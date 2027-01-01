using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>
/// Simulated Night Camp: screens, maps, AUTO, progress, and scripted incidents on a virtual clock.
/// Records every command the engine sends.
/// </summary>
public sealed partial class FakeWorld : IGame
{
    readonly ManualClock _clock;
    readonly List<(DateTimeOffset at, Action act)> _events = [];
    DateTimeOffset _lastSim;
    DateTimeOffset? _arriveAt;
    string? _arriveMap;
    int _travelFailuresLeft;

    public static readonly string[] Characters = ["JuuJuu", "JuudJuu", "Rush Bullet"];
    public const string Main = "ห้องสูบน้ำเหมืองท่วม";
    public const string Backup1 = "เหมืองลึกผลึกส้ม";
    public const string Backup2 = "โถงหินจีโอด";
    public const string Camp = "ลานกองไฟ";

    public Dictionary<string, (int lo, int hi)> MapLevels { get; } = new()
    {
        [Main] = (62, 72), [Backup1] = (62, 72), [Backup2] = (62, 72), ["ย่านโกดังริมน้ำ"] = (74, 86),
    };

    public GameScreen Screen { get; set; } = GameScreen.InGame;
    public string Map { get; set; } = Main;
    public bool AutoOn { get; set; } = true;
    public int Selected { get; set; } = 2;
    public int Hp { get; set; } = 981;
    public double Exp { get; set; } = 10;
    /// <summary>เลเวลสูงสุด: เกมขึ้น "EXP MAX" (ตัวอ่านหน้าเกมให้ ExpPercent = 100)</summary>
    public bool ExpMax { get; set; }
    public int Level { get; set; } = 70;
    /// <summary>หน้าต่างที่เปิดค้างบนจอ (เช่นการ์ดคำขอเป็นเพื่อน) · null = ไม่มี · แอปสั่งปิดแล้วหาย</summary>
    public string? OpenWindow { get; set; }
    /// <summary>ปิดหน้าต่างช้า (กด Esc/ปุ่มปิดหลายรอบ): ExecuteAsync รอตัวนี้ก่อนปิด · โดนยกเลิก = หน้าต่างยังเปิดอยู่</summary>
    public Func<CancellationToken, Task>? SlowClose { get; set; }
    async Task<CommandResult> SlowCloseAsync(CancellationToken ct) { await SlowClose!(ct); return CloseWindow(); }
    CommandResult CloseWindow() { var w = OpenWindow; OpenWindow = null; return CommandResult.Success(w); }
    public long Gold { get; set; } = 390_000;
    public int Weight { get; set; } = 1500;
    public bool AlwaysFailTravel { get; set; }
    /// <summary>รายชื่อแมปฟาร์มที่เกมให้แอปอ่าน (null = ไม่มี)</summary>
    public List<MapInfo>? Book { get; set; }
    public Task<IReadOnlyList<MapInfo>?> ReadMapBookAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<MapInfo>?>(Book);
    public MatEconomySnapshot? MatEcon { get; set; }
    public Task<MatEconomySnapshot?> ReadMatEconomyAsync(CancellationToken ct) => Task.FromResult(MatEcon);
    /// <summary>แมปที่วาร์ปไปไม่ได้เสมอ (เช่นกดหมุดในแผนที่ไม่ติด)</summary>
    public HashSet<string> FailTravelTo { get; } = [];
    public List<(DateTimeOffset at, GameCommand cmd)> Commands { get; } = [];
    public List<string> FarmMaps { get; } = [Main, Backup1, Backup2];
    /// <summary>EXP% ต่อนาทีของแต่ละแมป (ไม่มี = 0.05)</summary>
    public Dictionary<string, double> ExpRates { get; } = [];
    /// <summary>ทดสอบแมปเงิน: มูลค่าของดรอปในกระเป๋า (null = อ่านไม่ได้) · ฟาร์มแล้วเพิ่มตาม LootRates (เหรียญ/นาที) · ไปร้านแล้วขายเป็นเหรียญ</summary>
    public double? Loot { get; set; }
    public Dictionary<string, double> LootRates { get; } = [];
    /// <summary>ยาแดงที่ดื่มไประหว่างฟาร์มแต่ละแมป (ขวด/นาที)</summary>
    public Dictionary<string, double> PotionRates { get; } = [];
    double _potAcc;
    /// <summary>ตัวที่ตีเราตาย (โชว์ตอนอยู่หน้าตาย) · null = เกมไม่ได้บอก</summary>
    public KillerInfo? Killer { get; set; }
    /// <summary>บอสที่ล้มแล้วของแต่ละตัวละคร (ชื่อตัว → ชื่อบอส → ครั้ง) · ไม่มีชื่อตัว = เกมยังไม่ส่งมา</summary>
    public Dictionary<string, Dictionary<string, int>> BossKills { get; } = [];
    /// <summary>ก้อนดาเมจที่เกมจะส่งให้รอบถัดไป</summary>
    public DpsStats? NextDps { get; set; }
    public DpsStats? TakeDps() { var d = NextDps; NextDps = null; return d; }

    public FakeWorld(ManualClock clock)
    {
        _clock = clock;
        _lastSim = clock.UtcNow;
    }

    public void At(TimeSpan offsetFromStart, Action a, DateTimeOffset start) => _events.Add((start + offsetFromStart, a));
    public void AtTime(DateTimeOffset at, Action a) => _events.Add((at, a));
    public void FailNextTravels(int n) => _travelFailuresLeft = n;

