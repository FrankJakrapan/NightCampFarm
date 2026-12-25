namespace NightCamp.Core;

/// <summary>
/// ลงดันเจี้ยน: ทำธุระที่แคมป์ให้เสร็จ → เข้าห้องผ่านหน้าต่างของเกม → เปิด AUTO (AUTO ของเกมเดินไปทีละโซนจนถึงบอสเอง) → เปิดหีบ → ออก
/// วนจนรอบของวันหมด แล้วกลับไปฟาร์มตามปกติ · ขึ้นวันใหม่เที่ยงคืนเวลาไทย
/// อยู่ในห้อง = งานอื่นรอหมด (ไปร้าน ย้ายแมป ล่าบอส วาร์ปกลับแคมป์) ออกกลางทางคือเสียรอบฟรี
/// </summary>
public sealed partial class Engine
{
    /// <summary>ล้มบอสแล้วอยู่เก็บของที่ดรอปก่อนออก (ห้องเปิดต่อราว 60 วิ)</summary>
    static readonly TimeSpan DungeonLootTime = TimeSpan.FromSeconds(25);
    static readonly TimeSpan DungeonOutGrace = TimeSpan.FromSeconds(12);
    static readonly TimeSpan DungeonEnterWait = TimeSpan.FromSeconds(60);

    bool _dungeonRefresh = true;
    DateTimeOffset? _dungeonReadAt;
    /// <summary>เข้าไม่ได้ (เกมปฏิเสธ/กดไม่ติด): ลองใหม่เมื่อไหร่</summary>
    DateTimeOffset? _dungeonRetryAt;
    int _dungeonRefused;
    DateTimeOffset? _dungeonWarpAt;
    int _dungeonDrinks;
    /// <summary>ยาแดงน้อยกว่าที่ตั้งไว้สำหรับลงดัน: ให้ขั้นไปร้านซื้อก่อน</summary>
    bool _dungeonShop;
    (int Count, DateTimeOffset At)? _nightmareClaim;
    bool _inParty;

    public void RequestDungeonRefresh() => _dungeonRefresh = true;

    void ForgetDungeon()
    {
        _dungeonRefresh = true; _dungeonReadAt = _dungeonRetryAt = _dungeonWarpAt = null;
        _dungeonRefused = _dungeonDrinks = 0; _dungeonShop = _inParty = false; _nightmareClaim = null;
    }

