namespace NightCamp.Core;

public sealed record TickReport(Observation Observation, string Seen, string Plan, GameCommand? Sent, bool ObserveOnly);

/// <summary>
/// One observe → decide → act cycle per tick. At most one command per tick; every command
/// gets an on-screen expectation that later ticks confirm (or retry, up to MaxAttemptsPerStep).
/// </summary>
public sealed partial class Engine
{
    readonly IGame _game;
    readonly IClock _clock;
    readonly AppSettings _s;
    readonly StateStore _store;
    readonly EventLog _log;
    string? _lastPlan;
    GameScreen? _lastScreen;
    string? _lastMap;
    bool? _lastAuto;
    /// <summary>บอสที่กำลังล่า (null = ฟาร์มแมปหลัก/สำรองตามปกติ) · รหัสแมปที่เห็นรอบนี้</summary>
    BossInfo? _boss;
    /// <summary>บอสที่ตัวละครกำลังตีอยู่ (จากรอบตรวจล่าสุด) รหัส/ชื่อ</summary>
    (string Id, string Name)? _fightBoss;
    string? _obsMapId;
    int? _obsLevel;
    /// <summary>แมปสำรองใช้ไม่ได้ทั้งหมดตอนแมปหลักเลเวลเกินช่วง: อยู่แมปหลักไปก่อนถึงเวลานี้ (กันวนสลับไปมา)</summary>
    DateTimeOffset? _mainLevelHoldUntil;
    bool _bossRefresh;

    public RunState State { get; private set; }
    public bool ObserveOnly { get; set; }

    /// <summary>ปิดหน้าต่างที่กำลังทำอยู่: กดพักแล้วหยุดทันที (เคยกด Esc/ปุ่มปิดต่ออีก ~9 วิ แย่งหน้าต่างที่ผู้ใช้เพิ่งเปิดหลังกดพัก)</summary>
    CancellationTokenSource? _pauseCut;
    readonly object _pauseLock = new();

    /// <summary>ปุ่มพัก: ดูอย่างเดียวตั้งแต่ตอนนี้ และหยุดการปิดหน้าต่างที่กำลังกดอยู่</summary>
    public void PauseNow()
    {
        ObserveOnly = true;
        lock (_pauseLock) _pauseCut?.Cancel();
    }

    public Engine(IGame game, IClock clock, AppSettings settings, StateStore store, EventLog log)
    {
        _game = game;
        _clock = clock;
        _s = settings;
        _store = store;
        _log = log;
        var loaded = store.Load();
        if (loaded != null)
        {
            State = Reopened(loaded);
            log.SetSession(State.SessionId);
            log.Write("resume", new
            {
                goal = State.Goal.ToString(),
                deadline = State.BackupDeadlineUtc,
                note = "เปิดแอปใหม่ อ่านสถานะจากจอจริงก่อนทำต่อ",
            });
            if (State.FarmingMap != null)
                EndFarm("ปิดแอประหว่างฟาร์ม");
            _reloadAfterReopen = true;
        }
        else
        {
            State = new RunState { StartedUtc = clock.UtcNow, BossSkip = store.TakeKeptBossSkip(clock.UtcNow), Character = store.TakeKeptCharacter() };
            log.SetSession(State.SessionId);
            log.Write("session_start", new { character = settings.CharacterName, main = settings.MainMap.Name });
        }
        Save();
        Dps = DpsStore.Load(DpsPath);
    }

    public MapRef MainTarget => State.AutoMain ?? _s.MainMap;
    public MapRef CurrentTarget => Target;

    /// <summary>บอสที่กำลังล่าอยู่ (โชว์บนแอป)</summary>
    public BossInfo? CurrentBoss => _boss;
    /// <summary>ปุ่มรีเฟรชในแอป: อ่านตารางบอสจากเกมรอบถัดไป</summary>
    public void RequestBossRefresh() => _bossRefresh = true;

    /// <summary>ลิสต์ของที่ผู้ใช้เลือกไว้ขายให้ลุงโกโก้</summary>
    public SellList SellList { get; set; } = new();
    DateTimeOffset _sellRetryAt;
    int _sellFails;

    /// <summary>
    /// ขายของในลิสต์: "ขายตอนนี้" = กลับแคมป์ไปขายเลย · "รอบหน้า" = รอจนตัวละครอยู่แคมป์
    /// รอบไปร้านปกติขายลิสต์ให้อยู่แล้ว (ShopPlan.Picks) ตรงนี้ไว้สำหรับตอนที่ไม่มีเหตุให้ไปร้าน หรือใช้ Premium ไปร้าน
    /// </summary>
    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? SellPicksStep(Observation o, DateTimeOffset now)
    {
        if (SellList.When is not (SellWhen.Now or SellWhen.NextTrip) || now < _sellRetryAt || SellList.Ordered is not { Count: > 0 } picks) return null;
        if (SellList.When == SellWhen.NextTrip && !IsCamp(o.MapName)) return null;
        var plan = $"ขายของในลิสต์ {picks.Count} รายการ";
        if (!IsCamp(o.MapName) && CampWarpBlocked(now)) return ToCamp(plan + " · กลับแคมป์ไปหาลุงโกโก้", now);
        return (plan + " · ไปหาลุงโกโก้", new SellPicksCmd(_s.CampMap, picks) { MarketOrders = MarketQueue.Ready }, ("sell-picks", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(20)));
    }

    void NotePickSale(PickSale r)
    {
        _sellFails = 0;
        NoteSale(_log, SellList, r);
    }

    /// <summary>ขายของในลิสต์เสร็จ: บันทึกว่าขายอะไรไป แล้วเอาออกจากลิสต์ (ใช้ทั้งตอนฟาร์ม และตอนกดขายโดยไม่ได้ฟาร์ม)</summary>
    public static void NoteSale(EventLog log, SellList list, PickSale r)
    {
        var items = list.Picks.Where(p => r.Sold.Contains(p.U)).Select(p => p.Label).ToList();
        list.Apply(r);
        log.Write("sell_picks", new { sold = r.Sold.Count, items, booked = r.Booked.Count, gone = r.Gone.Count, gold = r.Gold, failed = r.Failed.Values.Distinct() });
    }

    /// <summary>คิววางขายในตลาดกลาง: วางให้ตอนไปซื้อขายที่ลุงโกโก้เท่านั้น ไม่เดินไปวางต่างหาก (นอกจากกดวางตอนนี้)</summary>
    public MarketQueue MarketQueue { get; set; } = new();
    /// <summary>Premium เพิ่งไปร้านให้เมื่อไหร่ และยังไม่ได้วางขายต่อ · null = ไม่มีอะไรค้าง</summary>
    DateTimeOffset? _premiumShopUtc;
    volatile bool _marketNow;
    /// <summary>ปุ่ม "วางขายตอนนี้" ตอนกำลังฟาร์ม: รอบถัดไปพากลับแคมป์ไปวาง แล้วกลับไปฟาร์มต่อ</summary>
    public void RequestMarketNow(bool on = true) => _marketNow = on;
    public bool MarketNowPending => _marketNow;

    /// <summary>
    /// วางขายของในคิวแยกจากรอบไปร้าน: เฉพาะผู้ใช้กดวางตอนนี้ หรือ Premium เพิ่งไปซื้อขายที่ร้านให้เสร็จ (เกมเดินเอง แอปวางในเที่ยวนั้นไม่ได้)
    /// รอบไปร้านของแอปและรอบขายของในลิสต์วางให้ในเที่ยวเดียวกันอยู่แล้ว (MarketOrders)
    /// </summary>
    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? MarketStep(Observation o, DateTimeOffset now)
    {
        if (MarketQueue.Ready is not { Count: > 0 } orders) { _marketNow = false; return null; }
        bool premiumShopped = IsCamp(o.MapName) && _premiumShopUtc is { } shop && now - shop < TimeSpan.FromMinutes(5);
        if (!_marketNow && !premiumShopped) return null;
        var plan = $"วางขายในตลาดกลาง {orders.Count} รายการ";
        if (!IsCamp(o.MapName) && CampWarpBlocked(now)) return ToCamp(plan + " · กลับแคมป์ไปหาลุงโกโก้", now);
        return (plan + " · ไปหาลุงโกโก้", new MarketPostCmd(_s.CampMap, orders), ("market-post", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(20)));
    }

    void NoteMarketPost(MarketPostResult r, DateTimeOffset now)
    {
        var names = MarketQueue.Orders.ToDictionary(x => x.Ref, x => x.Label);
        MarketQueue.Apply(r, now);
        // ยังวางไม่ได้ (ชั้นเต็ม เกมไม่ตอบ): รอรอบไปร้านครั้งหน้า
        _premiumShopUtc = null;
        _marketNow = false;
        _log.Write("market_post", new { listed = r.Listed.Select(x => $"{names.GetValueOrDefault(x.Key, x.Key)} {x.Value}"), gone = r.Gone.Count, failed = r.Failed.Values.Distinct(), waiting = r.Waiting.Values.Distinct(), deposit = r.DepositTotal });
    }

    volatile bool _storeCheck;
    volatile IReadOnlyList<DepositPick>? _storePut;
    /// <summary>ปุ่มตรวจของในคลังตอนกำลังฟาร์ม: รอบถัดไปพาไปหาลุงโกโก้ อ่านของ แล้วกลับไปฟาร์ม · ผลแจ้งทาง StoreChecked</summary>
    /// <param name="put">ของที่จะฝากเข้าคลังด้วยในเที่ยวเดียวกัน</param>
    public void RequestStoreCheck(bool on = true, IReadOnlyList<DepositPick>? put = null) { _storePut = on ? put : null; _storeCheck = on; }
    /// <summary>ตรวจคลังเสร็จหรือไม่สำเร็จ (มาจากเธรดของ engine)</summary>
    public event Action<CommandResult>? StoreChecked;

    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? StoreCheckStep(Observation o, DateTimeOffset now)
    {
        if (!_storeCheck) return null;
        var put = _storePut;
        var what = put == null ? "ตรวจของในคลัง" : $"ฝากของเข้าคลัง {put.Count} รายการ";
        if (!IsCamp(o.MapName) && CampWarpBlocked(now)) return ToCamp(what + " · กลับแคมป์ไปหาลุงโกโก้", now);
        return (what + " · ไปหาลุงโกโก้", new CheckStoreCmd(_s.CampMap, put), ("store-check", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(20)));
    }

    MapRef Target => FollowTarget is { } tm
        ? tm
        : (_boss is { } tb ? BossMap(tb) : FarmTarget);
    MapRef? _bossMap;
    /// <summary>แมปที่จะไปหาบอส: บอส "ย่าน" = แมปที่กำลังไล่ดูในย่าน · บอสจุดเกิดแน่นอน = แมปของบอส</summary>
    MapRef BossMap(BossInfo b)
    {
        var spot = b.Area is { Count: > 0 } a ? a[Math.Min(State.BossAreaIndex, a.Count - 1)] : null;
        var (id, name) = spot != null ? (spot.Id, spot.Name) : (b.MapId, b.MapName);
        return _bossMap is { } m && m.Id == id ? m : _bossMap = new MapRef { Region = "", Name = name, Id = id };
    }

    MapRef FarmTarget => State.TestQueue == null && State.Avoid is { } av ? av.To : NormalTarget;

    /// <summary>แมปที่จะฟาร์มถ้าไม่ต้องหลบบอส</summary>
    MapRef NormalTarget => State.TestQueue != null ? MainTarget
        : State.Goal == FarmGoal.Main || _s.BackupMaps.Count == 0
            ? (_s.MatQuotaOn && State.QuotaMap is { } qm ? qm : MainTarget)
            : BackupInRange() ?? _s.BackupMaps[State.BackupIndex % _s.BackupMaps.Count];

    /// <summary>
    /// เปิด "จำกัดช่วงเลเวลมอน" ไว้ แล้วเลเวลมอนของแมป (จากสมุดแมปของเกม) ไม่อยู่ในช่วง Lv ตัว − LevelBelow ถึง Lv ตัว + LevelAbove
    /// → ข้อความบอกเหตุผล · null = ผ่าน / ไม่รู้เลเวล / ปิดการจำกัด
    /// </summary>
    string? LevelBlock(MapRef m)
    {
        if (!_s.LevelRangeOn || _obsLevel is not { } lv || State.MapBook is not { Count: > 0 } book) return null;
        var info = m.Id != null ? book.FirstOrDefault(b => b.Id == m.Id) : book.FirstOrDefault(b => b.Name == m.Name);
        if (info == null) return null;
        int min = lv - _s.LevelBelow, max = lv + _s.LevelAbove;
        return info.LvMin < min || info.LvMax > max ? $"{m.Name} เลเวลมอน {info.LvMin}–{info.LvMax} เกินช่วงที่รับได้ {min}–{max}" : null;
    }

    string? ElementBlock(MapRef m) => _s.ExcludedMobElementReason(BookInfo(m));
    string? MapBlock(MapRef m) => LevelBlock(m) ?? ElementBlock(m);

    /// <summary>แมปสำรองตัวถัดไป (นับจาก BackupIndex) ที่เลเวลอยู่ในช่วงและไม่มีมอนธาตุที่งด · null = ไม่มีเลย</summary>
    MapRef? BackupInRange()
    {
        int n = _s.BackupMaps.Count;
        for (int i = 0; i < n; i++)
        {
            var m = _s.BackupMaps[(State.BackupIndex + i) % n];
            if (MapBlock(m) == null) return m;
        }
        return null;
    }

    /// <summary>
    /// แมปหลักเลเวลมอนเกินช่วงหรือมีมอนธาตุที่ตั้งงด → ไปฟาร์มแมปสำรองแทน · กลับแมปหลักเองเมื่อเงื่อนไขผ่านแล้ว
    /// </summary>
    void CheckMainLevel(DateTimeOffset now)
    {
        var why = MapBlock(MainTarget);
        bool canBackup = _s.BackupEnabled && BackupInRange() != null;
        if (State.Goal == FarmGoal.Main && why != null && canBackup && State.QuotaMap == null && !(_mainLevelHoldUntil is { } h && now < h))
        {
            SetGoal(FarmGoal.Backup, "แมปหลัก " + why + " → ไปแมปสำรอง", now);
            State.MainOffLevel = true;
        }
        else if (State.Goal == FarmGoal.Backup && State.MainOffLevel && (why == null || !canBackup))
            SetGoal(FarmGoal.Main, why == null ? "แมปหลักพร้อมฟาร์มแล้ว (เลเวลและธาตุผ่าน)" : "ไม่มีแมปสำรองที่ผ่านเงื่อนไข กลับแมปหลัก", now);
    }

    /// <summary>แผนกินยาล่าสุด (สำหรับแสดงบนหน้าจอแอป)</summary>
    public PotionPlanner.Plan? PotionPlan { get; private set; }
    /// <summary>เงิน/EXP/ยาที่ใช้ต่อชั่วโมง จากเกมจริง</summary>
    public Economy Economy { get; private set; } = new();

    /// <summary>แผนยาฟ้าล่าสุด</summary>
    public PotionPlanner.Plan? SpPlan { get; private set; }

    bool IsCamp(string? map) => map != null && _s.CampNames.Contains(map);
    bool IsKnownFarmMap(string? map) => map != null &&
        (map == _s.MainMap.Name || map == State.AutoMain?.Name || map == State.QuotaMap?.Name || _s.BackupMaps.Any(b => b.Name == map) || map == State.LeftFarmMap
         || (_s.PartySync == PartySyncMode.Follower && (map == FollowTarget?.Name || map == _followPrevMap))
         || State.MapStats.ContainsKey(map) || State.TestQueue?.Any(m => m.Name == map) == true
         || (_s.BossHuntOn || SeasonWantsBoss) && State.BossList?.Any(b => b.MapName == map || b.Area?.Any(a => a.Name == map) == true) == true);

    public async Task<TickReport> TickAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var obs = await _game.ObserveAsync(ct);
        await UseCharacterAsync(obs, now, ct);
        AddDps(now);
        _obsMapId = obs.MapId;
        if (obs.Level is { } olv) _obsLevel = olv;
        CancelTestIfAsked(now);
        // พักแอปหรือย่อหน้าต่างเกมไว้ = แอปกดพาไปแมปทดสอบไม่ได้: เลื่อนเวลาเริ่มออกไป ไม่นับเข้า 8 นาทีของ "ไปไม่ถึง"
        if (ObserveOnly || obs.Screen == GameScreen.Blocked) _testIdleFrom ??= now;
        else if (_testIdleFrom is { } idle)
        {
            _testIdleFrom = null;
            if (State.TestLegStartUtc is { } leg) State.TestLegStartUtc = leg + (now - (idle > leg ? idle : leg));
        }
        if (obs.Screen == GameScreen.InGame && !obs.IsDead) { _lastAlive = obs; _lastAliveAt = now; }
        if (obs.Screen == GameScreen.InGame && IsCamp(obs.MapName)) { _campWarpBlockedUntil = null; _campWarpFails = 0; }
        if (await MaybeRecoverPageAsync(obs, now, ct) is { } rp) return rp;
        if (await MaybeFixDeafGameAsync(obs, now, ct) is { } dg) return dg;
        if (await MaybeReloadAfterReopenAsync(obs, ct) is { } ro) return ro;
        bool walkArrived = State.WalkTo is { } wtn && (obs.MapName == wtn || State.WalkToId != null && obs.MapId == State.WalkToId);
        if (State.WalkTo is { } wt0 && (walkArrived || State.WalkSinceUtc is not { } ws0 || now - ws0 > TimeSpan.FromMinutes(30)))
        {
            _log.Write("walk_end", new { map = wt0, arrived = walkArrived });
            State.WalkTo = null; State.WalkToId = null; State.WalkSinceUtc = null;
        }
        if (obs.LootFlipFixes is { } lf)
        {
            if (_lootFlipSeen is { } lf0 && lf > lf0)
                _log.Write("loot_flipflop", new { map = obs.MapName, n = lf - lf0, detail = "ยังหันซ้ายขวาอยู่กับที่ · ไม่เดินไปเก็บของรอบตัว 20 วิ" });
            _lootFlipSeen = lf;
        }
        NoteChanges(obs);
        Economy.Add(now, obs);
        AccumulateMapStats(obs, now);
        TrackConnection(obs, now);
        // เข้าเกมได้แล้ว: ปัญหาตอนอยู่นอกเกม (ล็อกอิน/เลือกเซิร์ฟ/เลือกตัว) หมดไปแล้ว ไม่ต้องโชว์ค้าง
        if (obs.Screen == GameScreen.InGame && State.StuckStep is "login" or "server" or "open-server" or "select-char" or "enter-game")
        {
            State.StuckStep = null;
            State.StuckReason = null;
            State.CooldownUntilUtc = null;
        }
        var curMain = MainTarget.Name;
        if (State.LastMainMap != null && !string.IsNullOrEmpty(curMain) && State.LastMainMap != curMain)
        {
            State.MainUnsafeUntilUtc = null;
            State.BackupDeadlineUtc = null;
            State.BackupStartedUtc = null;
            State.MainReturnOrderedUtc = null;
            State.QuotaBackup = false;
            State.QuotaMap = null;
            if (State.StuckStep == "travel") { State.CooldownUntilUtc = null; State.StuckStep = State.StuckReason = null; State.Attempts.Clear(); }
            if (State.Goal == FarmGoal.Backup)
                SetGoal(FarmGoal.Main, $"เปลี่ยนแมปหลักเป็น {curMain}", now);
            _log.Write("main_map_changed", new { from = State.LastMainMap, to = curMain });
        }
        State.LastMainMap = curMain;
        CheckDeadline(now);
        CheckMainLevel(now);
        var minMoneyAtMs = State.StartedUtc > DateTimeOffset.MinValue.AddMinutes(1)
            ? State.StartedUtc.AddMinutes(-1).ToUnixTimeMilliseconds()
            : 0;
        bool moneyLogged = false;
        if (obs.VaultMoves is { Count: > 0 } vMoves)
        {
            foreach (var m in vMoves)
            {
                if (m.Key.Length == 0 || !_seenVaultMoves.Add(m.Key)) continue;
                if (m.AtMs > 0 && m.AtMs < minMoneyAtMs) continue;
                if (!State.SeenMoneyKeys.Add(m.Key)) continue;
                moneyLogged = true;
                _log.Write("vault_coin", new
                {
                    key = m.Key,
                    op = m.Op == "coinsIn" ? "in" : "out",
                    coins = m.Coins,
                    vault_coins = m.VaultCoins,
                    hero = m.Hero,
                    map = obs.MapName,
                });
            }
        }
        if (obs.MailClaims is { Count: > 0 } mClaims)
        {
            foreach (var m in mClaims)
            {
                if (m.Key.Length == 0 || !_seenMailClaims.Add(m.Key)) continue;
                if (m.AtMs > 0 && m.AtMs < minMoneyAtMs) continue;
                if (!State.SeenMoneyKeys.Add(m.Key)) continue;
                moneyLogged = true;
                _log.Write("mail_claim", new
                {
                    key = m.Key,
                    gold = m.Gold,
                    market_gold = m.MarketGold,
                    other_gold = m.OtherGold,
                    letters = m.Letters,
                    map = obs.MapName,
                });
            }
        }
        if (moneyLogged) Save();
        NoteBossKills(obs);
        if (obs.Screen == GameScreen.InGame && obs.Level is { } plv && obs.ExpPercent is { } pexp
            && (State.LastProgressLogUtc is not { } lp || now - lp >= TimeSpan.FromMinutes(_s.ProgressLogMinutes)))
        {
            State.LastProgressLogUtc = now;
            // บันทึกส่วนต่างเงินเทียบกับรอบก่อนที่อ่านค่าถูกต้อง (>0) เพื่อให้ไล่ดูใน log ได้ชัดว่าช่วงไหนเงินขึ้น/ลง
            long? goldDelta = _lastLoggedGold is { } lg && obs.Gold is > 0 and var g0 ? g0 - lg : null;
            if (obs.Gold is > 0) _lastLoggedGold = obs.Gold;
            _log.Write("progress", new
            {
                lv = plv, exp = pexp, gold = obs.Gold, gold_delta = goldDelta, vault_gold = obs.VaultCoins, kills = obs.Kills,
                weight = obs.Weight, weight_max = obs.WeightMax, red = obs.RedPotions, blue = obs.BluePotions,
                dur = obs.MinDurability, ch = obs.Channel, map = obs.MapName, auto = obs.AutoOn,
            });
        }

        // ตารางบอส (อ่านอย่างเดียว) แล้วเลือกบอสที่จะล่าตอนนี้
        if (obs.Screen == GameScreen.InGame && !obs.IsDead) { await MaybeReadSeasonAsync(now, ct); await MaybeReadBossesAsync(now, ct); await MaybeReadMapBookAsync(obs, now, ct); await MaybeReadBossWikiAsync(now, ct); await MaybeReadDungeonsAsync(obs, now, ct); await MaybeReadMonBookAsync(now, ct); await MaybeReadMatEconomyAsync(now, ct); }
        CheckMatQuota(now);
        _fightBoss = obs.Screen == GameScreen.InGame && !obs.IsDead && obs.FightingBoss is { Length: > 0 } fid ? (fid, obs.FightingBossName ?? fid) : null;
        ReadPartyLeader(obs, now);
        UpdateBoss(now);
        UpdateAvoid(obs, now);
        SyncPartyState(obs, now);
        await MaybeMaintainPartyAsync(obs, now, ct);

        // พักแอป (ดูอย่างเดียว): ปล่อยตัวทำอาชีพเสริมในเกม ไม่ให้ทำต่อเองระหว่างผู้ใช้เล่นเอง
        if (ObserveOnly && State.LifeJob != null && obs.Screen == GameScreen.InGame) await StopLifeAsync("พักแอป", ct);

        // 0) Potion: independent of any pending step (also while walking to the map).
        if (!ObserveOnly && await MaybeDrinkAsync(obs, now, ct) is { } drank)
        {
            // เลือดน้อยและโดนตีอยู่: กินยาแล้วเปิด AUTO สู้กลับในรอบเดียวกัน ไม่รออีกรอบ
            if (State.Pending is { } dp0 && NeedsFightBack(dp0, obs)) await FightBackAsync(obs, now, ct);
            return drank;
        }

        // 0b) หน้าสรุปคืนเด้งขึ้นระหว่างรอผลคำสั่ง (เช่นเดินทางแล้วเกมปิด AUTO): กด "เยี่ยม! ไปต่อ" ทันที ไม่รอคำสั่งเดิมหมดเวลา
        //     คำสั่งเดิม (เช่นเดินทาง) ยังรอผลต่อ · ไม่มีคำสั่งค้าง = ใช้ขั้นหน้าสรุปด้านล่างตามเดิม
        if (!ObserveOnly && obs.Screen == GameScreen.Summary && State.Pending is { Key: not "dismiss-summary" } sp)
        {
            var dsc = new DismissSummaryCmd();
            var dr = await _game.ExecuteAsync(dsc, ct);
            _log.Write("summary_closed", new { during = sp.Key, ok = dr.Ok, detail = dr.Detail });
            return Report(obs, $"ปิดหน้าสรุปคืน (ระหว่าง{sp.Title})", dsc);
        }

        // 0c) อยู่ในห้องดันเจี้ยน (หรือเพิ่งออกมา): งานอื่นรอหมด
        if (await DungeonRoomAsync(obs, now, ct) is { } dun) return dun;

        // 1) A command is waiting for confirmation.
        if (State.Pending is { } dp && obs.IsDead && dp.Key != "return-camp")
        {
            // Death overrides whatever we were waiting for.
            if (dp.Key == "auto-on" && dp.Attempt >= 2) State.AutoFailUtc = now;
            _log.Write("result", new { step = dp.Key, result = "dead", title = dp.Title, attempt = dp.Attempt });
            State.Attempts.Remove(dp.Key);
            State.Pending = null;
        }
        if (State.Pending is { } p)
        {
            if (Satisfied(p, obs))
            {
                _log.Write("result", new { step = p.Key, result = "ok", title = p.Title, attempt = p.Attempt });
                State.Attempts.Remove(p.Key);
                State.Pending = null;
                if (State.StuckStep == p.Key) { State.StuckStep = null; State.StuckReason = null; }
            }
            // สู้กลับเฉพาะตอนแอปกินยาช่วยไม่ไหวแล้ว (เลือดต่ำมาก/ยาหมด): ปกติแอปกินยาเองระหว่างทาง
            // เปิด AUTO กลางทางจะทำให้ AUTO ฟาร์มแมปทางผ่าน แล้วต้องวาร์ปกลับแคมป์ วนไม่จบ
            else if (p.Key == "travel" && LowRed(obs) && !IsCamp(obs.MapName))
            {
                // ยาแดงใกล้หมดระหว่างเดินไปแมป: เลิกเดิน ให้ขั้นตัดสินใจด้านล่างวาร์ปกลับแคมป์ไปซื้อยา
                State.Pending = null;
                _log.Write("travel_abort", new { map = obs.MapName, red = obs.RedPotions, reason = "ยาแดงใกล้หมด" });
            }
            else if (!ObserveOnly && NeedsFightBack(p, obs))
            {
                var fb = await FightBackAsync(obs, now, ct);
                return Report(obs, $"โดนตีอยู่ HP {obs.HpPercent:0}% · เปิด AUTO สู้กลับ", fb);
            }
            else if (now < p.ExpectByUtc)
            {
                if (p.Key != "walk-camp" || !WalkHomeStalled(obs, now)) return Report(obs, $"รอผล: {p.Title}", null);
                State.Pending = null;
                Failed(p.Key, p.Title, $"เดินไม่คืบ ติดอยู่ที่ {obs.MapName}", now);
            }
            else
            {
                State.Pending = null;
                if (p.Key == "warp-camp" && CampWarpFailed("กดวาร์ปแล้วไม่ไป", LowRed(obs), now)) State.Attempts.Remove(p.Key);
                else if (p.Key == "friend-warp")
                {
                    _friendWarpCooldownUntil = now + TimeSpan.FromSeconds(90);
                    State.Attempts.Remove(p.Key);
                    _log.Write("friend_warp_fallback", new { detail = $"ไม่เห็นผลบนจอภายในเวลา ({ExpectText(p)})" });
                }
                else Failed(p.Key, p.Title, $"ไม่เห็นผลบนจอภายในเวลา ({ExpectText(p)})", now);
            }
        }

        if (!obs.ServerDown && obs.Screen is not (GameScreen.Loading or GameScreen.Unknown)) { State.ServerDownSinceUtc = null; State.ServerDownReloads = 0; }
        if (!(obs.Screen == GameScreen.CharacterSelect && obs.EnteringGame) && obs.Screen is not (GameScreen.Loading or GameScreen.Unknown or GameScreen.Blocked)) State.EnteringSinceUtc = null;
        if (obs.Screen == GameScreen.InGame) State.EnteringReloads = 0;

        // 2) Back-off after a step failed too many times.
        // ขั้นของหน้าเข้าเกม (ล็อกอิน/เซิร์ฟเวอร์/เลือกตัว/เข้าเล่น) ค้างไว้ แต่ตอนนี้อยู่ในเกมแล้ว = ผ่านแล้ว ทำต่อทันที
        // (เคยค้างรอ 5 นาทีหลังเกมต่อกลับเอง ทั้งที่ตัวละครยืนอยู่ในแมปฟาร์ม)
        // หรือหน้าจอเปลี่ยนไปแล้ว (เช่นค้างหน้าเลือกเซิร์ฟเวอร์ตอนปิดปรับปรุง แล้วเกมพาไปหน้าเลือกตัวเอง) = ทำขั้นถัดไปเลย
        if (State.CooldownUntilUtc != null && StuckScreenLeft(State.StuckStep, obs.Screen))
        {
            _log.Write("cooldown_cleared", new { step = State.StuckStep, screen = obs.Screen.ToString(), reason = "หน้าจอเปลี่ยนแล้ว" });
            State.CooldownUntilUtc = null; State.StuckStep = null; State.StuckReason = null;
        }
        // ตายระหว่างรอ = จัดการการตายก่อน (นับ/กดกลับค่าย) ไม่รอจนหมดเวลาพัก
        if (State.CooldownUntilUtc is { } cd && now < cd && !obs.IsDead)
        {
            // ระหว่างรอลองใหม่ ห้ามยืนในแมปที่มีมอนโดยไม่มี AUTO (เคยยืนให้มอนตีจนตาย): วาร์ปกลับแคมป์ก่อน
            if (!ObserveOnly && obs.Screen == GameScreen.InGame && !obs.IsDead && !obs.AutoOn && obs.MapName != null && !IsCamp(obs.MapName)
                && !AtLifeFarm(obs) && State.Pending == null && (_safeWarpAt is not { } sw || now - sw > TimeSpan.FromMinutes(2)))
            {
                _safeWarpAt = now;
                var wc = new WarpToCampCmd(_s.CampMap);
                var wr = CampWarpBlocked(now) ? CommandResult.Fail(_campWarpWhy) : await _game.ExecuteAsync(wc, ct);
                _log.Write("safe_warp", new { map = obs.MapName, step = State.StuckStep, ok = wr.Ok, detail = wr.Detail });
                if (!wr.Ok)
                {
                    // วาร์ปออกไม่ได้: เปิด AUTO สู้ ดีกว่ายืนเฉยให้มอนตี
                    var ac = new SetAutoCmd(true);
                    var ar = await _game.ExecuteAsync(ac, ct);
                    _log.Write("safe_auto", new { map = obs.MapName, ok = ar.Ok, detail = ar.Detail });
                    return Report(obs, $"ค้างที่ขั้น \"{State.StuckStep}\" · วาร์ปกลับแคมป์ไม่ได้ เปิด AUTO สู้ไว้ก่อน รอลองใหม่ {ToLocal(cd):HH:mm}", ac);
                }
                return Report(obs, $"ค้างที่ขั้น \"{State.StuckStep}\" · ไม่ยืนในแมปมอนโดยไม่มี AUTO: วาร์ปกลับแคมป์ รอลองใหม่ {ToLocal(cd):HH:mm}", wc);
            }
            return Report(obs, $"ค้างที่ขั้น \"{State.StuckStep}\" ({State.StuckReason}) · ลองใหม่ {ToLocal(cd):HH:mm}", null);
        }
        State.CooldownUntilUtc = null;