    // ---- scripted incidents ----
    public void SellTrip(DateTimeOffset at, TimeSpan duration)
    {
        string? back = null;
        AtTime(at, () => { back = Map; Map = Camp; });
        AtTime(at + duration, () => { if (Map == Camp && AutoOn) Map = back!; });
    }

    /// <summary>เหมือนเกมจริง: เริ่มเดินทางแล้ว AUTO ปิด เกมเด้งหน้าสรุปคืนขึ้นมา · ตัวละครยังเดินต่อ</summary>
    public bool SummaryOnWalk { get; set; }

    /// <summary>Boss kills the character; Premium gives up: camp + summary window, AUTO off.</summary>
    public void StopAtCamp(DateTimeOffset at) => AtTime(at, () =>
    {
        Map = Camp;
        AutoOn = false;
        Screen = GameScreen.Summary;
    });

    public void Disconnect(DateTimeOffset at, TimeSpan downFor, int selectedOnReturn = 2, bool toLogin = false)
    {
        AtTime(at, () =>
        {
            Screen = toLogin ? GameScreen.Login : GameScreen.CharacterSelect;
            Selected = selectedOnReturn;
            _offlineUntil = at + downFor;
        });
    }

    DateTimeOffset _offlineUntil;

    public void UnknownScreen(DateTimeOffset at, TimeSpan duration)
    {
        GameScreen prev = GameScreen.InGame;
        AtTime(at, () => { prev = Screen; Screen = GameScreen.Unknown; });
        AtTime(at + duration, () => Screen = prev);
    }

    public void DieAndRespawnAtCamp(DateTimeOffset at) => AtTime(at, () =>
    {
        Hp = 0; AutoOn = false; Screen = GameScreen.Dead;
    });

    /// <summary>HP หลังกดกลับค่ายจากหน้าตาย (เกมจริงได้ ~10%)</summary>
    public int RespawnHp { get; set; } = 100;
    /// <summary>ถ้า false ปุ่มพักฟื้นไม่เพิ่ม HP</summary>
    public bool RestHeals { get; set; } = true;
    bool _resting;
    /// <summary>แมปที่ไปถึงแล้วตายทันที (เหมือนเกมจริงที่ตายระหว่างไปแมปหลัก)</summary>
    public HashSet<string> DeadlyMaps { get; } = new();
    public int Deaths { get; private set; }
    public int RedPotions { get; set; } = 150;
    public bool ShopWorks { get; set; } = true;
    /// <summary>ผู้ใช้กดหยุดระหว่างไปร้าน: รอบไปร้านถัดไปโดนยกเลิกกลางทาง (ยังไม่ได้ซื้ออะไร)</summary>
    public bool StopDuringShop { get; set; }
    /// <summary>แมประหว่างทางที่โดนรุมตีถ้า AUTO ปิด</summary>
    public string? AmbushMap { get; set; }
    /// <summary>HP ที่เสียต่อนาทีแม้ AUTO เปิดสู้กลับ (เกมจริงยังลดอยู่)</summary>
    public int AmbushDrainAutoOn { get; set; }
    public void AmbushOnTheWay(string map, DateTimeOffset at) => AtTime(at, () => { AmbushMap = map; _arriveDetour = map; });
    string? _arriveDetour;
    public int RestPresses { get; private set; }
    /// <summary>เงินไม่พอค่าวาร์ป: เกมจริงตอบได้ตั้งแต่ก่อนกด</summary>
    public bool NoGoldForWarp { get; set; }
    /// <summary>กดวาร์ปได้แต่ไม่ไปไหน</summary>
    public bool WarpDoesNothing { get; set; }
    /// <summary>เริ่มเดินกลับแคมป์แล้วติดอยู่ที่เดิม</summary>
    public bool WalkHomeStuck { get; set; }
    /// <summary>หน้าเกมไม่ตอบจนกว่าจะปิด-เปิดเบราว์เซอร์ใหม่</summary>
    public bool PageHung { get; set; }
    public bool RestartFixesPage { get; set; } = true;
    public int Reloads { get; private set; }
    /// <summary>หน้าเลือกตัวปุ่มเข้าเล่นล็อกค้าง (เกมต่อกลับเองไม่สำเร็จ) จนกว่าจะรีโหลดหน้าเกม</summary>
    public bool EnterLocked { get; set; }
    /// <summary>แมปดันเจี้ยนที่ชื่อบนจอสลับเป็นชื่อห้อง ("ห้องบอส") ทุกรอบอ่าน ทั้งที่รหัสแมปเดิม (ตัวละครวิ่งข้ามห้องไปมา)</summary>
    public string? RoomFlickerMap { get; set; }
    int _flicker;

