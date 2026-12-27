using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>เมนูทดสอบแมป EXP: เลือกแมปที่จะลอง เรียงผล ตั้งแมปหลัก/สำรอง และทดสอบจริงในโลกจำลอง</summary>
public sealed class ExpTestMenuTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-exptest-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly DateTimeOffset Start = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);

    public ExpTestMenuTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static MapInfo M(string name, int lo, int hi, int? exp = null, string? blocked = null, string region = "ภูมิภาค") =>
        new(region, name, lo, hi) { ExpPct = exp, Blocked = blocked, Id = name };

    [Fact]
    public void Pick_Auto_UsesLevelWindow_GameExpFirst_TwoPerBand()
    {
        var s = new AppSettings { EasierMapMaxLevelBelow = 10, ExpTestMaps = 4 };
        var book = new List<MapInfo>
        {
            M("ง่ายเกิน", 50, 60, 100), M("พอดี A", 80, 90, 80), M("พอดี B", 80, 90, 95), M("พอดี C", 80, 90, 99),
            M("โหดเกิน", 90, 99, 100), M("เข้าไม่ได้", 85, 92, 100, "ต้องขุดแร่ Lv 30"), M("ลานกองไฟ", 1, 90, 100), M("ต่ำนิด", 75, 85, 70),
        };
        var q = ExpTestPlan.Pick(book, s, 90, null);
        // Lv 90: มอนตัวสูงสุด 80–94 · ช่วง 80–90 ไม่เกิน 2 แมป (EXP ที่นี่มากก่อน) · ไม่เอาแมปเข้าไม่ได้/แคมป์
        Assert.Equal(["พอดี C", "พอดี B", "ต่ำนิด"], q.Select(m => m.Name));
    }

    [Fact]
    public void Pick_Auto_CustomLevelRange_And_MeasuredStatsBreakTies()
    {
        var s = new AppSettings { ExpTestLvOn = true, ExpTestLvMin = 60, ExpTestLvMax = 70, ExpTestMaps = 10 };
        var book = new List<MapInfo> { M("A", 50, 65), M("B", 55, 68), M("C", 60, 75), M("D", 40, 55) };
        var stats = new Dictionary<string, MapStat> { ["A"] = new() { Minutes = 30, Exp = 20 } };
        var q = ExpTestPlan.Pick(book, s, 90, stats);
        Assert.Equal(["A", "B"], q.Select(m => m.Name)); // ไม่มี EXP ที่นี่: แมปที่เคยฟาร์มได้ดีก่อน · C (75) เกินช่วง · D (55) ต่ำกว่าช่วง
    }

    [Fact]
    public void Pick_List_KeepsOrder_SkipsBlockedAndUnknown()
    {
        var s = new AppSettings { ExpTestMaps = 2, ExpTestList = ["B", "ไม่มีในเกม", "X", "A"] };
        var book = new List<MapInfo> { M("A", 50, 60), M("B", 90, 99), M("X", 70, 80, blocked: "เหมืองปิดอยู่") };
        Assert.Equal(["B", "A"], ExpTestPlan.Pick(book, s, 40, null).Select(m => m.Name));
    }

    [Fact]
    public void Pick_TickedFirst_ThenAppFillsUpToCount()
    {
        var s = new AppSettings { EasierMapMaxLevelBelow = 10, ExpTestMaps = 3, ExpTestList = ["ต่ำนิด"] };
        var book = new List<MapInfo> { M("พอดี A", 80, 90, 80), M("พอดี B", 80, 90, 95), M("ต่ำนิด", 75, 85, 70), M("ง่ายเกิน", 50, 60, 100) };
        // ติ๊กไว้ 1 แมป (ทดสอบก่อน) แอปเลือกเพิ่มอีก 2 แมปจนครบ 3 · แมปที่ติ๊กไม่ซ้ำ
        Assert.Equal(["ต่ำนิด", "พอดี B", "พอดี A"], ExpTestPlan.Pick(book, s, 90, null).Select(m => m.Name));
        s.ExpTestList = []; s.ExpTestMaps = 1; // ตั้งแค่จำนวนแมป ที่เหลือแอปเลือกเอง
        Assert.Equal(["พอดี B"], ExpTestPlan.Pick(book, s, 90, null).Select(m => m.Name));
    }

    /// <summary>แนะนำ 1–7 อยู่ช่วงเลเวลเดียวกัน (2 เข้าไม่ได้) · แอป A–C คือที่แอปเลือกเอง</summary>
    static List<MapInfo> RankedBook() =>
    [
        .. Enumerable.Range(1, 7).Select(i => M($"แนะนำ {i}", 70, 81, 50 - i, i == 2 ? "ต้องขุดแร่" : null) with { Rank = i }),
        M("แอป A", 84, 92, 99), M("แอป B", 80, 90, 98), M("แอป C", 82, 91, 97), M("ติ๊ก", 75, 85, 10),
    ];

    [Fact]
    public void Pick_AddsTopFiveGameMaps_AndKeepsTheAppsOwnPicks()
    {
        var s = new AppSettings { EasierMapMaxLevelBelow = 10, ExpTestMaps = 4, ExpTestList = ["ติ๊ก"] };
        var book = RankedBook();
        string[] Names() => [.. ExpTestPlan.Pick(book, s, 90).Select(m => m.Name)];
        string[] app = [.. ExpTestPlan.Pick([.. book.Select(m => m with { Rank = null })], s, 90).Select(m => m.Name)];
        Assert.Equal(["ติ๊ก", "แอป A", "แอป B", "แอป C"], app);
        Assert.Equal(["ติ๊ก", "แนะนำ 1", "แนะนำ 3", "แนะนำ 4", "แนะนำ 5", "แนะนำ 6", "แอป A", "แอป B", "แอป C"], Names());
        s.ExpTestMaps = 5; // แอปเลือก แนะนำ 1 ด้วย = แมปเดียว ไม่ซ้ำ
        Assert.Equal(9, Names().Length);
        s.ExpTestMaps = 1; // ติ๊กครบจำนวน = ทดสอบแค่ที่ติ๊ก
        Assert.Equal(["ติ๊ก"], Names());
        (s.ExpTestMaps, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax) = (4, true, 85, 95); // ตั้งช่วงเอง = แมปแนะนำต้องอยู่ในช่วงด้วย
        Assert.Equal(app, Names());
        s.MoneyTestMaps = 1; // ทดสอบแมปเงินไม่เปลี่ยน
        Assert.Equal(["แอป A"], MoneyTestPlan.Pick(book, s, 90).Select(m => m.Name));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)] // แอปเลือกซ้ำกับแมปแนะนำ
    public void Replan_WithGameMaps_LeavesTheQueueAlone_AtEveryStep(int maps)
    {
        var s = new AppSettings { EasierMapMaxLevelBelow = 10, ExpTestMaps = maps };
        var book = RankedBook();
        var q = ExpTestPlan.Pick(book, s, 90);
        for (int at = 0; at < q.Count; at++) Assert.Equal(q.Select(m => m.Name), ExpTestPlan.Replan(q, at, book, s, 90).Select(m => m.Name));
    }

    [Fact]
    public void Rank_And_Apply_SetsMainAndBackups_SkipsCostlyAndFailed()
    {
        var s = new AppSettings { MaxPotionsPerMinute = 6, ExpTestBackups = 2, MainMap = new MapRef { Region = "เดิม", Name = "แมปเดิม" } };
        var rep = new ExpTestReport
        {
            Results =
            [
                new TestResult("เปลืองยา", "R", 80, 90, 0.9, 12, 0, null),
                new TestResult("ดีสุด", "R", 80, 90, 0.6, 3, 10, null) { Id = "floor2", Dungeon = true },
                new TestResult("ตาย", "R", 85, 95, null, null, null, "ตาย"),
                new TestResult("รอง", "R", 70, 80, 0.4, 2, 5, null),
                new TestResult("สาม", "R", 70, 80, 0.3, 1, 5, null),
                new TestResult("สี่", "R", 70, 80, 0.2, 1, 5, null),
            ],
        };
        var ranked = ExpTestPlan.Rank(rep.Results, s.MaxPotionsPerMinute);
        Assert.Equal(["ดีสุด", "รอง", "สาม", "สี่", "เปลืองยา", "ตาย"], ranked.Select(x => x.R.Name));
        Assert.False(ranked[4].Ok);
        var msg = ExpTestPlan.Apply(s, rep);
        Assert.NotNull(msg);
        Assert.Equal("ดีสุด", s.MainMap.Name);
        Assert.Equal("floor2", s.MainMap.Id); // ชั้นดันเจี้ยน: จำรหัสแมปไว้เดินทาง
        Assert.Equal(["รอง", "สาม"], s.BackupMaps.Select(b => b.Name));
        Assert.Equal("ดีสุด", rep.AppliedMain);
    }

    [Fact]
    public void Apply_TooFewCheapMaps_FillsBackupsWithCostlyOnes_FewestPotionsFirst()
    {
        // ไอดี 2: แมปหลักได้แค่แมปเดียว อีกสองแมปใช้ยาเกิน · แมปสำรองว่างแล้วตายซ้ำ = ยืนพักที่แคมป์แทนการย้ายแมป
        var s = new AppSettings { MaxPotionsPerMinute = 6, ExpTestBackups = 2 };
        var rep = new ExpTestReport
        {
            Results =
            [
                new TestResult("น้ำตกขั้นบันได", "R", 26, 34, 4.38, 11.7, 0, null),
                new TestResult("ถ้ำหลังม่านน้ำ", "R", 26, 34, 4.97, 16.3, 0, null),
                new TestResult("หมู่บ้านคนขุดหลุม", "R", 18, 32, 1.90, 3.8, 0, null),
                new TestResult("เลเวลไม่ถึง", "R", 40, 50, null, null, null, "เลเวลไม่ถึง"),
            ],
        };
        Assert.NotNull(ExpTestPlan.Apply(s, rep));
        Assert.Equal("หมู่บ้านคนขุดหลุม", s.MainMap.Name);
        Assert.Equal(["น้ำตกขั้นบันได", "ถ้ำหลังม่านน้ำ"], s.BackupMaps.Select(b => b.Name));
        Assert.Equal(["น้ำตกขั้นบันได", "ถ้ำหลังม่านน้ำ"], rep.AppliedBackups);
    }

    [Fact]
    public void Apply_NothingUsable_ChangesNothing()
    {
        var s = new AppSettings { MainMap = new MapRef { Region = "เดิม", Name = "แมปเดิม" } };
        var rep = new ExpTestReport { Results = [new TestResult("ตาย", "R", 1, 2, null, null, null, "ตาย")] };
        Assert.Null(ExpTestPlan.Apply(s, rep));
        Assert.Equal("แมปเดิม", s.MainMap.Name);
    }

    [Fact]
    public async Task Engine_RunsListTest_RanksByRealExp_AppliesMaps_AndSavesReport()
    {
        const string Canyon = "ใจกลางหุบผา", Oasis = "โอเอซิสแห้งขอด";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70); w.MapLevels[Oasis] = (60, 70);
        w.FarmMaps.Add(Canyon); w.FarmMaps.Add(Oasis);
        w.ExpRates[Canyon] = 0.10; w.ExpRates[Oasis] = 0.20;
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 2, ExpTestList = [Canyon, Oasis], ExpTestMinutes = 2, ExpTestApply = true, ExpTestBackups = 1, ChannelHop = true,
        };
        var statePath = Path.Combine(_dir, "state.json");
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(statePath), log);
        async Task Run(TimeSpan d)
        {
            var end = _clock.UtcNow + d;
            while (_clock.UtcNow < end) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        }
        await Run(TimeSpan.FromMinutes(2));
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70), new MapInfo("แดนใต้สีแดง", Oasis, 60, 70)]);
        Assert.True(e.ExpTestRunning);
        w.OthersOnMap = 1; // มีคนอื่นในแมปตลอดการทดสอบ
        var end = _clock.UtcNow + TimeSpan.FromMinutes(30);
        while (e.ExpTestRunning && _clock.UtcNow < end) await Run(TimeSpan.FromSeconds(s.TickSeconds));
        Assert.Equal(0, w.ChannelHops); // ระหว่างทดสอบไม่ย้าย CH
        log.Dispose();

        Assert.False(e.ExpTestRunning);
        var rep = e.LastExpTest!;
        Assert.NotNull(rep.FinishedAt);
        Assert.Equal([Canyon, Oasis], rep.Results.Select(r => r.Name));
        Assert.All(rep.Results, r => Assert.True(r.ExpPerMin > 0));
        Assert.True(rep.Results[1].ExpPerMin > rep.Results[0].ExpPerMin);
        Assert.Equal(Oasis, s.MainMap.Name);          // ติ๊กเอาผลไปตั้งแมป: อันดับ 1 = แมปหลัก
        Assert.Equal([Canyon], s.BackupMaps.Select(b => b.Name));
        Assert.NotNull(e.MapsAppliedAt);
        Assert.Null(e.State.AutoMain);
        var saved = ExpTestStore.Load(ExpTestStore.PathNextTo(statePath))!;
        Assert.Equal(Oasis, saved.AppliedMain);
        Assert.Equal(2, saved.Results.Count);
    }

    [Fact]
    public async Task Engine_AutoTestEveryXLevels_StartsAtBasePlusX_ThenCountsFromThere()
    {
        const string Canyon = "ใจกลางหุบผา";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70);
        w.FarmMaps.Add(Canyon);
        w.Book = [new MapInfo("แดนใต้สีแดง", Canyon, 60, 70) { Id = Canyon }];
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 1, ExpTestList = [Canyon], ExpTestMinutes = 5, ExpTestEveryLv = 5,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        async Task<bool> RunUntilTest(TimeSpan d)
        {
            var end = _clock.UtcNow + d;
            while (_clock.UtcNow < end)
            {
                await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds));
                if (e.ExpTestRunning) return true;
            }
            return false;
        }
        Assert.False(await RunUntilTest(TimeSpan.FromMinutes(2)));
        Assert.Equal(70, e.State.ExpTestAutoBaseLv); // เปิดตัวเลือกตอน Lv 70: นับจากตอนนี้
        Assert.Equal(75, e.ExpTestAutoNextLv);
        w.Level = 74;
        Assert.False(await RunUntilTest(TimeSpan.FromMinutes(3)));
        w.Level = 75;
        Assert.True(await RunUntilTest(TimeSpan.FromMinutes(3)));
        await RunUntilTest(TimeSpan.FromSeconds(s.TickSeconds * 2));
        Assert.Equal(75, e.State.ExpTestAutoBaseLv); // ทดสอบแล้ว: รอบหน้านับจาก 75 → 80
        Assert.Equal(80, e.ExpTestAutoNextLv);
        var end = _clock.UtcNow + TimeSpan.FromMinutes(30);
        while (e.ExpTestRunning && _clock.UtcNow < end) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        Assert.False(e.ExpTestRunning);
        Assert.False(await RunUntilTest(TimeSpan.FromMinutes(3))); // ยัง Lv 75: ไม่ทดสอบซ้ำ
        log.Dispose();
        var evs = EventLog.ReadAll(Path.Combine(_dir, "logs"));
        Assert.Single(evs, ev => ev["type"]!.ToString() == "exp_test_auto");
        s.ExpTestEveryLv = 0;
        Assert.Null(e.ExpTestAutoNextLv);
    }

    [Fact]
    public async Task Engine_ShopTripsMidTest_ClockContinues_NotMarkedUnreachable()
    {
        // แมปดรอปเยอะ กระเป๋าเต็มทุก ~4 นาที (ทดสอบแมปละ 10 นาที): เคยเริ่มจับเวลาใหม่ทุกรอบแล้วโดน "ไปไม่ถึง" ตอนครบ 8 นาที
        const string Canyon = "ใจกลางหุบผา";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70);
        w.FarmMaps.Add(Canyon);
        w.ExpRates[Canyon] = 0.10;
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 1, ExpTestList = [Canyon], ExpTestMinutes = 10,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        for (int i = 0; i < 10; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        var t0 = _clock.UtcNow;
        int full = (int)(w.WeightMax * s.ShopWeightPercent / 100.0);
        double perTick = (full - w.WeightAfterShop) / 4.0 / 60 * s.TickSeconds; // เต็ม 80% ใน 4 นาทีที่อยู่ในแมป
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(40))
        {
            if (w.Map == Canyon) w.Weight += (int)Math.Ceiling(perTick);
            await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds));
        }
        log.Dispose();
        var evs = EventLog.ReadAll(Path.Combine(_dir, "logs"));
        Assert.False(e.ExpTestRunning);
        Assert.True(evs.Count(ev => ev["type"]!.ToString() == "shop_trip") >= 2);
        Assert.Contains(evs, ev => ev["type"]!.ToString() == "exp_test_pause");
        var r = e.LastExpTest!.Results.Single();
        Assert.Null(r.Note);
        Assert.InRange(r.ExpPerMin!.Value, 0.08, 0.12); // นับเฉพาะเวลาในแมป ไม่รวมเวลาไปร้าน
    }

    [Fact]
    public async Task Engine_DuringTest_NoBossHunt_ButAutoHitsBossesOnTheTestMap()
    {
        const string Canyon = "ใจกลางหุบผา";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70);
        w.FarmMaps.Add(Canyon);
        w.MapLevels["ลานบอส"] = (70, 80);
        var b = new BossInfo("ลานบอส:king", "king", "ราชาทดสอบ", 80, "ลานบอส", "ลานบอส", false,
            _clock.UtcNow - TimeSpan.FromSeconds(1), _clock.UtcNow + TimeSpan.FromHours(1), _clock.UtcNow + TimeSpan.FromHours(3));
        w.Bosses.Add(b);
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 1, ExpTestList = [Canyon], ExpTestMinutes = 5, AutoBoss = false,
            BossHuntOn = true, BossPicks = [new BossPick { Key = b.Key, Name = b.Name, Lv = 80, MapName = "ลานบอส" }],
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        var t0 = _clock.UtcNow;
        while (_clock.UtcNow - t0 < TimeSpan.FromMinutes(4)) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        log.Dispose();
        Assert.True(e.ExpTestRunning);
        Assert.Equal(Canyon, w.Map);           // ไม่ไปล่าบอสที่เลือกไว้
        Assert.Null(e.CurrentBoss);
        var applied = w.Commands.Select(c => c.cmd).OfType<ApplyGameAutoCmd>().Select(a => a.Config).ToList();
        Assert.NotEmpty(applied);
        Assert.All(applied, c => { Assert.True(c.Boss); Assert.False(c.BossOnly); }); // บอสในแมปทดสอบตีปกติ
    }

    [Fact]
    public async Task Engine_MapUnreachable_SkipsItRightAway_NoCooldown()
    {
        const string Canyon = "ใจกลางหุบผา", Oasis = "โอเอซิสแห้งขอด";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70); w.MapLevels[Oasis] = (60, 70);
        w.FarmMaps.Add(Canyon); w.FarmMaps.Add(Oasis);
        w.FailTravelTo.Add(Canyon);
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 2, ExpTestList = [Canyon, Oasis], ExpTestMinutes = 2,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        for (int i = 0; i < 10; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70), new MapInfo("แดนใต้สีแดง", Oasis, 60, 70)]);
        var t0 = _clock.UtcNow;
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(30)) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        log.Dispose();
        var rep = e.LastExpTest!;
        Assert.Equal("ไปไม่ได้", rep.Results[0].Note);
        Assert.True(rep.Results[1].ExpPerMin > 0);
        Assert.True(_clock.UtcNow - t0 < TimeSpan.FromMinutes(6)); // ไม่พัก 5 นาทีแล้ววนลองใหม่ก่อนข้าม
        Assert.DoesNotContain(EventLog.ReadAll(Path.Combine(_dir, "logs")), ev => ev["type"]!.ToString() == "recover_fail");
    }

    [Fact]
    public async Task Engine_MapNotInFarmList_DroppedFromQueue_NotCounted_NotVisited()
    {
        const string Canyon = "ใจกลางหุบผา", Daily = "โพรงเนื้อหนาม";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70); w.MapLevels[Daily] = (60, 70);
        w.FarmMaps.Add(Canyon); w.FarmMaps.Add(Daily);
        w.FailTravelTo.Add(Daily);
        // รายชื่อแมปฟาร์มรอบใหม่ไม่มีดันเจี้ยนรายวันแล้ว แต่คิวทดสอบเก่ายังมีอยู่
        w.Book = [new MapInfo("แดนใต้สีแดง", Canyon, 60, 70), new MapInfo("แดนใต้สีแดง", FakeWorld.Main, 60, 70)];
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 2, ExpTestList = [Daily, Canyon], ExpTestMinutes = 2,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Daily, 60, 70), new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        var t0 = _clock.UtcNow;
        while ((e.ExpTestRunning || _clock.UtcNow - t0 < TimeSpan.FromSeconds(30)) && _clock.UtcNow - t0 < TimeSpan.FromMinutes(20))
        { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        log.Dispose();
        var rep = e.LastExpTest!;
        Assert.Equal([Canyon], rep.Results.Select(r => r.Name)); // ไม่นับ
        var evs = EventLog.ReadAll(Path.Combine(_dir, "logs"));
        Assert.Contains(evs, ev => ev["type"]!.ToString() == "exp_test_drop");
        Assert.DoesNotContain(evs, ev => ev["type"]!.ToString() == "problem" && ev["message"]!.ToString().Contains(Daily)); // ไม่เดินทางไป
    }

    [Fact]
    public void Replan_KeepsDoneAndCurrent_AddsEveryTickedMap_ThenFillsToTheCount()
    {
        MapInfo M(string n, int hi) => new("เหนือ", n, hi - 4, hi);
        MapInfo[] book = [M("A", 50), M("B", 51), M("C", 52), M("D", 53), M("E", 49), M("F", 48)];
        var queue = new List<MapInfo> { M("A", 50), M("B", 51), M("C", 52) };
        string[] Names(AppSettings s, int at) => [.. ExpTestPlan.Replan(queue, at, book, s, 50).Select(m => m.Name)];

        Assert.Equal(["A", "B", "F", "E"], Names(new() { ExpTestMaps = 2, ExpTestList = ["F", "E"] }, 1));       // ครบจำนวนแล้ว ที่ติ๊กก็ยังได้ลองทุกแมป
        Assert.Equal(["A", "F"], Names(new() { ExpTestMaps = 2, ExpTestList = ["F", "A"] }, 0));                 // A กำลังทดสอบอยู่ ไม่ใส่ซ้ำ
        Assert.Equal(4, Names(new() { ExpTestMaps = 4, ExpTestList = ["F"] }, 0).Length);                        // ที่ขาดแอปเลือกเติม
        Assert.Equal("F", Names(new() { ExpTestMaps = 4, ExpTestList = ["F"] }, 0)[1]);
        Assert.Equal(["A", "B"], Names(new() { ExpTestMaps = 1 }, 1));                                           // ลดจำนวน = จบหลังแมปนี้
    }

    (FakeWorld W, AppSettings S, EventLog Log, Engine E, string State) TestRig(string[] maps, List<string> ticked, int count)
    {
        var w = new FakeWorld(_clock);
        foreach (var m in maps) { w.MapLevels[m] = (60, 70); w.FarmMaps.Add(m); w.ExpRates[m] = 0.1; }
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = count, ExpTestList = ticked, ExpTestMinutes = 2,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var state = Path.Combine(_dir, "state.json");
        return (w, s, log, new Engine(w, _clock, s, new StateStore(state), log), state);
    }

    async Task Ticks(Engine e, AppSettings s, int n)
    {
        for (int i = 0; i < n; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
    }

    [Fact]
    public async Task Engine_MapTickedWhileTesting_IsTestedInTheSameRun()
    {
        const string Canyon = "ใจกลางหุบผา", Oasis = "โอเอซิสแห้งขอด";
        var (_, s, log, e, _) = TestRig([Canyon, Oasis], [Canyon], 1);
        MapInfo[] cat = [new("แดนใต้สีแดง", Canyon, 60, 70), new("แดนใต้สีแดง", Oasis, 60, 70)];
        await Ticks(e, s, 10);
        e.RequestExpTest(cat);
        await Ticks(e, s, 20);
        Assert.Equal([Canyon], e.ExpTestQueue!.Select(m => m.Name));
        s.ExpTestList = [Canyon, Oasis];
        e.ReplanExpTest(cat);
        var t0 = _clock.UtcNow;
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(30)) await Ticks(e, s, 1);
        log.Dispose();
        Assert.Equal([Canyon, Oasis], e.LastExpTest!.Results.Select(r => r.Name));
        Assert.All(e.LastExpTest!.Results, r => Assert.True(r.ExpPerMin > 0));
    }

    [Fact]
    public async Task Engine_CancelThenStopBeforeNextTick_DoesNotResumeTheOldTest()
    {
        const string Canyon = "ใจกลางหุบผา";
        var (w, s, log, e, state) = TestRig([Canyon], [Canyon], 1);
        await Ticks(e, s, 10);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        await Ticks(e, s, 5);
        e.CancelExpTest();
        Assert.False(e.ExpTestRunning);   // เริ่มรอบใหม่ได้ทันที ไม่ต้องรอรอบตรวจ
        e.Shutdown("กดหยุด");              // หยุดก่อนแอปได้ทำรอบถัดไป
        var again = new Engine(w, _clock, s, new StateStore(state), log);
        Assert.False(again.ExpTestRunning);
        Assert.Equal(FakeWorld.Main, again.MainTarget.Name);
        Assert.True(again.LastExpTest!.Cancelled);
        log.Dispose();
    }

    [Fact]
    public async Task Engine_CancelThenStartAgain_UsesTheNewPicks()
    {
        const string Canyon = "ใจกลางหุบผา", Oasis = "โอเอซิสแห้งขอด";
        var (_, s, log, e, _) = TestRig([Canyon, Oasis], [Canyon], 1);
        MapInfo[] cat = [new("แดนใต้สีแดง", Canyon, 60, 70), new("แดนใต้สีแดง", Oasis, 60, 70)];
        await Ticks(e, s, 10);
        e.RequestExpTest(cat);
        await Ticks(e, s, 5);
        e.CancelExpTest();
        s.ExpTestList = [Oasis];
        e.RequestExpTest(cat);
        var t0 = _clock.UtcNow;
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(30)) await Ticks(e, s, 1);
        log.Dispose();
        Assert.Equal([Oasis], e.LastExpTest!.Results.Select(r => r.Name));
        Assert.False(e.LastExpTest!.Cancelled);
    }

    [Fact]
    public async Task Engine_Cancel_GoesBackToOwnMainMap()
    {
        const string Canyon = "ใจกลางหุบผา";
        var w = new FakeWorld(_clock);
        w.MapLevels[Canyon] = (60, 70); w.FarmMaps.Add(Canyon);
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            ExpTestMaps = 1, ExpTestList = [Canyon], ExpTestMinutes = 5,
        };
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        var e = new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
        for (int i = 0; i < 10; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        for (int i = 0; i < 40; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        Assert.Equal(Canyon, e.MainTarget.Name);
        e.CancelExpTest();
        for (int i = 0; i < 3; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
        log.Dispose();
        Assert.False(e.ExpTestRunning);
        Assert.Equal(FakeWorld.Main, e.MainTarget.Name);
        Assert.True(e.LastExpTest!.Cancelled);
        Assert.Equal(FakeWorld.Main, s.MainMap.Name); // ยกเลิก = ไม่แตะตั้งค่า
    }

    [Theory]
    [InlineData("closed")]  // กดหยุด/ปิดแอป แล้วเปิดใหม่
    [InlineData("paused")]  // กดพัก แล้วทำต่อ
    [InlineData("blocked")] // ย่อหน้าต่างเกมไว้
    public async Task Engine_GapMidTest_IsNotCountedAsMeasuredTime(string how)
    {
        const string Canyon = "ใจกลางหุบผา";
        var (w, s, log, e, state) = TestRig([Canyon], [Canyon], 1);
        s.ExpTestMinutes = 5;
        await Ticks(e, s, 10);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        var t0 = _clock.UtcNow;
        while (e.State.TestMeasuredMinutes(_clock.UtcNow) < 2 && _clock.UtcNow - t0 < TimeSpan.FromMinutes(15)) await Ticks(e, s, 1);
        e = await Gap(how, w, s, log, e, state);
        Assert.InRange(e.State.TestMeasuredMinutes(_clock.UtcNow), 1.8, 2.2); // หน้าจอไม่โชว์เวลาที่ไม่ได้วัด
        t0 = _clock.UtcNow;
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(20)) await Ticks(e, s, 1);
        log.Dispose();
        var r = e.LastExpTest!.Results.Single();
        Assert.Null(r.Note);
        Assert.InRange(r.ExpPerMin!.Value, 0.08, 0.12);
        Assert.True(_clock.UtcNow - t0 > TimeSpan.FromMinutes(2.8)); // วัดต่อจนครบ 5 นาทีจริง
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("paused")]
    public async Task Engine_GapOnTheWay_IsNotUnreachable(string how)
    {
        const string Canyon = "ใจกลางหุบผา";
        var (w, s, log, e, state) = TestRig([Canyon], [Canyon], 1);
        await Ticks(e, s, 10);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        await Ticks(e, s, 2);
        Assert.NotNull(e.State.TestQueue);
        Assert.Null(e.State.TestMeasureSinceUtc);
        e = await Gap(how, w, s, log, e, state);
        var t0 = _clock.UtcNow;
        while (e.ExpTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(20)) await Ticks(e, s, 1);
        log.Dispose();
        Assert.Null(e.LastExpTest!.Results.Single().Note); // เคยได้ "ไปไม่ถึง" เพราะนับ 8 นาทีรวมเวลาที่หยุด
    }

    /// <summary>แอปไม่ได้ฟาร์มอยู่ 30 นาที (ตัวละครยืนเฉย ไม่ได้ EXP) แล้วกลับมาทำต่อ</summary>
    async Task<Engine> Gap(string how, FakeWorld w, AppSettings s, EventLog log, Engine e, string state)
    {
        w.AutoOn = false;
        if (how == "closed")
        {
            e.Shutdown("กดหยุด");
            _clock.Advance(TimeSpan.FromMinutes(30));
            return new Engine(w, _clock, s, new StateStore(state), log);
        }
        if (how == "paused") e.ObserveOnly = true; else w.Screen = GameScreen.Blocked;
        await Ticks(e, s, 30 * 60 / s.TickSeconds);
        e.ObserveOnly = false;
        w.Screen = GameScreen.InGame;
        return e;
    }
}