        // 2.5) Housekeeping that reads/sets game panels: potion threshold, map choice.
        if (obs.Screen == GameScreen.InGame && obs.HpMax is { } mhp && obs.Vit is { } vit)
            PotionPlan = PotionPlanner.Make(mhp, vit, _s.PotionPlan, 30, _s.MaxPotionWastePercent, AutoHpFraction);
        if (obs.Screen == GameScreen.InGame && obs.SpMax is > 0 && obs.Int is { } intStat)
            SpPlan = PotionPlanner.MakeSp(obs.SpMax.Value, intStat, _s.SpPotionPlan, _s.MaxPotionWastePercent, _s.AutoSpPercent > 0 ? _s.AutoSpPercent / 100.0 : null);
        if (!ObserveOnly && obs.Screen == GameScreen.InGame && !obs.IsDead && !obs.WindowOpen && State.HaltReason == null)
        {
            if (await MaybeRestartBrowserAsync(obs, now, ct) is { } rb) return rb;
            if (await MaybeClaimSeasonAsync(obs, now, ct) is { } sc) return sc;
            if (await MaybeDungeonAsync(obs, now, ct) is { } md) return md;
            if (await MaybeSeasonLifeAsync(obs, now, ct) is { } sl) return sl;
            if (State.NeedAllMonsters && obs.AutoOn && obs.HpPercent is > 70 && State.Pending == null && OnTarget(obs.MapName, Target))
            {
                State.NeedAllMonsters = false;
                var all = new SelectAllMonstersCmd();
                var ar = await _game.ExecuteAsync(all, ct);
                _log.Write("all_monsters", new { map = obs.MapName, ok = ar.Ok, detail = ar.Detail });
                return Report(obs, "มาถึงแมปแล้ว · ตั้ง AUTO ให้ตีมอนทุกชนิด", all);
            }
            if (await MaybeRunExpTestAsync(obs, now) is { } et) return et;
            if (State.TestQueue == null)
            {
                CheckPotionCost(obs, now);
                MaybeTrialSwitch(obs, now);
            }
            if (await MaybeLootBossAsync(obs, now, ct) is { } lb) return lb;
            if (await MaybeWearBossSetAsync(obs, now, ct) is { } ws) return ws;
            if (await MaybeSwapArtsAsync(obs, now, ct) is { } sa) return sa;
            if (await MaybeMailAsync(obs, now, ct) is { } mb) return mb;
            if (await MaybeDailyAsync(obs, now, ct) is { } dy) return dy;
            if (await MaybeBuildAsync(obs, now, ct) is { } bd) return bd;
            // ยืนในแมปมอนโดย AUTO ปิด (เช่นเพิ่งเดินถึงแมปใหม่): เปิด AUTO ก่อน งานตั้งค่าไว้ทำรอบหลัง
            // (เคยตั้งค่า AUTO ในเกมก่อน 1 รอบ ตัวละครยืนเฉยให้มอนรุมจนตายทันทีที่ถึง)
            bool exposed = !obs.AutoOn && obs.MapName != null && !IsCamp(obs.MapName) && State.Pending == null;
            if (!exposed)
            {
                if (await MaybeApplyAutoPotionAsync(obs, now, ct) is { } ap) return ap;
                if (await MaybeApplyGameAutoAsync(obs, now, ct) is { } ga) return ga;
                if (await MaybeUseBoostAsync(obs, now, ct) is { } bu) return bu;
                if (await MaybeCheckMapAsync(obs, now, ct) is { } mc) return mc;
            }
            // ล่าบอส: AUTO ปิดระหว่างเดินหาบอส ตั้ง AUTO ให้ตีเฉพาะบอสไว้ก่อนเปิด (กดในหน้าต่าง AUTO ไม่กี่วิ)
            else if (State.BossKey != null && await MaybeApplyGameAutoAsync(obs, now, ct) is { } gb) return gb;
        }

        // 3) Decide.
        var (plan, cmd, expect) = Decide(obs, now);
        if (cmd is HuntBossCmd hunt)
            return ObserveOnly ? Report(obs, "[ดูอย่างเดียว] จะทำ: " + cmd.Title, null, observeOnly: true) : await HuntBossAsync(obs, now, hunt, plan, ct);
        if (cmd == null || expect == null)
            return Report(obs, plan, null);

        if (ObserveOnly)
            return Report(obs, "[ดูอย่างเดียว] จะทำ: " + cmd.Title, null, observeOnly: true);

        // นับเวลาลองซื้อใหม่จากตอนที่ไปร้านจริง (เคยนับตอนกดหยุดชั่วคราว แล้วยืนรอที่ฐาน 10 นาทีไม่ไปซื้อ)
        if (cmd is ShopTripCmd or BuySuppliesCmd) { State.LastShopUtc = now; State.RedAtShop = obs.RedPotions; State.ShopAfterCheck = true; }
        if (cmd is BuySuppliesCmd) _premiumShopUtc = now;
        if (cmd is ChangeChannelCmd)
        {
            _log.Write("channel_crowd", new { map = obs.MapName, ch = obs.Channel, others = obs.OthersOnMap, seconds = State.CrowdSinceUtc is { } cs ? (int)(now - cs).TotalSeconds : 0 });
            _prevHopBeforeAttempt = State.LastHopUtc;
            State.LastHopUtc = now; State.CrowdSinceUtc = null; State.CrowdLastUtc = null;
        }
        var key = expect.Value.key;
        State.Attempts.TryGetValue(key, out var n);
        n++;
        State.Attempts[key] = n;
        _log.Write("action", new { step = key, action = cmd.Title, attempt = n, map = obs.MapName, goal = State.Goal.ToString() });

        CommandResult res;
        CancellationTokenSource? cut = null;
        if (cmd is CloseWindowsCmd)
            lock (_pauseLock)
            {
                _pauseCut = cut = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (ObserveOnly) cut.Cancel(); // กดพักหลังตัดสินใจแต่ก่อนเริ่มกด
            }
        try
        {
            res = await _game.ExecuteAsync(cmd, cut?.Token ?? ct);
            if (cmd is TravelCmd tc && res.LandedMap is { } landed && landed != tc.Map.Name)
            {
                State.WarpLanding[tc.Map.Name] = landed;
                _log.Write("warp_landing", new { map = tc.Map.Name, landed });
            }
        }
        catch (OperationCanceledException) when (cut != null && !ct.IsCancellationRequested)
        {
            // กดพักระหว่างปิดหน้าต่าง: เลิกกด ปล่อยหน้าต่างไว้ให้ผู้ใช้ (ไม่นับเป็นความล้มเหลวของขั้นนี้)
            _log.Write("action_cancelled", new { step = key, reason = "กดพัก" });
            State.Attempts.Remove(key);
            return Report(obs, "พักแล้ว · หยุดปิดหน้าต่าง", cmd, observeOnly: true);
        }
        catch (OperationCanceledException)
        {
            _log.Write("action_cancelled", new { step = key });
            if (cmd is ShopTripCmd or BuySuppliesCmd)
            {
                // กดหยุดระหว่างไปร้าน = ยังไม่ได้ซื้อ: ไม่นับเป็นรอบซื้อ เริ่มใหม่แล้วไปร้านได้ทันที
                // (เคยนับไว้ เริ่มฟาร์มใหม่แล้วยาแดง 0 ยืนรอที่แคมป์ 10 นาทีโดยไม่เปิด AUTO)
                State.LastShopUtc = null; State.RedAtShop = null; State.ShopAfterCheck = false;
                _premiumShopUtc = null;
                Save();
            }
            throw;
        }
        finally
        {
            if (cut != null) lock (_pauseLock) { _pauseCut = null; cut.Dispose(); }
        }

        if (res.PickSale is { } sale) NotePickSale(sale);
        if (res.MarketPost is { } posted) NoteMarketPost(posted, now);
        if (!res.Ok && cmd is MarketPostCmd && !res.CampUnreachable)
        {
            // วางขายไม่ได้ไม่ใช่เหตุให้หยุดฟาร์ม: ลองใหม่ตอนไปร้านครั้งหน้า
            State.Attempts.Remove(key);
            _premiumShopUtc = null;
            _marketNow = false;
            _log.Problem("market-post", $"วางขายในตลาดกลางไม่สำเร็จ: {res.Detail} · ของยังอยู่ในคิว จะลองใหม่ตอนไปร้านลุงโกโก้ครั้งหน้า");
            return Report(obs, $"{plan} · ไม่สำเร็จ: {res.Detail}", cmd);
        }
        if (cmd is CloseWindowsCmd && res.Detail != null) _log.Write("close_windows", new { ok = res.Ok, windows = res.Detail });
        if (cmd is CheckStoreCmd)
        {
            // ทำครั้งเดียวต่อการกด: ไม่สำเร็จก็บอกผู้ใช้ แล้วกลับไปฟาร์ม
            _storeCheck = false;
            _storePut = null;
            _log.Write("store_check", new { ok = res.Ok, detail = res.Detail });
            if (res.Deposit is { } dep) _log.Write("deposit", new { done = dep.Done, left = dep.Left, note = dep.Note });
            StoreChecked?.Invoke(res);
            if (!res.Ok && !res.CampUnreachable)
            {
                State.Attempts.Remove(key);
                return Report(obs, $"{plan} · ไม่สำเร็จ: {res.Detail}", cmd);
            }
        }
        if (!res.Ok && cmd is SellPicksCmd && !res.CampUnreachable)
        {
            // ขายลิสต์ไม่ได้ไม่ใช่เหตุให้หยุดฟาร์ม: ลองใหม่ 2 ครั้ง แล้วเลิกจนกว่าผู้ใช้จะกดอีก
            State.Attempts.Remove(key);
            _sellRetryAt = now + TimeSpan.FromMinutes(1);
            if (++_sellFails >= 3)
            {
                _sellFails = 0;
                SellList.Order(SellWhen.NotYet);
                _log.Problem("sell-picks", $"ขายของในลิสต์ไม่สำเร็จ: {res.Detail} · ของยังอยู่ในลิสต์ กดขายใหม่ได้ที่แท็บกระเป๋าและคลัง");
            }
            return Report(obs, $"{plan} · ไม่สำเร็จ: {res.Detail}", cmd);
        }
        if (!res.Ok && cmd is ChangeChannelCmd)
        {
            // ย้ายไม่ได้ (ไม่มี CH ว่าง / เกมให้รอ) ไม่ใช่ขั้นค้าง: ฟาร์มต่อ แล้วดูใหม่หลังพักการย้าย
            State.Attempts.Remove(key);
            if (res.ChannelNoBetter)
            {
                State.LastHopUtc = _prevHopBeforeAttempt;
                _noBetterChStrangers = Math.Max(1, obs.OthersOnMap ?? 1);
                _noBetterChUntil = now + TimeSpan.FromSeconds(45);
                _log.Write("channel_hop", new { ok = false, no_better = true, detail = res.Detail });
                return Report(obs, $"{res.Detail} · ฟาร์ม CH เดิมต่อ (เช็กใหม่ใน 45 วิ หรือเมื่อมีคนเพิ่ม)", cmd);
            }
            _log.Write("channel_hop", new { ok = false, detail = res.Detail });
            return Report(obs, $"ไม่ได้ย้าย CH: {res.Detail} · ดูใหม่หลัง {ToLocal(now + TimeSpan.FromMinutes(Math.Max(5, _s.HopCooldownMinutes))):HH:mm}", cmd);
        }
        if (!res.Ok && cmd is TravelCmd { FromField: true } ftc && res.Detail == FailCodes.NoWarp)
        {
            // ไม่มีปุ่มวาร์ปตรงไปแมปนี้: รอบหน้ากลับแคมป์ก่อนแล้วเดินไปตามเดิม (ไม่เดินจากแมปมอน)
            _noFieldWarp.Add(ftc.Map.Name);
            State.Attempts.Remove(key);
            return Report(obs, $"{plan} · ไม่มีปุ่มวาร์ปไป {ftc.Map.Name} จากที่นี่ กลับแคมป์ก่อน", cmd);
        }
        if (!res.Ok && cmd is TravelCmd { FromField: true } gtc && res.Detail == FailCodes.NoGold)
        {
            // เงินไม่พอค่าวาร์ปตรงจากแมปฟาร์ม: กลับแคมป์ก่อน (วาร์ปไม่ไหวก็เดิน) แล้วเดินไปแมปใหม่ · 10 นาทีค่อยลองวาร์ปตรงอีก (ฟาร์มแล้วมีเงิน)
            _fieldWarpNoGoldUntil = now + TimeSpan.FromMinutes(10);
            State.Attempts.Remove(key);
            return Report(obs, $"{plan} · เงินไม่พอค่าวาร์ปไป {gtc.Map.Name} กลับแคมป์ก่อนแล้วเดินไป", cmd);
        }
        if (!res.Ok && (cmd is WarpToCampCmd || res.CampUnreachable))
        {
            if (cmd is ShopTripCmd)
            {
                // ไม่ได้ไปถึงร้านเลย: ไม่นับเป็นรอบซื้อ ถึงแคมป์เมื่อไหร่ซื้อได้ทันที
                State.LastShopUtc = null; State.RedAtShop = null; State.ShopAfterCheck = false;
            }
            var warpWhy = res.Detail == FailCodes.NoGold ? "เงินไม่พอค่าวาร์ป" : res.Detail ?? "วาร์ปไม่ได้";
            if (CampWarpFailed(warpWhy, res.Detail == FailCodes.NoGold || LowRed(obs), now))
            {
                State.Attempts.Remove(key);
                return Report(obs, $"{plan} · {warpWhy} จะเดินกลับแคมป์แทน", cmd);
            }
        }
        if (!res.Ok && cmd is WarpToFriendCmd wtf)
        {
            _friendWarpCooldownUntil = now + TimeSpan.FromSeconds(90);
            State.Attempts.Remove(key);
            _log.Write("friend_warp_fallback", new { friend = wtf.FriendName, detail = res.Detail });
            if (wtf.TargetMap is { Name.Length: > 0 } ft && obs.Channel != null && (string.IsNullOrEmpty(wtf.TargetChannel) || obs.Channel == wtf.TargetChannel))
            {
                var fbCmd = Travel(obs, ft);
                if (!IsCamp(obs.MapName)) fbCmd = fbCmd with { FromField = true };
                var fbRes = await _game.ExecuteAsync(fbCmd, ct);
                _log.Write("friend_warp_instant_travel", new { to = ft.Name, ok = fbRes.Ok, detail = fbRes.Detail });
                if (fbRes.Ok)
                {
                    if (fbRes.LandedMap is { Length: > 0 } lm && lm != ft.Name) State.WarpLanding[ft.Name] = lm;
                    State.Pending = new PendingStep
                    {
                        Key = "travel",
                        Title = $"เดินทางไป {ft.Name}",
                        Expect = ExpectKind.MapIs,
                        Arg = ft.Name,
                        IssuedUtc = now,
                        ExpectByUtc = _clock.UtcNow + (fbRes.Walking ? TimeSpan.FromMinutes(8) : TimeSpan.FromSeconds(60)),
                        Attempt = 1,
                    };
                    return Report(obs, $"วาร์ปหน้าเพื่อนไม่พร้อม → วาร์ปแมปไป {ft.Name} ทันที", fbCmd);
                }
            }
            return Report(obs, $"{plan} · วาร์ปหน้าเพื่อนไม่ได้ ({res.Detail}) · ใช้วาร์ปแมป/ย้าย CH แทน", cmd);
        }
        if (!res.Ok)
        {
            // ทดสอบ EXP: แมปที่วาร์ปไปไม่ได้/เวลไม่ถึง ข้ามทันที ไม่ต้องรอ 8 นาที
            if (cmd is TravelCmd && res.Detail is FailCodes.LevelOutOfRange or FailCodes.MapNotFound or FailCodes.NoWarp
                && State.TestQueue is { } tq && State.TestIndex >= 0 && State.TestIndex < tq.Count)
            {
                var m = tq[State.TestIndex];
                var why = res.Detail switch { FailCodes.NoWarp => "ยังไม่เคยไป วาร์ปไม่ได้", FailCodes.LevelOutOfRange => "เลเวลไม่ถึง", _ => "หาแมปไม่เจอ" };
                AddTestResult(Res(m, null, null, null, why));
                _log.Write("exp_test_map", new { map = m.Name, note = why });
                State.Attempts.Remove(key);
                NextTestMap(now);
                return Report(obs, $"{TestLabel}: ข้าม {m.Name} ({why})", cmd);
            }
            if (cmd is TravelCmd { } atc && State.Avoid is { } av && atc.Map.Name == av.To.Name
                && (res.Detail is FailCodes.LevelOutOfRange or FailCodes.MapNotFound or FailCodes.NoWarp || State.Attempts.GetValueOrDefault(key) >= _s.MaxAttemptsPerStep))
            {
                RejectAvoidMap(res.Detail switch { FailCodes.NoWarp => "ยังไม่เคยไป วาร์ปไม่ได้", FailCodes.LevelOutOfRange => "เลเวลมอนเกินช่วงที่รับได้", FailCodes.MapNotFound => "หาแมปไม่เจอ", _ => res.Detail ?? "ไปไม่ได้" }, now);
                return Report(obs, plan + " · ไปไม่ได้ เปลี่ยนแมปที่หลบบอส", cmd);
            }
            if (cmd is TravelCmd && State.QuotaMap is { } rqm && State.Goal == FarmGoal.Main
                && (res.Detail is FailCodes.LevelOutOfRange or FailCodes.MapNotFound or FailCodes.NoWarp || State.Attempts.GetValueOrDefault(key) >= _s.MaxAttemptsPerStep))
            {
                State.RejectedMaps[rqm.Name] = now + TimeSpan.FromHours(6);
                _log.Write("mat_quota_map", new { action = "reject_unreachable", map = rqm.Name, detail = res.Detail });
                State.QuotaMap = null;
                State.CooldownUntilUtc = null;
                State.StuckStep = State.StuckReason = null;
                State.Attempts.Remove(key);
                return Report(obs, $"{plan} · ไป {rqm.Name} ไม่ได้ ({res.Detail}) เลือกแมปโควต้าอื่น", cmd);
            }
            if (cmd is TravelCmd && res.Detail is FailCodes.LevelOutOfRange or FailCodes.MapNotFound or FailCodes.NoWarp && State.Goal == FarmGoal.Backup)
            {
                var why = res.Detail switch
                {
                    FailCodes.NoWarp => "ยังไม่เคยไป วาร์ปไม่ได้",
                    FailCodes.LevelOutOfRange => obs.Level is { } blv ? $"เลเวลมอนเกินช่วงที่รับได้ {blv - _s.LevelBelow}–{blv + _s.LevelAbove}" : "เลเวลมอนเกินช่วงที่รับได้",
                    _ => "หาแมปไม่เจอ",
                };
                _log.Problem("backup-rejected", $"แมปสำรอง {Target.Name} ใช้ไม่ได้: {why}", key);
                _backupRejects[Target.Name] = why;
                State.BackupIndex++;
                State.Attempts.Remove(key);
                if (State.BackupIndex >= _s.BackupMaps.Count * 2)
                {
                    // บอกให้ชัดว่าแมปไหนไม่ผ่านเพราะอะไร (หน้าแดชบอร์ดโชว์ข้อความนี้)
                    SetGoal(FarmGoal.Main, $"{ToLocal(now):HH:mm} แมปสำรองใช้ไม่ได้: " + string.Join(" · ", _backupRejects.Select(kv => $"{kv.Key} ({kv.Value})")), now);
                    _mainLevelHoldUntil = now + TimeSpan.FromMinutes(_s.BackupMinutes);
                    _backupRejects.Clear();
                    State.BackupIndex = 0;
                }
                return Report(obs, plan + " · แมปไม่ผ่าน เปลี่ยนแมปสำรอง", cmd);
            }
            // ทดสอบแมป EXP: ไปแมปนี้ไม่ได้ครบทุกครั้งที่ลอง (เช่นชั้นใต้แมปที่ยังวาร์ปไม่ได้ เกมเดินเข้าให้ไม่ได้) = ข้ามแมปนี้ทันที
            // ไม่พักขั้น 5 นาทีที่แคมป์แล้ววนลองใหม่
            if (cmd is TravelCmd && State.TestQueue is { } ftq && State.TestIndex >= 0 && State.TestIndex < ftq.Count
                && State.Attempts.GetValueOrDefault(key) >= _s.MaxAttemptsPerStep)
            {
                var tm = ftq[State.TestIndex];
                AddTestResult(Res(tm, null, null, null, "ไปไม่ได้"));
                _log.Write("exp_test_map", new { map = tm.Name, note = "ไปไม่ได้", detail = res.Detail });
                State.Attempts.Remove(key);
                NextTestMap(now);
                return Report(obs, $"{TestLabel}: ไป {tm.Name} ไม่ได้ ({res.Detail}) · ข้ามไปแมปถัดไป", cmd);
            }
            // ล่าบอส: ไปแมปบอสไม่ได้ครบทุกครั้งที่ลอง = ข้ามบอสตัวนี้รอบนี้แล้วกลับไปฟาร์มเลย
            // (เคยพักขั้น 5 นาทีแล้วลองใหม่ซ้ำ ยืนเฉยที่แคมป์/ห้องบอสเกือบครึ่งชั่วโมง)
            if (cmd is TravelCmd && _boss is { } fb && State.Attempts.GetValueOrDefault(key) >= _s.MaxAttemptsPerStep)
            {
                State.Attempts.Remove(key);
                SkipBoss(fb, $"ไปแมปบอสไม่ได้ ({res.Detail})", now);
                return Report(obs, $"{plan} · ไปแมปบอสไม่ได้ ข้าม {fb.Name} รอบนี้ กลับไปฟาร์ม", cmd);
            }
            Failed(key, cmd.Title, res.Detail == FailCodes.NoWarp ? "ยังไม่เคยไปแมปนี้ วาร์ปไม่ได้ (เดินไปเองครั้งแรกครั้งเดียว)" : res.Detail ?? "คำสั่งล้มเหลว", now);
            return Report(obs, plan + " · ล้มเหลว: " + res.Detail, cmd);
        }