    // ---- free AUTO (no Premium) ----
    public int? Vit { get; set; }
    /// <summary>ยาแดงใหญ่ในจำนวน RedPotions (null = ไม่บอกแยกขนาด)</summary>
    public int? RedLarge { get; set; }
    public MapAdvice? Advice { get; set; }
    public int AdviceReads { get; private set; }
    public double? AutoHp { get; private set; }
    public List<ShopPlan> ShopTrips { get; } = [];
    public List<MarketPostCmd> MarketPosts { get; } = [];
    /// <summary>หน้าเกมเพี้ยน: กด Z แล้ว AUTO ไม่เปิด จนกว่าจะรีโหลดหน้าเกม</summary>
    public bool ReloadFixesAuto { get; set; }
    /// <summary>ผลการวางขายในตลาดกลาง · null = วางได้ทุกรายการ</summary>
    public Func<IReadOnlyList<MarketOrder>, MarketPostResult>? MarketPoster { get; set; }
    MarketPostResult Post(IReadOnlyList<MarketOrder> orders) => MarketPoster?.Invoke(orders)
        ?? new(orders.ToDictionary(o => o.Ref, _ => "ok"), [], new Dictionary<string, string>(), new Dictionary<string, string>());
    public int WeightMax { get; set; } = 3650;
    public int? Durability { get; set; }
    /// <summary>น้ำหนักหลังขายของที่ร้าน (ของที่ขายไม่ได้/ยาที่ถือ)</summary>
    public int WeightAfterShop { get; set; } = 400;
    /// <summary>ผู้เล่นคนอื่นในแมปเดียวกัน CH เดียวกัน</summary>
    public int OthersOnMap { get; set; }
    public bool InParty { get; set; }
    public int Channel { get; set; } = 3;
    public int ChannelHops { get; set; }
    public int FriendWarps { get; set; }
    public string? FriendWarpError { get; set; }
    public string? FriendLocationMap { get; set; }
    public int? FriendLocationChannel { get; set; }
    /// <summary>เวลาที่ย้าย CH เสร็จจริง (คำสั่งย้ายใช้เวลารอที่ฐานก่อน)</summary>
    public DateTimeOffset? LastHopAt { get; set; }
    /// <summary>ใบคูณ: มีกี่ใบ / ใบที่ใช้อยู่หมดเมื่อไหร่ (null = ไม่มีระบบ)</summary>
    public Dictionary<string, int>? BoostHave { get; set; }
    public Dictionary<string, DateTimeOffset> BoostUntil { get; } = [];
    /// <summary>เซิร์ฟเวอร์ตอบช้า: ใช้แล้วยังไม่ขึ้นเวลา</summary>
    public bool BoostServerSlow { get; set; }
    /// <summary>กด Z แล้ว AUTO ไม่เปิด (บั๊ก/ของหนัก)</summary>
    public bool AutoBlocked { get; set; }
    /// <summary>แมปที่ยังไม่เคยไป: วาร์ปตรงไม่ได้ ต้องเดินผ่าน RouteMap</summary>
    public HashSet<string> Unvisited { get; } = [];
    public const string RouteMap = "ทางเดินผ่าน";
    public int Walks { get; set; }
    /// <summary>ตารางบอสที่เกมตอบ · บอสยืนอยู่ในแมปบอสไหม (ตามตีบอส)</summary>
    public List<BossInfo> Bosses { get; } = [];
    public bool BossVisible { get; set; } = true;
    /// <summary>ไม่เห็นบอส: AUTO พาออกห่างจุดเกิดแล้วแอปพาเดินกลับ (สลับ ถึงจุด/เดิน ทุกรอบ)</summary>
    public bool BossSpotWander { get; set; }
    /// <summary>บอสถูกล้มแล้ว · บอส "ย่าน" อยู่แมปไหน (null = แมปของบอส)</summary>
    public bool BossKilled { get; set; }
    /// <summary>ของที่บอสดรอป: แต่ละคำสั่งเก็บได้ 1 ชิ้น · Stuck = เก็บไม่ได้สักที</summary>
    public int BossDrops { get; set; }
    public bool DropsStuck { get; set; }
    /// <summary>เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว (event bossRace "down")</summary>
    public bool BossDownHere { get; set; }
    public string? BossOnMap { get; set; }
    /// <summary>AUTO กำลังตีบอสตัวนี้อยู่ (รหัส, ชื่อ)</summary>
    public (string Id, string Name)? FightingBoss { get; set; }
    public bool SantaSeen { get; set; }
    public int? MailOpen { get; set; }
    public bool SantaFight { get; set; }
    /// <summary>หนีบอส: บอสที่เห็นใกล้ตัว · ประกาศว่าบอสย่านอยู่แมปไหน</summary>
    public List<string> BossesNear { get; set; } = [];
    public List<BossSpotNews> BossNews { get; set; } = [];
    /// <summary>เลือดบอสที่เห็นตอนตี (%)</summary>
    public int? BossHp { get; set; }
    public SeasonInfo? Season { get; set; }
    public List<int> SeasonClaims { get; } = [];
    /// <summary>ฟาร์มหิ่งห้อย (แมปปลอดภัย) · อาชีพเสริมที่ตัวทำงานในเกมทำอยู่ · สั่งหยุดกี่ครั้ง</summary>
    public const string LifeFarm = "homefarm";
    public string? LifeJob { get; private set; }
    public int LifeStops { get; private set; }
    /// <summary>เลเวลอาชีพเสริม: ทำงานที่ฟาร์มครบ 3 ครั้ง = ขึ้น 1 เลเวล</summary>
    public Dictionary<string, int> LifeLv { get; } = new() { ["farm"] = 2, ["mine"] = 1, ["wood"] = 1, ["fish"] = 1, ["cook"] = 1 };
    readonly Dictionary<string, int> _lifeWorks = [];
    /// <summary>ทำอาหารติดเลเวล: ต้องมีอาชีพนี้ถึงเลเวลนี้ก่อน (ไม่ถึง = ข้อทำอาหารไม่ขยับ)</summary>
    public LifeNeed? CookNeed { get; set; }
    public int BossHunts { get; set; }
    /// <summary>หน้าเกมโหลดเมื่อไร (null = อ่านไม่ได้) · ปิด-เปิดเบราว์เซอร์ = นับใหม่</summary>
    public DateTimeOffset? PageLoadedAt { get; set; }
    public int BrowserRestarts { get; set; }
    public List<string> BoostsUsed { get; } = [];
    /// <summary>ของในลิสต์ที่ขายไม่ได้ → เหตุผล · ไปหาลุงโกโก้ไม่สำเร็จ (null = ไปถึง)</summary>
    public Dictionary<long, string> PickFails { get; } = [];
    public string? PickShopFails { get; set; }
    PickSale? SellPicks(IReadOnlyList<SellPick> picks) => picks.Count == 0 ? null
        : new([.. picks.Where(p => !PickFails.ContainsKey(p.U)).Select(p => p.U)], [], picks.Where(p => PickFails.ContainsKey(p.U)).ToDictionary(p => p.U, p => PickFails[p.U]), 100);