    async Task MaybeReadDungeonsAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        NewDungeonDay(now);
        if (o.Room != null) return;
        // เกมเพิ่งเข้า ยังไม่บอกว่าดันเปิดไหม: อ่านซ้ำเร็วหน่อย
        var gap = State.Dungeon is { } d && (d.DailyOpen || d.NightmareOpen) ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(1);
        if (!_dungeonRefresh && _dungeonReadAt is { } t && now - t < gap) return;
        _dungeonReadAt = now;
        _dungeonRefresh = false;
        if (await _game.ReadDungeonsAsync(ct) is not { } got) return;
        State.Dungeon = got;
        State.DungeonUtc = now;
    }

    void NewDungeonDay(DateTimeOffset now)
    {
        var day = Dungeons.DayOf(now);
        if (State.DungeonDay == day) return;
        State.DungeonDay = day;
        State.DungeonToday = [];
        _dungeonRefresh = true;
        _dungeonRetryAt = null;
    }

    static string TallyKey(string kind, string? tier) => kind == Dungeons.Nightmare ? Dungeons.Nightmare : tier ?? "?";
    DungeonTally Tally(string key) => State.DungeonToday.TryGetValue(key, out var t) ? t : State.DungeonToday[key] = new();
    /// <summary>วันนี้ไม่ผ่านครบที่ตั้งไว้แล้ว: ไม่ลงระดับนี้อีกจนขึ้นวันใหม่</summary>
    bool DungeonGaveUp(string key) => State.DungeonToday.TryGetValue(key, out var t) && t.Failed >= Math.Max(1, _s.DungeonMaxFails);

    /// <summary>รอบถัดไปที่ควรลงตอนนี้: รอบฟรีจากง่ายไปยาก → ใช้ตั๋วจากยากไปง่าย → แดนฝันร้าย · null = ไม่มีแล้ว</summary>
    EnterDungeonCmd? NextDungeon(Observation o, DateTimeOffset now)
    {
        // (ค่าที่จำไว้จากรอบก่อนหรือเมื่อวาน ใช้ตัดสินไม่ได้)
        if (State.Dungeon is not { } d || State.DungeonUtc is not { } at || now - at > TimeSpan.FromMinutes(15)) return null;
        if (_s.DungeonOn && d.DailyOpen)
        {
            var mine = d.Daily.Where(t => _s.DungeonTiers.Contains(t.Key) && !t.Low && !DungeonGaveUp(t.Key)).ToList();
            if (mine.FirstOrDefault(t => t.CanEnter) is { } free) return new(Dungeons.Daily, free.Key);
            if (d.DailyTickets > 0 && mine.LastOrDefault(t => t.CanTicket && t.TicketsUsed < _s.DungeonTicketsPerTier) is { } paid)
                return new(Dungeons.Daily, paid.Key, UseTicket: true);
        }
        // (อยู่ในปาร์ตี้: เกมให้หัวหน้าเรียกตี้และทุกคนกดพร้อมก่อน แอปทำแทนคนอื่นไม่ได้)
        if (_s.NightmareOn && d.NightmareOpen && !d.NightmareLow && !o.InParty && !DungeonGaveUp(Dungeons.Nightmare)
            // กล่องเต็มเกมไม่ให้เข้า: กลับแคมป์ไปรับของก่อน · เพิ่งรับแล้วยังเต็ม (กระเป๋าไม่ว่าง) = รอ
            && (d.NightmareBox < d.NightmareBoxLimit || !NightmareClaimTried(d.NightmareBox, now)))
        {
            int tier = Math.Clamp(_s.NightmareTier, 1, Dungeons.NightmareTiers), done = State.DungeonToday.GetValueOrDefault(Dungeons.Nightmare)?.Runs ?? 0;
            if (done < _s.NightmareRuns && d.NightmareTickets - tier >= Math.Max(0, _s.NightmareKeepTickets))
                return new(Dungeons.Nightmare, tier.ToString(), Dungeons.Scenes.Any(x => x.Key == _s.NightmareScene) ? _s.NightmareScene : Dungeons.Scenes[done % Dungeons.Scenes.Count].Key);
        }
        return null;
    }

    /// <summary>นอกห้อง: ถึงคิวลงดันไหม ถ้าถึงก็เตรียมตัวแล้วเข้า · null = ไม่มีอะไรต้องทำ ให้งานอื่นทำต่อ</summary>
    async Task<TickReport?> MaybeDungeonAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        _dungeonShop = false;
        _inParty = o.InParty;
        if (!_s.DungeonOn && !_s.NightmareOn || o.Room != null) return null;
        if (_boss != null || State.TestQueue != null || State.Pending != null || State.RestUntilUtc is { } rest && now < rest) return null;
        if (await MaybeClaimNightmareAsync(o, now, ct) is { } claimed) return claimed;
        if (_dungeonRetryAt is { } retry && now < retry || NextDungeon(o, now) is not { } want) return null;
        if (FightBossHold(o, now) != null) return null;
        var head = $"ลงดันเจี้ยน: {Dungeons.Name(want.Kind, want.Tier)}";
        if (State.LifeJob != null) await StopLifeAsync("ไปลงดันเจี้ยน", ct);

        // ธุระที่แคมป์ก่อน (ซื้อยา ขายของ ซ่อม): เข้าห้องแล้วออกมาทำไม่ได้
        if (_storeCheck || SellPicksStep(o, now) != null || MarketStep(o, now) != null) return null;
        _dungeonShop = _s.BuyPotions && RedLeft(o) is { } red && red < Math.Min(_s.DungeonMinRed, _s.BuyRedTo);
        bool canShop = State.LastShopUtc is not { } shop || now - shop >= TimeSpan.FromMinutes(_s.ShopRetryMinutes);
        if (_dungeonShop && !canShop)
        {
            // เพิ่งไปร้านมาแล้วยายังไม่ถึง (เงินไม่พอ): ไม่เข้าไปเสียรอบ และไม่วนไปร้านซ้ำ
            _dungeonShop = false;
            DungeonRefused($"ไม่ได้ลงดันเจี้ยน: ยาแดงเหลือ {RedLeft(o)} ไปร้านแล้วยังไม่ถึง {Math.Min(_s.DungeonMinRed, _s.BuyRedTo)} ขวด", now);
            return null;
        }
        if (canShop && ShopReason(o) != null || LowRed(o) || AutoStoppedByWeight(o) != null) return null;

        if (!IsCamp(o.MapName))
        {
            if (CampWarpBlocked(now)) return null;
            if (_dungeonWarpAt is { } w && now - w < TimeSpan.FromSeconds(45)) return Report(o, $"{head} · รอวาร์ปถึงแคมป์", null);
            _dungeonWarpAt = now;
            if (State.FarmingMap != null) EndFarm("ไปลงดันเจี้ยน");
            var wc = new WarpToCampCmd(_s.CampMap);
            var wr = await _game.ExecuteAsync(wc, ct);
            _log.Write("dungeon", new { action = "warp_camp", map = o.MapName, ok = wr.Ok, detail = wr.Detail });
            if (wr.WarpCost is > 0) _log.Write("warp", new { to = _s.CampMap, from = o.MapName, cost = wr.WarpCost.Value, ok = wr.Ok, detail = wr.Detail });
            if (!wr.Ok) CampWarpFailed(wr.Detail ?? "วาร์ปไม่ได้", false, now);
            return Report(o, $"{head} · วาร์ปกลับแคมป์ก่อน (AUTO สู้อยู่จนวาร์ปลง)", wc);
        }
        _dungeonWarpAt = null;
        if (o.HpPercent is { } hp && hp < _s.MinTravelHpPercent && o.RedPotions is > 0 && _dungeonDrinks < 6)
        {
            _dungeonDrinks++;
            var drink = new DrinkPotionCmd();
            await _game.ExecuteAsync(drink, ct);
            return Report(o, $"{head} · HP {hp:0}% กินยาแดงก่อนเข้า", drink);
        }
        _dungeonDrinks = 0;

        if (State.FarmingMap != null) EndFarm("ไปลงดันเจี้ยน");
        State.Baseline = null;
        State.LastProgressUtc = now;
        State.DungeonRun = new() { Kind = want.Kind, Tier = want.Tier, Scene = want.Scene, Ticket = want.UseTicket, StartUtc = now };
        var r = await _game.ExecuteAsync(want, ct);
        _log.Write("dungeon", new { action = "enter", kind = want.Kind, tier = want.Tier, scene = want.Scene, ticket = want.UseTicket, ok = r.Ok, detail = r.Detail });
        if (r.Ok) { _dungeonRefused = 0; return Report(o, head + (want.UseTicket ? " · ใช้ตั๋วรีดัน 1 ใบ" : ""), want); }
        State.DungeonRun = null;
        DungeonRefused($"เข้า{Dungeons.Name(want.Kind, want.Tier)}ไม่ได้: {r.Detail}", now);
        return Report(o, $"{head} · เข้าไม่ได้ ({r.Detail}) ลองใหม่ {ToLocal(_dungeonRetryAt!.Value):HH:mm}", want);
    }

    /// <summary>เข้าไม่ได้: กลับไปฟาร์มก่อน ลองใหม่อีก 5 นาที · ครบ 3 ครั้งติดกันรอ 1 ชั่วโมง (ไม่วาร์ปไปมาทั้งวัน)</summary>
    void DungeonRefused(string why, DateTimeOffset now)
    {
        _dungeonRetryAt = now + TimeSpan.FromMinutes(++_dungeonRefused >= 3 ? 60 : 5);
        _dungeonRefresh = true;
        _log.Problem("dungeon-enter", why);
    }

    bool NightmareClaimTried(int box, DateTimeOffset now) => _nightmareClaim is { } c && c.Count == box && now - c.At < TimeSpan.FromMinutes(30);

    /// <summary>หีบแดนฝันร้ายเก็บไว้ในกล่องรางวัล (เต็ม 20 = เข้าไม่ได้): อยู่แคมป์แล้วมีของก็รับ · รับไม่หมด (กระเป๋าเต็ม) ลองใหม่อีก 30 นาที</summary>
    async Task<TickReport?> MaybeClaimNightmareAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.NightmareOn || !IsCamp(o.MapName) || State.Dungeon is not { NightmareBox: > 0 and var box }) return null;
        if (NightmareClaimTried(box, now)) return null;
        var cmd = new ClaimNightmareBoxCmd();
        var r = await _game.ExecuteAsync(cmd, ct);
        _nightmareClaim = r.Ok ? null : (box, now);
        _log.Write("dungeon", new { action = "claim_box", box, ok = r.Ok, detail = r.Detail });
        _dungeonRefresh = true;
        return Report(o, $"รับของในกล่องรางวัลแดนฝันร้าย {box} หีบ" + (r.Ok ? "" : $" · {r.Detail}"), cmd);
    }

    /// <summary>
    /// อยู่ในห้องดัน หรือเพิ่งออกมา · ทำงานก่อนขั้นอื่นทั้งหมด (คำสั่งค้าง เวลาพัก ไปร้าน เดินทาง) null = ไม่เกี่ยวกับดัน
    /// เข้าห้องเองด้วยมือก็ดูแลให้เหมือนกัน: ไม่งั้นขั้นเดินทางจะวาร์ปออกเพราะไม่ใช่แมปฟาร์ม
    /// </summary>
    async Task<TickReport?> DungeonRoomAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (o.Screen is not (GameScreen.InGame or GameScreen.Dead) || State.HaltReason != null) return null;
        if (o.Room is not { } room) return State.DungeonRun is { } left ? DungeonOutside(o, left, now) : null;

        if (State.DungeonRun is not { } run || run.Kind != room.Kind)
            State.DungeonRun = run = new() { Kind = room.Kind, Tier = room.Tier, StartUtc = now };
        if (run.EnteredUtc == null)
        {
            run.EnteredUtc = now;
            if (State.FarmingMap != null) EndFarm("อยู่ในดันเจี้ยน");
            _log.Write("dungeon", new { action = "start", kind = run.Kind, tier = room.Tier ?? run.Tier, map = o.MapName });
        }
        run.Tier = room.Tier ?? run.Tier;
        run.OutSinceUtc = null;
        State.Pending = null;
        State.Baseline = null;
        State.IdleSinceUtc = State.OffTargetSinceUtc = null;
        State.LastProgressUtc = now;
        var head = Dungeons.Name(run.Kind, run.Tier);
        if (ObserveOnly) return Report(o, $"[ดูอย่างเดียว] {head} · {RoomText(room)}", null, observeOnly: true);

        if (o.IsDead)
        {
            NoteDungeonDeath(o, run);
            if (o.Screen != GameScreen.Dead) return Report(o, $"{head} · หมดแรง รอเกิดใหม่", null);
            var back = new ReturnToCampCmd();
            await _game.ExecuteAsync(back, ct);
            return Report(o, $"{head} · หมดแรงครั้งที่ {run.Deaths}" + (run.Kind == Dungeons.Nightmare ? " · ฟื้นที่ทางเข้าแล้วสู้ต่อ" : " · กลับค่าย"), back);
        }
        State.DeadNoted = false;

        if (room.Cleared)
        {
            if (run.ClearedUtc == null)
            {
                run.ClearedUtc = now;
                _log.Write("dungeon", new { action = "clear", kind = run.Kind, tier = run.Tier, minutes = Math.Round((now - run.EnteredUtc.Value).TotalMinutes, 1), deaths = run.Deaths });
            }
            var since = now - run.ClearedUtc.Value;
            if (room.ChestWaits && run.Kind == Dungeons.Daily)
            {
                var open = new OpenDungeonChestCmd();
                var or = await _game.ExecuteAsync(open, ct);
                if (or.Ok) { run.ChestOpened = true; run.Loot = or.Detail; }
                _log.Write("dungeon", new { action = "chest", kind = run.Kind, tier = run.Tier, ok = or.Ok, detail = or.Detail });
                return Report(o, $"{head} · ล้มบอสแล้ว เปิดหีบ" + (or.Detail is { Length: > 0 } got ? $" ({got})" : ""), open);
            }
            if (since >= DungeonLootTime && !room.ChestWaits)
            {
                var leave = new LeaveDungeonCmd();
                var lr = await _game.ExecuteAsync(leave, ct);
                if (!lr.Ok) _log.Write("dungeon", new { action = "leave", ok = false, detail = lr.Detail });
                return Report(o, $"{head} · ผ่านแล้ว กลับออกไป", leave);
            }
        }

        if (o.WindowOpen)
        {
            var close = new CloseWindowsCmd();
            await _game.ExecuteAsync(close, ct);
            return Report(o, $"{head} · ปิดหน้าต่างที่บังอยู่", close);
        }
        if (!o.AutoOn)
        {
            var on = new SetAutoCmd(true);
            var ar = await _game.ExecuteAsync(on, ct);
            if (!ar.Ok) _log.Problem("dungeon-auto", $"{head}: เปิด AUTO ไม่ได้ ({ar.Detail})");
            return Report(o, $"{head} · เปิด AUTO" + (ar.Ok ? "" : $" ไม่ได้ ({ar.Detail})"), on);
        }
        return Report(o, $"{head} · {RoomText(room)}", null);
    }

    static string RoomText(DungeonRoom r)
    {
        var left = r.LeftSeconds is { } s ? $" · เหลือเวลา {s / 60}:{s % 60:00}" : "";
        var falls = r.Falls > 0 && r.MaxFalls > 0 ? $" · ล้ม {r.Falls}/{r.MaxFalls}" : "";
        return (r.Cleared ? "ล้มบอสแล้ว เก็บของ" : r.Prep ? "เตรียมตัว รอเริ่ม"
            : r.Need == 0 ? "รอข้อมูลห้องจากเกม"
            : r.Boss ? (r.Kind == Dungeons.Nightmare ? "สู้จ่าฝูง" : "สู้บอสท้ายดัน")
            : (r.Zones > 0 ? $"โซน {r.Zone}/{r.Zones} " : "") + $"ฆ่ามอน {r.Kills}/{r.Need}") + falls + left;
    }

    void NoteDungeonDeath(Observation o, DungeonRun run)
    {
        if (State.DeadNoted) return;
        State.DeadNoted = true;
        run.Deaths++;
        // ไม่นับเป็นความผิดของแมปฟาร์ม (ไม่ย้ายแมป ไม่พัก) ดันนับของมันเอง
        _log.Write("dead", new { map = o.MapName ?? _lastAlive?.MapName, goal = "Dungeon", cause = "ลงดันเจี้ยน", by = o.KilledBy?.Name, by_lv = o.KilledBy?.Lv, by_kind = o.KilledBy?.Kind });
    }

    /// <summary>กดเข้าแล้วยังไม่เห็นห้อง หรือออกจากห้องมาแล้ว</summary>
    TickReport? DungeonOutside(Observation o, DungeonRun run, DateTimeOffset now)
    {
        var head = Dungeons.Name(run.Kind, run.Tier);
        if (run.EnteredUtc is not { } entered)
        {
            if (now - run.StartUtc < DungeonEnterWait && !o.IsDead) return Report(o, $"{head} · รอเข้าห้อง", null);
            State.DungeonRun = null;
            _log.Write("dungeon", new { action = "enter_lost", kind = run.Kind, tier = run.Tier, map = o.MapName });
            DungeonRefused($"กดเข้า{head}แล้วไม่ถึงห้อง", now);
            return null;
        }
        // ตายในห้อง เกมย้ายกลับค่ายก่อนแอปทันเห็นว่าตาย: นับเป็นของดัน แล้วให้ขั้นปกติกดกลับค่ายต่อ
        if (o.IsDead) { NoteDungeonDeath(o, run); return null; }
        run.OutSinceUtc ??= now;
        if (now - run.OutSinceUtc < DungeonOutGrace) return Report(o, $"{head} · กำลังออกจากห้อง", null);

        bool ok = run.ClearedUtc != null;
        var why = ok ? "ผ่าน" : run.Deaths > 0 ? "ไม่ผ่าน: ตาย" : "ไม่ผ่าน: หมดเวลาหรือหลุดจากห้อง";
        var minutes = Math.Round(((run.ClearedUtc ?? run.OutSinceUtc.Value) - entered).TotalMinutes, 1);
        var tally = Tally(TallyKey(run.Kind, run.Tier));
        tally.Runs++;
        if (ok) tally.Cleared++; else tally.Failed++;
        tally.Last = $"{ToLocal(now):HH:mm} {why} ({minutes:0.#} นาที)";
        _log.Write("dungeon", new { action = "end", kind = run.Kind, tier = run.Tier, scene = run.Scene, ticket = run.Ticket, ok, why, minutes, deaths = run.Deaths, loot = run.Loot });
        State.DungeonRun = null;
        _dungeonRefresh = true;
        if (!ok) _log.Problem("dungeon-fail", $"{head} {why}" + (DungeonGaveUp(TallyKey(run.Kind, run.Tier)) ? " · ไม่ลงระดับนี้อีกจนขึ้นวันใหม่" : ""));
        return Report(o, $"{head} · {why} ใช้เวลา {minutes:0.#} นาที", null);
    }

    /// <summary>บรรทัดสถานะดันเจี้ยนบนแดชบอร์ด (null = ปิดอยู่)</summary>
    public string? DungeonStatus()
    {
        if (!_s.DungeonOn && !_s.NightmareOn) return null;
        if (State.DungeonRun is { EnteredUtc: not null } run) return $"กำลังลง{Dungeons.Name(run.Kind, run.Tier)}";
        if (State.Dungeon is not { } d) return "รออ่านจากเกม";
        var parts = new List<string>();
        if (_s.DungeonOn)
            parts.Add(!d.DailyOpen ? "ดันรายวันยังไม่เปิด" : "เหลือรอบวันนี้ " + string.Join(" · ", d.Daily.Where(t => _s.DungeonTiers.Contains(t.Key))
                .Select(t => $"{Dungeons.TierName(t.Key)} " + (t.Low ? $"(ต้อง Lv {t.MinLv})" : DungeonGaveUp(t.Key) && t.Left > 0 ? $"{t.Left} (ไม่ผ่าน พักถึงพรุ่งนี้)" : t.Left.ToString()))));
        if (_s.NightmareOn)
            parts.Add(!d.NightmareOpen ? "แดนฝันร้ายยังไม่เปิด" : _inParty ? "แดนฝันร้าย: ออกจากปาร์ตี้ก่อน แอปถึงจะเข้าให้" : d.NightmareLow ? $"แดนฝันร้ายต้อง Lv {Dungeons.NightmareMinLv}"
                : $"แดนฝันร้าย {State.DungeonToday.GetValueOrDefault(Dungeons.Nightmare)?.Runs ?? 0}/{_s.NightmareRuns} รอบ (ตั๋ว {d.NightmareTickets} ใบ)"
                    + (d.NightmareBox >= d.NightmareBoxLimit ? " กล่องรางวัลเต็ม" : ""));
        if (_dungeonRetryAt is { } at && _clock.UtcNow < at) parts.Add($"เข้าไม่ได้ ลองใหม่ {ToLocal(at):HH:mm}");
        return string.Join(" · ", parts);
    }
}