        if (cmd is TravelCmd or ShopTripCmd or ChangeChannelCmd or ApplyGameAutoCmd or SetAutoCmd) _reloadAfterReopen = false;
        if (cmd is TravelCmd) State.IdleSinceUtc = null;
        if (cmd is WalkToCampCmd)
        {
            State.WalkTo = null; State.WalkToId = null; State.WalkSinceUtc = null;
            _walkHomeMap = obs.MapName; _walkHomeAt = _clock.UtcNow;
        }
        if (cmd is TravelCmd wtc && res.Walking)
        {
            State.WalkTo = wtc.Map.Name;
            State.WalkToId = wtc.Map.Id;
            State.WalkSinceUtc = now;
            _log.Write("walk_route", new { map = wtc.Map.Name, detail = res.Detail });
        }
        // The hunt robot ticks only one monster in AUTO: tick all once we are there.
        if (cmd is TravelCmd) State.BotTravel = res.Ok && res.Detail?.Contains("บอท") == true;
        if (State.BotTravel) State.NeedAllMonsters = true;
        if (cmd is ChangeChannelCmd)
        {
            _log.Write("channel_hop", new { ok = true, detail = res.Detail });
            // นับเวลาพักจากตอนย้ายเสร็จจริง (เกมนับ 5 นาทีจากตอนย้าย ไม่ใช่ตอนเริ่มกลับฐาน ~1 นาทีก่อนหน้า)
            State.LastHopUtc = _clock.UtcNow;
        }
        if (cmd is TravelCmd or WarpToCampCmd && res.WarpCost is > 0)
        {
            _log.Write("warp", new
            {
                to = cmd is TravelCmd tc2 ? tc2.Map.Name : _s.CampMap.Name,
                from = obs.MapName,
                cost = res.WarpCost.Value,
                ok = res.Ok,
                detail = res.Detail,
            });
        }
        if (cmd is ShopTripCmd)
        {
            bool triedStoreSell = _s.MatQuotaOn && _s.MatQuotaSellFromStore && _s.SellMonsterMaterials;
            bool soldStore = res.Detail?.Contains("เบิกคลังขาย", StringComparison.Ordinal) == true;
            if (_matEcon is { } eq)
            {
                if (!triedStoreSell || (!soldStore && _storeSellFails >= 2))
                {
                    State.QuotaSoldDay = eq.MarketDay;
                    _storeSellFails = 0;
                }
                else if (soldStore)
                {
                    _storeSellFails = 0;
                    _storeSellRetryAt = now + TimeSpan.FromMinutes(1);
                }
                else
                {
                    _storeSellFails++;
                    _storeSellRetryAt = now + TimeSpan.FromMinutes(3);
                }
            }
            _matEcon = null;
            State.LastShopResult = $"{ToLocal(now):HH:mm} {res.Detail}" + (SoldItems.Short(res.ShopSoldItems) is { } names ? $" · ขายไป: {names}" : "");
            var paidBrew = res.ShopBrewPaid ?? NightSummary.BrewIn(res.Detail);
            var paidBuy = res.ShopBuyPaid ?? 0;
            var paidFeathers = res.ShopFeathersPaid ?? NightSummary.FeathersIn(res.Detail);
            var paidPotions = res.ShopBrewPaid != null || res.ShopBuyPaid != null || res.ShopFeathersPaid != null
                ? paidBrew + paidBuy + paidFeathers
                : NightSummary.PaidIn(res.Detail);
            var paidRepair = res.ShopRepairPaid ?? NightSummary.RepairIn(res.Detail);
            _log.Write("shop_trip", new
            {
                detail = res.Detail,
                sold = res.ShopSold ?? NightSummary.SoldIn(res.Detail),
                sold_items = res.ShopSoldItems,
                paid_potions = paidPotions,
                paid_brew = paidBrew,
                paid_buy = paidBuy,
                paid_feathers = paidFeathers,
                paid_repair = paidRepair,
                gold_before = obs.Gold,
            });
        }
        State.Pending = new PendingStep
        {
            Key = key,
            Title = cmd.Title,
            Expect = expect.Value.kind,
            Arg = expect.Value.arg,
            IssuedUtc = now,
            ExpectByUtc = _clock.UtcNow + (res.Walking ? TimeSpan.FromMinutes(8) : expect.Value.timeout), // เดินหลายแมปใช้เวลา
            Attempt = n,
        };
        if (cmd is TravelCmd or WarpToCampCmd or WalkToCampCmd && State.Goal == FarmGoal.Main && State.Avoid == null && State.BackupDeadlineUtc != null && State.MainReturnOrderedUtc == null)
        {
            State.MainReturnOrderedUtc = _clock.UtcNow;
            _log.Write("main_return_ordered", new { map = Target.Name });
        }
        return Report(obs, plan, cmd);
    }

    string? _mapNow;
    DateTimeOffset _mapSince;

    /// <summary>ล่าบอส: ยังต้องรออีกกี่วิก่อนวาร์ปต่อ (ถึงแมปแล้วอ่านข้อมูลมอนก่อน · กันวาร์ปรัว ๆ)</summary>
    int BossWarpWait(DateTimeOffset now) => Math.Max(0, (int)Math.Ceiling(Math.Max(0, _s.BossWarpGapSeconds) - (now - _mapSince).TotalSeconds));

    (string plan, GameCommand? cmd, (string key, ExpectKind kind, string? arg, TimeSpan timeout)? expect) Decide(Observation o, DateTimeOffset now)
    {
        // นับเวลาถึงแมปตามรหัสแมปของเกม ไม่ใช่ชื่อบนจอ: ดันเจี้ยนเดินข้ามห้อง ("ทางเข้า" / "ห้องบอส") ชื่อเปลี่ยนแต่แมปเดิม
        // (เคยนับตามชื่อ: จบบอสแล้ว AUTO ตีเฉพาะบอสพาวิ่งข้ามห้องไปมา ชื่อสลับ เวลารอก่อนวาร์ป 10 วิ เริ่มใหม่ทุกรอบ ค้างวิ่งวน 20–45 วิ)
        var mapKey = o.MapId is { Length: > 0 } mid ? mid : o.MapName;
        if (mapKey != _mapNow) { _mapNow = mapKey; _mapSince = now; }
        switch (o.Screen)
        {
            case GameScreen.Blocked:
                _log.Problem("blocked", o.BlockReason ?? "หน้าต่างไม่พร้อม");
                return ("พักการกด: " + o.BlockReason, null, null);
            case GameScreen.Unknown:
                _log.Problem("unknown-screen", "หน้าจอไม่รู้จัก");
                return ("หน้าจอไม่รู้จัก · พักการกดและรอ", null, null);
            case GameScreen.Loading:
                return ("กำลังโหลด · รอ", null, null);
            case GameScreen.ServerSelect when !o.ServerDown:
                return ("เจอหน้าเลือกเซิร์ฟเวอร์", new SelectServerCmd(_s.Server),
                    ("server", ExpectKind.ScreenLeaves, nameof(GameScreen.ServerSelect), TimeSpan.FromSeconds(40)));
            case GameScreen.CharacterSelect or GameScreen.ServerSelect when o.ServerDown:
                // เซิร์ฟเวอร์รีสตาร์ท/ปิดปรับปรุง: รอ (กดเข้าเล่นไปก็ไม่ผ่าน) · รีโหลดหน้าเกมทุก 3 นาทีได้ 3 ครั้ง ยังไม่ได้ก็เว้นทีละ 30 นาที
                State.ServerDownSinceUtc ??= now;
                var downWait = ServerDownWait(State.ServerDownReloads);
                if (now - State.ServerDownSinceUtc.Value >= downWait)
                {
                    State.ServerDownSinceUtc = now;
                    State.ServerDownReloads++;
                    _log.Write("server_down_reload", new { note = o.EnteringNote, count = State.ServerDownReloads });
                    return ($"ต่อเซิร์ฟเวอร์ไม่ได้มา {downWait.TotalMinutes:0} นาที · รีโหลดหน้าเกม", new ReloadPageCmd(),
                        ("reload", ExpectKind.PageLoaded, null, TimeSpan.FromSeconds(60)));
                }
                return ($"{(o.Screen == GameScreen.ServerSelect ? $"เซิร์ฟเวอร์ {_s.Server} ปิดปรับปรุง" : "ต่อเซิร์ฟเวอร์ไม่ได้ (เซิร์ฟเวอร์รีสตาร์ท?)")} · รอ ลองรีโหลด {ToLocal(State.ServerDownSinceUtc.Value + downWait):HH:mm}", null, null);
            case GameScreen.Login or GameScreen.CharacterSelect
                when o.ServerName is { } sv && !SameServer(sv, _s.Server):
                return ($"อยู่เซิร์ฟเวอร์ {sv} ไม่ใช่ {_s.Server} · เปิดหน้าเลือกเซิร์ฟเวอร์", new OpenServerListCmd(),
                    ("open-server", ExpectKind.ScreenLeaves, o.Screen.ToString(), TimeSpan.FromSeconds(10)));
            case GameScreen.Login:
                if (!_s.AutoLogin)
                {
                    _log.Problem("login-needed", "เด้งออกมาหน้าเข้าสู่ระบบ และปิดล็อกอินอัตโนมัติไว้");
                    return ("ต้องเข้าสู่ระบบเอง (ปิดล็อกอินอัตโนมัติ)", null, null);
                }
                return ("เจอหน้าเข้าสู่ระบบ", new SubmitLoginCmd(),
                    ("login", ExpectKind.ScreenLeaves, nameof(GameScreen.Login), TimeSpan.FromSeconds(45)));
            case GameScreen.CharacterSelect when o.EnteringGame:
                // เกมกำลังเข้าเกม/ต่อกลับเองอยู่ (ปุ่มเข้าเล่นล็อก): รอ ไม่กดซ้ำ ไม่นับเป็นความล้มเหลว
                // แต่ล็อกค้างนาน = เกมต่อกลับไม่สำเร็จแล้ว: รีโหลดหน้าเกมแบบเดียวกับต่อเซิร์ฟเวอร์ไม่ได้ (3 ครั้งแรกทุก 3 นาที แล้วทุก 30 นาที)
                // (16 ธ.ค. หลุดตี 5 ทั้งสองจอ ค้างหน้าเลือกตัวปุ่มล็อก แอปรอเฉย ๆ 4 ชั่วโมงจนหน้าเกมรีโหลดเอง)
                if (State.EnteringSinceUtc == null)
                {
                    State.EnteringSinceUtc = now;
                    _log.Write("entering_wait", new { note = o.EnteringNote });
                }
                var enterWait = ServerDownWait(State.EnteringReloads);
                if (now - State.EnteringSinceUtc.Value >= enterWait)
                {
                    State.EnteringSinceUtc = now;
                    State.EnteringReloads++;
                    _log.Problem("entering-stuck", $"ปุ่มเข้าเล่นล็อกค้าง {enterWait.TotalMinutes:0} นาที" + (string.IsNullOrWhiteSpace(o.EnteringNote) ? "" : $" ({o.EnteringNote})") + $" · รีโหลดหน้าเกม ครั้งที่ {State.EnteringReloads}");
                    return ($"ปุ่มเข้าเล่นล็อกค้าง {enterWait.TotalMinutes:0} นาที · รีโหลดหน้าเกม", new ReloadPageCmd(),
                        ("reload", ExpectKind.PageLoaded, null, TimeSpan.FromSeconds(60)));
                }
                return ($"เกมกำลังเข้าเกมเอง · รอ{(string.IsNullOrWhiteSpace(o.EnteringNote) ? "" : " (" + o.EnteringNote + ")")} · ยังค้างจะรีโหลด {ToLocal(State.EnteringSinceUtc.Value + enterWait):HH:mm}", null, null);
            case GameScreen.CharacterSelect:
                var want = WantedCharacter(o);
                if (!string.Equals(o.SelectedCharacter, want, StringComparison.Ordinal))
                    return ($"ตัวที่เลือกอยู่คือ {o.SelectedCharacter ?? "?"} ยังไม่ใช่ {want} · กดเลือก {want}", new NextCharacterCmd(want),
                        ("select-char", ExpectKind.SelectedChanges, o.SelectedCharacter ?? "", TimeSpan.FromSeconds(5)));
                _enterWant = want;
                return ($"เลือก {want} แล้ว · กดเข้าเล่น", new EnterGameCmd(want),
                    ("enter-game", ExpectKind.ScreenLeaves, nameof(GameScreen.CharacterSelect), TimeSpan.FromSeconds(60)));
            case GameScreen.Summary:
                // Free AUTO: the summary is just the game's report; dismiss it and carry on with the same goal.
                if (_s.UsePremiumShop && State.Goal == FarmGoal.Main && _s.BackupEnabled && _s.BackupMaps.Count > 0)
                    SetGoal(FarmGoal.Backup, "เจอหน้าสรุป = AUTO หยุดระหว่างรอบหลัก", now);
                EndFarm("AUTO หยุด (หน้าสรุป)");
                // A summary means AUTO really stopped (not a Premium sell trip): no need to wait at camp.
                State.IdleSinceUtc = now - TimeSpan.FromHours(1);
                return ("เจอหน้าสรุปคืนที่ผ่านมา", new DismissSummaryCmd(),
                    ("dismiss-summary", ExpectKind.ScreenLeaves, nameof(GameScreen.Summary), TimeSpan.FromSeconds(8)));
        }

        if (o.IsDead)
        {
            if (!State.DeadNoted)
            {
                State.DeadNoted = true;
                if (_boss is { } db)
                {
                    // ตายตอนล่าบอส: นับแยกของบอสตัวนั้น ไม่นับเป็นความผิดของแมปหลัก/สำรอง
                    _log.Write("dead", new { map = o.MapName ?? _lastAlive?.MapName, goal = "Boss", boss = db.Name, cause = "ล่าบอส", by = o.KilledBy?.Name, by_lv = o.KilledBy?.Lv, by_kind = o.KilledBy?.Kind });
                    NoteBossDeath(db, now);
                }
                else
                {
                    var cause = SystemDeathCause(now);
                    _log.Write("dead", new { map = o.MapName ?? _lastAlive?.MapName, goal = State.Goal.ToString(), cause = cause ?? "สู้แพ้ (AUTO ทำงาน)", by = o.KilledBy?.Name, by_lv = o.KilledBy?.Lv, by_kind = o.KilledBy?.Kind });
                    NoteDeath(now, cause);
                }
            }
            EndFarm("ตาย");
            if (o.Screen == GameScreen.Dead)
                return ("หมดแรง · กดกลับค่าย (เป้าหมายและเส้นตายเดิม)", new ReturnToCampCmd(),
                    ("return-camp", ExpectKind.ScreenLeaves, nameof(GameScreen.Dead), TimeSpan.FromSeconds(60)));
            return ("ตัวละครตาย · รอเกิดใหม่", null, null);
        }
        State.DeadNoted = false;

        if (State.HaltReason != null)
        {
            _log.Problem("halted", State.HaltReason);
            return ($"หยุดกดแล้ว: {State.HaltReason} · กด ⏹ หยุด แล้ว ▶ เริ่มฟาร์ม เมื่อพร้อม", null, null);
        }

        if (o.WindowOpen)
            return ("มีหน้าต่างเปิดค้าง", new CloseWindowsCmd(),
                ("close-windows", ExpectKind.ScreenLeaves, "Window", TimeSpan.FromSeconds(5)));

        if (FightBossHold(o, now) is { } hold) return hold;

        // รอบที่แล้วซื้อยาได้ (ยาแดงเพิ่มจากตอนไปร้าน) = ไม่ต้องรอเวลาลองใหม่ ยาหมดรอบหน้าไปซื้อได้ทันที
        // (เคยรอ 10 นาทีนับจากรอบก่อนทุกครั้ง ยืนที่ค่ายรอบละ ~4 นาที) · รอเฉพาะรอบที่ซื้อไม่ได้ เช่นเงินไม่พอ
        // กลับจากร้านแล้ว เหตุที่ไปหายแล้ว (ยาครบ / กระเป๋าเบาลง) = ไม่ต้องรอเวลาลองใหม่: ของหนักหรือยาหมดรอบหน้าไปได้ทันที
        // เหตุยังอยู่ (เช่น ขายแล้วยังหนักเกิน % เพราะยา/ของที่เก็บไว้หนัก หรือเงินไม่พอซื้อยา) = รอ ShopRetryMinutes กันวนไปร้านซ้ำ
        if (State.ShopAfterCheck && State.LastShopUtc is { } lastShop)
        {
            State.ShopAfterCheck = false;
            if (ShopReason(o) is { } still)
            {
                var retryAt = ToLocal(lastShop + TimeSpan.FromMinutes(_s.ShopRetryMinutes)).ToString("HH:mm");
                _log.Problem("shop-still", $"กลับจากร้านแล้วแต่{still} (ของที่ขายไม่ได้/ยาในตัวหนัก) · ลองใหม่ {retryAt} · ถ้าเป็นบ่อยให้ตั้ง % ของหนักสูงขึ้น");
            }
            else { State.LastShopUtc = null; State.RedAtShop = null; }
        }

        // ตีบอสในลิสต์ล่าอยู่: ของหนัก/ยาฟ้า/ซ่อม/ขายของ รอตีจบก่อน (เจ้าของ 16 ธ.ค. 2026: บอสเหลือเลือด 71% แอปวาร์ปกลับไปขายของ)
        bool huntFight = HuntFightDefersShop(o);
        if (!huntFight && ShopReason(o) is { } why
            && (State.LastShopUtc is not { } ls || now - ls >= TimeSpan.FromMinutes(_s.ShopRetryMinutes)))
        {
            if (!_s.UsePremiumShop && !IsCamp(o.MapName) && CampWarpBlocked(now)) return ToCamp($"{why} · กลับแคมป์ไปหาลุงโกโก้", now);
            if (_s.UsePremiumShop)
                return ($"{why} · ให้ Premium ไปร้าน", new BuySuppliesCmd(),
                    ("shop", ExpectKind.RedAtLeast, Math.Max(1, _s.MinRedPotions).ToString(), TimeSpan.FromSeconds(120)));
            return ($"{why} · กลับแคมป์ไปหาลุงโกโก้", new ShopTripCmd(BuildShopPlan()),
                ("shop", ExpectKind.RedAtLeast, Math.Max(1, _s.MinRedPotions).ToString(), TimeSpan.FromSeconds(20)));
        }

        if (!huntFight && MarketStep(o, now) is { } post) return post;
        if (!huntFight && SellPicksStep(o, now) is { } sell) return sell;
        if (!huntFight && StoreCheckStep(o, now) is { } check) return check;

        if (LowRed(o) && !huntFight)
        {
            if (!IsCamp(o.MapName))
                return ToCamp($"ยาแดงเหลือ {RedLeft(o)} (ต่ำกว่า {_s.MinRedPotions}) · วาร์ปกลับแคมป์ (AUTO ยังสู้อยู่)", now);
            var retry = State.LastShopUtc is { } lsu ? ToLocal(lsu + TimeSpan.FromMinutes(_s.ShopRetryMinutes)).ToString("HH:mm") : "เร็ว ๆ นี้";
            return ($"ยาแดงเหลือ {RedLeft(o)} · ไม่ออกไปฟาร์มจนกว่าจะซื้อยาได้ (ลองซื้อใหม่ {retry})", null, null);
        }

        // พักหลังตายซ้ำ: อยู่แคมป์จนถึงเวลา แล้วกลับไปฟาร์มเอง (ไม่หยุดถาวร)
        if (State.RestUntilUtc is { } restUntil)
        {
            if (now < restUntil)
            {
                if (!IsCamp(o.MapName))
                    return ToCamp($"พักหลังตายซ้ำ · วาร์ปกลับแคมป์", now);
                return ($"พักที่แคมป์ ({State.RestReason}) · กลับไปฟาร์มเอง {ToLocal(restUntil):HH:mm}", null, null);
            }
            State.RestUntilUtc = null;
            State.Deaths.Clear();
            State.SystemDeaths.Clear();
            if (State.RestToMain)
            {
                State.RestToMain = false;
                State.MainUnsafeUntilUtc = null;
                State.BackupIndex = 0;
                if (State.Goal != FarmGoal.Main) SetGoal(FarmGoal.Main, "พักครบแล้ว ลองแมปหลักใหม่", now);
            }
            _log.Write("rest_end", new { reason = State.RestReason, goal = State.Goal.ToString() });
            State.RestReason = null;
        }

        // กระเป๋าหนักถึงจุดที่ AUTO ของเกมหยุด (90%): ออกไปฟาร์มก็ยืนเฉยให้มอนตี (เคยตายติดกันจนแอปหยุด)
        if (AutoStoppedByWeight(o) is { } heavyPct)
        {
            if (!IsCamp(o.MapName))
                return ToCamp($"กระเป๋าหนัก {heavyPct}% (ตั้งแต่ 90% AUTO ของเกมหยุด) · วาร์ปกลับแคมป์", now);
            var retry = State.LastShopUtc is { } lsh ? ToLocal(lsh + TimeSpan.FromMinutes(_s.ShopRetryMinutes)).ToString("HH:mm") : "เร็ว ๆ นี้";
            _log.Problem("too-heavy", $"กระเป๋าหนัก {heavyPct}% · ตั้งแต่ 90% AUTO ของเกมหยุด ไม่ออกไปฟาร์ม · ลองไปขายใหม่ {retry} (ถ้ายังหนัก ขายหรือฝากคลังเอง)");
            return ($"กระเป๋าหนัก {heavyPct}% · รอที่แคมป์ ลองไปขายใหม่ {retry}", null, null);
        }

        if (FollowWaitStep(o, now) is { } fwait) return fwait;

        var target = Target;
        var goalText = _s.PartySync == PartySyncMode.Follower && _followLeader is { } fl ? FollowText(fl, target)
            : _boss is { } gb ? $"ล่าบอส {gb.Name}" + (gb.Area is { Count: > 0 } ga ? $" ย่าน{gb.MapName} แมป {Math.Min(State.BossAreaIndex + 1, ga.Count)}/{ga.Count}" : "") + (gb.End is { } ge ? $" (หมดรอบ {ToLocal(ge):HH:mm})" : "")
            : State.Avoid is { } ga2 ? $"หลบบอส {ga2.Boss} Lv {ga2.Lv} ที่ {ga2.From} ถึง {ToLocal(ga2.UntilUtc):HH:mm}"
            : State.QuotaMap is { } qtm ? $"แมปโควต้า {qtm.Name}"
            : State.QuotaBackup ? "สำรองโควต้า"
            : State.Goal == FarmGoal.Main ? "รอบหลัก" : $"รอบสำรอง ถึง {(State.BackupDeadlineUtc is { } d ? ToLocal(d).ToString("HH:mm") : "(เริ่มนับเมื่อยืนยันฟาร์ม)")}";

        if (_s.MatQuotaOn && _boss == null && State.Avoid == null && State.QuotaNote is { Length: > 0 } qn) goalText += $" · {qn}";
        if (_avoidNone != null) goalText += " · " + _avoidNone;
        // ยืนอยู่แมปที่มีบอส: ออกเดี๋ยวนี้ ไม่รอดูว่าไล่มอนข้ามเขต ไม่รอเลือด
        bool fleeing = _boss == null && State.Avoid is { } fa && o.MapName == fa.From;

        if (o.AutoOn || OnTarget(o.MapName, target)) State.IdleSinceUtc = null;
        // ล่าบอส: เพิ่งวาร์ปถึงแมปนี้ ยังไม่วาร์ปต่อทันที (ตั้งได้ในแท็บล่าบอส)
        if (_boss != null && !OnTarget(o.MapName, target) && o.MapName is { Length: > 0 } wm && !IsCamp(wm) && BossWarpWait(now) is > 0 and var ww)
            return ($"{goalText} · รอ {ww} วิ ก่อนวาร์ปต่อ", null, null);
        if (OnTarget(o.MapName, target))
        {
            State.OffTargetSinceUtc = null;
            State.CampAutoSinceUtc = null;
            if (_boss is { } hb)
            {
                // ล่าบอสปาร์ตี้: มาถึงแล้วแต่คนละ CH กับหัวตี้ = ไม่เห็นบอสตัวเดียวกัน ย้ายตามก่อน
                if (PartyBossFollower && _fightBoss == null && FollowChannelStep(o, now, target) is { } bch) return bch;
                // แมปบอส: ไม่ย้าย CH (คนอื่นมาตีบอสเหมือนกัน) ไม่นับความคืบหน้า · เปิด AUTO/เดินไปหาบอส/เลือกบอสเป็นเป้า ทำในคำสั่งเดียว
                State.BossArriveUtc ??= now;
                if (BossSearch(o, now, hb, goalText) is { } bs) return bs;
                // เพิ่งข้ามบอสตัวนี้ (มีตัวถัดไปหรือไม่มีก็ตาม): ไม่สั่งเดินหาตัวเดิมอีก (คำสั่งเดินปิด AUTO กลางห้องบอส
                // 17 ธ.ค. ข้ามนักบุญออเรลแล้วยังสั่งเดินไปจุดเกิด AUTO ปิดอยู่ในห้องบอส โดนตีจน HP 4 ตาย) · รอบถัดไปค่อยไปตัวใหม่/กลับฟาร์ม
                if (_boss == null) return ($"ข้ามบอส {hb.Name} · กลับไปฟาร์มตามปกติ", null, null);
                if (_boss.Key != hb.Key) return ($"ข้ามบอส {hb.Name} · ไปล่า {_boss.Name} ต่อ", null, null);
                return ($"{goalText} · อยู่ {hb.MapName}" + (o.Channel is { } ch ? $" CH {ch}" : ""), new HuntBossCmd(hb.BossId, hb.Name, State.BossLookSinceUtc != null || State.BossEverSeen, _s.TravelFightBack, hb.Area is { Count: > 0 }, hb.Start), null);
            }
            if (!o.AutoOn)
            {
                EndFarm("AUTO ปิด");
                bool? warpBack = _s.ManagePremiumWarpBack ? State.Goal == FarmGoal.Main : null;
                return ($"{goalText} · อยู่ {target.Name} แต่ AUTO ปิด", new SetAutoCmd(true, warpBack),
                    ("auto-on", ExpectKind.AutoIs, "true", TimeSpan.FromSeconds(10)));
            }
            // ทดสอบแมป EXP: ไม่ย้าย CH (กลับฐานรอ 60 วิแล้วเดินทางใหม่ เสียเกือบ 2 นาทีต่อแมป จับเวลาใหม่ทุกครั้ง)
            _hopWaitNote = null;
            if (FollowChannelStep(o, now, target) is { } fch) return fch;
            if (State.TestQueue == null && HopCommand(o, now, target) is { } hop) return hop;
            var progressText = TrackProgress(o, now, goalText) + (_hopWaitNote is { } hw ? " · " + hw : "");
            var unstick = StuckCommand(o, now);
            return unstick == null
                ? (progressText, null, null)
                : (progressText + " · ไม่มีความคืบหน้า วาร์ปกลับแคมป์แล้วเริ่มใหม่ (ไม่ปิด AUTO กลางการสู้)", unstick, ("unstick", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(40)));
        }

        // Not on the target map.
        State.BossArriveUtc = null;
        State.BossLookSinceUtc = null;
        if (State.FarmingMap != null) EndFarm($"ออกจาก {State.FarmingMap}");
        State.Baseline = null;

        if (IsCamp(o.MapName))
        {
            State.OffTargetSinceUtc = null;
            State.LeftFarmMap = null;
            if (o.AutoOn)
            {
                State.CampAutoSinceUtc ??= now;
                var waited = now - State.CampAutoSinceUtc.Value;
                if (waited < TimeSpan.FromMinutes(_s.CampAutoMaxMinutes))
                    return ($"{goalText} · AUTO กลับแคมป์ (ขายของ/พัก) รอ {waited.TotalMinutes:0} นาที", null, null);
                _log.Problem("camp-too-long", $"AUTO อยู่แคมป์เกิน {_s.CampAutoMaxMinutes} นาที");
                return ("AUTO ค้างที่แคมป์", new SetAutoCmd(false), ("auto-off", ExpectKind.AutoIs, "false", TimeSpan.FromSeconds(10)));
            }
            State.CampAutoSinceUtc = null;
            if (IdleWait(now, _s.UsePremiumShop ? _s.CampIdleGraceSeconds : 3) is { } left)
                return ($"{goalText} · อยู่แคมป์ AUTO ปิด รอ {left:0} วิ", null, null);
            return TravelOrRest(o, target, $"{goalText} · อยู่แคมป์และ AUTO ปิด");
        }

        State.CampAutoSinceUtc = null;
        if (o.AutoOn && !IsCamp(o.MapName) && State.WalkTo == target.Name && !OnTarget(o.MapName, target))
        {
            // กำลังเดินไปแมปที่ยังไม่เคยไปแล้วโดนตีจนเปิด AUTO สู้: สู้ให้จบ HP กลับมาก่อน แล้วเดินต่อจากตรงนี้
            // (ไม่วาร์ปกลับแคมป์ เพราะต้องเริ่มเดินใหม่ทั้งทาง)
            if (_s.TravelFightBack && o.HpPercent is { } whp && whp < _s.MinTravelHpPercent)
                return ($"{goalText} · สู้อยู่ระหว่างเดินไป {target.Name} HP {whp:0}% · รอถึง {_s.MinTravelHpPercent}% แล้วเดินต่อ", null, null);
            if (State.FightBacks.Count > 0 && now - State.FightBacks[^1] < TimeSpan.FromSeconds(20))
                return ($"{goalText} · สู้อยู่ระหว่างเดินไป {target.Name} · รอให้มอนหมดก่อน", null, null);
            State.OffTargetSinceUtc = null;
            return TravelOrRest(o, target, $"{goalText} · เดินต่อไป {target.Name}");
        }
        if (_boss != null && o.AutoOn)
        {
            // ล่าบอส: วาร์ป/เดินจากตรงนี้ไปแมปบอส (หรือแมปถัดไปในย่าน) เลย ไม่กลับแคมป์ก่อน · AUTO สู้อยู่จนวาร์ปลง
            if (_s.TravelFightBack && o.HpPercent is { } bhp && bhp < _s.MinTravelHpPercent)
                return ($"{goalText} · HP {bhp:0}% · สู้/กินยาให้ถึง {_s.MinTravelHpPercent}% ก่อนไป {target.Name}", null, null);
            State.OffTargetSinceUtc = null;
            return FollowTravelStep(o, now, target, $"{goalText} · ไป {target.Name}");
        }
        if (o.AutoOn && IsKnownFarmMap(o.MapName))
        {
            // Our own farm map but not the goal (map switch / deadline). Walking needs AUTO off, which is how the
            // character died once; warping to camp is instant and AUTO keeps fighting until the warp lands.
            // AUTO chasing a monster across the border into the next map is not a map switch: give it a moment.
            // ยังอยู่แมปที่เพิ่งฟาร์ม (เปลี่ยนแมปหลักในตั้งค่า/ครบเวลาแมปสำรอง) = ย้ายแมปจริง ไม่ใช่ไล่มอนข้ามเขต: ไปเลยไม่ต้องรอ
            State.OffTargetSinceUtc ??= now;
            if (!fleeing && o.MapName != State.LeftFarmMap && now - State.OffTargetSinceUtc.Value < TimeSpan.FromSeconds(20))
                return ($"{goalText} · AUTO อยู่ {o.MapName} (อาจไล่มอนข้ามเขต) รอดู", null, null);
            State.OffTargetSinceUtc = null;
            // ย้ายแมปฟาร์ม: วาร์ปจากตรงนี้ไปแมปใหม่เลยเหมือนผู้เล่นกดเอง (AUTO สู้อยู่จนวาร์ปลง) ไม่แวะแคมป์
            // · แมปที่ไม่มีปุ่มวาร์ป (ต้องเดิน) เท่านั้นที่ยังกลับแคมป์ก่อน เพราะเดินจากแมปมอนต้องปิด AUTO
            if (IsKnownFarmMap(target.Name) && !_noFieldWarp.Contains(target.Name) && !(_fieldWarpNoGoldUntil is { } ng && now < ng))
            {
                if (!fleeing && _s.TravelFightBack && o.HpPercent is { } shp && shp < _s.MinTravelHpPercent)
                    return ($"{goalText} · HP {shp:0}% · สู้/กินยาให้ถึง {_s.MinTravelHpPercent}% ก่อนไป {target.Name}", null, null);
                return FollowTravelStep(o, now, target, $"{goalText} · ย้ายจาก {o.MapName} ไป {target.Name}: วาร์ปไปเลย", fromField: true);
            }
            return ToCamp($"{goalText} · จะย้ายจาก {o.MapName} ไป {target.Name}: วาร์ปกลับแคมป์ก่อน", now);
        }
        if (o.AutoOn)
        {
            // On a farm map that is not the goal (e.g. deadline passed): stop now. Unknown map: Premium may be travelling.
            if (!IsKnownFarmMap(o.MapName))
            {
                State.OffTargetSinceUtc ??= now;
                var waited = now - State.OffTargetSinceUtc.Value;
                // Free AUTO never travels by itself: AUTO on at a map that is not ours means we fought back on the way.
                // Leave right away by warp (AUTO keeps fighting until it lands) instead of standing there taking hits.
                if (!_s.UsePremiumShop && State.FightBacks.Count > 0 && now - State.FightBacks[^1] < TimeSpan.FromMinutes(2))
                    return ToCamp($"{goalText} · AUTO สู้อยู่ที่ {o.MapName} (ทางผ่าน) · วาร์ปกลับแคมป์", now);
                if (_s.TravelFightBack && o.HpPercent is { } fhp && fhp < _s.FightBackHpPercent)
                    return ($"{goalText} · AUTO สู้อยู่ที่ {o.MapName} HP {fhp:0}% รอให้ปลอดภัยก่อน", null, null);
                if (waited < TimeSpan.FromSeconds(_s.OffTargetGraceSeconds))
                    return ($"{goalText} · AUTO อยู่ {o.MapName} (อาจกำลังเดินทาง) รอ", null, null);
            }
            // Never switch AUTO off out there (a fight with AUTO off costs EXP and gold): warp to camp instead.
            return ToCamp($"{goalText} · AUTO เปิดอยู่ที่ {o.MapName} ซึ่งไม่ใช่เป้าหมาย · วาร์ปกลับแคมป์ก่อน", now);
        }
        State.OffTargetSinceUtc = null;
        if (!IsKnownFarmMap(o.MapName) && IdleWait(now, _s.UsePremiumShop ? _s.RouteIdleGraceSeconds : 3) is { } left2)
            return ($"{goalText} · อยู่ {o.MapName} AUTO ปิด รอ {left2:0} วิ (เผื่อ Premium กำลังพากลับ)", null, null);
        return TravelOrRest(o, target, $"{goalText} · อยู่ {o.MapName ?? "?"} ต้องไป {target.Name}");
    }

    // ---------- กลับแคมป์ ----------

    DateTimeOffset? _campWarpBlockedUntil;
    int _campWarpFails;
    string _campWarpWhy = "";
    string? _walkHomeMap;
    DateTimeOffset _walkHomeAt;

    bool CampWarpBlocked(DateTimeOffset now) => _campWarpBlockedUntil is { } u && now < u;

    DateTimeOffset? _fightHoldSince;
    string? _fightHoldId;
    bool _fightHoldWarned;
    /// <summary>ตีบอสได้นานสุดเท่านี้ก่อนกลับไปทำตามแผน (กันบอสที่ตีไม่ลง/ไม่มีใครตี ยืนรอไม่จบ)</summary>
    static readonly TimeSpan FightBossMax = TimeSpan.FromMinutes(15);

    /// <summary>
    /// AUTO กำลังตีบอสอยู่ (บอสทุกตัว ไม่ใช่แค่ในลิสต์ล่าหรือแมปฟาร์มหลัก/สำรอง): ตีให้จบก่อน ไม่วาร์ป ไม่เดินออก ไม่กลับแคมป์ ไม่ย้าย CH
    /// ยกเว้น: บอสตัวที่กำลังล่าอยู่บนแมปของมัน (ปล่อยให้ขั้นล่าบอสทำงาน) · กำลังหนีบอสที่ตั้งให้หลบ · ที่แคมป์ · ตีเกิน 15 นาที
    /// </summary>
    (string plan, GameCommand? cmd, (string key, ExpectKind kind, string? arg, TimeSpan timeout)? expect)? FightBossHold(Observation o, DateTimeOffset now)
    {
        (string Id, string Name)? fight = _fightBoss ?? (SantaHeld(o) ? SantaId : null);
        if (fight is not { } fb || !o.AutoOn || IsCamp(o.MapName)
            || (_boss is { } hb && hb.BossId == fb.Id && OnTarget(o.MapName, Target))
            || (_boss == null && State.Avoid is { } fa && o.MapName == fa.From))
        {
            _fightHoldSince = null; _fightHoldId = null; _fightHoldWarned = false;
            return null;
        }
        if (_fightHoldId != fb.Id) { _fightHoldId = fb.Id; _fightHoldSince = now; _fightHoldWarned = false; _log.Write("boss_fight", new { boss = fb.Name, map = o.MapName, action = "hold" }); }
        if (now - _fightHoldSince!.Value >= FightBossMax)
        {
            if (!_fightHoldWarned) _fightHoldWarned = true; else return null;
            _log.Problem("boss-fight-long", $"ตีบอส {fb.Name} มาเกิน {FightBossMax.TotalMinutes:0} นาทียังไม่จบ · กลับไปทำตามแผน");
            return null;
        }
        return ($"กำลังตีบอส {fb.Name} อยู่ที่ {o.MapName} · ตีให้จบก่อน ไม่วาร์ป/ไม่ย้ายแมป", null, null);
    }

    /// <summary>
    /// AUTO กำลังตีบอสตัวที่ล่าอยู่บนแมปของมัน (FightBossHold ปล่อยให้ขั้นล่าบอสทำงาน): ไม่ออกไปร้าน/ขายของจนตีจบ
    /// ยกเว้นยาแดงใกล้หมดจริง (ต่ำกว่า 1/4 ของที่ตั้ง อย่างน้อย 5 ขวด) · AUTO หยุดเพราะของหนัก 90% = AutoOn ปิด ไปขายตามปกติ
    /// </summary>
    bool HuntFightDefersShop(Observation o) =>
        _fightBoss is { } fb && o.AutoOn && !IsCamp(o.MapName) && _boss is { } hb && hb.BossId == fb.Id && OnTarget(o.MapName, Target)
        && !(_s.BuyPotions && RedLeft(o) is { } red && red < Math.Max(5, _s.MinRedPotions / 4));

    /// <summary>กลับแคมป์: วาร์ปตามปกติ · วาร์ปไม่ได้อยู่ (เงินไม่พอ/กดแล้วไม่ไป) = เดินกลับ</summary>

    (string plan, GameCommand? cmd, (string key, ExpectKind kind, string? arg, TimeSpan timeout)? expect) ToCamp(string plan, DateTimeOffset now) =>
        CampWarpBlocked(now)
            ? ($"{plan} · {_campWarpWhy} เดินกลับแทน", new WalkToCampCmd(_s.CampMap), ("walk-camp", ExpectKind.AtCamp, null, TimeSpan.FromMinutes(8)))
            : (plan, new WarpToCampCmd(_s.CampMap), ("warp-camp", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(40)));

    /// <summary>
    /// วาร์ปกลับแคมป์ไม่สำเร็จ · true = เลิกวาร์ปไว้ 5 นาที ใช้เดินแทน (urgent: ยาใกล้หมด/เงินไม่พอ = ทันที · ไม่งั้นหลังพลาด 2 ครั้ง)
    /// (เคยกดวาร์ปซ้ำทั้งที่เงินไม่พอ แล้วพักรอ 5 นาทีกลางแมปมอนจนยาหมดแล้วตาย)
    /// </summary>
    bool CampWarpFailed(string why, bool urgent, DateTimeOffset now)
    {
        if (!urgent && ++_campWarpFails < 2) return false;
        _campWarpWhy = why;
        _campWarpBlockedUntil = now + TimeSpan.FromMinutes(5);
        _log.Write("camp_warp_blocked", new { why, until = _campWarpBlockedUntil });
        return true;
    }

    /// <summary>เดินกลับแคมป์แล้วอยู่แมปเดิมนานเกิน 90 วิ = ติด (AUTO ปิดอยู่ ยืนนานไม่ได้)</summary>
    bool WalkHomeStalled(Observation o, DateTimeOffset now)
    {
        if (o.Screen != GameScreen.InGame || o.MapName != _walkHomeMap) { _walkHomeMap = o.MapName; _walkHomeAt = now; return false; }
        return now - _walkHomeAt > TimeSpan.FromSeconds(90);
    }

    // ---------- หน้าเกมค้าง ----------

    DateTimeOffset? _pageBadSince, _pageFixAt;
    int _pageFixes;

    /// <summary>
    /// หน้าเกมไม่ตอบเกิน 2 นาที = ปิด-เปิดเบราว์เซอร์ใหม่ · ค้างหน้าโหลดเกิน 5 นาที = รีโหลดก่อน ไม่หายค่อยเปิดใหม่
    /// แก้แล้วไม่หายเว้นนานขึ้นเรื่อย ๆ (10 → 20 → 40 → 60 นาที) ไม่ปิด-เปิดถี่ · พักแอปอยู่ = ไม่แตะ
    /// (หน้าต่างถูกย่อ/ซ่อน ไม่ใช่หน้าเกมค้าง ไม่นับ · หน้าที่ไม่รู้จัก = ยังไม่กดอะไรเหมือนเดิม)
    /// </summary>
    async Task<TickReport?> MaybeRecoverPageAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        bool stuckScreen = o.Screen == GameScreen.Loading;
        if (!o.Unreadable && !stuckScreen)
        {
            _pageBadSince = null; // อ่านหน้าได้แล้ว (รวมถึงตอนถูกย่อ): เริ่มนับใหม่
            if (o.Screen != GameScreen.Blocked) { _pageFixAt = null; _pageFixes = 0; }
            return null;
        }
        if (ObserveOnly) { _pageBadSince = null; return null; }
        _pageBadSince ??= now;
        var bad = now - _pageBadSince.Value;
        var wait = TimeSpan.FromMinutes(Math.Min(60, 5 * Math.Pow(2, _pageFixes)));
        if (bad < TimeSpan.FromMinutes(o.Unreadable ? 2 : 5) || _pageFixAt is { } last && now - last < wait) return null;
        _pageFixAt = now;
        GameCommand cmd = o.Unreadable || _pageFixes > 0 ? new RestartBrowserCmd() : new ReloadPageCmd();
        _pageFixes++;
        if (State.Pending is { } p) { State.Attempts.Remove(p.Key); State.Pending = null; }
        var r = await _game.ExecuteAsync(cmd, ct);
        _log.Write("page_recover", new { screen = o.Screen.ToString(), reason = o.BlockReason, minutes = Math.Round(bad.TotalMinutes, 1), action = cmd.Title, ok = r.Ok, detail = r.Detail });
        return Report(o, $"หน้าเกมค้างมา {bad.TotalMinutes:0} นาที · {cmd.Title}" + (r.Ok ? "" : $" (ไม่สำเร็จ: {r.Detail})"), cmd);
    }

    // ---------- เกมไม่ตอบสนอง (หน้าเกมเปิดอยู่ แต่ตัวละครไม่ทำตาม) ----------

    readonly List<DateTimeOffset> _deafAt = [];
    DateTimeOffset? _deafFixAt;
    int _deafFixes;

    /// <summary>ความล้มเหลวที่บอกว่าเกมไม่ทำตามคำสั่ง (ไม่ใช่แมปยากหรือของหนัก)</summary>
    static bool DeafSign(string reason) =>
        reason.Contains("เดินไปหาลุงโกโก้ไม่ถึง") || reason.Contains("AUTO ไม่เปิด") || reason.Contains("เปิด AUTO ไม่ติด");

    /// <summary>ฟาร์มติดแล้ว = เกมตอบสนองปกติ เริ่มนับใหม่</summary>
    void DeafReset() { _deafAt.Clear(); _deafFixes = 0; }

    /// <summary>
    /// หน้าเกมเพี้ยนทั้งที่ยังอ่านได้ (เคยค้าง 4 ชม.ครึ่ง: เดินไปหาลุงโกโก้ไม่ถึง วาร์ปแล้วเปิด AUTO ไม่ติด ตายวนอยู่อย่างนั้น
    /// หายเองตอนเกมเด้งไปหน้าเลือกตัวแล้วเข้าใหม่) · ล้มแบบนี้ 4 ครั้งใน 30 นาทีโดยไม่ได้ฟาร์มติดเลย = รีโหลดหน้าเกม
    /// รีโหลดแล้วยังเป็นอีก = ปิด-เปิดเบราว์เซอร์ · ทำตอนอยู่แคมป์หรือตายแล้วเท่านั้น และเว้นอย่างน้อย 15 นาทีต่อครั้ง
    /// </summary>
    async Task<TickReport?> MaybeFixDeafGameAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        _deafAt.RemoveAll(t => now - t > TimeSpan.FromMinutes(30));
        if (ObserveOnly || _deafAt.Count < 4 || o.Screen != GameScreen.InGame) return null;
        if (!IsCamp(o.MapName) && !o.IsDead) return null;
        if (_deafFixAt is { } last && now - last < TimeSpan.FromMinutes(15)) return null;
        GameCommand cmd = _deafFixes > 0 ? new RestartBrowserCmd() : new ReloadPageCmd();
        int n = _deafAt.Count;
        _deafFixAt = now; _deafFixes++; _deafAt.Clear();
        if (State.Pending is { } p) { State.Attempts.Remove(p.Key); State.Pending = null; }
        State.StuckStep = null; State.StuckReason = null; State.CooldownUntilUtc = null;
        var r = await _game.ExecuteAsync(cmd, ct);
        _log.Write("page_recover", new { screen = o.Screen.ToString(), reason = $"เกมไม่ทำตามคำสั่ง {n} ครั้งใน 30 นาที", action = cmd.Title, ok = r.Ok, detail = r.Detail });
        _log.Problem("game-deaf", $"เกมไม่ทำตามคำสั่ง (เดินไม่ถึงร้าน/เปิด AUTO ไม่ติด) {n} ครั้งใน 30 นาที · {cmd.Title}" + (r.Ok ? "" : $" ไม่สำเร็จ: {r.Detail}"));
        return Report(o, $"เกมไม่ทำตามคำสั่ง {n} ครั้งใน 30 นาที · {cmd.Title}" + (r.Ok ? "" : $" (ไม่สำเร็จ: {r.Detail})"), cmd);
    }

    bool _reloadAfterReopen;

    /// <summary>
    /// เปิดแอปใหม่ทั้งที่หน้าเกมเปิดค้างอยู่: หลายครั้งเกมไม่ทำตามคำสั่งต่อ (เดินไปหาลุงโกโก้ไม่ถึง เปิด AUTO ไม่ติด ตายวน)
    /// จนกว่าจะรีโหลดหน้าเกม · รีโหลดให้ครั้งเดียวตั้งแต่แรก ตอนตัวละครอยู่แคมป์หรือตายแล้ว (อยู่แมปฟาร์ม = รอจนกลับแคมป์)
    /// </summary>
    async Task<TickReport?> MaybeReloadAfterReopenAsync(Observation o, CancellationToken ct)
    {
        if (!_reloadAfterReopen || ObserveOnly || o.Screen != GameScreen.InGame) return null;
        if (!IsCamp(o.MapName) && !o.IsDead) return null;
        _reloadAfterReopen = false;
        if (State.Pending is { } p) { State.Attempts.Remove(p.Key); State.Pending = null; }
        var cmd = new ReloadPageCmd();
        var r = await _game.ExecuteAsync(cmd, ct);
        _log.Write("page_recover", new { screen = o.Screen.ToString(), reason = "เปิดแอปใหม่ รีโหลดหน้าเกมก่อนทำต่อ", action = cmd.Title, ok = r.Ok, detail = r.Detail });
        return Report(o, "เปิดแอปใหม่ · รีโหลดหน้าเกมก่อนทำต่อ (กันเกมไม่ทำตามคำสั่ง)" + (r.Ok ? "" : $" (ไม่สำเร็จ: {r.Detail})"), cmd);
    }

    double? IdleWait(DateTimeOffset now, int graceSeconds)
    {
        State.IdleSinceUtc ??= now;
        var left = graceSeconds - (now - State.IdleSinceUtc.Value).TotalSeconds;
        return left > 0 ? left : null;
    }

    /// <summary>Never leave for a farm map with low HP: arriving weak gets the character killed on arrival.</summary>
    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?) TravelOrRest(Observation o, MapRef target, string text)
    {
        var now = _clock.UtcNow;
        if (o.HpPercent is { } hp && hp < _s.MinTravelHpPercent)
        {
            bool havePotions = o.RedPotions is > 0;
            State.Attempts.TryGetValue("camp-potion", out var potionTries);
            if (havePotions && potionTries < 2)
                return ($"{text} · HP {hp:0}% กินยาแดงก่อนออกเดินทาง", new DrinkPotionCmd(),
                    ("camp-potion", ExpectKind.HpAbove, o.Hp!.Value.ToString(), TimeSpan.FromSeconds(8)));
            State.Attempts.TryGetValue("rest", out var restTries);
            if (havePotions && restTries >= 2)
            {
                // Neither potion nor rest raised HP here: leave anyway, potions are drunk on the way.
                State.RestLastHp = null; State.RestLastRiseUtc = null;
                return ($"{text} · HP {hp:0}% ฟื้นที่นี่ไม่ได้ ออกเดินทางแล้วกินยาระหว่างทาง", Travel(o, target),
                    ("travel", ExpectKind.MapIs, target.Name, TimeSpan.FromSeconds(240)));
            }
            // Pressing rest again while already resting could toggle it off: only press when HP has stopped rising.
            if (State.RestLastHp is { } last && o.Hp > last) { State.RestLastHp = o.Hp; State.RestLastRiseUtc = now; }
            if (State.RestLastRiseUtc is { } rise && now - rise < TimeSpan.FromSeconds(75))
                return ($"{text} · พักฟื้นอยู่ HP {hp:0}% (ออกเมื่อถึง {_s.MinTravelHpPercent}%)", null, null);
            State.RestLastHp = o.Hp;
            State.RestLastRiseUtc = now;
            return ($"{text} · HP {hp:0}% ต่ำกว่า {_s.MinTravelHpPercent}% พักฟื้นก่อน", new RestCmd(),
                ("rest", ExpectKind.HpAbove, o.Hp!.Value.ToString(), TimeSpan.FromSeconds(70)));
        }
        State.RestLastHp = null;
        State.RestLastRiseUtc = null;
        State.Attempts.Remove("camp-potion");
        State.Attempts.Remove("rest");
        return FollowTravelStep(o, now, target, text);
    }

    /// <summary>อยู่ที่แมปเป้าหมาย หรือโซนที่วาร์ปไปแมปนั้นแล้วเกมพาไปลง</summary>
    bool OnTarget(string? map, MapRef target) =>
        target.Id != null && _obsMapId != null ? _obsMapId == target.Id
        : map != null && (map == target.Name || State.WarpLanding.TryGetValue(target.Name, out var z) && z == map);

    TravelCmd Travel(Observation o, MapRef target)
    {
        // แมปบอส: ไปตามรหัสแมป ไม่จำกัดเลเวล (ผู้ใช้เลือกบอสเอง)
        if (target.Id != null) return new TravelCmd(target, _s.AllowWarp, null, null);
        int? min = null, max = null;
        bool backup = State.TestQueue == null && State.Avoid is { } av ? av.To.Name != MainTarget.Name : State.Goal == FarmGoal.Backup;
        if (_s.LevelRangeOn && backup && o.Level is { } lv)
        {
            min = State.Avoid == null ? lv - _s.LevelBelow : null; // หลบบอส: แมปง่ายกว่าช่วงก็ไปได้
            max = lv + _s.LevelAbove;
        }
        // แมปสำรองต้องวาร์ปได้: เดินไปแมปที่ไม่เคยไปผ่านแมปมอนแรง ๆ ทำให้โดนตีแล้ววนกลับฐาน
        return new TravelCmd(target, _s.AllowWarp, min, max, RequireWarp: backup && _s.AllowWarp);
    }

    string TrackProgress(Observation o, DateTimeOffset now, string goalText)
    {
        if (State.Baseline == null || State.Baseline.Map != o.MapName)
        {
            State.Baseline = ProgressSnapshot.From(o);
            State.LastProgressUtc = now;
            return $"{goalText} · AUTO เปิดที่ {o.MapName} · รอดูความคืบหน้า";
        }
        if (State.Baseline.ProgressedTo(o))
        {
            State.Baseline = ProgressSnapshot.From(o);
            State.LastProgressUtc = now;
            if (State.FarmingMap != o.MapName) StartFarm(o.MapName!, now);
        }
        if (State.FarmingMap == o.MapName)
            return $"{goalText} · ฟาร์มอยู่ที่ {o.MapName} (ยืนยันแล้ว) · เฝ้าอย่างเดียว";
        return $"{goalText} · AUTO เปิดที่ {o.MapName} · รอดู EXP/เงิน/ของเพิ่ม";
    }

    GameCommand? StuckCommand(Observation o, DateTimeOffset now)
    {
        if (State.LastProgressUtc is { } lp && now - lp >= TimeSpan.FromMinutes(_s.StuckMinutes))
        {
            _log.Problem("no-progress", $"AUTO เปิดแต่ไม่มีความคืบหน้า {_s.StuckMinutes} นาที", "unstick");
            State.LastProgressUtc = now; // one unstick per window, never periodic while progressing
            EndFarm("ไม่มีความคืบหน้า");
            return new WarpToCampCmd(_s.CampMap);
        }
        return null;
    }

    void StartFarm(string map, DateTimeOffset now)
    {
        State.FarmingMap = map;
        State.FarmingSinceUtc = now;
        State.LeftFarmMap = null;
        _log.Write("farm_confirmed", new { map, goal = State.Goal.ToString() });
        DeafReset();
        if (State.Goal == FarmGoal.Backup && State.BackupStartedUtc == null)
        {
            State.BackupStartedUtc = now;
            State.BackupDeadlineUtc = now + TimeSpan.FromMinutes(_s.BackupMinutes);
            _log.Write("backup_timer", new { map, start = now, deadline = State.BackupDeadlineUtc });
        }
        if (State.Goal == FarmGoal.Main && State.Avoid == null && State.MainReturnOrderedUtc != null)
        {
            _log.Write("main_confirmed", new { map, ordered = State.MainReturnOrderedUtc, confirmed = now });
            State.MainReturnOrderedUtc = null;
            State.BackupStartedUtc = null;
            State.BackupDeadlineUtc = null;
        }
    }

    void EndFarm(string reason)
    {
        if (State.FarmingMap == null) return;
        _log.Write("farm_end", new { map = State.FarmingMap, reason, since = State.FarmingSinceUtc });
        State.LeftFarmMap = State.FarmingMap;
        State.FarmingMap = null;
        State.FarmingSinceUtc = null;
    }

    void SetGoal(FarmGoal goal, string reason, DateTimeOffset now)
    {
        if (State.Goal == goal) return;
        State.MainOffLevel = false;
        State.Goal = goal;
        State.GoalReason = reason;
        State.Pending = null;
        State.Attempts.Clear();
        if (goal == FarmGoal.Backup)
        {
            State.BackupStartedUtc = null;
            State.BackupDeadlineUtc = null;
        }
        _log.Write("goal", new { goal = goal.ToString(), reason, deadline = State.BackupDeadlineUtc });
    }

    async Task<TickReport?> MaybeDrinkAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (_s.PotionHpPercent <= 0 && !BossPotion || o.Screen != GameScreen.InGame || o.HpPercent is not { } hp || hp <= 0)
            return null;
        // The game's AUTO drinks only while it is farming: walking a route, a hunt trip, or an open panel (map,
        // shop...) drinks nothing, which killed the character. Then the app drinks at the plan's point itself;
        // while AUTO farms the app is only a backup a bit lower.
        double planAt = (PotionPlan?.Best.DrinkAt ?? 0.7) * 100;
        bool autoFarming = o.AutoOn && !o.WindowOpen && State.Pending?.Key is not ("travel" or "warp-camp" or "walk-camp" or "shop");
        double limit = autoFarming ? Math.Min(_s.PotionHpPercent, planAt - 10)
            : _s.TravelPotionHpPercent > 0 ? _s.TravelPotionHpPercent : Math.Max(_s.PotionHpPercent, planAt);
        // ไปตีบอส: AUTO ของเกมกินที่ 70% แล้ว แอปสำรองให้ที่ 60% · AUTO ไม่ได้กินให้ (เดินอยู่ หรือยังตั้งในเกมไม่ได้) แอปกินเองที่ 70%
        if (BossPotion) limit = Math.Max(limit, autoFarming && State.AppliedAutoHp is >= BossDrinkAt - 0.001 ? 60 : BossDrinkAt * 100);
        if (hp >= limit) return null;
        if (IsCamp(o.MapName)) return null; // safe zone: handled before leaving (TravelOrRest)
        // ทำอาชีพเสริมที่ฟาร์มหิ่งห้อย (ไม่มีมอน): ไม่กินยา · เลือดที่ลดเองตอนไม่ได้สู้ (เช่นนิสัย "กระหาย" 1%/วิ) เกมหยุดไว้ที่ 10%
        // ก่อนออกไปแมปมอน TravelOrRest กินยา/พักให้ถึงเลือดที่ตั้งเหมือนเดิม
        // (ดูแค่แมป ไม่ต้องมีงานค้าง: ตอนเพิ่งเปิดแอปใหม่ยังไม่ได้สั่งงาน ก็ไม่กินเหมือนกัน)
        if ((o.MapId ?? _obsMapId) == LifeFarmId) return null;
        if (o.RedPotions is 0)
        {
            if (!State.NoPotionWarned) { State.NoPotionWarned = true; _log.Write("no_potion", new { hp = o.Hp, map = o.MapName }); }
            _log.Problem("no-potion", "ยาแดงหมด กินยาไม่ได้");
            return null;
        }
        State.NoPotionWarned = false;
        if (State.LastPotionUtc is { } last && now - last < TimeSpan.FromSeconds(_s.PotionCooldownSeconds))
            return null;
        State.LastPotionUtc = now;
        var cmd = new DrinkPotionCmd();
        var r = await _game.ExecuteAsync(cmd, ct);
        _log.Write("potion", new { hp = o.Hp, max = o.HpMax, left = o.RedPotions, ok = r.Ok, map = o.MapName });
        // Keep the pending step as it is; the next tick carries on. Hit on the way: still go on to the
        // fight-back check in this same tick.
        if (State.Pending?.Key == "travel" && !o.AutoOn) return null;
        return Report(o, $"HP {hp:0}% · กินยาแดง (เหลือ {o.RedPotions?.ToString() ?? "?"})", cmd);
    }

    /// <summary>
    /// ต้องเปิด AUTO สู้กลับทันทีไหม: เดินทางแล้วโดนตีหนัก หรือเพิ่งเข้าเกมมาโผล่ในแมปฟาร์ม (ไม่ใช่แคมป์) โดย AUTO ปิด
    /// (เข้าเกมใหม่ = ตัวละครยืนเฉยกลางมอน ต้องสู้ก่อน แล้วค่อยตัดสินใจว่าจะอยู่หรือวาร์ปออก)
    /// </summary>
    bool NeedsFightBack(PendingStep p, Observation obs)
    {
        if (obs.Screen != GameScreen.InGame || obs.AutoOn || obs.IsDead || IsCamp(obs.MapName) || obs.HpPercent is not { } hp) return false;
        if (p.Key == "enter-game") return true;
        // ปิด "หยุดสู้ระหว่างเดินทาง" (ค่าเริ่มต้น): ไม่หยุด กินยาแล้วเดินต่อ
        return p.Key == "travel" && _s.TravelFightBack && (hp < 50 || (obs.RedPotions is 0 && hp < _s.FightBackHpPercent));
    }

    async Task<GameCommand> FightBackAsync(Observation obs, DateTimeOffset now, CancellationToken ct)
    {
        State.Pending = null;
        _log.Write("fight_back", new { map = obs.MapName, hp = obs.Hp });
        NoteFightBack(now);
        var fb = new SetAutoCmd(true, null);
        var r = await _game.ExecuteAsync(fb, ct);
        if (r.Ok)
            State.Pending = new PendingStep { Key = "fight-back", Title = "เปิด AUTO สู้กลับ", Expect = ExpectKind.AutoIs,
                Arg = "true", IssuedUtc = now, ExpectByUtc = _clock.UtcNow + TimeSpan.FromSeconds(10), Attempt = 1 };
        return fb;
    }

    /// <summary>
    /// ตัวที่จะเข้าเกม เลือกจากชื่อก่อนเลขช่อง (18 ธ.ค. ลบตัวละครไป 1 ตัว ตัวที่เล่นเลื่อนจากช่อง 3 เป็นช่อง 2 แอปหาช่อง 3 ไม่เจอ ค้างหน้าเลือกตัว):
    /// ชื่อที่ตั้งไว้ → ตัวที่เล่นอยู่ล่าสุด (ถ้าตั้งค่ายังเป็นช่องเดิมตอนเข้าเกมด้วยตัวนั้น) → ตัวในช่องที่ตั้งไว้ → ตัวที่เล่นอยู่ล่าสุด → ตัวที่เกมเลือกไว้ให้
    /// </summary>
    string WantedCharacter(Observation o)
    {
        var names = o.CharacterNames ?? [];
        bool Has(string? n) => n is { Length: > 0 } && names.Contains(n);
        if (Has(_s.CharacterName)) return _s.CharacterName;
        if (Has(State.Character) && State.CharacterSlot == _s.CharacterSlot) return State.Character!;
        if (_s.CharacterSlot > 0 && names.Count >= _s.CharacterSlot) return names[_s.CharacterSlot - 1];
        if (Has(State.Character)) return State.Character!;
        if (names.Count > 0 && Has(o.SelectedCharacter)) return o.SelectedCharacter!;
        return _s.CharacterName is { Length: > 0 } ? _s.CharacterName : o.SelectedCharacter ?? "";
    }

    /// <summary>ปิดการเลือกแมปเอง: กลับไปฟาร์มแมปที่ผู้ใช้ตั้งไว้</summary>
    public void ClearAutoMap()
    {
        if (State.AutoMain == null) return;
        _log.Write("map_pick", new { from = State.AutoMain.Name, to = _s.MainMap.Name, reason = "ผู้ใช้ปิดการเลือกแมปเอง" });
        State.AutoMain = null;
        State.AutoMainExp = null;
    }

    /// <summary>รายชื่อแมปฟาร์มล่าสุดที่อ่านจากแผนที่ของเกม (แอปเอาไปทำ dropdown)</summary>
    public IReadOnlyList<MapInfo>? LatestCatalog { get; private set; }

    /// <summary>
    /// ย้าย CH: มีคนอื่นในแมปฟาร์มต่อเนื่อง HopAfterSeconds (คนเดินผ่านไม่นับ: หายไปเกิน 15 วิ เริ่มนับใหม่)
    /// ไม่ย้ายตอนอยู่ปาร์ตี้ · ย้ายห่างกันอย่างน้อย HopCooldownMinutes (เกมเองให้ย้ายห่าง 5 นาที)
    /// </summary>
    string? _hopWaitNote;
    /// <summary>วาร์ปตรงจากแมปฟาร์มแล้วเงินไม่พอ: ถึงเวลานี้ไปทางแคมป์แทน</summary>
    DateTimeOffset? _fieldWarpNoGoldUntil;
    DateTimeOffset _storeSellRetryAt;
    int _storeSellFails;
    DateTimeOffset? _prevHopBeforeAttempt;
    DateTimeOffset? _noBetterChUntil;
    int _noBetterChStrangers;

    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? HopCommand(Observation o, DateTimeOffset now, MapRef target)
    {
        if (_s.PartySync == PartySyncMode.Follower) { State.CrowdSinceUtc = null; return null; }
        bool allowParty = _s.HopAllowInParty || _s.PartySync == PartySyncMode.Leader;
        if (!_s.ChannelHop || (o.InParty && !allowParty) || o.OthersOnMap is not { } others) { State.CrowdSinceUtc = null; return null; }
        int minOthers = Math.Max(1, _s.HopMinOthers);
        _hopWaitNote = null;
        if (_noBetterChUntil is { } nb)
        {
            if (others > _noBetterChStrangers) _noBetterChUntil = null;
            else if (now < nb)
            {
                if (others >= minOthers)
                    _hopWaitNote = $"มีคนอื่น {others} คน แต่ทุก CH มีคนอย่างน้อยเท่ากัน · เช็กใหม่ใน {(int)Math.Ceiling((nb - now).TotalSeconds)} วิ";
                return null;
            }
            else _noBetterChUntil = null;
        }
        if (others >= minOthers)
        {
            if (State.CrowdLastUtc is { } last && now - last > TimeSpan.FromSeconds(15)) State.CrowdSinceUtc = null;
            State.CrowdSinceUtc ??= now;
            State.CrowdLastUtc = now;
        }
        else if (State.CrowdLastUtc is { } last2 && now - last2 > TimeSpan.FromSeconds(15)) State.CrowdSinceUtc = null;
        if (State.CrowdSinceUtc is not { } since || now - since < TimeSpan.FromSeconds(Math.Max(10, _s.HopAfterSeconds))) return null;
        if (State.LastHopUtc is { } lh && lh + TimeSpan.FromMinutes(Math.Max(5, _s.HopCooldownMinutes)) is var next && now < next)
        {
            // ยังไม่ครบเวลาพักหลังย้ายครั้งก่อน: ฟาร์มต่อ แต่บอกบนจอว่ารออยู่ (เดิมเงียบ ดูเหมือนแอปไม่ย้าย)
            _hopWaitNote = $"มีคนอื่น {others} คน · ย้าย CH ได้หลัง {ToLocal(next):HH:mm}";
            return null;
        }
        if (LowRed(o)) return null; // ยาใกล้หมด ให้ขั้นไปร้านทำก่อน
        return ($"มีคนอื่น {others} คนใน {target.Name} (CH {o.Channel}) · กลับฐานแล้วย้าย CH", new ChangeChannelCmd(target, _s.CampMap, Math.Clamp(_s.HopWaitAtCampSeconds, 5, 300), PartyHere: allowParty ? o.PartyOnMap : 0, MinOthers: minOthers),
            ("channel", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(30)));
    }

    Observation? _lastAlive;
    int? _lootFlipSeen;
    DateTimeOffset _lastAliveAt;
    DateTimeOffset? _safeWarpAt;

    /// <summary>% น้ำหนักเมื่อถึงจุดที่ AUTO ของเกมหยุดทำงาน (NC.Weight bands.auto = 90%) ไม่ถึง = null</summary>
    static int? AutoStoppedByWeight(Observation o) =>
        o.Weight is { } w && o.WeightMax is > 0 && w * 100L >= o.WeightMax.Value * 90L ? (int)(w * 100L / o.WeightMax.Value) : null;

    /// <summary>ยาแดงใหญ่สำรองที่ต้องมี · 0 = ปิด, ใช้ Premium ซื้อ, หรือยาหลักเป็นยาใหญ่อยู่แล้ว</summary>
    int RedReserve => _s.BuyPotions && !_s.UsePremiumShop && _s.RedReserveOn && (PotionPlan?.Best.Size.Id ?? "red_l") != "red_l"
        ? Math.Clamp(_s.RedReserveLarge, 0, 500) : 0;

    /// <summary>ยาแดงที่นับว่า "เหลือ" ตอนเช็กกลับร้าน: ไม่นับยาใหญ่สำรอง (เก็บไว้ตอนเลือดต่ำ)</summary>
    int? RedLeft(Observation o)
    {
        if (o.RedPotions is not { } r) return null;
        int res = RedReserve;
        int large = o.RedBySize != null && o.RedBySize.TryGetValue("red_l", out var n) ? n : 0;
        return res > 0 ? r - Math.Min(large, res) : r;
    }

    /// <summary>ยาแดงต่ำกว่าจุดกลับร้าน (ห้ามออกไป/อยู่ในแมปฟาร์มต่อ)</summary>
    bool LowRed(Observation o) => _s.BuyPotions && _s.MinRedPotions > 0 && RedLeft(o) is { } r && r < _s.MinRedPotions;

    /// <summary>ยาแดงขั้นต่ำก่อนออกจากแคมป์ (ฟาร์ม ล่าบอส ดันเจี้ยน) · ไม่เกินจำนวนที่ซื้อให้ครบ</summary>
    int RedToLeave => Math.Min(_s.DungeonMinRed, _s.BuyRedTo);
    bool RedShort(Observation o) => _s.BuyPotions && RedLeft(o) is { } r && r < RedToLeave;
    /// <summary>กำลังจะออกเดินทาง: อยู่แคมป์ หรือกำลังจะไปหาบอสแต่ยังไม่ถึง</summary>
    bool HeadingOut(Observation o) => IsCamp(o.MapName) || _boss != null && State.BossArriveUtc == null && !OnTarget(o.MapName, Target);

    string? ShopReason(Observation o)
    {
        if (_s.BuyPotions && _s.MinRedPotions > 0 && RedLeft(o) is { } red && red < _s.MinRedPotions)
            return $"ยาแดงเหลือ {red}";
        if (RedShort(o) && HeadingOut(o)) return $"ยาแดงเหลือ {RedLeft(o)} ไม่ถึง {RedToLeave} ขวดที่ต้องมีก่อนออกจากแคมป์";
        if (_dungeonShop) return $"ยาแดงเหลือ {RedLeft(o)} ไม่ถึง {Math.Min(_s.DungeonMinRed, _s.BuyRedTo)} ขวดสำหรับลงดันเจี้ยน";
        // นับยาทุกขนาดรวมกัน (ผู้ใช้ขอ): มียาใหญ่เหลือเยอะก็ไม่กลับไปเติมยากลาง · AUTO ของเกมเลือกขนาดที่พอดีเอง
        // (ขวดใหญ่สุดที่ไม่เสียเกินราว 1/5 ไม่งั้นขวดเล็กสุดที่มี)
        if (_s.BuyPotions && _s.MinBluePotions > 0 && _s.BuyBlueTo > 0 && o.BluePotions is { } blue && blue < _s.MinBluePotions)
            return $"ยาฟ้าเหลือ {blue}";
        if (!_s.UsePremiumShop && _s.ShopWeightPercent > 0 && o.Weight is { } w && o.WeightMax is > 0
            && 100.0 * w / o.WeightMax.Value >= _s.ShopWeightPercent)
            return $"กระเป๋าหนัก {100.0 * w / o.WeightMax!.Value:0}%";
        // ของใกล้พัง: เดิมซ่อมแค่ตอนบังเอิญกลับไปขายของ (อาวุธเหลือ 19% ก็ยังไม่กลับ)
        if (!_s.UsePremiumShop && _s.RepairBelowPercent > 0 && o.MinDurability is { } dur && dur < _s.RepairBelowPercent)
            return $"ความทนอุปกรณ์เหลือ {dur}%";
        if (!_s.UsePremiumShop && _s.MatQuotaOn && _s.MatQuotaSellFromStore && _s.SellMonsterMaterials
            && _matEcon is { } me && State.QuotaSoldDay != me.MarketDay && _clock.UtcNow >= _storeSellRetryAt)
        {
            if (MatQuotaPlanner.SellableStorePieces(_s, me) >= 50)
                return "ขึ้นวันใหม่: เบิกวัสดุในคลังมาขายตามโควต้า";
            bool waitingReset = me.StoreCounts.Any(kv => kv.Value > 0 && !MatQuotaPlanner.IsKept(kv.Key, _s, me)
                && !(_s.KeepBossItems && me.BossMatIds?.Contains(kv.Key) == true)
                && !MatQuotaPlanner.IsFilteredOutMaterial(kv.Key)
                && me.SoldCount(kv.Key) == 0 && !me.IsDayReset(kv.Key));
            if (!waitingReset && me.EconDay == me.MarketDay)
                State.QuotaSoldDay = me.MarketDay;
        }
        return null;
    }

    ShopPlan BuildShopPlan()
    {
        var now0 = _clock.UtcNow;
        var buy = new Dictionary<string, int>();
        var size = PotionPlan?.Best.Size.Id ?? "red_l";
        // ซื้อให้ครบตามจำนวนที่ตั้ง (แบบ AUTO Premium ของเกม) ไม่คำนวณเพิ่มเอง
        // ยาใหญ่สำรองเป็นของแถม: ยาหลักยังให้ครบตามที่ตั้ง (ยอดรวมทุกขนาด = ที่ตั้ง + สำรอง)
        int reserve = RedReserve;
        if (_s.BuyPotions && _s.BuyRedTo > 0) buy[size] = _s.BuyRedTo + reserve;
        if (_s.BuyPotions && _s.BuyBlueTo > 0) buy[SpPlan?.Best.Size.Id ?? "blue_m"] = _s.BuyBlueTo;
        return new ShopPlan
        {
            Picks = SellList.When == SellWhen.NotYet ? [] : SellList.Ordered,
            MarketOrders = MarketQueue.Ready,
            KeepUids = [.. MarketQueue.Orders.Where(x => x.K == "item").Select(x => x.U)],
            Camp = _s.CampMap,
            Buy = buy,
            Reserve = reserve > 0 ? new() { ["red_l"] = reserve } : [],
            BrewFirst = _s.BrewPotions,
            BrewSwiftTo = _s.BrewSwift ? Math.Clamp(_s.BrewSwiftTo, 5, 100) : 0,
            GoldReserve = _s.GoldReserve,
            SellMaterials = _s.SellMonsterMaterials,
            KeepBossItems = _s.KeepBossItems,
            KeepCraftMats = _s.KeepCraftMats,
            KeepMaterialIds = [.. _s.KeepMaterialIds, .. MarketQueue.Orders.Where(x => x.K == "mat").Select(x => x.Id)],
            SellOffClassWeapons = _s.SellOffClassWeapons,
            SellWrongElementWeapons = _s.SellWrongElementWeapons,
            KeepWeaponElement = _s.KeepWeaponElement,
            KeepArmorMinRows = _s.KeepArmorMinRows,
            KeepLuckTop = _s.KeepLuckTop,
            KeepGearKinds = _s.GearKeepKinds(),
            KeepWeaponTypes = [.. _s.KeepWeaponTypes],
            KeepBestWeaponOnly = _s.KeepBestWeaponOnly,
            KeepBestWeaponCount = Math.Clamp(_s.KeepBestWeaponCount, 1, 20),
            SellWeaponsFromStore = _s.SellWeaponsFromStore,
            KeepItemIds = [.. _s.KeepItems.Select(k => k.Id)],
            DepositKeptGear = _s.DepositKeptGear,
            DepositCards = _s.DepositCards ?? _s.DepositKeptGear,
            RepairBelowPercent = _s.RepairBelowPercent,
            RepairEveryTrip = _s.RepairEveryTrip,
            KeepReviveLeaves = _s.KeepReviveLeaves,
            KeepFeathers = _s.KeepFeathers,
            MatQuotaMinPercent = _s.MatQuotaOn ? Math.Clamp(_s.MatQuotaMinPercent, 40, 100) : 0,
            MatQuotaSellFromStore = _s.MatQuotaOn && _s.MatQuotaSellFromStore,
        };
    }

    /// <summary>กำลังไปตี/ตีบอสอยู่ และติ๊กให้กินยาแดงที่ 70% ไว้</summary>
    bool BossPotion => _s.BossPotionOn && State.BossKey != null;
    const double BossDrinkAt = 0.7;
    double? _autoHpTried;

    async Task<TickReport?> MaybeApplyAutoPotionAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.ManageGameAutoPotion || PotionPlan is not { } plan || State.Pending != null) return null;
        var want = BossPotion ? BossDrinkAt : _s.AutoHpPercent == 0 ? 0 : plan.Best.DrinkAt; // 0 = ไม่ใช้ยาแดงใน AUTO (ตัวเลือก "ไม่ใช้" ของเกม)
        if (State.AppliedAutoHp is { } have && Math.Abs(have - want) < 0.001)
            return await MaybeApplyAutoSpAsync(o, now, ct);
        // เริ่ม/จบล่าบอส = จุดกินเปลี่ยน ตั้งเลย · ตั้งค่าเดิมไม่สำเร็จ = เว้น 5 นาที
        if (_autoHpTried == want && State.LastAutoPotionTryUtc is { } t && now - t < TimeSpan.FromMinutes(5)) return null;
        // Only when calm: at camp, or AUTO running with HP comfortably high.
        if (!IsCamp(o.MapName) && !(o.AutoOn && o.HpPercent is > 75)) return null;
        State.LastAutoPotionTryUtc = now;
        _autoHpTried = want;
        var cmd = new SetAutoPotionCmd(want);
        var r = await _game.ExecuteAsync(cmd, ct);
        if (r.Ok) State.AppliedAutoHp = want;
        _log.Write("auto_potion", new { hp = want, ok = r.Ok, detail = r.Detail, plan = plan.Explain });
        return Report(o, r.Ok ? (want > 0 ? $"ตั้ง AUTO ดื่มยาที่ {want * 100:0}% · {(BossPotion ? "ระหว่างไปตีบอส" : plan.Explain)}" : "ตั้ง AUTO ไม่ใช้ยาแดง") : "ตั้งจุดกินยาใน AUTO ไม่สำเร็จ: " + r.Detail, cmd);
    }

    /// <summary>
    /// ค่า AUTO ในเกมที่ต้องการ: ฟาร์มปกติ = ตามหน้า "AUTO ในเกม" · ล่าบอสอยู่ = ตีเฉพาะบอส (มอนปกติไม่ตี แต่ตีสวนตัวที่รุมเรา กันตาย)
    /// จบล่าบอสแล้ว รายการมอนในเกมกลับเป็นแบบเดิมก่อนล่า
    /// · ทดสอบ EXP = ไม่ไปล่าบอสที่อื่น แต่บอสที่เกิดในแมปที่ทดสอบตีตามปกติ (เหมือนฟาร์มแมปนั้นจริง)
    /// </summary>
    GameAutoConfig GameAutoWanted(Observation o, DateTimeOffset now)
    {
        var c = GameAutoFromSettings();
        if (SantaChaseWanted(o, now)) return c with { SantaChase = true, Range = "map", Stand = false, Group = false };
        if (State.BossKey != null && SantaHeld(o) && !SantaGivenUp) return c;
        if (State.TestQueue != null && State.BossKey == null) return c with { Boss = true };
        return State.BossKey != null ? c with { BossOnly = true, Boss = true, Retaliate = true, Santa = false } : c;
    }

    GameAutoConfig GameAutoFromSettings() => new(
        _s.AutoAllMonsters, _s.AutoSkillMode is "all" or "only" or "basic" ? _s.AutoSkillMode : "all", _s.AutoSkillOff,
        _s.AutoRange == "near" ? "near" : "map", Math.Clamp(_s.AutoRadius / 100 * 100, 200, 2000),
        _s.AutoNoSteal, _s.AutoGroup, _s.AutoFlee, _s.AutoRetaliate, _s.AutoQuest, _s.AutoRise, _s.AutoWarpOut,
        _s.AutoStand, _s.AutoRest, _s.AutoLoot is "fight" or "near" or "off" ? _s.AutoLoot : "near", _s.AutoBoss, KeepBuffs: _s.AutoKeepBuffs, Santa: _s.AutoSanta);

    /// <summary>
    /// ตั้งหน้าต่าง AUTO ของเกมตามหน้า "AUTO ในเกม" ของแอป: เมื่อค่าในแอปเปลี่ยน และทุกครั้งที่ถึงแมปฟาร์มใหม่
    /// (ปุ่ม "ทั้งหมด" ของมอนเลือกได้เฉพาะมอนในแมปที่ยืนอยู่)
    /// </summary>
    /// <summary>
    /// เวลาที่ใบคูณชนิดนี้ยังได้ผล: เวลาจากเกม แต่ถ้าเพิ่งกดใช้ ถือว่ายังมีผล (กันกดซ้ำจนหมดกระเป๋าตอนเซิร์ฟเวอร์ตอบช้า)
    /// · ใบออกจากกระเป๋าแล้ว = อย่างน้อย 30 นาทีนับจากตอนกด · ยังไม่ออกเกิน 60 วิ = กดไม่ติด ลองใหม่ได้
    /// </summary>
    public TimeSpan BoostLeft(string kind, BoostInfo b, DateTimeOffset now)
    {
        var srv = TimeSpan.FromSeconds(Math.Max(0, b.LeftSeconds));
        if (!State.BoostHolds.TryGetValue(kind, out var h)) return srv;
        if (h.Until == null && b.Have < h.HaveBefore) h.Until = h.At + TimeSpan.FromMinutes(BoostCards.Minutes);
        if (h.Until == null)
        {
            if (now - h.At < TimeSpan.FromSeconds(60)) return srv > TimeSpan.Zero ? srv : TimeSpan.FromSeconds(1);
            State.BoostHolds.Remove(kind);
            return srv;
        }
        var floor = h.Until.Value - now;
        if (floor <= TimeSpan.Zero && srv <= TimeSpan.Zero) State.BoostHolds.Remove(kind);
        return floor > srv ? floor : srv;
    }

    /// <summary>ใช้ใบคูณที่เปิดไว้ทีละใบ: ใบใหม่เมื่อใบเดิมหมดเวลาเท่านั้น · ใช้ตอนฟาร์มอยู่ในแมปเป้าหมายและ AUTO เปิด (เวลาของใบเดินตลอดที่ออนไลน์)</summary>
    DateTimeOffset? _browserRestartAt;

    /// <summary>
    /// หน้าเกมเปิดนานเกินที่ตั้ง = ปิด-เปิดเบราว์เซอร์ใหม่ (เปิดนาน ๆ หน่วยความจำบวม เกมกระตุก/GPU ของเบราว์เซอร์ล่มจนหน้าเกมโหลดใหม่)
    /// ทำเฉพาะตอนยืนในแคมป์ ไม่มีขั้นที่รอผล (เช่นเพิ่งกลับจากร้าน): ระหว่างเบราว์เซอร์ปิด ตัวละครยังอยู่ในโลกเกม แคมป์ไม่มีมอน
    /// (เคยหลุดกลางแมปฟาร์มตอนเบราว์เซอร์ล่ม กลับเข้าเกมมาเจอตัวละครตายแล้ว) · เปิดใหม่แล้วขั้นเข้าเกมปกติพาเข้าเกมต่อเอง
    /// </summary>
    async Task<TickReport?> MaybeRestartBrowserAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.BrowserRestartOn || _s.BrowserRestartHours <= 0 || o.PageUpSeconds is not { } up) return null;
        if (up < _s.BrowserRestartHours * 3600L || !IsCamp(o.MapName) || o.AutoOn) return null;
        if (State.Pending != null || _boss != null || State.TestQueue != null) return null;
        // ปิดไม่ลง/เปิดใหม่แล้วอ่านเวลาไม่ได้: ไม่ลองซ้ำถี่ ๆ
        if (_browserRestartAt is { } last && now - last < TimeSpan.FromMinutes(30)) return null;
        _browserRestartAt = now;
        var cmd = new RestartBrowserCmd();
        var r = await _game.ExecuteAsync(cmd, ct);
        _log.Write("browser_restart", new { hours = Math.Round(up / 3600.0, 1), ok = r.Ok, detail = r.Detail });
        if (!r.Ok) _log.Problem("browser-restart", "ปิด-เปิดเบราว์เซอร์ใหม่ไม่สำเร็จ: " + r.Detail);
        return Report(o, $"เปิดหน้าเกมมา {up / 3600.0:0.#} ชม. · ปิด-เปิดเบราว์เซอร์ใหม่ตอนอยู่แคมป์" + (r.Ok ? "" : $" (ไม่สำเร็จ: {r.Detail})"), cmd);
    }

    async Task<TickReport?> MaybeUseBoostAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (o.Boosts is not { } boosts || State.Pending != null || !o.AutoOn || !OnTarget(o.MapName, Target)) return null;
        foreach (var (kind, itemId, name, _) in BoostCards.All)
        {
            // เหลือในกระเป๋าเท่าที่ตั้งให้เก็บไว้แล้ว = ไม่ใช้ต่อ (นับจากกระเป๋าจริง ปิดเปิดแอปก็ไม่เริ่มนับใหม่)
            if (!_s.UseBoost(kind) || !boosts.TryGetValue(kind, out var b) || b.Have < 1 || b.Have <= _s.BoostKeepOf(kind)) continue;
            if (BoostLeft(kind, b, now) > TimeSpan.Zero) continue;
            var cmd = new UseBoostCmd(kind, itemId);
            State.BoostHolds[kind] = new BoostHold { At = now, HaveBefore = b.Have };
            var r = await _game.ExecuteAsync(cmd, ct);
            _log.Write("boost", new { kind, ok = r.Ok, have = b.Have, detail = r.Detail });
            return Report(o, r.Ok ? $"ใช้{name} 1 ใบ (เหลือ {b.Have - 1} ใบ)" : $"ใช้{name}ไม่สำเร็จ: {r.Detail}", cmd);
        }
        return null;
    }

    async Task<TickReport?> MaybeApplyGameAutoAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.ManageGameAuto || State.Pending != null || o.MapName is not { Length: > 0 } map) return null;
        var want = GameAutoWanted(o, now);
        var sig = System.Text.Json.JsonSerializer.Serialize(want);
        // ถึงแมปใหม่ (ไม่ใช่ค่าย) = ตั้งอีกรอบ: หน้าต่าง AUTO เลือกมอนได้เฉพาะชนิดในแมปที่ยืนอยู่
        // (มอนทั้งหมด · ล่าบอสปิดมอนปกติของแมปนี้ · จบล่าบอสคืนมอนที่ปิดไว้ของแมปนั้น)
        // นับตามรหัสแมปของเกม: เดินข้ามโซนในแมปเดียวกัน (ชื่อบนจอเปลี่ยน) ไม่ต้องเปิดหน้าต่างซ้ำ
        var mapKey = o.MapId is { Length: > 0 } id ? id : map;
        bool newMap = !IsCamp(map) && State.AllMonstersMap != mapKey;
        // AUTO ของเกมข้ามมอนที่อยู่ในแมปนี้ ("เฉพาะชนิดที่เลือก") = ตัวละครเดินวนไม่ตี: สั่งตีทุกชนิดอีกรอบ
        // (ตอนเพิ่งถึงแมปมอนอาจยังไม่โผล่ สั่งรอบแรกเลยไม่มีผล ต้องคอยเช็กตลอดการฟาร์ม)
        bool skipping = want.AllMonsters && !want.BossOnly && !IsCamp(map) && o.AutoSkipsHere is > 0;
        // มีบัฟนอกแถบสกิลที่ยังไม่ได้ติ๊ก "บัฟค้างไว้" (เพิ่งเรียน ย้ายออกจากแถบ หรือเอาติ๊กออกในเกม) = ติ๊กให้ · ไม่ด่วน ติ๊กไม่ติดก็เว้น 5 นาที
        bool buffsOff = want.KeepBuffs && want.Skills != "basic" && o.AutoBuffsOff is > 0;
        if (State.AppliedGameAuto == sig && !newMap && !skipping && !buffsOff) return null;
        // เริ่ม/จบล่าบอส · ถึงแมปใหม่ · มอนในแมปนี้ถูกตั้งไม่ตี (AUTO เปิดแต่ยืนเฉยให้มอนรุม) = ตั้งทันที ไม่รอเลือด
        // (หน้าต่าง AUTO ไม่หยุดการสู้: AUTO ยังตีและกินยาระหว่างเปิด) เว้นแค่ไม่กดรัว: เริ่ม/จบล่าบอสไม่รอ · แมปใหม่ 10 วิ · มอนถูกข้าม 30 วิ
        // เคยรอ 1 นาทีนับจากตั้งครั้งก่อน: จบล่าบอสแล้ววาร์ปมาแมปฟาร์ม มอนยังถูกปิดอยู่ ตัวละครยืนโดนรุมเกือบตาย
        // ค่าในแอปเปลี่ยนเฉย ๆ = เว้น 1 นาที และนอกค่ายรอเลือดเกิน 60% ก่อน
        bool modeFlip = State.AppliedGameAuto is { } prev && prev.Contains("\"BossOnly\":true") != want.BossOnly;
        // เห็นซานต้า/ซานต้าตายแล้ว: ขยายหรือคืนระยะล่าทันที ไม่งั้นซานต้าหายไปก่อน
        bool santaFlip = State.AppliedGameAuto is { } had && had.Contains("\"SantaChase\":true") != want.SantaChase;
        bool urgent = modeFlip || newMap || skipping || santaFlip;
        var gap = modeFlip ? TimeSpan.Zero : newMap || santaFlip ? TimeSpan.FromSeconds(10) : skipping ? TimeSpan.FromSeconds(30)
            : State.AppliedGameAuto == sig ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(1);
        if (State.LastGameAutoTryUtc is { } t && now - t < gap) return null;
        if (!urgent && !IsCamp(map) && o.HpPercent is not > 60) return null;
        State.LastGameAutoTryUtc = now;
        var cmd = new ApplyGameAutoCmd(want);
        var r = await _game.ExecuteAsync(cmd, ct);
        if (r.Ok)
        {
            State.AppliedGameAuto = sig;
            if (!IsCamp(map)) State.AllMonstersMap = mapKey;
        }
        _log.Write("game_auto", new { map, ok = r.Ok, detail = r.Detail });
        if (r.Ok && string.IsNullOrEmpty(r.Detail)) return null; // ตรงอยู่แล้ว ไม่ต้องรายงาน
        return Report(o, r.Ok ? "ตั้งค่า AUTO ในเกมตามแอป: " + r.Detail : "ตั้งค่า AUTO ในเกมไม่สำเร็จ: " + r.Detail, cmd);
    }

    /// <summary>จุดกินยาแดงที่ผู้ใช้เลือก (ตัวเลือกเดียวกับในเกม 30/50/70%)</summary>
    double AutoHpFraction => _s.AutoHpPercent is 30 or 50 or 70 ? _s.AutoHpPercent / 100.0 : 0.7;

    async Task<TickReport?> MaybeApplyAutoSpAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (SpPlan is not { } plan) return null;
        var want = _s.AutoSpPercent > 0 ? plan.Best.DrinkAt : 0; // 0 = ปิดดื่มยาฟ้าใน AUTO
        if (State.AppliedAutoSp is { } have && Math.Abs(have - want) < 0.001) return null;
        if (State.LastAutoPotionTryUtc is { } t && now - t < TimeSpan.FromMinutes(2)) return null;
        if (!IsCamp(o.MapName) && !(o.AutoOn && o.HpPercent is > 75)) return null;
        State.LastAutoPotionTryUtc = now;
        var cmd = new SetAutoSpPotionCmd(want);
        var r = await _game.ExecuteAsync(cmd, ct);
        if (r.Ok) State.AppliedAutoSp = want;
        _log.Write("auto_sp_potion", new { sp = want, ok = r.Ok, detail = r.Detail, plan = plan.Explain });
        return Report(o, r.Ok ? (want > 0 ? $"ตั้ง AUTO ดื่มยาฟ้าที่ {want * 100:0}% · {plan.Explain}" : "ปิดดื่มยาฟ้าใน AUTO") : "ตั้งจุดกินยาฟ้าใน AUTO ไม่สำเร็จ: " + r.Detail, cmd);
    }

    async Task<TickReport?> MaybeCheckMapAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.AutoPickMap || State.Goal != FarmGoal.Main || State.Pending != null || o.Level is not { } lv || State.TestQueue != null) return null;
        // Only in the safe camp: with the map panel open the game's AUTO stops drinking potions.
        if (!(IsCamp(o.MapName) && !o.AutoOn)) return null;
        bool due = State.LastMapCheckUtc is not { } last || State.LastMapCheckLevel != lv
                   || now - last >= TimeSpan.FromMinutes(_s.MapCheckMinutes);
        if (!due) return null;
        State.LastMapCheckUtc = now;
        State.LastMapCheckLevel = lv;
        var before = MainTarget;
        var advice = await _game.ReadMapAdviceAsync(before, ct);
        if (advice?.Catalog is { Count: > 0 } cat) LatestCatalog = cat;
        if (advice == null)
        {
            _log.Problem("map-advice", "อ่าน EXP% จากแผนที่ไม่ได้");
            return Report(o, "อ่านข้อมูลแมปจากแผนที่ไม่ได้ · ฟาร์มแมปเดิมต่อ", null);
        }
        foreach (var k in State.RejectedMaps.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
            State.RejectedMaps.Remove(k);
        _lastAdvice = advice;
        var pick = MapChooser.Choose(advice, before.Name, _s.MapMinExpPercent, _s.MapTargetExpPercent, State.RejectedMaps.Keys, ChooseCtx(lv));
        _log.Write("map_check", new
        {
            lv, map = before.Name, exp = advice.TargetExpPercent,
            cands = advice.Candidates.Select(c => $"{c.Name} {c.ExpPercent}%{(c.Usable ? "" : " (" + c.Note + ")")}").ToArray(),
            pick = pick?.Name,
        });
        if (pick == null)
        {
            if (State.AutoMain?.Name == before.Name) State.AutoMainExp = advice.TargetExpPercent;
            return Report(o, $"เช็กแมป: {before.Name} EXP {advice.TargetExpPercent?.ToString() ?? "?"}% · ฟาร์มต่อ", null);
        }
        State.AutoMain = new MapRef { Region = pick.Region, Name = pick.Name };
        State.AutoMainExp = pick.ExpPercent;
        State.AutoMainLvMin = pick.LvMin;
        _log.Write("map_pick", new { from = before.Name, from_exp = advice.TargetExpPercent, to = pick.Name, to_exp = pick.ExpPercent, lv, why = pick.Note });
        EndFarm($"เปลี่ยนแมปเป็น {pick.Name}");
        return Report(o, $"{before.Name} ให้ EXP {advice.TargetExpPercent?.ToString() ?? "?"}% · ย้ายไป {pick.Name} (EXP {pick.ExpPercent}%)", null);
    }

    MapAdvice? _lastAdvice;

    /// <summary>
    /// สู้กลับระหว่างทาง = ทางไปแมปนี้อันตราย: ทดสอบ EXP → ข้ามแมปนี้ทันที · ฟาร์มปกติ → ครั้งที่ 2 ใน 30 นาที พักแมปนี้แล้วเลือกใหม่
    /// (กันวน: โดนตี → เปิด AUTO → วาร์ปแคมป์ → ไปใหม่ → โดนตีซ้ำ)
    /// </summary>
    void NoteFightBack(DateTimeOffset now)
    {
        var target = Target.Name;
        if (State.FightBackTarget != target) { State.FightBackTarget = target; State.FightBacks.Clear(); }
        State.FightBacks.Add(now);
        State.FightBacks.RemoveAll(t => now - t > TimeSpan.FromMinutes(30));
        if (State.TestQueue is { } tq && State.TestIndex >= 0 && State.TestIndex < tq.Count)
        {
            var m = tq[State.TestIndex];
            AddTestResult(Res(m, null, null, null, "ทางไปอันตราย"));
            _log.Write("exp_test_map", new { map = m.Name, note = "ทางไปอันตราย" });
            NextTestMap(now);
            return;
        }
        if (State.FightBacks.Count < 2 || (!_s.AutoPickMap || State.AutoMain?.Name != target) && State.QuotaMap?.Name != target) return;
        State.RejectedMaps[target] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
        _log.Write("route_unsafe", new { map = target, fight_backs = State.FightBacks.Count });
        State.FightBacks.Clear();
        if (State.QuotaMap?.Name == target) { State.QuotaMap = null; EndFarm("ทางไปอันตราย เลือกแมปโควต้าใหม่"); return; }
        State.AutoMain = null; State.AutoMainExp = null;
        State.LastMapCheckUtc = null;
        EndFarm($"ทางไป {target} อันตราย เลือกแมปใหม่");
    }

    volatile IReadOnlyList<MapInfo>? _testRequest;
    volatile IReadOnlyList<MapInfo>? _testReplan;
    volatile bool _testCancel;
    /// <summary>คำขอที่กดไว้ (ยังไม่ได้เริ่ม) เป็นทดสอบแมปเงิน</summary>
    volatile bool _testRequestMoney;

    /// <summary>ปุ่ม "ทดสอบ EXP": เริ่มในรอบ tick ถัดไป (เรียกจาก UI ได้) · catalog = สมุดแมปทั้งหมด แอปเลือกแมปตามตั้งค่าเมนูทดสอบ</summary>
    public void RequestExpTest(IReadOnlyList<MapInfo> catalog) { _testRequestMoney = false; _testRequest = catalog; }
    /// <summary>ปุ่มในเมนูทดสอบแมปเงิน: เหมือนทดสอบ EXP แต่ใช้ตั้งค่าของเมนูเงินและจัดอันดับตามเงินสุทธิ</summary>
    public void RequestMoneyTest(IReadOnlyList<MapInfo> catalog) { _testRequestMoney = true; _testRequest = catalog; }
    /// <summary>ยกเลิกการทดสอบที่กำลังทำ (EXP หรือเงิน ทำได้ทีละอย่าง)</summary>
    public void CancelExpTest() { _testRequest = null; _testCancel = true; }
    public void CancelMoneyTest() => CancelExpTest();
    /// <summary>ติ๊กแมปหรือแก้จำนวนแมประหว่างทดสอบ: จัดแมปที่ยังไม่ถึงคิวใหม่ในรอบ tick ถัดไป (เฉพาะเมนูของการทดสอบที่กำลังทำ)</summary>
    public void ReplanExpTest(IReadOnlyList<MapInfo> catalog) { if (!State.TestMoney) _testReplan = catalog; }
    public void ReplanMoneyTest(IReadOnlyList<MapInfo> catalog) { if (State.TestMoney) _testReplan = catalog; }
    bool TestingMoney => _testRequest != null ? _testRequestMoney : State.TestMoney;
    /// <summary>กดยกเลิกแล้ว = ไม่นับว่าทดสอบอยู่ทันที (เริ่มรอบใหม่ได้เลย ไม่ต้องรอแอปทำขั้นที่ค้างจบ)</summary>
    public bool AnyTestRunning => _testRequest != null || State.TestQueue != null && !_testCancel;
    public bool ExpTestRunning => AnyTestRunning && !TestingMoney;
    public bool MoneyTestRunning => AnyTestRunning && TestingMoney;
    /// <summary>คิวของรอบที่กำลังทดสอบ · null = ไม่ได้ทดสอบ หรือเพิ่งกดเริ่มรอบใหม่และยังไม่ได้จัดคิว</summary>
    public IReadOnlyList<MapInfo>? ExpTestQueue => _testRequest == null && !_testCancel && !State.TestMoney ? State.TestQueue : null;
    public IReadOnlyList<MapInfo>? MoneyTestQueue => _testRequest == null && !_testCancel && State.TestMoney ? State.TestQueue : null;
    string TestLabel => State.TestMoney ? "ทดสอบเงิน" : "ทดสอบ EXP";
    double TestMinutes => State.TestMoney ? _s.MoneyTestMinutes : _s.ExpTestMinutes;
    /// <summary>มีการแก้รายการแมปที่ยังไม่ได้จัดคิวใหม่</summary>
    public bool ExpTestReplanPending => _testReplan != null;

    /// <summary>ทำตามที่กดยกเลิก · ทำต้นรอบทุกครั้ง และตอนกดหยุดด้วย (เคยกดยกเลิกแล้วกดหยุดก่อนแอปทันทำ เปิดใหม่รอบเดิมกลับมาทดสอบต่อ)</summary>
    void CancelTestIfAsked(DateTimeOffset now)
    {
        if (!_testCancel) return;
        if (State.TestQueue != null)
        {
            State.TestQueue = null;
            State.AutoMain = null; State.AutoMainExp = null; // กลับไปฟาร์มแมปหลักที่ตั้งไว้
            State.Attempts.Remove("travel");
            if (State.Pending?.Key == "travel") State.Pending = null; // กำลังไปแมปทดสอบ: ไม่ต้องรอให้ถึง
            if (CurrentTestReport is { } rep) { rep.Cancelled = true; rep.FinishedAt = now; rep.Results = [.. State.TestResults]; SaveCurrentTestReport(); }
            _log.Write("exp_test_cancel", new { done = State.TestResults.Count, money = State.TestMoney });
            EndFarm(State.TestMoney ? "ยกเลิกทดสอบแมปเงิน" : "ยกเลิกทดสอบแมป EXP");
            State.TestMoney = false;
        }
        _testReplan = null;
        _testCancel = false;
    }

    ExpTestReport? _expReport;
    bool _expReportLoaded;
    /// <summary>ผลทดสอบแมป EXP รอบล่าสุด (ระหว่างทดสอบก็อัปเดตทีละแมป) · เก็บใน exptest.json ไม่หายตอนขึ้นคืนใหม่</summary>
    public ExpTestReport? LastExpTest
    {
        get
        {
            if (!_expReportLoaded) { _expReportLoaded = true; _expReport ??= ExpTestStore.Load(ExpTestStore.PathNextTo(_store.Path)); }
            return _expReport;
        }
    }
    /// <summary>แอปตั้งแมปหลัก/สำรองตามผลทดสอบเมื่อไหร่ (UI เห็นแล้วบันทึกการตั้งค่า + เปลี่ยนช่องเลือกแมปให้ตรง)</summary>
    public DateTimeOffset? MapsAppliedAt { get; private set; }

    void SaveExpReport()
    {
        if (_expReport is { } r) ExpTestStore.Save(ExpTestStore.PathNextTo(_store.Path), r);
    }

    ExpTestReport? _moneyReport;
    bool _moneyReportLoaded;
    /// <summary>ผลทดสอบแมปเงินรอบล่าสุด · เก็บใน moneytest.json</summary>
    public ExpTestReport? LastMoneyTest
    {
        get
        {
            if (!_moneyReportLoaded) { _moneyReportLoaded = true; _moneyReport ??= ExpTestStore.Load(ExpTestStore.MoneyPathNextTo(_store.Path)); }
            return _moneyReport;
        }
    }

    void SaveMoneyReport()
    {
        if (_moneyReport is { } r) ExpTestStore.Save(ExpTestStore.MoneyPathNextTo(_store.Path), r);
    }

    ExpTestReport? CurrentTestReport => State.TestMoney ? LastMoneyTest : LastExpTest;
    void SaveCurrentTestReport() { if (State.TestMoney) SaveMoneyReport(); else SaveExpReport(); }

    static TestResult Res(MapInfo m, double? exp, double? red, long? gold, string? note, double? mins = null) =>
        new(m.Name, m.Region, m.LvMin, m.LvMax, exp, red, gold, note) { Id = m.Id, Dungeon = m.Dungeon, GameExpPct = m.ExpPct, Minutes = mins };

    void AddTestResult(TestResult r)
    {
        State.TestResults.Add(r);
        if (CurrentTestReport is { } rep) { rep.Results = [.. State.TestResults]; SaveCurrentTestReport(); }
    }

    /// <summary>
    /// ตั้งแมปหลัก = อันดับ 1 · แมปสำรอง = อันดับถัดไป (เฉพาะแมปที่วัดได้และไม่เปลืองยาเกิน) · ใช้ได้ทั้งตอนทดสอบเสร็จ (ติ๊กไว้) และปุ่มในแท็บผลลัพธ์
    /// คืนข้อความบอกผล · null = ไม่มีแมปที่ใช้ได้
    /// </summary>
    public string? ApplyExpTest(ExpTestReport rep) => ApplyTest(rep, false);
    /// <summary>ตั้งแมปหลัก/สำรองตามผลทดสอบแมปเงิน (อันดับเงินสุทธิ · จำนวนแมปสำรองตามเมนูเงิน)</summary>
    public string? ApplyMoneyTest(ExpTestReport rep) => ApplyTest(rep, true);

    string? ApplyTest(ExpTestReport rep, bool money)
    {
        if ((money ? MoneyTestPlan.Apply(_s, rep) : ExpTestPlan.Apply(_s, rep)) is not { } msg) return null;
        State.AutoMain = null; State.AutoMainExp = null;
        if (State.Goal == FarmGoal.Backup) EndFarm("ตั้งแมปใหม่ตามผลทดสอบ");
        if (ReferenceEquals(rep, _expReport)) SaveExpReport();
        if (ReferenceEquals(rep, _moneyReport)) SaveMoneyReport();
        MapsAppliedAt = _clock.UtcNow;
        _log.Write("exp_test_apply", new { main = rep.AppliedMain, backups = rep.AppliedBackups, money });
        return msg;
    }

    /// <summary>เพิ่งเปิดแอป/กดเริ่ม: การทดสอบที่ค้างจากรอบก่อนต้องตัดช่วงที่แอปหยุดอยู่ออก</summary>
    bool _testFresh = true;
    DateTimeOffset? _testIdleFrom;

    /// <summary>หยุดจับเวลาไว้ก่อน: เก็บช่วงที่วัดไปแล้วถึงครั้งล่าสุดที่เห็นว่าฟาร์มในแมปอยู่ ถึงแมป/กลับมาฟาร์มแล้วจับต่อ · เวลาไปให้ถึงเริ่มนับใหม่จากตอนนี้</summary>
    void HoldTestClock(string map, string why, DateTimeOffset now)
    {
        if (State.TestMeasureSinceUtc is { } s0 && State.TestLastUtc is { } la && la > s0)
        {
            State.TestBankMin += (la - s0).TotalMinutes;
            State.TestBankExp += (State.TestLastLv - State.TestStartLv) * 100 + State.TestLastExp - State.TestStartExp;
            if (State.TestStartRed is { } br0 && State.TestLastRed is { } br1) State.TestBankRed += Math.Max(0, br0 - br1);
            if (State.TestStartGold is { } bg0 && State.TestLastGold is { } bg1) State.TestBankGold += bg1 - bg0;
            if (State.TestStartWorth is { } bw0 && State.TestLastWorth is { } bw1) State.TestBankWorth += bw1 - bw0;
            if (State.TestStartLoot is { } bl0 && State.TestLastLoot is { } bl1) State.TestBankLoot += bl1 - bl0;
            _log.Write("exp_test_pause", new { map, why, measured_min = Math.Round(State.TestBankMin, 2) });
        }
        State.TestMeasureSinceUtc = null;
        State.TestArriveUtc = null;
        State.TestLastUtc = null;
        State.TestLegStartUtc = now;
    }

    void NextTestMap(DateTimeOffset now)
    {
        State.TestIndex++;
        State.TestMeasureSinceUtc = null;
        State.TestArriveUtc = null;
        State.TestLegStartUtc = now;
        State.TestBankMin = 0; State.TestBankExp = 0; State.TestBankRed = 0; State.TestBankGold = 0;
        State.TestBankWorth = 0; State.TestBankLoot = 0;
        State.TestLastUtc = null;
        if (State.TestQueue is { } q && State.TestIndex < q.Count)
        {
            var m = q[State.TestIndex];
            State.AutoMain = new MapRef { Region = m.Region, Name = m.Name, Id = m.Dungeon ? m.Id : null };
            State.AutoMainLvMin = m.LvMin;
            EndFarm($"{TestLabel} แมปถัดไป: {m.Name}");
        }
    }

    /// <summary>
    /// ทดสอบ EXP: ไปฟาร์มทีละแมป (บอทพาไป + ตั้ง AUTO ตีทุกตัว) แมปละ ExpTestMinutes วัด EXP/ยา/เงินต่อนาทีจริง
    /// ครบแล้วเลือกแมปที่ EXP/นาทีสูงสุดที่ไม่เปลืองยาเกินเกณฑ์ · ไปไม่ถึงใน 8 นาที = ข้าม
    /// </summary>
    async Task<TickReport?> MaybeRunExpTestAsync(Observation o, DateTimeOffset now)
    {
        await Task.CompletedTask;
        MaybeAutoExpTest(o);
        if (_testRequest is { } cat && o.Level is { } lv0)
        {
            bool money = _testRequestMoney;
            _testReplan = null;
            if (_testOther && State.MapBook is { Count: > 0 } own) cat = [.. own.Where(m => m.Blocked == null)];
            _testOther = false;
            if (!money && _s.ExpTestEveryLv > 0) State.ExpTestAutoBaseLv = lv0; // ทดสอบแล้ว (กดเองหรืออัตโนมัติ): รอบหน้านับจากเลเวลนี้
            var q = money ? MoneyTestPlan.Pick(cat, _s, lv0, State.MapStats) : ExpTestPlan.Pick(cat, _s, lv0, State.MapStats);
            var (wlo, whi) = money ? MoneyTestPlan.LvWindow(_s, lv0) : ExpTestPlan.LvWindow(_s, lv0);
            var listed = money ? _s.MoneyTestList : _s.ExpTestList;
            var label = money ? "ทดสอบแมปเงิน" : "ทดสอบแมป EXP";
            if (q.Count == 0)
            {
                _testRequest = null;
                _log.Write("exp_test_start", new { lv = lv0, maps = Array.Empty<string>(), listed = listed.Count, money });
                return Report(o, $"{label}: ไม่มีแมปที่เข้าได้ซึ่งมอนตัวสูงสุด Lv {wlo}–{whi} (และแมปที่ติ๊กไว้เข้าไม่ได้)", null);
            }
            State.RejectedMaps.Clear();
            State.TestResults = [];
            State.TestIndex = -1;
            State.TestQueue = q;
            State.TestMoney = money;
            _testRequest = null;
            var rep = new ExpTestReport
            {
                StartedAt = now, Level = lv0, MinutesPerMap = TestMinutes, FromList = listed.Count > 0,
                LvRange = $"{wlo}–{whi}",
            };
            if (money) { _moneyReport = rep; _moneyReportLoaded = true; }
            else { _expReport = rep; _expReportLoaded = true; }
            SaveCurrentTestReport();
            _log.Write("exp_test_start", new { lv = lv0, listed = listed.Count, money, maps = q.Select(m => $"{m.Name} Lv{m.LvMin}-{m.LvMax}").ToArray() });
            NextTestMap(now);
            return Report(o, $"เริ่ม{TestLabel} {q.Count} แมป แมปละ {TestMinutes:0.#} นาที", null);
        }
        if (_testReplan is { } rcat && State.TestQueue is { } old && State.TestIndex >= 0 && (o.Level ?? _obsLevel) is { } rlv)
        {
            _testReplan = null;
            var nq = State.TestMoney ? MoneyTestPlan.Replan(old, State.TestIndex, rcat, _s, rlv, State.MapStats)
                : ExpTestPlan.Replan(old, State.TestIndex, rcat, _s, rlv, State.MapStats);
            if (!nq.Select(m => m.Name).SequenceEqual(old.Select(m => m.Name)))
            {
                State.TestQueue = nq;
                var listed = State.TestMoney ? _s.MoneyTestList : _s.ExpTestList;
                CurrentTestReport?.FromList = nq.Any(m => listed.Contains(m.Name));
                SaveCurrentTestReport();
                _log.Write("exp_test_replan", new { at = State.TestIndex, listed = _s.ExpTestList.Count, left = nq.Skip(State.TestIndex + 1).Select(m => m.Name).ToArray() });
            }
        }
        if (State.TestQueue is not { } tq) return null;
        if (State.TestIndex >= tq.Count) return FinishExpTest(o, now);
        var cur = tq[State.TestIndex];
        // แมปที่ไม่อยู่ในรายชื่อแมปฟาร์มแล้ว (เช่นดันเจี้ยนรายวันที่ตัดออกจากรายชื่อ): เอาออกจากคิว ไม่นับ ไม่เดินทางไป
        if (State.MapBook is { Count: > 0 } book && !book.Any(m => m.Name == cur.Name))
        {
            tq.RemoveAt(State.TestIndex);
            State.TestIndex--;
            _log.Write("exp_test_drop", new { map = cur.Name, reason = "ไม่อยู่ในรายชื่อแมปฟาร์ม" });
            NextTestMap(now);
            return Report(o, $"{TestLabel}: ตัด {cur.Name} ออก (ไม่ใช่แมปฟาร์ม)", null);
        }
        if (State.AutoMain?.Name != cur.Name) State.AutoMain = new MapRef { Region = cur.Region, Name = cur.Name, Id = cur.Dungeon ? cur.Id : null };

        if ((State.TestMeasureSinceUtc != null || State.TestArriveUtc != null) && (IsCamp(o.MapName) || State.Pending?.Key is "warp-camp" or "walk-camp" or "travel"))
        {
            // ออกจากแมป (กลับไปร้าน ฯลฯ): เก็บช่วงที่จับเวลาไปแล้วไว้ ถึงแมปอีกรอบจับต่อ · เวลาไปให้ถึงเริ่มนับใหม่จากตอนนี้
            // (เคยเริ่มจับเวลาใหม่ทุกรอบ + นับเวลาไปให้ถึงจากตอนเริ่มแมป: ไปร้าน 2 รอบ = "ไปไม่ถึง" ทั้งที่ฟาร์มอยู่ในแมปแล้ว)
            HoldTestClock(cur.Name, "ออกจากแมป", now);
        }
        // แอปหยุด/ปิด/พัก หรือเกมถูกย่ออยู่: ไม่รู้ว่าช่วงนั้นได้ตีมอนไหม ไม่นับทั้งเวลาและ EXP (เคยนับเวลาที่ปิดแอปเป็นเวลาวัด EXP/นาทีเลยต่ำเกินจริง)
        else if (_testFresh) HoldTestClock(cur.Name, "เพิ่งเริ่มแอป", now);
        else if (State.TestMeasureSinceUtc != null && State.TestLastUtc is { } seen && now - seen > RunState.TestGap(_s.TickSeconds)) HoldTestClock(cur.Name, "ไม่ได้ดูเกมอยู่พักหนึ่ง", now);
        _testFresh = false;
        if (State.TestMeasureSinceUtc is not { } since)
        {
            if (OnTarget(o.MapName, new MapRef { Name = cur.Name }) && o.AutoOn && !State.NeedAllMonsters && State.Pending == null
                && o.Level is { } lv && o.ExpPercent is { } xp)
            {
                // ลงแมปแล้วรอ 20 วิก่อน: ยาที่กินเติมเลือดหลังวาร์ป/เดินทางไม่นับเป็นค่ายาของแมปนี้
                if (State.TestArriveUtc is not { } arrived)
                {
                    State.TestArriveUtc = now;
                    return Report(o, $"{TestLabel} {State.TestIndex + 1}/{tq.Count}: ถึง {cur.Name} แล้ว รอ AUTO ตีสัก 20 วิก่อนเริ่มจับเวลา", null);
                }
                if (now - arrived < TimeSpan.FromSeconds(20)) return null;
                State.TestMeasureSinceUtc = now;
                State.TestStartLv = lv; State.TestStartExp = xp; State.TestStartRed = o.RedPotions; State.TestStartGold = o.Gold;
                State.TestStartWorth = MoneyTestPlan.Worth(o); State.TestStartLoot = o.LootValue;
                State.TestLastUtc = now; State.TestLastLv = lv; State.TestLastExp = xp; State.TestLastRed = o.RedPotions; State.TestLastGold = o.Gold;
                State.TestLastWorth = State.TestStartWorth; State.TestLastLoot = o.LootValue;
                return Report(o, State.TestBankMin > 0
                    ? $"{TestLabel} {State.TestIndex + 1}/{tq.Count}: กลับถึง {cur.Name} แล้ว จับเวลาต่อ ({State.TestBankMin:0.0}/{TestMinutes:0.#} นาที)"
                    : $"{TestLabel} {State.TestIndex + 1}/{tq.Count}: ถึง {cur.Name} แล้ว เริ่มจับเวลา {TestMinutes:0.#} นาที", null);
            }
            if (State.TestLegStartUtc is { } ls && now - ls > TimeSpan.FromMinutes(8))
            {
                AddTestResult(Res(cur, null, null, null, "ไปไม่ถึง"));
                _log.Write("exp_test_map", new { map = cur.Name, note = "ไปไม่ถึง" });
                NextTestMap(now);
            }
            return null;
        }
        if (OnTarget(o.MapName, new MapRef { Name = cur.Name }) && o.Level is { } lvNow && o.ExpPercent is { } xpNow)
        {
            State.TestLastUtc = now; State.TestLastLv = lvNow; State.TestLastExp = xpNow; State.TestLastRed = o.RedPotions; State.TestLastGold = o.Gold;
            State.TestLastWorth = MoneyTestPlan.Worth(o); State.TestLastLoot = o.LootValue;
        }
        var seg = (now - since).TotalMinutes;
        var mins = State.TestBankMin + seg;
        if (o.HpPercent is < 40)
        {
            // เลือดตกหนักระหว่างทดสอบ = โหดเกิน: ออกทันที (วาร์ป AUTO ยังเปิด) ไม่ยืนรอตาย
            AddTestResult(Res(cur, null, null, null, "โหดเกิน (เลือดต่ำกว่า 40%)"));
            _log.Write("exp_test_map", new { map = cur.Name, note = "โหดเกิน", hp = o.Hp });
            NextTestMap(now);
            return Report(o, $"{TestLabel}: {cur.Name} โหดเกิน ออกไปแมปถัดไป", null);
        }
        if (mins < TestMinutes || o.Level is not { } lv2 || o.ExpPercent is not { } xp2) return null;
        double exp = (State.TestBankExp + (lv2 - State.TestStartLv) * 100 + xp2 - State.TestStartExp) / mins;
        double? red = o.RedPotions is { } r && State.TestStartRed is { } r0 ? (State.TestBankRed + Math.Max(0, r0 - r)) / mins : null;
        long? gold = o.Gold is { } g && State.TestStartGold is { } g0 ? (long)((State.TestBankGold + g - g0) / mins) : null;
        long? loot = o.LootValue is { } l && State.TestStartLoot is { } l0 ? (long)((State.TestBankLoot + l - l0) / mins) : null;
        long? net = MoneyTestPlan.Worth(o) is { } wv && State.TestStartWorth is { } w0 ? (long)((State.TestBankWorth + wv - w0) / mins) : null;
        AddTestResult(Res(cur, exp, red, gold, null, mins) with { LootPerMin = loot, MoneyPerMin = net });
        _log.Write("exp_test_map", new { map = cur.Name, exp_per_min = Math.Round(exp, 3), red_per_min = red, gold_per_min = gold, loot_per_min = loot, money_per_min = net });
        NextTestMap(now);
        return Report(o, State.TestMoney
            ? $"ทดสอบเงิน: {cur.Name} ได้ " + (net is { } mm ? $"{mm * 60:#,0} เหรียญต่อชั่วโมง" : "(วัดเงินไม่ได้)") + $" · ยา {red:0.0} ขวด/นาที"
            : $"ทดสอบ EXP: {cur.Name} ได้ {exp:0.00}% ต่อนาที · ยา {red:0.0} ขวด/นาที", null);
    }

    /// <summary>ทดสอบเองทุก X เลเวล: เลเวลที่จะทดสอบรอบถัดไป · null = ปิด หรือยังไม่รู้เลเวล</summary>
    public int? ExpTestAutoNextLv => _s.ExpTestEveryLv > 0 && State.ExpTestAutoBaseLv is { } b ? b + _s.ExpTestEveryLv : null;

    /// <summary>
    /// ทดสอบเองทุก X เลเวล (ตั้งในเมนูทดสอบแมป EXP): เลเวลถึงแล้วเริ่มทดสอบเหมือนกดปุ่มเอง
    /// เพิ่งเปิดตัวเลือก = เริ่มนับจากเลเวลตอนนี้ · รอข้อมูลแมปของเลเวลใหม่ก่อน (EXP ที่นี่ % เปลี่ยนตามเลเวล) · ไม่แทรกตอนรอผลขั้นอื่นหรือล่าบอสอยู่
    /// </summary>
    void MaybeAutoExpTest(Observation o)
    {
        if (_s.ExpTestEveryLv <= 0) { State.ExpTestAutoBaseLv = null; return; }
        if (_testRequest != null || State.TestQueue != null || _testCancel || o.Level is not { } lv) return;
        if (State.ExpTestAutoBaseLv is not { } b || lv < b) { State.ExpTestAutoBaseLv = lv; return; }
        if (lv < b + _s.ExpTestEveryLv || State.Pending != null || State.BossKey != null) return;
        if (State.MapBook is not { Count: > 0 } book || State.MapBookLv != lv) return;
        var open = book.Where(m => m.Blocked == null).ToList();
        if (open.Count == 0) return;
        _log.Write("exp_test_auto", new { lv, from = b, every = _s.ExpTestEveryLv });
        _testRequest = open;
    }

    /// <summary>
    /// ทดสอบครบ: เรียงผล (EXP/นาทีมากสุด ที่ใช้ยาไม่เกินเกณฑ์) · ติ๊ก "เอาผลไปตั้งแมป" ไว้ = ตั้งแมปหลัก/สำรองให้เลย
    /// ไม่ติ๊ก = แค่โชว์ผลในแท็บผลลัพธ์ แล้วกลับไปฟาร์มแมปหลักที่ตั้งไว้
    /// </summary>
    TickReport FinishExpTest(Observation o, DateTimeOffset now)
    {
        bool money = State.TestMoney;
        var ranked = money ? MoneyTestPlan.Rank(State.TestResults, _s.MaxPotionsPerMinute) : ExpTestPlan.Rank(State.TestResults, _s.MaxPotionsPerMinute);
        var best = ranked.FirstOrDefault(x => x.Ok).R;
        var label = money ? "ทดสอบแมปเงิน" : "ทดสอบแมป EXP";
        var rep = CurrentTestReport ?? new ExpTestReport { StartedAt = now, Level = o.Level ?? 0, MinutesPerMap = TestMinutes };
        if (money) _moneyReport = rep; else _expReport = rep;
        rep.Results = [.. State.TestResults];
        rep.FinishedAt = now;
        SaveCurrentTestReport();
        State.TestQueue = null;
        State.TestMoney = false;
        State.AutoMain = null; State.AutoMainExp = null;
        State.LastMapCheckUtc = now;
        _log.Write("exp_test_done", new { best = best?.Name, money, results = State.TestResults.Select(r => money
            ? $"{r.Name}: {r.MoneyPerMin * 60:#,0}/ชม. ยา {r.RedPerMin:0.0}/นาที {r.Note}" : $"{r.Name}: {r.ExpPerMin:0.00}%/นาที ยา {r.RedPerMin:0.0}/นาที {r.Note}").ToArray() });
        if (best == null)
        {
            EndFarm($"{label} จบ");
            return Report(o, $"{label} จบ: ไม่มีแมปที่" + (money ? "ได้เงิน" : "วัดได้") + "และไม่เปลืองยาเกิน · กลับไปฟาร์มแมปหลัก", null);
        }
        var applied = (money ? _s.MoneyTestApply : _s.ExpTestApply) ? ApplyTest(rep, money) : null;
        EndFarm($"{label} จบ ดีสุด {best.Name}");
        return Report(o, $"{label} จบ: ดีสุด {best.Name} (" + (money ? $"{best.MoneyPerMin * 60:#,0} เหรียญ/ชม." : $"{best.ExpPerMin * 60:0.0}%/ชม.") + $" · ยา {best.RedPerMin:0.0} ขวด/นาที)"
            + (applied != null ? $" · {applied}" : $" · ดูผลในเมนู{label}"), null);
    }

    ChooseContext ChooseCtx(int lv)
    {
        if (State.EasierSetAtLevel is { } el && lv > el) { State.EasierThanLv = null; State.EasierSetAtLevel = null; }
        return new ChooseContext(lv, State.EasierThanLv, _s.EasierMapMaxLevelBelow, State.MapStats, LatestCatalog,
            ExcludeElements: _s.ExcludeMobElementsOn && _s.ExcludeMobElements.Count > 0 ? _s.ExcludeMobElements : null);
    }

    Observation? _prevFarm;
    DateTimeOffset _prevFarmT;

    /// <summary>สะสมผลจริงของแมปที่กำลังฟาร์ม: EXP (ข้ามเลเวลได้), ยาแดงที่ลด, เงินที่เปลี่ยน</summary>
    void AccumulateMapStats(Observation o, DateTimeOffset now)
    {
        bool farming = o.Screen == GameScreen.InGame && o.AutoOn && !o.IsDead && o.MapName is { } m && !IsCamp(m)
                       && o.Level is not null && o.ExpPercent is not null;
        var prev = _prevFarm; var pt = _prevFarmT;
        _prevFarm = farming ? o : null; _prevFarmT = now;
        if (!farming || prev == null || prev.MapName != o.MapName) return;
        var dt = (now - pt).TotalMinutes;
        if (dt <= 0 || dt > 2) return;
        if (!State.MapStats.TryGetValue(o.MapName!, out var st) || st.Level < o.Level!.Value - 3)
            State.MapStats[o.MapName!] = st = new MapStat { Level = o.Level!.Value };
        double dexp = (o.Level!.Value - prev.Level!.Value) * 100 + o.ExpPercent!.Value - prev.ExpPercent!.Value;
        st.Minutes += dt;
        if (dexp > 0) st.Exp += dexp;
        if (o.RedPotions is { } r && prev.RedPotions is { } pr && r < pr) st.Red += pr - r;
        if (o.Gold is { } g && prev.Gold is { } pg) st.Gold += g - pg;
        st.Level = Math.Max(st.Level, o.Level.Value);
    }

    /// <summary>
    /// ฟาร์มแมปนี้ครบ MapTrialMinutes แล้ว: เทียบ EXP/ชม. ที่ได้จริงกับแมปอื่น · มีแมปน่าลอง/ดีกว่า → ตั้งเป้าใหม่ (ออกด้วยวาร์ป AUTO ยังเปิด)
    /// </summary>
    void MaybeTrialSwitch(Observation o, DateTimeOffset now)
    {
        if (!_s.AutoPickMap || State.Avoid != null || State.Goal != FarmGoal.Main || !o.AutoOn || o.MapName is not { } map || map != Target.Name
            || State.Pending != null || _lastAdvice == null || o.Level is not { } lv || State.CostSinceUtc is not { } since) return;
        if (now - since < TimeSpan.FromMinutes(_s.MapTrialMinutes)) return;
        if (State.LastTrialCheckUtc is { } lt && now - lt < TimeSpan.FromMinutes(_s.MapTrialMinutes)) return;
        State.LastTrialCheckUtc = now;
        var pick = MapChooser.Choose(_lastAdvice, map, _s.MapMinExpPercent, _s.MapTargetExpPercent, State.RejectedMaps.Keys, ChooseCtx(lv));
        _log.Write("map_trial", new { map, exp_per_h = MapChooser.Rate(ChooseCtx(lv), map), pick = pick?.Name, why = pick?.Note });
        if (pick == null) return;
        State.AutoMain = new MapRef { Region = pick.Region, Name = pick.Name };
        State.AutoMainExp = pick.ExpPercent;
        State.AutoMainLvMin = pick.LvMin;
        _log.Write("map_pick", new { from = map, to = pick.Name, lv, why = pick.Note });
        EndFarm($"{pick.Note}: {pick.Name}");
    }

    /// <summary>
    /// ฟาร์มอยู่แล้วใช้ยาแดงเกิน MaxPotionsPerMinute (วัด 10 นาทีขึ้นไป) = มอนเก่งเกินอุปกรณ์ เปลืองเงิน:
    /// พักแมปนี้ ให้รอบเช็กแมปถัดไป (ที่แคมป์) เลือกแมปมอนเวลต่ำลง · ออกจากแมปด้วยวาร์ป AUTO ยังเปิด
    /// </summary>
    void CheckPotionCost(Observation o, DateTimeOffset now)
    {
        if (!_s.AutoPickMap || State.Avoid != null || _s.MaxPotionsPerMinute <= 0 || State.Goal != FarmGoal.Main || !o.AutoOn || o.MapName is not { } map
            || map != Target.Name || IsCamp(map) || State.Pending != null)
        {
            // เดินเข้าโซนย่อย (เช่น เต็นท์ในแมป) ชั่วคราวไม่นับว่าออกจากแมป: ล้างเมื่อ AUTO ปิดหรือเป้าหมายเปลี่ยนเท่านั้น
            if (!o.AutoOn || State.CostMap != Target.Name) { State.CostMap = null; State.CostSinceUtc = null; }
            return;
        }
        if (State.CostMap != map) { State.CostMap = map; State.CostSinceUtc = now; return; }
        if (Economy.UsedPerMinuteSince(State.CostSinceUtc!.Value, false, 10) is not { } perMin || perMin < _s.MaxPotionsPerMinute) return;
        int? lvMin = State.AutoMain?.Name == map ? State.AutoMainLvMin : null;
        lvMin ??= LatestCatalog?.FirstOrDefault(c => c.Name == map)?.LvMin;
        State.RejectedMaps[map] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
        int cap = lvMin ?? o.Level ?? 0;
        State.EasierThanLv = State.EasierThanLv is { } old ? Math.Min(old, cap) : cap;
        State.EasierSetAtLevel = o.Level;
        _log.Write("too_costly", new { map, potions_per_min = Math.Round(perMin, 2), limit = _s.MaxPotionsPerMinute, easier_than_lv = State.EasierThanLv });
        State.CostMap = null; State.CostSinceUtc = null;
        State.AutoMain = null; State.AutoMainExp = null;
        State.LastMapCheckUtc = null;
        EndFarm($"เปลืองยา {perMin:0.0} ขวด/นาที หาแมปง่ายลง");
    }

    DateTimeOffset? _wikiTriedAt;
    bool _wikiLoaded, _wikiRefresh;

    /// <summary>
    /// ค่าพลังบอสจากวิกิของเกม (ขอไฟล์จากเว็บเกม): ครั้งเดียวแล้วเก็บไว้ใน bosswiki.json ไม่ขอซ้ำ (เจ้าของ: อย่ายิงดึงข้อมูลบ่อย)
    /// ขอใหม่เฉพาะตอนกดอ่านข้อมูลเกมใหม่ · ยังไม่เคยได้ = ลองไม่เกินทุก 6 ชม. · ไม่ทำให้รอบตรวจล้ม
    /// </summary>
    async Task MaybeReadBossWikiAsync(DateTimeOffset now, CancellationToken ct)
    {
        var path = BossWikiStore.PathNextTo(_store.Path);
        if (!_wikiLoaded)
        {
            _wikiLoaded = true;
            if (BossWikiStore.Load(path) is { Bosses.Count: > 0 } kept && State.BossWiki is not { Count: > 0 })
            {
                State.BossWiki = kept.Bosses.GroupBy(b => b.BossId).ToDictionary(g => g.Key, g => g.First());
                State.WikiAt = kept.WikiAt;
                State.BossWikiUtc = kept.At;
            }
        }
        if (!_wikiRefresh && State.BossWiki is { Count: > 0 }) return;
        if (!_wikiRefresh && _wikiTriedAt is { } tried && now - tried < TimeSpan.FromHours(6)) return;
        _wikiRefresh = false;
        _wikiTriedAt = now;
        (DateTimeOffset? At, IReadOnlyList<BossWiki> Bosses)? w;
        try { w = await _game.ReadBossWikiAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { w = null; _log.Write("boss_wiki", new { ok = false, why = ex.GetType().Name }); }
        if (w is not { Bosses.Count: > 0 } got) return;
        State.BossWiki = got.Bosses.GroupBy(b => b.BossId).ToDictionary(g => g.Key, g => g.First());
        State.WikiAt = got.At;
        State.BossWikiUtc = now;
        BossWikiStore.Save(path, new BossWikiBook { At = now, WikiAt = got.At, Bosses = [.. got.Bosses] });
        _log.Write("boss_wiki", new { ok = true, bosses = got.Bosses.Count, at = got.At });
    }

    DateTimeOffset? _bookTriedAt;
    bool _bookRefresh;
    /// <summary>ปุ่มในแอป: อ่านข้อมูลแมป/มอน/วิกิบอสใหม่รอบถัดไป (ปกติอ่านครั้งเดียวแล้วเก็บไว้)</summary>
    public void RequestMapBookRefresh() { _bookRefresh = true; _monRefresh = true; _wikiRefresh = true; }

    /// <summary>แมปสำรองที่ลองแล้วใช้ไม่ได้รอบนี้ → เหตุผล (รวมบอกตอนกลับแมปหลัก)</summary>
    readonly Dictionary<string, string> _backupRejects = [];
    /// <summary>แมปที่วาร์ปตรงจากแมปฟาร์มไม่ได้ (ไม่มีปุ่มวาร์ป): ย้ายไปแมปนี้ต้องกลับแคมป์ก่อน</summary>
    readonly HashSet<string> _noFieldWarp = [];

    /// <summary>มอนและของดรอปทุกแมป (ช่องค้นหาแมปจากชื่อมอน/ไอเทม) · อ่านจากข้อมูลที่เกมโหลดไว้ในหน้าเกมครั้งเดียว เก็บใน monbook.json · อ่านใหม่เฉพาะตอนกดอ่านข้อมูลเกมใหม่</summary>
    public MonBook? MonBook { get; private set; }
    bool _monLoaded, _monRefresh;
    DateTimeOffset? _monTriedAt;

    async Task MaybeReadMonBookAsync(DateTimeOffset now, CancellationToken ct)
    {
        var path = MonBookStore.PathNextTo(_store.Path);
        if (!_monLoaded) { _monLoaded = true; MonBook = MonBookStore.Load(path); }
        if (!_monRefresh && MonBook is { Mons.Count: > 0 }) return;
        if (!_monRefresh && _monTriedAt is { } t && now - t < TimeSpan.FromMinutes(10)) return;
        _monRefresh = false;
        _monTriedAt = now;
        IReadOnlyList<MonEntry>? list;
        try { list = await _game.ReadMonBookAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { list = null; _log.Write("mon_book", new { ok = false, why = ex.GetType().Name }); }
        if (list is not { Count: > 0 }) return;
        MonBook = new MonBook { At = now, Mons = [.. list] };
        MonBookStore.Save(path, MonBook);
        _log.Write("mon_book", new { ok = true, mons = list.Count, drops = list.Sum(m => m.Drops.Count) });
    }

    /// <summary>
    /// ข้อมูลแมปทั้งหมดจากข้อมูลที่เกมโหลดไว้ในหน้าเกม (ไม่ขอจากเซิร์ฟเวอร์): ยังไม่มี / เลเวลขึ้น (EXP ที่นี่ % เปลี่ยนตามเลเวล) / กดอ่านใหม่
    /// อ่านไม่ได้ไม่ทำให้รอบตรวจล้ม
    /// </summary>
    /// <summary>2 = ไม่มีดันเจี้ยนรายวันในรายชื่อแมป · 3 = มีอันดับ "แมพที่เหมาะกับเรา" ของเกม</summary>
    public const int MapBookVersion = 6;

    async Task MaybeReadMapBookAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        bool lvChanged = o.Level is { } lv && State.MapBookLv != lv;
        if (!_bookRefresh && !lvChanged && State.MapBook is { Count: > 0 } && State.MapBookVer == MapBookVersion) return;
        if (!_bookRefresh && _bookTriedAt is { } tried && now - tried < TimeSpan.FromSeconds(60)) return;
        _bookRefresh = false;
        _bookTriedAt = now;
        IReadOnlyList<MapInfo>? book;
        try { book = await _game.ReadMapBookAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { book = null; _log.Write("map_book", new { ok = false, why = ex.GetType().Name }); }
        if (book is not { Count: > 0 }) return;
        State.MapBook = [.. book];
        State.MapBookUtc = now;
        State.MapBookLv = o.Level;
        State.MapBookVer = MapBookVersion;
        _log.Write("map_book", new { ok = true, maps = book.Count, dungeons = book.Count(m => m.Dungeon), blocked = book.Count(m => m.Blocked != null), lv = o.Level });
    }

    /// <summary>ผลอ่านตารางบอสครั้งล่าสุด (โชว์ในแท็บล่าบอส) · null = อ่านได้</summary>
    public string? BossReadError { get; private set; }
    DateTimeOffset? _bossTriedAt;

    async Task MaybeReadBossesAsync(DateTimeOffset now, CancellationToken ct)
    {
        // ล่าบอสอยู่: อ่านทุกนาที (เท่าที่เกมถามเอง) · ไม่ได้ล่า: ทุก 10 นาที ไว้โชว์ในแอปให้เลือก · อ่านไม่ได้: ลองใหม่ทุกนาที
        var every = _s.BossHuntOn && _s.BossPicks.Count > 0 && _s.BossHoursAllow(ToLocal(now).TimeOfDay) || AvoidOn || SeasonWantsBoss || BossReadError != null ? TimeSpan.FromSeconds(60) : TimeSpan.FromMinutes(10);
        var last = _bossTriedAt ?? State.BossListUtc;
        if (!_bossRefresh && last is { } t && now - t < every) return;
        _bossRefresh = false;
        _bossTriedAt = now;
        IReadOnlyList<BossInfo>? list;
        try { list = await _game.ReadBossesAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { list = null; BossReadError = ex.GetType().Name; }
        // อ่านตารางไม่ได้ต้องไม่ทำให้รอบตรวจเกมทั้งรอบล้ม (ยา/AUTO ต้องทำต่อ)
        if (list is { Count: > 0 })
        {
            State.BossList = [.. list];
            State.BossListUtc = now;
            BossReadError = null;
        }
        else
        {
            BossReadError ??= "เกมไม่ตอบตารางบอส";
            _log.Write("boss_table", new { ok = false, why = BossReadError });
        }
    }

    /// <summary>บอสตัวแรกตามลำดับที่ผู้ใช้เลือก ที่เกิดอยู่และไม่ได้ข้าม · ไม่มี = กลับไปฟาร์มแมปหลัก/สำรองตามปกติ</summary>
    void UpdateBoss(DateTimeOffset now)
    {
        foreach (var k in State.BossSkip.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) State.BossSkip.Remove(k);
        // เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว (ตารางบอสยังขึ้นว่าเกิดอยู่ เพราะแชนแนลอื่นยังแข่ง): ข้ามถึงจบรอบ ไม่ไปหา
        // (ลูกตี้ล่าบอสปาร์ตี้: เชื่อหัวตี้ เพราะตัวเองอาจยังอยู่คนละ CH)
        if (!PartyBossFollower && State.BossList is { } bl)
            foreach (var d in bl.Where(x => x.DownHere && x.LiveAt(now) && !State.BossSkip.ContainsKey(x.Key)))
            {
                var until = d.End ?? now + TimeSpan.FromMinutes(30);
                State.BossSkip[d.Key] = until;
                _log.Write("boss_hunt", new { action = "skip", key = d.Key, name = d.Name, reason = "เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว", until });
            }
        BossInfo? want = null;
        bool inHours = _s.BossHoursAllow(ToLocal(now).TimeOfDay);
        if (PartyBossFollower) want = CalledBoss(now);
        else if (_s.BossHuntOn && inHours && State.BossList is { } list && State.TestQueue == null)
            foreach (var p in _s.BossPicks.ToArray())
            {
                var b = list.FirstOrDefault(x => x.Key == p.Key);
                if (b == null || !b.LiveAt(now) || State.BossSkip.ContainsKey(b.Key)) continue;
                want = b;
                break;
            }
        // Auto Season ข้อล้มบอส: ไม่มีบอสที่ผู้ใช้เลือกเกิดอยู่ = บอสเลเวลต่ำสุดที่เกิดอยู่
        bool fromSeason = false;
        if (want == null && !PartyBossFollower && SeasonBossNow(now) is { } sb) { want = sb; fromSeason = true; }
        // ไปล่า/กำลังตีตัวนี้อยู่ แล้วตัวที่ลำดับมาก่อนเกิด (หรือผู้ใช้สลับลำดับ): ทำตัวนี้ให้จบก่อน (ล้ม/หาย/ข้าม/หมดรอบเกิด) ค่อยไปตัวนั้น
        if (want != null && !PartyBossFollower && State.BossKey is { } cur && want.Key != cur && !State.BossSkip.ContainsKey(cur)
            && State.BossList?.FirstOrDefault(x => x.Key == cur) is { } cb && cb.LiveAt(now) && cb.Start == State.BossRound)
        {
            if (cur == State.SeasonBossKey ? SeasonWantsBoss && SeasonBossCandidates().Any(x => x.Key == cur)
                : _s.BossHuntOn && inHours && State.TestQueue == null && _s.BossPicks.Any(p => p.Key == cur))
            { want = cb; fromSeason = cur == State.SeasonBossKey; }
        }
        if (BossWaitsPotions(want, now) || !PartyBossFollower && BossRestHolds(want, now)) { want = null; fromSeason = false; }
        if (want?.Key != State.BossKey || want != null && want.Start != State.BossRound)
        {
            if (State.BossKey is { } old && want?.Key != old)
            {
                _log.Write("boss_hunt", new { action = "end", key = old, reason = State.BossSkip.ContainsKey(old) ? "ข้ามแล้ว" : PartyBossFollower ? "หัวตี้เลิกเรียกแล้ว" : BossResting(now) ? "พักตีบอส" : old == State.SeasonBossKey ? "จบรอบ Auto Season" : !_s.BossHuntOn ? "ปิดล่าบอส" : !inHours && old != State.SeasonBossKey ? "นอกช่วงเวลาล่าบอส" : want != null ? "บอสตัวที่มาก่อนเกิด" : "หมดรอบเกิด / ไม่มีบอสที่เลือกเกิดอยู่" });
                // หมดรอบเกิดทั้งที่เห็นบอสยังไม่ล้ม (ข้อเดิม ความคืบหน้าเท่าเดิม) = ตีไม่ลง 1 ครั้ง
                if (old == State.SeasonBossKey && !State.BossSkip.ContainsKey(old) && State.BossEverSeen
                    && State.Season?.Current is { Kind: "boss" } sc && State.SeasonBossHave == new SeasonMark(sc.No, sc.Have)
                    && State.BossList?.FirstOrDefault(x => x.Key == old) is { } ob)
                    SeasonBossTry(ob, "หมดรอบเกิดแล้วบอสยังไม่ล้ม");
                if (old == State.SeasonBossKey) _seasonRefresh = true;
            }
            if (want != null)
            {
                _log.Write("boss_hunt", new { action = "start", key = want.Key, name = want.Name, lv = want.Lv, map = want.MapName, until = want.End, season = fromSeason });
                if (fromSeason && State.Season?.Current is { } cs) State.SeasonBossHave = new SeasonMark(cs.No, cs.Have);
                if (!State.BossDeathRound.TryGetValue(want.Key, out var counted) || counted != want.Start)
                {
                    State.BossDeathRound[want.Key] = want.Start;
                    State.BossQuickDeaths[want.Key] = 0;
                    State.BossDeaths[want.Key] = 0;
                }
                State.OffTargetSinceUtc = null;
            }
            State.BossKey = want?.Key;
            State.BossRound = want?.Start;
            State.BossArriveUtc = null;
            State.BossSeenUtc = null;
            State.BossEverSeen = false;
            State.BossLastHp = null;
            _bossLook = null;
            State.BossLookSinceUtc = null;
            State.BossSpotUtc = null;
            State.BossAreaIndex = 0;
        }
        State.SeasonBossKey = fromSeason ? want?.Key : null;
        _boss = want;
    }

    /// <summary>ยาแดงยังไม่ถึงขั้นต่ำและเพิ่งไปร้านมาแล้ว (เงินไม่พอ): ยังไม่ออกไปตีบอส ฟาร์มหาเงินก่อน</summary>
    bool BossWaitsPotions(BossInfo? want, DateTimeOffset now) =>
        want != null && State.BossArriveUtc == null && !State.ShopAfterCheck && _lastAlive is { } o && RedShort(o) && !OnTarget(o.MapName, BossMap(want))
        && State.LastShopUtc is { } shop && now - shop < TimeSpan.FromMinutes(_s.ShopRetryMinutes);

    public bool BossResting(DateTimeOffset now) => _s.BossRestOn && State.BossRestUntilUtc is { } until && now < until;

    /// <summary>
    /// รอบตี/พักบอส: true = ตอนนี้ไม่ไปตีบอส · นับต่อเนื่องจากบอสตัวแรก ช่วงว่างที่สั้นกว่าเวลาพักยังนับรวม
    /// ครบชั่วโมงที่ตั้งแล้วตีตัวที่ค้างอยู่ให้จบก่อน แล้วจึงเริ่มพัก
    /// </summary>
    bool BossRestHolds(BossInfo? want, DateTimeOffset now)
    {
        if (!_s.BossRestOn)
        {
            State.BossStreakStartUtc = State.BossStreakLastUtc = State.BossRestUntilUtc = null;
            return false;
        }
        if (State.BossRestUntilUtc is { } until)
        {
            if (now < until) return true;
            State.BossRestUntilUtc = null;
            _log.Write("boss_rest", new { action = "end" });
        }
        var rest = TimeSpan.FromMinutes(Math.Max(1, _s.BossRestMinutes));
        if (State.BossStreakLastUtc is { } last && now - last >= rest) State.BossStreakStartUtc = State.BossStreakLastUtc = null;
        if (want == null) return false;
        var limit = TimeSpan.FromHours(Math.Max(1, _s.BossRestAfterHours));
        if (State.BossStreakStartUtc is { } start && now - start >= limit && want.Key != State.BossKey)
        {
            State.BossStreakStartUtc = State.BossStreakLastUtc = null;
            State.BossRestUntilUtc = now + rest;
            _log.Write("boss_rest", new { action = "start", hours = _s.BossRestAfterHours, minutes = _s.BossRestMinutes, until = State.BossRestUntilUtc });
            return true;
        }
        State.BossStreakStartUtc ??= now;
        State.BossStreakLastUtc = now;
        return false;
    }

    // ---------- Auto Season ----------

    int CharLv => _lastAlive?.Level ?? State.MapBookLv ?? 0;

    /// <summary>Auto Season อยู่ที่ข้อล้มบอส (เปิดแล้ว ยังไม่ครบ)</summary>
    bool SeasonWantsBoss => _s.SeasonOn && State.Season?.Current is { Kind: "boss", Open: true } && State.TestQueue == null;

    /// <summary>บอสที่ Auto Season เลือกได้: เลเวลไม่เกินเรา + SeasonBossLvAbove · ไม่ใช่ตัวที่ตีไม่ไหว (เลเวลขึ้นแล้วลองใหม่) · เลเวลต่ำก่อน</summary>
    IEnumerable<BossInfo> SeasonBossCandidates()
    {
        int lv = CharLv;
        return (State.BossList ?? [])
            .Where(b => (lv == 0 || b.Lv <= lv + _s.SeasonBossLvAbove) && !(State.SeasonBossGaveUp.TryGetValue(b.Key, out var glv) && glv >= lv))
            .OrderBy(b => b.Lv).ThenBy(b => b.Name, StringComparer.Ordinal);
    }

    /// <summary>บอสเลเวลต่ำสุดที่เกิดอยู่ตอนนี้ (ไม่ได้ข้ามรอบนี้)</summary>
    BossInfo? SeasonBossNow(DateTimeOffset now) =>
        SeasonWantsBoss ? SeasonBossCandidates().FirstOrDefault(b => b.LiveAt(now) && !State.BossSkip.ContainsKey(b.Key)) : null;

    /// <summary>ไม่มีตัวไหนเกิดอยู่: ตัวที่ใกล้เกิดที่สุด (ไว้บอกบนแดชบอร์ด ระหว่างรอฟาร์มปกติ)</summary>
    (BossInfo Boss, DateTimeOffset At)? SeasonBossNext(DateTimeOffset now) =>
        SeasonBossCandidates()
            .Select(b => (Boss: b, At: b.Start is { } s && s > now ? s : b.Next is { } nx && nx > now ? nx : DateTimeOffset.MaxValue))
            .Where(x => x.At != DateTimeOffset.MaxValue)
            .OrderBy(x => x.At).ThenBy(x => x.Boss.Lv)
            .Select(x => ((BossInfo, DateTimeOffset)?)x).FirstOrDefault();

    /// <summary>ตีบอสตัวนี้ไม่ลง 1 ครั้ง (ตาย / หมดรอบเกิด) · ครบ SeasonBossTries แล้วเลือดบอสยังเกิน SeasonBossGiveUpHp% = ข้ามตัวนี้ไปตัวอื่น</summary>
    void SeasonBossTry(BossInfo b, string why)
    {
        int tries = State.SeasonBossTries.GetValueOrDefault(b.Key) + 1;
        State.SeasonBossTries[b.Key] = tries;
        int hp = State.SeasonBossHp.GetValueOrDefault(b.Key, 100);
        _log.Write("season_boss", new { action = "try", key = b.Key, name = b.Name, tries, boss_hp = hp, why });
        if (tries < Math.Max(1, _s.SeasonBossTries) || hp <= _s.SeasonBossGiveUpHp) return;
        State.SeasonBossGaveUp[b.Key] = CharLv;
        State.SeasonBossTries.Remove(b.Key);
        _log.Write("season_boss", new { action = "give_up", key = b.Key, name = b.Name, tries, boss_hp = hp, lv = CharLv });
        _log.Problem("season-boss-hard", $"Auto Season: ข้ามบอส {b.Name} Lv {b.Lv} · ตีไม่ลง {tries} ครั้ง เลือดบอสยัง {hp}% · ไปตัวอื่นก่อน ลองใหม่เมื่อเลเวลขึ้น");
    }

    DateTimeOffset? _seasonTriedAt, _claimTriedAt;
    bool _seasonRefresh;
    readonly HashSet<int> _claimFailed = [];
    /// <summary>ปุ่มในแอป: อ่าน Season Pass จากเกมรอบถัดไป</summary>
    public void RequestSeasonRefresh() => _seasonRefresh = true;

    /// <summary>อ่าน Season Pass: เปิด Auto Season ทุกนาที · ปิดอยู่ทุก 15 นาที (ไว้โชว์ในแอป) · อ่านไม่ได้ไม่ทำให้รอบตรวจล้ม</summary>
    async Task MaybeReadSeasonAsync(DateTimeOffset now, CancellationToken ct)
    {
        var every = !_s.SeasonOn ? TimeSpan.FromMinutes(15) : State.LifeJob != null ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(1);
        var last = _seasonTriedAt ?? State.SeasonUtc;
        if (!_seasonRefresh && last is { } t && now - t < every) return;
        _seasonRefresh = false;
        _seasonTriedAt = now;
        SeasonInfo? s;
        try { s = await _game.ReadSeasonAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { s = null; _log.Write("season", new { ok = false, why = ex.GetType().Name }); }
        if (s is not { Steps.Count: > 0 }) return;
        var before = State.Season?.Current;
        State.Season = s;
        State.SeasonUtc = now;
        var cur = s.Current;
        if (cur?.No != before?.No)
            _log.Write("season", new { ok = true, step = cur?.No, kind = cur?.Kind, words = cur?.Words, have = cur?.Have, need = cur?.Need });
        // ข้อที่แอปยังทำไม่ได้: บอกครั้งเดียวต่อข้อ แล้วฟาร์มตามปกติ (ทำเสร็จแล้วแอปไปข้อถัดไปเอง)
        if (_s.SeasonOn && cur is { } c && !SeasonKinds.AppDoes(c.Kind) && State.SeasonHandToldNo != c.No)
        {
            State.SeasonHandToldNo = c.No;
            _log.Problem("season-hand", $"Auto Season ข้อ {c.No} \"{c.Words}\" แอปยังทำให้ไม่ได้ · {SeasonKinds.Hint(c.Kind)} · ระหว่างนี้แอปฟาร์มตามปกติ ทำเสร็จแล้วแอปไปข้อถัดไปเอง");
        }
    }

    /// <summary>มีรางวัลรอกดรับ: กดรับทีละข้อ (นาทีละครั้ง) · ข้อที่เกมไม่ให้รับ (เช่นต้องเลือกรางวัลเอง) ไม่ลองซ้ำ</summary>
    async Task<TickReport?> MaybeClaimSeasonAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.SeasonOn || !_s.SeasonClaim || State.Season?.Steps.FirstOrDefault(s => s.Claimable && !_claimFailed.Contains(s.No)) is not { } st) return null;
        if (_claimTriedAt is { } t && now - t < TimeSpan.FromMinutes(1)) return null;
        _claimTriedAt = now;
        var cmd = new ClaimSeasonCmd(st.No, st.Words);
        var r = await _game.ExecuteAsync(cmd, ct);
        if (!r.Ok) _claimFailed.Add(st.No);
        _log.Write("season_claim", new { step = st.No, reward = st.Reward, ok = r.Ok, detail = r.Detail });
        _seasonRefresh = true;
        return Report(o, $"Auto Season: รับรางวัลข้อ {st.No} ({st.Reward})" + (r.Ok ? "" : $" · {r.Detail}"), cmd);
    }

    // ---------- Auto Season: อาชีพเสริม (ตัดไม้ ขุดแร่ ตกปลา ปลูกผัก) ----------
    // ทำที่ฟาร์มหิ่งห้อย (แมปปลอดภัย ไม่มีมอน) ด้วยตัวทำงานในเกมที่กดแบบผู้เล่น (ไม่ใช้ AUTO อาชีพเสริมของเกมที่ต้องมี Premium)
    // แอปสั่งซ้ำทุกรอบตรวจ ตัวทำงานเดินไป ทำ รอเกิดใหม่เอง · ข้อเสร็จ/เปลี่ยนเป็นข้ออื่น = หยุดตัวทำงานแล้วฟาร์มตามปกติ

    public const string LifeFarmId = "homefarm";
    DateTimeOffset? _lifeWarpAt;
    long? _lastLoggedGold;
    readonly HashSet<string> _seenVaultMoves = [];
    readonly HashSet<string> _seenMailClaims = [];
    readonly Dictionary<string, DateTimeOffset> _lifeSpotSkip = [];

    bool AtLifeFarm(Observation o) => State.LifeJob != null && (o.MapId ?? _obsMapId) == (State.LifeMapId ?? LifeFarmId);

    /// <summary>อาชีพเสริมที่ข้อ Season ตอนนี้ต้องการ (null = ไม่ต้องทำ/ให้งานอื่นไปก่อน)</summary>
    string? SeasonLifeWant() =>
        _s.SeasonOn && State.Season?.Current is { Open: true } c && SeasonKinds.IsLife(c.Kind)
        && _boss == null && State.TestQueue == null && State.HaltReason == null ? c.Kind : null;

    int? LifeLvOf(string skill) => State.LifeLv.TryGetValue(skill, out var v) ? v : null;

    /// <summary>ข้อ Season ติดเลเวลอาชีพอยู่ (ยังไม่ถึง · อ่านมาไม่เกิน 10 นาที: เกินแล้วกลับไปดูข้อนั้นใหม่ เผื่อตลาดมีของขายแล้ว)</summary>
    LifeNeed? SeasonNeed(DateTimeOffset now) =>
        State.LifeNeed is { } n && (LifeLvOf(n.Skill) ?? 0) < n.Lv && State.LifeNeedUtc is { } at && now - at < TimeSpan.FromMinutes(10) ? n : null;

    /// <summary>อาชีพเสริมที่ต้องฝึกต่อ (ยังไม่ถึงเป้าที่ตั้ง) · null = ปิดอยู่/ครบแล้ว</summary>
    string? TrainNext() => !_s.LifeTrainOn ? null
        : SeasonKinds.Trainable.FirstOrDefault(k => _s.LifeTrainTarget(k) > 0 && (LifeLvOf(k) is not { } lv || lv < _s.LifeTrainTarget(k)));

    /// <summary>อาชีพเสริมที่ตั้งให้ขุด/ฟาร์มต่อเนื่อง (ยังไม่ถึงเป้า และไม่ติดคูลดาวน์ย้าย CH) · null = ปิดอยู่/ครบเป้า/รอคูลดาวน์</summary>
    string? ContinuousLifeSkill(bool ignoreCooldown = false)
    {
        if (!_s.LifeFarmOn) return null;
        var sk = SeasonKinds.Trainable.Contains(_s.LifeFarmSkill) ? _s.LifeFarmSkill : "mine";
        if (_s.LifeFarmTargetLv > 0 && LifeLvOf(sk) >= _s.LifeFarmTargetLv) return null;
        if (!ignoreCooldown && State.LifeHopCooldownUntilUtc is { } hc && _clock.UtcNow < hc) return null;
        return sk;
    }

    LifeSpot? BestLifeSpot(string skill) => State.LifeSpots?
        .Where(x => x.Skill == skill && !(_lifeSpotSkip.TryGetValue(x.MapId, out var until) && _clock.UtcNow < until))
        .OrderByDescending(x => x.Exp)
        .ThenByDescending(x => x.MaxLv)
        .ThenByDescending(x => x.Nodes)
        .FirstOrDefault();

    /// <summary>งานอาชีพเสริมที่ทำตอนนี้: ข้อ Season ก่อน (ติดเลเวล = ฝึกอาชีพนั้นให้ถึงก่อน) -> ฝึกตามเป้าที่ตั้ง -> ขุดอาชีพเสริมต่อเนื่อง</summary>
    (string Job, string Head, bool Continuous)? LifeWant(DateTimeOffset now)
    {
        if (SeasonLifeWant() is { } sw)
        {
            var c = State.Season!.Current!;
            var head = $"Auto Season ข้อ {c.No} {c.Words} ({c.Have:#,0}/{c.Need:#,0})";
            if (SeasonNeed(now) is { } n)
                return (n.Skill, $"{head} · ติดเลเวล: ฝึก{SeasonKinds.SkillName(n.Skill)} Lv {LifeLvOf(n.Skill)}/{n.Lv} ก่อน ({n.Why})", false);
            return (sw, head, false);
        }
        if (_boss != null || State.TestQueue != null || State.HaltReason != null) return null;
        if (TrainNext() is { } t)
            return (t, $"ฝึกอาชีพเสริม: {SeasonKinds.SkillName(t)} Lv {LifeLvOf(t)?.ToString() ?? "?"}/{_s.LifeTrainTarget(t)}", false);
        if (ContinuousLifeSkill() is { } cf)
        {
            var goal = _s.LifeFarmTargetLv > 0 ? $"/{_s.LifeFarmTargetLv}" : "";
            return (cf, $"ขุดอาชีพเสริม: {SeasonKinds.SkillName(cf)} Lv {LifeLvOf(cf)?.ToString() ?? "?"}{goal}", true);
        }
        return null;
    }

    async Task<TickReport?> MaybeSeasonLifeAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (LifeWant(now) is not { } life)
        {
            if (State.LifeJob == null) return null;
            var was = State.LifeJob;
            var why = State.Season?.Current is { } nc && SeasonKinds.IsLife(nc.Kind) && nc.Kind != was ? $"ข้อ Season เปลี่ยนเป็น \"{nc.Words}\""
                : _s.LifeFarmOn && _s.LifeFarmTargetLv > 0 && LifeLvOf(was) >= _s.LifeFarmTargetLv ? $"ขุดอาชีพเสริมครบเป้า Lv {_s.LifeFarmTargetLv} แล้ว"
                : State.LifeHopCooldownUntilUtc is { } hc && now < hc ? "จุดฟาร์มหมดและติดคูลดาวน์ย้าย CH"
                : _s.LifeTrainOn && TrainNext() == null && SeasonKinds.Trainable.Contains(was) ? "ฝึกอาชีพเสริมครบเป้าแล้ว"
                : State.Season?.Current is { } sc && sc.Kind != was ? $"ข้อ Season เปลี่ยนเป็น \"{sc.Words}\"" : "ไม่ต้องทำแล้ว";
            await StopLifeAsync(why, ct);
            return Report(o, $"อาชีพเสริม: เลิก{SeasonKinds.SkillName(was)} ({why}) · กลับไปฟาร์มตามปกติ", new LifeStopCmd());
        }
        // สั่งขายของในลิสต์ระหว่างทำอาชีพเสริม: พักอาชีพเสริมไปขายก่อน แล้วค่อยกลับมาทำต่อ
        if (State.LifeJob != null && SellList.When == SellWhen.Now && SellPicksStep(o, now) != null) { await StopLifeAsync("ไปขายของในลิสต์", ct); return null; }
        if (State.LifeJob != null && _storeCheck) { await StopLifeAsync("ไปตรวจของในคลัง", ct); return null; }
        if (State.LifeJob != null && _marketNow && MarketStep(o, now) != null) { await StopLifeAsync("ไปวางขายในตลาดกลาง", ct); return null; }
        if (State.LifeJob != null && !_s.UsePremiumShop && _s.ShopWeightPercent > 0 && o.Weight is { } wt && o.WeightMax is > 0
            && 100.0 * wt / o.WeightMax.Value >= _s.ShopWeightPercent
            && (State.LastShopUtc is not { } lsw || now - lsw >= TimeSpan.FromMinutes(_s.ShopRetryMinutes)))
        { await StopLifeAsync("กระเป๋าหนัก ไปฝาก/ขายของที่แคมป์", ct); return null; }
        var (want, head, isContinuous) = life;
        var step = State.Season?.Current?.No;
        // ยังไม่เริ่ม: ซื้อยา/ขายของที่ถึงรอบไปก่อน (ไม่ให้ค้างตอนกลับไปฟาร์ม)
        if (State.LifeJob == null && (_storeCheck || SellPicksStep(o, now) != null || MarketStep(o, now) != null)) return null;
        if (State.LifeJob == null && ShopReason(o) != null
            && (State.LastShopUtc is not { } ls || now - ls >= TimeSpan.FromMinutes(_s.ShopRetryMinutes))) return null;

        // ขุดอาชีพเสริมต่อเนื่อง: ดึงข้อมูลจุดฟาร์มทุกแมปแล้วเลือกแมปที่ได้ EXP สูงสุดก่อน
        LifeSpot? spot = null;
        if (isContinuous)
        {
            if (State.LifeSpots == null || State.LifeSpotsUtc is not { } su || now - su > TimeSpan.FromMinutes(10))
            {
                if (await _game.ReadLifeSpotsAsync(ct) is { } spots)
                {
                    State.LifeSpots = [.. spots];
                    State.LifeSpotsUtc = now;
                    _log.Write("life_spots", new { count = spots.Count, skill = want, top = spots.FirstOrDefault(x => x.Skill == want)?.MapName });
                }
            }
            spot = BestLifeSpot(want);
        }
        var targetId = spot?.MapId ?? LifeFarmId;
        var targetName = spot?.MapName ?? "ฟาร์มหิ่งห้อย";
        State.LifeMapId = targetId;

        bool atTarget = (o.MapId ?? _obsMapId) == targetId || (targetId != LifeFarmId && o.MapName == targetName);
        if (!atTarget)
        {
            if (targetId == LifeFarmId)
            {
                if (!IsCamp(o.MapName))
                {
                    // อยู่แมปมอน: วาร์ปกลับแคมป์ก่อน (AUTO สู้อยู่จนวาร์ปลง ไม่ปิด AUTO กลางการสู้) แล้วค่อยเดินไปฟาร์มหิ่งห้อย
                    if (_lifeWarpAt is { } lw && now - lw < TimeSpan.FromSeconds(45))
                        return Report(o, $"{head} · รอวาร์ปถึงแคมป์ แล้วเดินไปฟาร์มหิ่งห้อย", null);
                    _lifeWarpAt = now;
                    if (State.FarmingMap != null) EndFarm($"อาชีพเสริม: ไป{SeasonKinds.SkillName(want)}");
                    var wc = new WarpToCampCmd(_s.CampMap);
                    var wr = await _game.ExecuteAsync(wc, ct);
                    _log.Write("season_life", new { action = "warp_camp", job = want, step, map = o.MapName, ok = wr.Ok, detail = wr.Detail });
                    return Report(o, $"{head} · วาร์ปกลับแคมป์ก่อน แล้วเดินไปฟาร์มหิ่งห้อย (AUTO สู้อยู่จนวาร์ปลง)", wc);
                }
            }
            else
            {
                if (State.LifeJob != null) await StopLifeAsync($"เดินทางไป{targetName}", ct);
                if (State.FarmingMap != null) EndFarm($"อาชีพเสริม: ไป{targetName}");
                var dest = new MapRef { Region = spot!.Region, Name = targetName, Id = targetId };
                var tc = new TravelCmd(dest, AllowWarp: true, null, null);
                var tr = await _game.ExecuteAsync(tc, ct);
                if (tr.WarpCost is > 0)
                    _log.Write("warp", new { to = targetName, from = o.MapName, cost = tr.WarpCost.Value, ok = tr.Ok, detail = tr.Detail });
                if (!tr.Ok)
                {
                    // วาร์ปไม่สำเร็จ (เช่น ดันเจี้ยนไม่มีหมุดวาร์ป): ลองเดินจากจุดนี้แทน · ไม่ได้อีก = ข้ามแมปนี้ 5 นาทีไปแมปถัดไป
                    var walkCmd = new TravelCmd(dest, AllowWarp: false, null, null);
                    var wr = await _game.ExecuteAsync(walkCmd, ct);
                    if (wr.Ok) { tc = walkCmd; tr = wr; }
                    else _lifeSpotSkip[targetId] = now + TimeSpan.FromMinutes(5);
                }
                _log.Write("season_life", new { action = "travel_spot", job = want, to = targetName, id = targetId, ok = tr.Ok, walking = tr.Walking, detail = tr.Detail });
                if (tr.Ok && string.IsNullOrEmpty(tr.LandedMap))
                    State.Pending = new PendingStep { Key = "life-travel", Title = $"ไป{targetName}", Expect = ExpectKind.MapIs, Arg = targetName, IssuedUtc = now, ExpectByUtc = now + TimeSpan.FromMinutes(tr.Walking ? 5 : 1), Attempt = 1 };
                return Report(o, $"{head} · {(tr.Ok ? $"ไป{targetName}" : $"ไป{targetName}ไม่สำเร็จ (ข้ามไปจุดอื่น)")}" + (string.IsNullOrEmpty(tr.Detail) ? "" : $" ({tr.Detail})"), tc);
            }
        }
        if (State.LifeJob != want)
        {
            if (State.FarmingMap != null) EndFarm($"อาชีพเสริม: ไป{SeasonKinds.SkillName(want)}");
            _log.Write("season_life", new { action = "start", job = want, step, mapId = targetId, mapName = targetName, have = State.Season?.Current?.Have, need = State.Season?.Current?.Need, train = SeasonLifeWant() != want, map = o.MapName });
            State.LifeJob = want;
            State.LifeSinceUtc = now;
            _seasonRefresh = true;
        }
        var cmd = new LifeWorkCmd(want, targetId);
        var r = await _game.ExecuteAsync(cmd, ct);
        var note = r.Detail ?? "";
        if (note != State.LifeNote && r.LifeState is "error" or "need-camp")
            _log.Write("season_life", new { action = "note", job = want, state = r.LifeState, detail = note });
        State.LifeNote = note;
        if (r.LifeLevels is { } lvs)
            foreach (var (k, v) in lvs)
            {
                if (State.LifeLv.TryGetValue(k, out var old) && v > old)
                {
                    _log.Write("life_lv", new { skill = k, lv = v, was = old });
                    State.LifeSpotsUtc = null;
                }
                State.LifeLv[k] = v;
            }
        // จุดฟาร์มในแมปนี้หมดแล้ว (โหมดขุดอาชีพเสริมต่อเนื่อง): ย้าย CH ถ้าติดคูลดาวน์กลับไปฟาร์มแมปหลักรอ
        if (isContinuous && r.LifeDepleted && atTarget)
        {
            await StopLifeAsync("จุดฟาร์มหมด ย้าย CH", ct);
            var hopDest = new MapRef { Region = spot?.Region ?? "", Name = targetName, Id = targetId };
            var hopCmd = new ChangeChannelCmd(hopDest, _s.CampMap, Math.Clamp(_s.HopWaitAtCampSeconds, 5, 300), ForDepleted: true);
            var hr = await _game.ExecuteAsync(hopCmd, ct);
            if (hr.Ok)
            {
                _log.Write("life_channel_hop", new { job = want, map = targetName, ok = true, detail = hr.Detail });
                return Report(o, $"{head} · จุดฟาร์มที่{targetName}หมดแล้ว: {hr.Detail}", hopCmd);
            }
            var waitSec = hr.ChannelWaitSeconds is > 0 ? hr.ChannelWaitSeconds.Value : 60;
            State.LifeHopCooldownUntilUtc = now + TimeSpan.FromSeconds(waitSec);
            _log.Write("life_hop_cooldown", new { job = want, map = targetName, waitSec, detail = hr.Detail });
            return Report(o, $"{head} · จุดฟาร์มหมดและย้าย CH ไม่ได้ ({hr.Detail}) · กลับไปฟาร์มแมปหลักรอ {waitSec} วิ", hopCmd);
        }
        // งานของข้อ Season เอง (เช่น ทำอาหาร) บอกว่าติดเลเวลอะไร: รอบหน้าไปฝึกอาชีพนั้นก่อน
        if (r.Ok && want == SeasonLifeWant())
        {
            if (r.LifeNeed != State.LifeNeed)
                _log.Write("season_life", new { action = "need", job = want, skill = r.LifeNeed?.Skill, lv = r.LifeNeed?.Lv, why = r.LifeNeed?.Why });
            State.LifeNeed = r.LifeNeed;
            State.LifeNeedUtc = now;
        }
        State.Baseline = null;
        State.LastProgressUtc = now; // (ไม่ได้ฟาร์มมอน: ไม่นับเป็นค้าง)
        return Report(o, $"{head} · {(string.IsNullOrEmpty(note) ? SeasonKinds.SkillName(want) : note)}", cmd);
    }

    async Task StopLifeAsync(string why, CancellationToken ct)
    {
        var was = State.LifeJob;
        State.LifeJob = null;
        State.LifeMapId = null;
        State.LifeSinceUtc = null;
        State.LifeNote = null;
        State.Baseline = null;
        State.LastProgressUtc = _clock.UtcNow;
        State.IdleSinceUtc = null;
        CommandResult? r = null;
        try { r = await _game.ExecuteAsync(new LifeStopCmd(), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { r = CommandResult.Fail(ex.GetType().Name); }
        _log.Write("season_life", new { action = "stop", job = was, why, ok = r?.Ok, detail = r?.Detail });
    }

    /// <summary>แอปหยุด: ปล่อยตัวทำอาชีพเสริมในเกม (ไม่ให้ทำต่อเองหลังผู้ใช้กดหยุด)</summary>
    public async Task ReleaseGameAsync(CancellationToken ct)
    {
        if (State.LifeJob == null) return;
        await StopLifeAsync("แอปหยุด", ct);
        Save();
    }

    /// <summary>บรรทัดสถานะฝึกอาชีพเสริมบนแดชบอร์ด (null = ปิดอยู่)</summary>
    public string? LifeTrainStatus()
    {
        if (!_s.LifeTrainOn) return null;
        var goals = SeasonKinds.Trainable.Where(k => _s.LifeTrainTarget(k) > 0)
            .Select(k => $"{SeasonKinds.SkillName(k)} {LifeLvOf(k)?.ToString() ?? "?"}/{_s.LifeTrainTarget(k)}" + (LifeLvOf(k) >= _s.LifeTrainTarget(k) ? " ✓" : "")).ToList();
        if (goals.Count == 0) return "ยังไม่ได้ตั้งเลเวลเป้า";
        var note = string.IsNullOrEmpty(State.LifeNote) ? "" : $" · {State.LifeNote}";
        string what = TrainNext() is not { } t ? (_s.LifeFarmOn ? "ครบเป้าทุกอย่างแล้ว · ต่อด้วยขุดอาชีพเสริม" : "ครบเป้าทุกอย่างแล้ว · ฟาร์มปกติ")
            : SeasonLifeWant() != null ? "รอ Auto Season ทำข้ออาชีพเสริมก่อน"
            : State.LifeJob == t ? $"กำลังฝึก{SeasonKinds.SkillName(t)}ที่ฟาร์มหิ่งห้อย{note}"
            : _boss != null ? $"ล่าบอส {_boss.Name} ก่อน แล้วค่อยไปฝึก"
            : $"กำลังไปฝึก{SeasonKinds.SkillName(t)}ที่ฟาร์มหิ่งห้อย";
        return string.Join(" · ", goals) + "\n" + what;
    }

    /// <summary>บรรทัดสถานะขุดอาชีพเสริมต่อเนื่องบนแดชบอร์ด (null = ปิดอยู่)</summary>
    public string? LifeFarmStatus()
    {
        if (!_s.LifeFarmOn) return null;
        var sk = SeasonKinds.Trainable.Contains(_s.LifeFarmSkill) ? _s.LifeFarmSkill : "mine";
        var lvStr = LifeLvOf(sk)?.ToString() ?? "?";
        var goalStr = _s.LifeFarmTargetLv > 0 ? $"/{_s.LifeFarmTargetLv}" : " (ต่อเนื่อง)";
        if (_s.LifeFarmTargetLv > 0 && LifeLvOf(sk) >= _s.LifeFarmTargetLv)
            return $"{SeasonKinds.SkillName(sk)} Lv {lvStr}{goalStr} ✓\nครบเป้าแล้ว · ฟาร์มปกติ";
        var spotName = BestLifeSpot(sk)?.MapName ?? "ฟาร์มหิ่งห้อย";
        var note = string.IsNullOrEmpty(State.LifeNote) ? "" : $" · {State.LifeNote}";
        string what = SeasonLifeWant() != null ? "รอ Auto Season ทำข้ออาชีพเสริมก่อน"
            : TrainNext() is { } t ? $"รอฝึก{SeasonKinds.SkillName(t)}ให้ครบเป้าก่อน"
            : State.LifeHopCooldownUntilUtc is { } hc && _clock.UtcNow < hc ? $"จุดฟาร์มหมด · รอคูลดาวน์ย้าย CH ถึง {ToLocal(hc):HH:mm:ss} (ฟาร์มแมปหลักรอ)"
            : _boss != null ? $"ล่าบอส {_boss.Name} ก่อน แล้วค่อยไปทำต่อ"
            : State.LifeJob == sk ? $"กำลัง{SeasonKinds.SkillName(sk)}ที่{spotName}{note}"
            : $"กำลังไป{SeasonKinds.SkillName(sk)}ที่{spotName}";
        return $"{SeasonKinds.SkillName(sk)} Lv {lvStr}{goalStr}\n{what}";
    }

    /// <summary>บรรทัดสถานะ Auto Season บนแดชบอร์ด (null = ปิดอยู่)</summary>
    public string? SeasonStatus()
    {
        if (!_s.SeasonOn) return null;
        var now = _clock.UtcNow;
        if (State.Season is not { } s) return "รออ่าน Season Pass จากเกม (อ่านตอนตัวละครอยู่ในเกม)";
        if (s.Current is not { } c) return $"{s.Title}: ทำครบทุกข้อแล้ว";
        var head = $"ข้อ {c.No}/{s.Steps.Count} {c.Words} ({c.Have:#,0}/{c.Need:#,0})";
        string what = c.Kind switch
        {
            "boss" when _boss is { } b && State.SeasonBossKey == b.Key => $"ไปล้ม {b.Name} Lv {b.Lv}",
            "boss" when SeasonBossNext(now) is { } nx => $"รอบอส {nx.Boss.Name} Lv {nx.Boss.Lv} เกิด {ToLocal(nx.At):HH:mm} · ระหว่างรอฟาร์มปกติ",
            "boss" => State.BossList == null ? "รออ่านตารางบอส" : $"ไม่มีบอสเลเวลไม่เกิน {CharLv + _s.SeasonBossLvAbove} ที่ยังตีไหว · ฟาร์มปกติ",
            _ when SeasonKinds.IsLife(c.Kind) && State.LifeJob == c.Kind => $"ทำ{SeasonKinds.SkillName(c.Kind)}ที่ฟาร์มหิ่งห้อย" + (string.IsNullOrEmpty(State.LifeNote) ? "" : $" · {State.LifeNote}"),
            _ when SeasonKinds.IsLife(c.Kind) && State.LifeNeed is { } n && State.LifeJob == n.Skill
                => $"ติดเลเวล: ฝึก{SeasonKinds.SkillName(n.Skill)} Lv {LifeLvOf(n.Skill)}/{n.Lv} ก่อน ({n.Why})" + (string.IsNullOrEmpty(State.LifeNote) ? "" : $" · {State.LifeNote}"),
            _ when SeasonKinds.IsLife(c.Kind) && _boss != null => $"ล่าบอส {_boss.Name} ก่อน แล้วค่อยไป{SeasonKinds.SkillName(c.Kind)}",
            _ when SeasonKinds.IsLife(c.Kind) && !c.Open => "ข้อนี้ยังไม่เปิด · ระหว่างนี้ฟาร์มปกติ",
            _ when SeasonKinds.AppDoes(c.Kind) => SeasonKinds.Hint(c.Kind),
            _ => "✋ ต้องทำเอง: " + SeasonKinds.Hint(c.Kind) + " · ระหว่างนี้แอปฟาร์มปกติ",
        };
        return head + "\n" + what;
    }

    /// <summary>บอสที่ฆ่าเราไวติด ๆ กัน: ไม่ไปหาอีก 24 ชั่วโมง (ข้ามรอบเกิดด้วย ไม่ใช่แค่รอบนี้)</summary>
    static readonly TimeSpan BossKillerSkip = TimeSpan.FromHours(24);

    void SkipBoss(BossInfo b, string reason, DateTimeOffset now, TimeSpan? hold = null)
    {
        var until = hold is { } h ? now + h : b.End is { } e && e > now ? e : now + TimeSpan.FromMinutes(30);
        State.BossSkip[b.Key] = until;
        _log.Write("boss_hunt", new { action = "skip", key = b.Key, name = b.Name, reason, until });
        _log.Problem("boss-skip", $"ข้ามบอส {b.Name}: {reason} · " + (hold != null ? $"ไม่ไปอีกถึง {ToLocal(until):d MMM HH:mm}" : "ลองใหม่รอบเกิดหน้า"));
        UpdateBoss(now);
    }

    void NoteBossDeath(BossInfo b, DateTimeOffset now)
    {
        bool quick = State.BossArriveUtc is { } arr && now - arr <= TimeSpan.FromSeconds(_s.BossQuickDeathSeconds);
        int streak = quick ? State.BossQuickDeaths.GetValueOrDefault(b.Key) + 1 : 0;
        int total = State.BossDeaths.GetValueOrDefault(b.Key) + 1;
        State.BossQuickDeaths[b.Key] = streak;
        State.BossDeaths[b.Key] = total;
        State.BossArriveUtc = null;
        _log.Write("boss_death", new { key = b.Key, name = b.Name, quick, streak, total });
        if (b.Key == State.SeasonBossKey) SeasonBossTry(b, "ตาย");
        // ตายไวติดกันครบ = บอสตัวนี้แรงเกินตัวเรา: ไม่ไปอีก 24 ชม. (เดิมข้ามแค่รอบนี้ ครบ 5 ครั้ง รอบเกิดหน้าก็ไปตายซ้ำ)
        if (streak >= _s.BossQuickDeathLimit) SkipBoss(b, $"ตายไว {streak} ครั้งติดกัน (ภายใน {_s.BossQuickDeathSeconds} วิหลังไปถึง)", now, BossKillerSkip);
        else if (total >= _s.MaxDeaths) SkipBoss(b, $"ตาย {total} ครั้งในรอบเกิดนี้", now);
    }

    async Task<TickReport> HuntBossAsync(Observation o, DateTimeOffset now, HuntBossCmd cmd, string plan, CancellationToken ct)
    {
        var b = _boss!;
        var r = await _game.ExecuteAsync(cmd, ct);
        if (r.BossDown)
        {
            SkipBoss(b, r.Detail ?? "เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว", now);
            return Report(o, plan + " · " + r.Detail + " · ข้ามบอสตัวนี้", cmd);
        }
        // บอสย่าน: เกมประกาศว่าบอสอยู่แมปไหน = ไปแมปนั้นเลย ไม่ไล่ดูทีละแมป
        if (r.BossHintMap is { } hm && b.Area is { Count: > 0 } ar && ar.ToList().FindIndex(s => s.Id == hm) is var hi and >= 0 && hi != State.BossAreaIndex)
        {
            if (BossWarpWait(now) is > 0 and var hw) return Report(o, plan + " · " + r.Detail + $" · รอ {hw} วิ ก่อนวาร์ป", cmd);
            _log.Write("boss_hunt", new { action = "hint", key = b.Key, map = ar[hi].Name, detail = r.Detail });
            State.BossAreaIndex = hi;
            State.BossLookSinceUtc = null;
            return Report(o, plan + " · " + r.Detail + " · ไปแมปนั้นเลย", cmd);
        }
        if (r.BossHpPercent is { } bhp) State.SeasonBossHp[b.Key] = bhp;
        if (r.BossSeen)
        {
            State.BossSeenUtc = now;
            State.BossLastHp = r.BossHpPercent;
            State.BossLookSinceUtc = null;
            State.BossSpotUtc = null;
            if (!State.BossEverSeen) { State.BossEverSeen = true; _log.Write("boss_hunt", new { action = "seen", key = b.Key, name = b.Name, ch = o.Channel }); }
        }
        else if (r.Ok && !r.Walking) State.BossLookSinceUtc ??= now; // ถึงจุดแล้ว (หรือบอสเดินไปมา) แต่ยังไม่เห็น
        else if (r.Walking) State.BossLookSinceUtc = null;
        if (r.BossAtSpot && !r.BossSeen) State.BossSpotUtc ??= now;
        // บันทึกเฉพาะตอนสถานะเปลี่ยน (เห็น/เดิน/รอ/ล้มเหลว) ไว้ตรวจย้อนหลัง
        var look = !r.Ok ? "fail" : r.BossSeen ? "seen" : r.Walking ? "walk" : "wait";
        if (look != _bossLook)
        {
            _bossLook = look;
            _log.Write("boss_look", new { key = b.Key, state = look, map = o.MapName, ch = o.Channel, detail = r.Detail });
        }
        return Report(o, plan + " · " + (r.Ok ? r.Detail : "ไม่สำเร็จ: " + r.Detail), cmd);
    }

    string? _bossLook;

    /// <summary>
    /// บอสหายไป 90 วิหลังเคยเห็น = ถูกล้มแล้ว → ข้ามตัวนี้ · บอส "ย่าน" ไม่เจอในแมปนี้ = ไปดูแมปถัดไปในย่าน (ครบทุกแมปแล้วไม่เจอ = ข้าม)
    /// บอสจุดเกิดแน่นอน ไม่เจอนาน BossLostMinutes = ข้าม
    /// </summary>
    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? BossSearch(Observation o, DateTimeOffset now, BossInfo b, string goalText)
    {
        var arrived = State.BossArriveUtc ?? now;
        if (State.BossEverSeen)
        {
            // เห็นเลือดบอสเหลือน้อยก่อนหายไป = ล้มแน่ ไม่ต้องรอ 90 วิ
            // (ระหว่างรอ AUTO ไล่ตีมอนรอบ ๆ แล้วแอปพากลับจุดเกิด = ตัวละครเดินวนไปมา ไม่กลับไปฟาร์ม)
            var wait = State.BossLastHp is <= 30 ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(90);
            if (State.BossSeenUtc is { } seen && now - seen > wait) SkipBoss(b, "บอสหายไปแล้ว (ถูกล้ม)", now);
            return null;
        }
        // หัวตี้ยังเห็นบอสอยู่: หาต่อ ไม่ข้ามเอง · หัวตี้ล้มบอสหรือข้ามแล้วสัญญาณหายไปเอง
        if (PartyBossFollower) return null;
        var looked = State.BossLookSinceUtc is { } look ? now - look : TimeSpan.Zero;
        if (b.Area is { Count: > 0 } area)
        {
            // ดูแมปนี้แล้ว (อ่านข้อมูลมอนที่เกมส่งมาแล้ว) ไม่เห็นบอสก็วาร์ปไปแมปถัดไป ไม่เดินวนหา
            if (State.BossLookSinceUtc == null) return null;
            if (BossWarpWait(now) > 0) return null; // ถึงแมปแล้วอ่านข้อมูลมอนก่อน ไม่วาร์ปต่อรัว ๆ
            var here = area[Math.Min(State.BossAreaIndex, area.Count - 1)];
            if (State.BossAreaIndex + 1 >= area.Count)
            {
                SkipBoss(b, $"ไล่ดูครบ {area.Count} แมปในย่าน{b.MapName}แล้วไม่เจอ (อาจถูกล้มแล้ว)", now);
                return null;
            }
            State.BossAreaIndex++;
            State.BossLookSinceUtc = null;
            var next = area[State.BossAreaIndex];
            _log.Write("boss_hunt", new { action = "next_map", key = b.Key, from = here.Name, to = next.Name, n = State.BossAreaIndex + 1, of = area.Count });
            var to = Target;
            return ($"{goalText} · ไม่เจอบอสที่ {here.Name} · ไปดูแมปถัดไปในย่าน: {next.Name} ({State.BossAreaIndex + 1}/{area.Count})",
                Travel(o, to), ("travel", ExpectKind.MapIs, to.Name, TimeSpan.FromSeconds(240)));
        }
        // ถึงจุดเกิดแล้วไม่เจอบอส = ถูกล้มไปแล้ว กลับไปฟาร์มเลย (ไม่เดินวนหา: AUTO พาออกห่าง แอปพากลับจุดเกิด วนไม่จบ)
        if (State.BossSpotUtc is { } spot && now - spot >= TimeSpan.FromSeconds(_s.BossSpotGiveUpSeconds))
            SkipBoss(b, $"ถึงจุดเกิดบอสแล้วไม่เจอ {(now - spot).TotalSeconds:0} วิ (น่าจะถูกล้มไปแล้ว) · กลับไปฟาร์ม", now);
        else if (looked > TimeSpan.FromMinutes(_s.BossLostMinutes) || now - arrived > TimeSpan.FromMinutes(_s.BossLostMinutes * 2))
            SkipBoss(b, $"ไม่เจอบอสใน {b.MapName} {(now - arrived).TotalMinutes:0} นาที (อาจถูกล้มแล้ว)", now);
        return null;
    }

    /// <summary>
    /// ตายเพราะระบบ ไม่ใช่เพราะแมปยาก: ของหนักถึง 90% (AUTO ของเกมหยุด) หรือเพิ่งเปิด AUTO ไม่ติด · null = ตายตอน AUTO ทำงานปกติ
    /// </summary>
    string? SystemDeathCause(DateTimeOffset now)
    {
        if (_lastAlive is { } a && now - _lastAliveAt < TimeSpan.FromSeconds(90) && AutoStoppedByWeight(a) is { } pct)
            return $"กระเป๋าหนัก {pct}% AUTO ของเกมหยุด";
        if (State.AutoFailUtc is { } af && now - af < TimeSpan.FromMinutes(3))
            return "เปิด AUTO ไม่ติด";
        // ตายกลางทาง (แมปผ่าน ไม่ใช่แคมป์/แมปที่จะฟาร์ม) ตอน AUTO ปิด = ยังไม่ได้สู้เลย ไม่ใช่เพราะแมปยาก
        if (_lastAlive is { AutoOn: false, MapName: { } lm } && now - _lastAliveAt < TimeSpan.FromSeconds(90) && !IsCamp(lm))
        {
            if (lm != Target.Name) return $"ตายกลางทางที่ {lm} ตอน AUTO ปิด";
            // เพิ่งถึงแมปเป้าหมาย ยังไม่ได้เปิด AUTO สู้เลย (ยังไม่เริ่มฟาร์ม) = ไม่ใช่เพราะแมปยาก
            if (State.FarmingMap != lm) return $"ตายทันทีที่ถึง {lm} ก่อนเปิด AUTO";
        }
        return null;
    }

    /// <summary>พักที่แคมป์แล้วกลับไปฟาร์มเอง (แทนการหยุดถาวร)</summary>
    void StartRest(DateTimeOffset now, int minutes, string reason, bool toMain)
    {
        State.RestUntilUtc = now + TimeSpan.FromMinutes(minutes);
        State.RestReason = reason;
        State.RestToMain = toMain;
        State.LastRestUtc = now;
        EndFarm("พักหลังตายซ้ำ");
        _log.Write("death_guard", new { action = "rest", reason, minutes, until = State.RestUntilUtc });
        _log.Problem("death-rest", $"{reason} · พักที่แคมป์ {minutes} นาที กลับไปฟาร์มเอง {ToLocal(State.RestUntilUtc.Value):HH:mm}");
    }

    void NoteDeath(DateTimeOffset now, string? systemCause = null)
    {
        if (State.TestQueue is { } tq && State.TestIndex < tq.Count)
        {
            // ตายระหว่างทดสอบ: บันทึกว่าแมปนี้อันตราย แล้วไปแมปถัดไป (ไม่นับเข้า death guard)
            var m = tq[State.TestIndex];
            AddTestResult(Res(m, null, null, null, "ตาย"));
            State.RejectedMaps[m.Name] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
            _log.Write("exp_test_map", new { map = m.Name, note = "ตาย" });
            NextTestMap(now);
            return;
        }
        if (_s.DeathRestOn)
        {
            // เลือกพักก่อน: นับทุกการตาย (ไม่ว่าสาเหตุไหน แมปไหน ยกเว้นตอนล่าบอสและทดสอบแมป) ครบแล้วพักตามที่ตั้ง แล้วกลับไปฟาร์มแมปเดิม ไม่ย้ายแมป
            State.Deaths.Add(now);
            State.Deaths.RemoveAll(t => now - t > TimeSpan.FromMinutes(_s.DeathWindowMinutes));
            if (State.Deaths.Count < _s.MaxDeaths) return;
            State.Deaths.Clear();
            StartRest(now, _s.DeathRestMinutes, $"ตาย {_s.MaxDeaths} ครั้งใน {_s.DeathWindowMinutes} นาที", toMain: false);
            return;
        }
        if (systemCause != null)
        {
            // ไม่นับเป็นความผิดของแมป (ไม่ย้ายไปแมปสำรอง) · ตายแบบนี้ 2 ครั้งใน 30 นาที = พักที่แคมป์ 10 นาทีก่อนลองใหม่
            State.SystemDeaths.Add(now);
            State.SystemDeaths.RemoveAll(t => now - t > TimeSpan.FromMinutes(30));
            if (State.SystemDeaths.Count >= 2)
            {
                State.SystemDeaths.Clear();
                if (State.LastRestUtc is { } lr0 && now - lr0 > TimeSpan.FromHours(3)) State.RestCount = 0;
                int sysMin = State.RestCount switch { 0 => 10, 1 => 20, _ => 30 };
                State.RestCount++;
                StartRest(now, sysMin, $"ตายซ้ำเพราะ{systemCause}", toMain: false);
            }
            return;
        }
        if (State.Avoid is { } av)
        {
            // ตายตอนหลบบอส: ไม่นับเป็นความผิดของแมปหลัก/สำรองตามรอบ · ตายครบที่แมปที่หลบไป = เปลี่ยนไปหลบแมปอื่น
            if (_lastAlive?.MapName != av.To.Name) return;
            State.AvoidDeaths.Add(now);
            State.AvoidDeaths.RemoveAll(t => now - t > TimeSpan.FromMinutes(_s.DeathWindowMinutes));
            if (State.AvoidDeaths.Count < _s.MaxDeaths) return;
            State.AvoidDeaths.Clear();
            RejectAvoidMap($"ตาย {_s.MaxDeaths} ครั้ง", now);
            return;
        }
        State.Deaths.Add(now);
        State.Deaths.RemoveAll(t => now - t > TimeSpan.FromMinutes(_s.DeathWindowMinutes));
        if (State.Deaths.Count < _s.MaxDeaths) return;
        State.Deaths.Clear();
        if (State.Goal == FarmGoal.Main && State.AutoMain is { } am)
        {
            State.RejectedMaps[am.Name] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
            _log.Write("death_guard", new { action = "map_rejected", map = am.Name, until = State.RejectedMaps[am.Name] });
            State.AutoMain = null;
            State.AutoMainExp = null;
            State.LastMapCheckUtc = null; // pick another map on the next safe tick
            EndFarm("ตายซ้ำ เลือกแมปใหม่");
            return;
        }
        if (State.Goal == FarmGoal.Main && State.QuotaMap is { } qm)
        {
            State.RejectedMaps[qm.Name] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
            _log.Write("death_guard", new { action = "quota_map_rejected", map = qm.Name, until = State.RejectedMaps[qm.Name] });
            State.QuotaMap = null;
            EndFarm("ตายซ้ำ เลือกแมปโควต้าใหม่");
            return;
        }
        if (State.Goal == FarmGoal.Main && _s.BackupEnabled && _s.BackupMaps.Count > 0 && NextBackupAfterDeath(now))
        {
            // พักแมปหลักเท่ากับเวลาฟาร์มแมปสำรอง: ครบแล้วกลับแมปเดิมเลย
            State.MainUnsafeUntilUtc = now + TimeSpan.FromMinutes(_s.BackupMinutes);
            _log.Write("death_guard", new { action = "main_unsafe", until = State.MainUnsafeUntilUtc });
            SetGoal(FarmGoal.Backup, $"ตาย {_s.MaxDeaths} ครั้งใน {_s.DeathWindowMinutes} นาทีระหว่างรอบหลัก", now);
        }
        else if (State.Goal == FarmGoal.Backup && _s.BackupMaps.Count > 0 && State.BackupIndex % _s.BackupMaps.Count + 1 < _s.BackupMaps.Count)
        {
            State.RejectedMaps[Target.Name] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
            State.BackupIndex++;
            EndFarm("ตายซ้ำ เปลี่ยนแมปสำรอง");
            _log.Write("death_guard", new { action = "next_backup", map = Target.Name });
        }
        else if (TrySwitchQuotaOnDeath(Target.Name, now))
        {
            return;
        }
        else
        {
            // ทุกแมปตายซ้ำ: ไม่หยุดถาวร พักที่แคมป์ 15 → 30 → 60 นาที (นับใหม่ถ้าห่างจากรอบก่อนเกิน 3 ชม.) แล้วเริ่มที่แมปหลักใหม่
            if (State.LastRestUtc is { } lr && now - lr > TimeSpan.FromHours(3)) State.RestCount = 0;
            int minutes = State.RestCount switch { 0 => 15, 1 => 30, _ => 60 };
            State.RestCount++;
            var where = _s.BackupEnabled && _s.BackupMaps.Count > 0 ? "ทั้งแมปหลักและแมปสำรอง" : "ที่แมปหลัก และไม่ได้ตั้งแมปสำรองไว้ (ไม่มีแมปให้ย้าย)";
            StartRest(now, minutes, $"ตาย {_s.MaxDeaths} ครั้งใน {_s.DeathWindowMinutes} นาที {where}", toMain: true);
        }
    }

    void CheckDeadline(DateTimeOffset now)
    {
        bool quotaWait = State.QuotaBackup && _s.MatQuotaOn && _matEcon is { } me
            && MatQuotaPlanner.IsMapSaturated(BookInfo(MainTarget), _s, me);
        if (State.Goal == FarmGoal.Backup && State.BackupDeadlineUtc is { } d0 && now >= d0
            && (State.MainUnsafeUntilUtc is { } unsafeUntil && now < unsafeUntil || State.MainOffLevel || quotaWait))
        {
            State.BackupDeadlineUtc = d0 + TimeSpan.FromMinutes(_s.BackupMinutes);
            _log.Write("backup_extended", new { deadline = State.BackupDeadlineUtc, reason = State.MainOffLevel ? "แมปหลักเลเวลเกินช่วงที่ตั้ง" : quotaWait ? "แมปหลักครบโควต้าวัสดุแล้ว" : "แมปหลักยังถูกพักเพราะตายซ้ำ" });
        }
        if (State.Goal == FarmGoal.Backup && State.BackupDeadlineUtc is { } d && now >= d)
        {
            var reason = State.Disconnected ? $"ครบ {_s.BackupMinutes} นาทีระหว่างหลุด" : $"ครบ {_s.BackupMinutes} นาที";
            SetGoal(FarmGoal.Main, reason, now);
        }
    }

    void TrackConnection(Observation o, DateTimeOffset now)
    {
        bool outside = o.Screen is GameScreen.CharacterSelect or GameScreen.Login or GameScreen.ServerSelect;
        if (outside && !State.Disconnected)
        {
            State.Disconnected = true;
            EndFarm("หลุดออกจากเกม");
            _log.Write("disconnected", new { screen = o.Screen.ToString(), goal = State.Goal.ToString() });
        }
        else if (o.Screen == GameScreen.InGame && State.Disconnected)
        {
            State.Disconnected = false;
            _log.Write("reconnected", new { map = o.MapName, character = o.CharName });
        }
    }

    void Failed(string key, string title, string reason, DateTimeOffset now)
    {
        if (key == "auto-on") State.AutoFailUtc = now;
        if (DeafSign(reason)) _deafAt.Add(now);
        State.Attempts.TryGetValue(key, out var n);
        n = Math.Max(n, 1);
        State.Attempts[key] = n;
        if (n >= _s.MaxAttemptsPerStep)
        {
            State.StuckStep = key;
            State.StuckReason = reason;
            // กลับแคมป์ไม่ได้ = ยังยืนอยู่กลางมอน: พักสั้น ๆ แล้วลองใหม่ ไม่รอเต็มเวลา
            // ขั้นเข้าเกม (ล็อกอิน/เซิร์ฟเวอร์/เลือกตัว) ลองครบแล้วไม่ผ่าน: เว้น 30 นาที ไม่กดรัว ๆ (กันบัญชีโดนล็อกตอนรหัสไม่ผ่าน / เซิร์ฟเวอร์ปิด)
            State.CooldownUntilUtc = now + (key is "warp-camp" or "walk-camp" ? TimeSpan.FromSeconds(30)
                : IsEntryStep(key) ? EntryRetryWait : TimeSpan.FromMinutes(_s.StepCooldownMinutes));
            State.Attempts.Remove(key);
            _log.Write("recover_fail", new { step = key, title, reason, attempts = n, retry_at = State.CooldownUntilUtc });
        }
        else
        {
            _log.Problem("step-retry:" + key, $"{title}: {reason}", key, n);
        }
    }

    /// <summary>ลองเข้าเกมครบรอบแล้วไม่ผ่าน: รอเท่านี้ค่อยลองใหม่</summary>
    public static readonly TimeSpan EntryRetryWait = TimeSpan.FromMinutes(30);

    static bool IsEntryStep(string key) => key is "login" or "server" or "open-server" or "select-char" or "enter-game";

    /// <summary>ต่อเซิร์ฟเวอร์ไม่ได้: 3 ครั้งแรกรีโหลดทุก 3 นาที หลังจากนั้นทุก 30 นาที</summary>
    public static TimeSpan ServerDownWait(int reloads) => reloads < 3 ? TimeSpan.FromMinutes(3) : EntryRetryWait;

    /// <summary>ขั้นของหน้าเข้าเกมที่ค้าง แต่ตอนนี้หน้าจอไม่ใช่หน้านั้นแล้ว (ไม่นับระหว่างโหลด/หน้าไม่รู้จัก)</summary>
    static bool StuckScreenLeft(string? step, GameScreen now)
    {
        if (now is GameScreen.Loading or GameScreen.Unknown or GameScreen.Blocked) return false;
        GameScreen[]? on = step switch
        {
            "login" => [GameScreen.Login],
            "server" => [GameScreen.ServerSelect],
            "open-server" => [GameScreen.Login, GameScreen.CharacterSelect],
            "select-char" or "enter-game" => [GameScreen.CharacterSelect],
            "dismiss-summary" => [GameScreen.Summary],
            _ => null,
        };
        return on != null && !on.Contains(now);
    }

    /// <summary>ชื่อเซิร์ฟเวอร์บนจอ "Stardust" หรือ "stardust.nightcamp.app" (ตอนรายชื่อยังไม่โหลด) = ตัวเดียวกัน</summary>
    static bool SameServer(string onScreen, string wanted)
    {
        static string Norm(string s) { s = s.Trim(); int dot = s.IndexOf('.'); return (dot > 0 ? s[..dot] : s).ToLowerInvariant(); }
        return Norm(onScreen) == Norm(wanted);
    }

    bool Satisfied(PendingStep p, Observation o) => p.Expect switch
    {
        ExpectKind.ScreenLeaves when p.Arg == "Window" => o.Screen != GameScreen.InGame || !o.WindowOpen,
        ExpectKind.ScreenLeaves => o.Screen.ToString() != p.Arg && o.Screen is not (GameScreen.Unknown or GameScreen.Blocked or GameScreen.Loading),
        ExpectKind.SelectedChanges => o.Screen != GameScreen.CharacterSelect || o.SelectedCharacter != p.Arg,
        ExpectKind.AutoIs => o.Screen == GameScreen.InGame && o.AutoOn == (p.Arg == "true"),
        ExpectKind.MapIs => o.Screen == GameScreen.InGame && (o.MapName == p.Arg || (p.Arg != null && State.WarpLanding.TryGetValue(p.Arg, out var landed) && landed == o.MapName)
            || (Target.Id != null && p.Arg == Target.Name && o.MapId == Target.Id)
            || (p.Key == "life-travel" && State.LifeMapId != null && o.MapId == State.LifeMapId)),
        ExpectKind.HpAbove => o.Screen != GameScreen.InGame || (o.Hp is { } h && int.TryParse(p.Arg, out var h0) && h > h0 + 20),
        ExpectKind.RedAtLeast => o.RedPotions is { } rp && int.TryParse(p.Arg, out var need) && rp >= need,
        ExpectKind.AtCamp => o.Screen == GameScreen.InGame && IsCamp(o.MapName),
        ExpectKind.PageLoaded => o.Screen is not (GameScreen.Unknown or GameScreen.Blocked or GameScreen.Loading),
        _ => false,
    };

    static string ExpectText(PendingStep p) => p.Expect switch
    {
        ExpectKind.ScreenLeaves => $"รอให้ {p.Arg} หายไป",
        ExpectKind.SelectedChanges => "รอให้แผงขวาเปลี่ยนตัว",
        ExpectKind.AutoIs => $"รอ AUTO = {(p.Arg == "true" ? "ON" : "OFF")}",
        ExpectKind.MapIs => $"รอชื่อแมป = {p.Arg}",
        ExpectKind.HpAbove => $"รอ HP ขึ้นจาก {p.Arg}",
        ExpectKind.RedAtLeast => $"รอยาแดง ≥ {p.Arg}",
        ExpectKind.AtCamp => "รอถึงแคมป์",
        ExpectKind.PageLoaded => "รอหน้าเกมโหลดเสร็จ",
        _ => "",
    };

    void NoteChanges(Observation o)
    {
        if (o.Screen != _lastScreen || o.MapName != _lastMap || o.AutoOn != _lastAuto)
        {
            if (_lastScreen != null)
                _log.Write("state", new { screen = o.Screen.ToString(), map = o.MapName, auto = o.AutoOn, goal = State.Goal.ToString() });
            _lastScreen = o.Screen;
            _lastMap = o.MapName;
            _lastAuto = o.AutoOn;
        }
    }

    DateTimeOffset ToLocal(DateTimeOffset utc)
    {
        try { return TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(_s.TimeZoneId)); }
        catch (TimeZoneNotFoundException) { return utc.ToLocalTime(); }
    }

    TickReport Report(Observation o, string plan, GameCommand? sent, bool observeOnly = false)
    {
        if (plan != _lastPlan && observeOnly)
            _log.Write("observe_only", new { seen = o.Describe(), plan });
        _lastPlan = plan;
        Save();
        return new TickReport(o, o.Describe(), plan, sent, observeOnly);
    }

    void Save() => _store.SaveIfChanged(State);

    /// <summary>Stop pressed: close the open farm segment and flush folded problems.</summary>
    public void Shutdown(string reason)
    {
        StopPartySync();
        CancelTestIfAsked(_clock.UtcNow);
        EndFarm(reason);
        _log.Write("session_pause", new { reason });
        _log.FlushRepeats();
        Save();
        SaveDps();
    }

    // ---------- DPS ----------

    string DpsPath => DpsStore.PathNextTo(_store.Path);
    readonly object _dpsLock = new();
    DateTimeOffset _dpsSavedAt;
    bool _dpsDirty;
    /// <summary>ดาเมจที่ตัวนี้ทำได้ตั้งแต่กดเริ่มนับใหม่ในหน้า DPS · null = ยังไม่มี</summary>
    public DpsStats? Dps { get; private set; }

    void AddDps(DateTimeOffset now)
    {
        var got = _game.TakeDps();
        lock (_dpsLock)
        {
            if (got != null) { Dps = Dps?.Merge(got) ?? got; _dpsDirty = true; }
            else if (Dps is { Now: > 0 } d) Dps = d with { Now = 0 };
        }
        // เขียนไฟล์ห่างกันอย่างน้อย 30 วิ (ตอนฟาร์มค่าเปลี่ยนทุกรอบ)
        if (_dpsDirty && now - _dpsSavedAt >= TimeSpan.FromSeconds(30)) { SaveDps(); _dpsSavedAt = now; }
    }

    void SaveDps()
    {
        lock (_dpsLock)
        {
            if (_dpsDirty) DpsStore.Save(DpsPath, Dps);
            _dpsDirty = false;
        }
    }

    /// <summary>ปุ่ม "เริ่มนับใหม่" ในหน้า DPS</summary>
    public void ResetDps()
    {
        lock (_dpsLock) { Dps = null; _dpsDirty = false; DpsStore.Save(DpsPath, null); }
    }

    /// <summary>
    /// กด ▶ เริ่มฟาร์มหลังแอปหยุดเพราะตายซ้ำ = ผู้ใช้พร้อมทำต่อแล้ว: ล้างการหยุด นับตายใหม่ กลับแมปหลัก
    /// (เดิมการหยุดถูกบันทึกไว้ เปิดแอปใหม่/กดเริ่มก็ยังยืนเฉยจนกว่าจะไปกด "เริ่มคืนใหม่" ในหน้าตั้งค่า)
    /// </summary>
    public bool ClearHaltOnStart()
    {
        if (State.HaltReason is not { } why) return false;
        _log.Write("halt_cleared", new { reason = why, note = "กดเริ่มฟาร์มใหม่" });
        ResetRun();
        return true;
    }

    /// <summary>Start a fresh night: forget goal/timer (used by "เริ่มคืนใหม่").</summary>
    public void ResetRun()
    {
        EndFarm("เริ่มคืนใหม่");
        _store.Delete();
        // บอสที่ล้ม/ข้ามไปแล้วในรอบเกิดนี้ยังจำไว้ (เริ่มคืนใหม่แล้วกลับไปหาบอสที่เพิ่งล้ม = เดินหาเปล่า ๆ)
        var now = _clock.UtcNow;
        State = new RunState { StartedUtc = now, Character = State.Character, BossSkip = State.BossSkip.Where(kv => kv.Value > now).ToDictionary(kv => kv.Key, kv => kv.Value) };
        _log.SetSession(State.SessionId);
        _log.Write("session_start", new { character = _s.CharacterName, main = _s.MainMap.Name });
        Save();
    }
}