    void Simulate()
    {
        var now = _clock.UtcNow;
        foreach (var e in _events.Where(e => e.at <= now).OrderBy(e => e.at).ToList())
        {
            _events.Remove(e);
            e.act();
        }
        if (_arriveAt is { } t && now >= t)
        {
            if (Map != _arriveMap) AutoOn = false; // changing map stops AUTO (as in the game)
            Map = _arriveMap!;
            _arriveAt = null;
            if (DeadlyMaps.Contains(Map)) { Deaths++; Hp = 0; AutoOn = false; Screen = GameScreen.Dead; }
        }
        var minutes = (now - _lastSim).TotalMinutes;
        _lastSim = now;
        SimulateDungeon(now, minutes);
        if (Screen == GameScreen.InGame && Map == AmbushMap && minutes > 0)
        {
            Hp = Math.Max(0, Hp - (int)((AutoOn ? AmbushDrainAutoOn : 3000) * minutes));
            if (Hp == 0) { Deaths++; AutoOn = false; Screen = GameScreen.Dead; }
        }
        if (_resting && RestHeals && Screen == GameScreen.InGame && minutes > 0)
            Hp = Math.Min(981, Hp + (int)(300 * minutes));
        if (Screen == GameScreen.InGame && AutoOn && Hp > 0 && FarmMaps.Contains(Map) && minutes > 0)
        {
            Exp += (ExpRates.TryGetValue(Map, out var er) ? er : 0.05) * minutes;
            Gold += (long)(40 * minutes);
            if (Loot is { } lt) Loot = lt + (LootRates.TryGetValue(Map, out var lr) ? lr : 0) * minutes;
            if (PotionRates.TryGetValue(Map, out var pr)) { _potAcc += pr * minutes; int n = (int)_potAcc; _potAcc -= n; RedPotions = Math.Max(0, RedPotions - n); }
        }
        if (Screen == GameScreen.InGame && AutoOn && Map == Camp && minutes > 0)
            Weight = Math.Max(0, Weight - 5);
    }

    /// <summary>บัฟนอกแถบสกิลที่ยังไม่ได้ติ๊ก "บัฟค้างไว้" ในเกม · BuffsStuck = ติ๊กแล้วไม่ติด</summary>
    public int? BuffsOff;
    public bool BuffsStuck;
    /// <summary>ชื่อตัวละครบน HUD อ่านไม่ได้ชั่วคราว</summary>
    public bool HideName;
    /// <summary>หน้าเลือกตัวส่งรายชื่อตัวละครตามลำดับช่องมาด้วย (เหมือนเกมจริง)</summary>
    public bool ShowCharNames;

    public Task<Observation> ObserveAsync(CancellationToken ct)
    {
        if (AutoOn && Map != Camp) _foughtAt = _clock.UtcNow;
        Simulate();
        if (PageHung) return Task.FromResult(new Observation { Screen = GameScreen.Blocked, Unreadable = true, BlockReason = "อ่านหน้าเกมไม่ได้: หน้าเกมไม่ตอบ" });
        var o = Screen switch
        {
            GameScreen.InGame or GameScreen.Summary => new Observation
            {
                Screen = Screen,
                MapName = RoomFlickerMap == Map && ++_flicker % 2 == 0 ? "ห้องบอส" : Map,
                MapId = Map,
                CharName = HideName ? null : Characters[Selected],
                Level = Level,
                BossKills = BossKills.GetValueOrDefault(Characters[Selected])?.ToDictionary(k => "id_" + k.Key, k => new BossKill(k.Key, k.Value)),
                WindowOpen = Screen == GameScreen.InGame && OpenWindow != null,
                Hp = Hp,
                HpMax = 981,
                ExpPercent = ExpMax ? 100 : Math.Round(Exp, 2),
                ExpMax = ExpMax,
                Gold = Gold,
                Weight = Weight,
                WeightMax = WeightMax,
                MinDurability = Durability,
                OthersOnMap = OthersOnMap,
                PageUpSeconds = PageLoadedAt is { } pl ? (long)(_clock.UtcNow - pl).TotalSeconds : null,
                InParty = InParty,
                BossesNear = BossesNear,
                FightingBoss = FightingBoss?.Id,
                FightingBossName = FightingBoss?.Name,
                SantaSeen = SantaSeen,
                MailOpen = MailOpen,
                SantaFight = SantaFight,
                BossNews = BossNews,
                Channel = Channel.ToString(),
                Boosts = BoostHave?.ToDictionary(kv => kv.Key, kv => new BoostInfo(kv.Value,
                    BoostUntil.TryGetValue(kv.Key, out var u) && u > _clock.UtcNow ? (int)Math.Ceiling((u - _clock.UtcNow).TotalSeconds) : 0)),
                Vit = Vit,
                AutoOn = AutoOn,
                Room = Room,
                AutoBuffsOff = BuffsOff,
                RedPotions = RedPotions,
                RedBySize = RedLarge is { } rl && RedPotions is { } rp ? new Dictionary<string, int> { ["red_m"] = rp - rl, ["red_l"] = rl } : null,
                LootValue = Loot is { } lv ? (long)lv : null,
            },
            GameScreen.Dead => new Observation { Screen = Screen, MapName = Map, Hp = 0, HpMax = 981, KilledBy = Killer, Room = Room },
            GameScreen.CharacterSelect => new Observation { Screen = Screen, SelectedCharacter = Characters[Selected], EnteringGame = EnterLocked, CharacterNames = ShowCharNames ? Characters : null },
            _ => new Observation { Screen = Screen },
        };
        return Task.FromResult(o);
    }

    public Task<CommandResult> ExecuteAsync(GameCommand command, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Commands.Add((_clock.UtcNow, command));
        if (Room != null) RoomCommands.Add(command);
        if (StopDuringShop && command is ShopTripCmd or BuySuppliesCmd)
        {
            StopDuringShop = false;
            throw new OperationCanceledException();
        }
        if (SlowClose != null && command is CloseWindowsCmd) return SlowCloseAsync(ct);
        var now = _clock.UtcNow;
        bool online = now >= _offlineUntil;
        CommandResult r = command switch
        {
            ApplyGameAutoCmd { Config.KeepBuffs: true } when BuffsOff > 0 && !BuffsStuck => Do(() => BuffsOff = 0),
            SelectServerCmd when Screen == GameScreen.ServerSelect => Do(() => Screen = GameScreen.Login),
            SubmitLoginCmd when Screen == GameScreen.Login && online => Do(() => Screen = GameScreen.CharacterSelect),
            NextCharacterCmd when Screen == GameScreen.CharacterSelect => Do(() => Selected = (Selected + 1) % Characters.Length),
            EnterGameCmd c when Screen == GameScreen.CharacterSelect =>
                Characters[Selected] != c.Character ? CommandResult.Fail("wrong character")
                : !online ? CommandResult.Success("server not ready")
                : Do(() => Screen = GameScreen.InGame),
            DismissSummaryCmd when Screen == GameScreen.Summary => Do(() => Screen = GameScreen.InGame),
            SetAutoCmd { On: true } when Screen == GameScreen.InGame && AutoBlocked => CommandResult.Fail("กด Z แล้ว AUTO ไม่เปิด"),
            SetAutoCmd c when Screen == GameScreen.InGame => Do(() => { AutoOn = c.On; if (c.On) _resting = false; }),
            TravelCmd c when Screen == GameScreen.InGame => Travel(c),
            HuntBossCmd when Screen == GameScreen.InGame && BossDownHere && (BossKilled || !BossVisible) => CommandResult.Success("เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว") with { BossDown = true },
            HuntBossCmd c when Screen == GameScreen.InGame && Bosses.FirstOrDefault(b => b.BossId == c.BossId) is { } hb =>
                BossHuntResult(hb),
            ClaimSeasonCmd c when Season?.Steps.FirstOrDefault(s => s.No == c.No) is { Claimable: true } cs => Do(() =>
            {
                SeasonClaims.Add(c.No);
                Season = Season! with { Steps = Season.Steps.Select(s => s.No == c.No ? s with { Claimable = false } : s).ToList() };
            }),
            LifeWorkCmd c when Screen == GameScreen.InGame => LifeWork(c),
            LifeStopCmd => Do(() => { if (LifeJob != null) LifeStops++; LifeJob = null; }),
            CloseWindowsCmd => CloseWindow(),
            // ปิด-เปิดเบราว์เซอร์: ตัวละครยังอยู่ที่เดิม หน้าเกมกลับมาที่หน้าเลือกตัว
            RestartBrowserCmd => Do(() => { BrowserRestarts++; PageHung &= !RestartFixesPage; PageLoadedAt = now; Screen = GameScreen.CharacterSelect; AutoOn = false; }),
            ReturnToCampCmd when Screen == GameScreen.Dead && Room?.Kind == Dungeons.Nightmare => Do(() => { Screen = GameScreen.InGame; Hp = 981; }),
            ReturnToCampCmd when Screen == GameScreen.Dead && Room != null => Do(() => { Screen = GameScreen.InGame; Hp = RespawnHp; LeaveRoom(); }),
            EnterDungeonCmd c when Screen == GameScreen.InGame => EnterDungeon(c),
            OpenDungeonChestCmd when Room is { ChestWaits: true } => Do(() => { Chests++; Room = Room with { ChestWaits = false }; }) with { Detail = "เศษเนื้อ x3" },
            LeaveDungeonCmd when Room != null => Do(LeaveRoom),
            ClaimNightmareBoxCmd when BagFull => CommandResult.Fail("กระเป๋าเต็ม"),
            ClaimNightmareBoxCmd when Dungeon != null => Do(() => Dungeon = Dungeon with { NightmareBox = 0 }),
            ReturnToCampCmd when Screen == GameScreen.Dead => Do(() => { Screen = GameScreen.InGame; Map = Camp; Hp = RespawnHp; }),
            BuySuppliesCmd when Screen == GameScreen.InGame && ShopWorks => Do(() => { RedPotions = 150; Map = Camp; Weight = 0; }),
            DrinkPotionCmd when Screen == GameScreen.InGame && RedPotions > 0 => Do(() => { RedPotions--; Hp = Math.Min(981, Hp + 400); }),
            RestCmd when Screen == GameScreen.InGame => Do(() => { _resting = true; RestPresses++; }),
            ReloadPageCmd => Do(() => { Reloads++; AutoBlocked &= !ReloadFixesAuto; Screen = GameScreen.CharacterSelect; AutoOn = false; EnterLocked = false; }),
            WarpToCampCmd when NoGoldForWarp => CommandResult.Fail(FailCodes.NoGold),
            WarpToCampCmd when WarpDoesNothing => CommandResult.Success(),
            ShopTripCmd when Map != Camp && NoGoldForWarp => CommandResult.Fail(FailCodes.NoGold) with { CampUnreachable = true },
            ShopTripCmd when Map != Camp && WarpDoesNothing => CommandResult.Fail("วาร์ปแล้วแต่ไม่ถึงแคมป์ใน 60 วิ") with { CampUnreachable = true },
            WalkToCampCmd when Screen == GameScreen.InGame => Do(() =>
            {
                AutoOn = false; _resting = false;
                if (!WalkHomeStuck) { _arriveAt = now + TimeSpan.FromSeconds(60); _arriveMap = Camp; }
            }) with { Walking = true },
            WarpToCampCmd when Screen == GameScreen.InGame => Do(() => { Map = Camp; AutoOn = false; _resting = false; }),
            SetArtsCmd when ArtSwapFails-- > 0 => CommandResult.Fail("เกมยังไม่ให้สลับการ์ด"),
            SetArtsCmd c when Arts != null => Do(() => Arts = Arts with { Slots = [.. Arts.Slots.Select((s, i) => i < c.Slots.Count && c.Slots[i] is { } w ? w : c.Slots.Contains(s) ? null : s)] }),
            PressArtsCmd c when Arts != null => Do(() => Arts = Arts with { Cards = [.. Arts.Cards.Select(x => c.Ids.Contains(x.Id) && !ArtDead.Contains(x.Id) && x.Used < Arts.UseDay ? x with { Used = x.Used + 1, Points = x.Points + 1 } : x)] }),
            WearSetCmd when SetInCombatAlways || SetNeedsCalm && _clock.UtcNow - _foughtAt < TimeSpan.FromSeconds(5) => CommandResult.Fail(Engine.SetInCombat),
            WearSetCmd when SetSwapFails-- > 0 => CommandResult.Fail("เกมยังไม่ให้สลับ"),
            WearSetCmd c when Screen == GameScreen.InGame => Do(() => WearSet(c.No)),
            SetAutoPotionCmd c when Screen == GameScreen.InGame => Do(() => AutoHp = c.HpFraction),
            UseBoostCmd c when Screen == GameScreen.InGame && BoostHave != null => Do(() =>
            {
                BoostsUsed.Add(c.Kind);
                BoostHave[c.Kind]--;
                if (!BoostServerSlow) BoostUntil[c.Kind] = _clock.UtcNow + TimeSpan.FromMinutes(30);
            }),
            ChangeChannelCmd when Screen == GameScreen.InGame && ChannelNoBetter =>
                CommandResult.Fail("ทุก CH มีคนอย่างน้อย 1 คน (ที่นี่คนอื่น 1 คน)") with { ChannelNoBetter = true },
            ChangeChannelCmd when Screen == GameScreen.InGame && ChannelHopCooldownSec > 0 =>
                CommandResult.Fail($"เกมให้ย้าย CH ห่างกัน 5 นาที (อีก {ChannelHopCooldownSec} วิ)") with { ChannelWaitSeconds = ChannelHopCooldownSec },
            ChangeChannelCmd ch when Screen == GameScreen.InGame => Do(() => { Map = Camp; AutoOn = false; _resting = false; _clock.Advance(TimeSpan.FromSeconds(ch.WaitSeconds)); Channel = int.TryParse(ch.TargetChannel, out var tc) ? tc : Channel + 1; ChannelHops++; OthersOnMap = 0; LastHopAt = _clock.UtcNow; LifeDepleted = false; }),
            WarpToFriendCmd wf when Screen == GameScreen.InGame && FriendWarpError != null => CommandResult.Fail(FriendWarpError),
            WarpToFriendCmd wf when Screen == GameScreen.InGame => Do(() =>
            {
                FriendWarps++;
                Map = FriendLocationMap ?? wf.TargetMap?.Name ?? Main;
                if (FriendLocationChannel is { } fc) Channel = fc;
                else if (int.TryParse(wf.TargetChannel, out var tc)) Channel = tc;
                AutoOn = true;
            }),
            SellPicksCmd when Screen == GameScreen.InGame && PickShopFails != null => CommandResult.Fail(PickShopFails),
            LootDropsCmd c when Screen == GameScreen.InGame => Do(() => { AutoOn = c.Stop; if (!c.Stop && BossDrops > 0 && !DropsStuck) BossDrops--; }) with { Loot = new(BossDrops, 0, 0) },
            DailyCmd when Screen == GameScreen.InGame => CommandResult.Success() with { Daily = new(new(now, null, []), [], null) },
            BuildCmd when Screen == GameScreen.InGame => CommandResult.Success() with { Build = new(new(now, Characters[Selected], "", 1, 1, null, 0, 0, [], [], [], []), [], null) },
            MailCmd when Screen == GameScreen.InGame => CommandResult.Success() with { Mail = new(new(now, null, []), [], 0, [], null) },
            CheckStoreCmd when Screen == GameScreen.InGame && PickShopFails != null => CommandResult.Fail(PickShopFails),
            CheckStoreCmd c when Screen == GameScreen.InGame => Do(() => { Map = Camp; AutoOn = false; _resting = false; }) with
            {
                Bag = new BagSnapshot { Character = "h" }, Deposit = c.Put is { } put ? new DepositResult(put.Count, []) : null,
            },
            MarketPostCmd c when Screen == GameScreen.InGame => Do(() => { MarketPosts.Add(c); Map = Camp; AutoOn = false; _resting = false; }) with { MarketPost = Post(c.Orders) },
            SellPicksCmd c when Screen == GameScreen.InGame => Do(() => { Map = Camp; AutoOn = false; _resting = false; }) with { PickSale = SellPicks(c.Picks), MarketPost = c.MarketOrders.Count > 0 ? Post(c.MarketOrders) : null },
            ShopTripCmd c when Screen == GameScreen.InGame && ShopWorks => Do(() =>
            {
                ShopTrips.Add(c.Plan);
                Map = Camp; AutoOn = false; _resting = false; Weight = WeightAfterShop;
                if (Loot is { } sold) { Gold += (long)sold; Loot = 0; }
                if (c.Plan.RepairBelowPercent > 0 && Durability < c.Plan.RepairBelowPercent) Durability = 100;
                RedPotions = c.Plan.Buy.Where(kv => kv.Key.StartsWith("red")).Sum(kv => kv.Value);
                if (RedLarge != null) RedLarge = c.Plan.Reserve.GetValueOrDefault("red_l");
            }) with { PickSale = SellPicks(c.Plan.Picks), MarketPost = c.Plan.MarketOrders.Count > 0 ? Post(c.Plan.MarketOrders) : null },
            _ => CommandResult.Success("ไม่มีผล"),
        };
        return Task.FromResult(r);
    }

    public List<LifeSpot>? LifeSpots { get; set; }
    public bool LifeDepleted { get; set; }
    public int ChannelHopCooldownSec { get; set; }
    public bool ChannelNoBetter { get; set; }

    public Task<IReadOnlyList<LifeSpot>?> ReadLifeSpotsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LifeSpot>?>(LifeSpots);

    public Task<SeasonInfo?> ReadSeasonAsync(CancellationToken ct) => Task.FromResult(Season);

    /// <summary>เซ็ตในเกม · SetsByMap = เซ็ตที่เกมจำไว้ของแต่ละแมป (สลับเองตอนเข้าแมป) · SetSwapFails = กี่ครั้งแรกที่เกมไม่ให้สลับ</summary>
    public List<WeaponSet>? Sets { get; set; }
    public Dictionary<string, int> SetsByMap { get; } = [];
    public int SetSwapFails { get; set; }
    /// <summary>กติกาจริงของเกม: สลับได้เมื่อไม่ได้ต่อสู้ 5 วินาที · AUTO เปิดนอกแคมป์ = ต่อสู้อยู่</summary>
    public bool SetNeedsCalm { get; set; }
    public bool SetInCombatAlways { get; set; }
    DateTimeOffset _foughtAt;
    string? _setMap;
    public int? SetWorn => Sets?.First(s => s.On).No;
    void WearSet(int no) { Sets = [.. Sets!.Select(s => s with { On = s.No == no })]; SetsByMap[Map] = no; }
    /// <summary>สมุดวิชามอน · ArtDead = กดแล้วแต้มไม่ขึ้น</summary>
    public ArtBook? Arts { get; set; }
    public HashSet<string> ArtDead { get; } = [];
    public int ArtSwapFails { get; set; }
    public Task<ArtBook?> ReadArtBookAsync(CancellationToken ct) => Task.FromResult(Arts);

    public Task<IReadOnlyList<WeaponSet>?> ReadWeaponSetsAsync(CancellationToken ct)
    {
        if (Sets != null && _setMap != Map) { _setMap = Map; if (SetsByMap.TryGetValue(Map, out var no)) WearSet(no); }
        return Task.FromResult<IReadOnlyList<WeaponSet>?>(Sets);
    }

    public Task<IReadOnlyList<BossInfo>?> ReadBossesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BossInfo>?>(Bosses.Count > 0 ? Bosses.ToList() : null);

    public Task<MapAdvice?> ReadMapAdviceAsync(MapRef target, CancellationToken ct)
    {
        AdviceReads++;
        Commands.Add((_clock.UtcNow, new CloseWindowsCmd())); // opening the map counts as input
        return Task.FromResult(Advice);
    }

    CommandResult Travel(TravelCmd c)
    {
        if (FailTravelTo.Contains(c.Map.Name)) return CommandResult.Fail("วาร์ปไป " + c.Map.Name + " ไม่ได้: เลือกหมุด ไม่ติด");
        if (AlwaysFailTravel || _travelFailuresLeft > 0)
        {
            _travelFailuresLeft = Math.Max(0, _travelFailuresLeft - 1);
            return CommandResult.Fail("ไม่เห็นปุ่มวาร์ป/นำทาง");
        }
        if (!MapLevels.TryGetValue(c.Map.Name, out var lv)) return CommandResult.Fail(FailCodes.MapNotFound);
        if (c.MinLevel is { } min && c.MaxLevel is { } max && (lv.lo < min || lv.hi > max))
            return CommandResult.Fail(FailCodes.LevelOutOfRange);
        _resting = false;
        if (c.FromField && Unvisited.Contains(c.Map.Name)) return CommandResult.Fail(FailCodes.NoWarp);
        if (c.FromField && NoGoldForWarp) return CommandResult.Fail(FailCodes.NoGold);
        if (Unvisited.Remove(c.Map.Name) | NoGoldForWarp) // เงินไม่พอค่าวาร์ป = เดินไปเองแบบแมปที่ยังไม่เคยไป
        {
            // วาร์ปไปจุดใกล้สุดแล้วเดินต่อ: ระหว่างเดินอยู่แมปทางผ่าน AUTO ปิด
            Walks++;
            Map = RouteMap; AutoOn = false;
            if (SummaryOnWalk) Screen = GameScreen.Summary;
            _arriveAt = _clock.UtcNow + TimeSpan.FromSeconds(150);
            _arriveMap = c.Map.Name;
            return CommandResult.Success("เดิน") with { Walking = true };
        }
        if (_arriveDetour != null && c.Map.Name == Main)
        {
            // Warp lands on the route map first; the walk takes a while.
            Map = _arriveDetour;
            _arriveAt = _clock.UtcNow + TimeSpan.FromSeconds(60);
            _arriveMap = c.Map.Name;
            return CommandResult.Success();
        }
        _arriveAt = _clock.UtcNow + TimeSpan.FromSeconds(20);
        _arriveMap = c.Map.Name;
        return CommandResult.Success();
    }

    /// <summary>ตัวทำอาชีพเสริม: อยู่แคมป์ = เดินไปฟาร์มหิ่งห้อย (30 วิ) · อยู่ฟาร์ม = ทำ 1 ชิ้นต่อคำสั่ง · ที่อื่น = ให้กลับแคมป์ก่อน</summary>
    CommandResult LifeWork(LifeWorkCmd c)
    {
        var targetMap = c.MapId is null or "homefarm"
            ? LifeFarm
            : LifeSpots?.FirstOrDefault(s => s.MapId == c.MapId)?.MapName ?? LifeFarm;
        if (targetMap == LifeFarm && Map == Camp)
        {
            AutoOn = false;
            LifeJob = c.Skill;
            if (_arriveAt == null || _arriveMap != LifeFarm) { _arriveAt = _clock.UtcNow + TimeSpan.FromSeconds(30); _arriveMap = LifeFarm; }
            return CommandResult.Success("เดินไปฟาร์มหิ่งห้อย") with { LifeState = "walk" };
        }
        if (Map != targetMap) return CommandResult.Success("กลับแคมป์ก่อน") with { LifeState = "need-camp" };
        LifeJob = c.Skill;
        AutoOn = false;
        if (LifeDepleted)
            return CommandResult.Success("รอสายแร่เกิดใหม่") with { LifeState = "wait", LifeLevels = new Dictionary<string, int>(LifeLv), LifeDepleted = true };
        _lifeWorks[c.Skill] = _lifeWorks.GetValueOrDefault(c.Skill) + 1;
        if (_lifeWorks[c.Skill] % 3 == 0) LifeLv[c.Skill] = LifeLv.GetValueOrDefault(c.Skill, 1) + 1;
        var need = c.Skill == "cook" && CookNeed is { } n && LifeLv.GetValueOrDefault(n.Skill) < n.Lv ? n : null;
        if (need == null && Season?.Current is { } st && st.Kind == c.Skill)
        {
            var have = st.Have + 1;
            Season = Season with { Steps = Season.Steps.Select(s => s.No == st.No ? s with { Have = have, Done = have >= s.Need, Claimable = have >= s.Need } : s).ToList() };
        }
        return CommandResult.Success(need == null ? "ทำอยู่" : "รอผักโต") with { LifeState = need == null ? "work" : "wait", LifeLevels = new Dictionary<string, int>(LifeLv), LifeNeed = need };
    }

    int _bossCalls;
    CommandResult BossHuntResult(BossInfo hb)
    {
        AutoOn = true;
        BossHunts++;
        bool seen = BossVisible && !BossKilled && Map == (BossOnMap ?? hb.MapName);
        bool walk = !seen && BossSpotWander && _bossCalls++ % 2 == 1;
        return CommandResult.Success() with { BossSeen = seen, BossHpPercent = BossHp, Walking = walk, BossAtSpot = !seen && !walk };
    }

    static CommandResult Do(Action a)
    {
        a();
        return CommandResult.Success();
    }
}
