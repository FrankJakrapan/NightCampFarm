using NightCamp.Core;
using Xunit;

namespace NightCamp.Tests;

public sealed class MatQuotaTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 23, 18, 0, 0, TimeSpan.FromHours(7));

    [Theory]
    [InlineData(100, 400)]
    [InlineData(80, 1400)]
    [InlineData(73, 1750)]
    [InlineData(40, 3400)]
    public void DailyQuota_MatchesGamePriceDropCurve(int minPct, int wantDaily)
    {
        Assert.Equal(wantDaily, MatQuotaPlanner.DailyQuota(minPct));
    }

    [Fact]
    public void StoreCap_FollowsAutoOrManualSetting()
    {
        var s = new AppSettings { MatQuotaMinPercent = 73, MatQuotaStoreAuto = true, MatQuotaStoreCap = 2000 };
        Assert.Equal(1750, MatQuotaPlanner.StoreCap(s));

        s.MatQuotaStoreAuto = false;
        Assert.Equal(2000, MatQuotaPlanner.StoreCap(s));
    }

    [Fact]
    public void Saturation_FollowsTopDrops_NotSlowSecondaryCoreDrops()
    {
        var s = new AppSettings { MatQuotaMinPercent = 80, MatQuotaStoreAuto = true };
        var prime = new MapInfo("ที่ราบสูง", "ป่าดึกดำบรรพ์", 88, 99)
        {
            Spawns = 41.3,
            MatDrops =
            [
                new("mat_raptor_claw", "กรงเล็บแร็พเตอร์", 19, 0.21, true),
                new("mat_beetle_horn", "เขาด้วงแรด", 20, 0.09, true),
                new("mat_ancient_sap", "ยางไม้โบราณ", 20, 0.05, true),
            ]
        };
        var econ = new MatEconomySnapshot(
            1, 1,
            new Dictionary<string, int> { ["mat_raptor_claw"] = 1400, ["mat_beetle_horn"] = 1400, ["mat_ancient_sap"] = 1400 },
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int> { ["mat_raptor_claw"] = 1400, ["mat_beetle_horn"] = 1400, ["mat_ancient_sap"] = 939 });

        Assert.True(MatQuotaPlanner.IsMapSaturated(prime, s, econ));

        var balanced = new MapInfo("เมือง", "ย่านวิหาร", 92, 99)
        {
            Spawns = 39,
            MatDrops =
            [
                new("mat_gold_string", "เชือกทอง", 29, 0.13, true),
                new("mat_sun_plate", "แผ่นตราตะวัน", 29, 0.13, true),
            ]
        };
        var partial = new MatEconomySnapshot(
            1, 1,
            new Dictionary<string, int> { ["mat_gold_string"] = 1400, ["mat_sun_plate"] = 1400 },
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int> { ["mat_gold_string"] = 1400, ["mat_sun_plate"] = 700 });

        Assert.False(MatQuotaPlanner.IsMapSaturated(balanced, s, partial));

        // ย่านวิหาร: 0.13/0.13 เต็มแล้ว ไม่ควรโดน 0.10/0.09 มารั้งไว้
        var cathedral = new MapInfo("เมืองหอระฆัง", "ย่านวิหาร", 92, 99)
        {
            Spawns = 39,
            MatDrops =
            [
                new("mat_gold_string", "เชือกทองของคาร์ดินัล", 29, 0.13, true),
                new("mat_sun_plate", "แผ่นเกราะตราตะวัน", 29, 0.13, true),
                new("mat_rat_tail", "หางหนูคลอง", 22, 0.10, true),
                new("mat_red_thread", "ด้ายแดง", 27, 0.09, true),
            ]
        };
        var cathedralEcon = new MatEconomySnapshot(
            1, 1,
            new Dictionary<string, int> { ["mat_gold_string"] = 1400, ["mat_sun_plate"] = 1400, ["mat_rat_tail"] = 12, ["mat_red_thread"] = 1200 },
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int> { ["mat_gold_string"] = 1450, ["mat_sun_plate"] = 1450, ["mat_rat_tail"] = 59, ["mat_red_thread"] = 367 });
        Assert.True(MatQuotaPlanner.IsMapSaturated(cathedral, s, cathedralEcon));
        Assert.Equal(2, MatQuotaPlanner.TrackedDrops(cathedral, s).Count);

        // ถ้าของหลักตัวหนึ่งยังไม่เต็ม แต่ตัวหลักอีกตัวเก็บเกิน 110% ของเพดาน (1,400 × 1.1 = 1,540) → ย้ายทันทีกันของล้น
        var overflowEcon = new MatEconomySnapshot(
            1, 1,
            new Dictionary<string, int> { ["mat_gold_string"] = 1400, ["mat_sun_plate"] = 1400 },
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int> { ["mat_gold_string"] = 1540, ["mat_sun_plate"] = 700 });
        Assert.True(MatQuotaPlanner.IsMapSaturated(balanced, s, overflowEcon));
        Assert.Contains("รอ แผ่นตราตะวัน", MatQuotaPlanner.ProgressSummary(balanced, s, partial));
    }

    [Fact]
    public void DayReset_RequiresZeroSoldToday_And_PriceAtOrAboveBase()
    {
        var s = new AppSettings { MatQuotaSellFromStore = true, KeepMaterialIds = ["mat_opt_stone"] };

        // วันใหม่แล้ว (econDay < marketDay → soldToday == 0) แต่ราคายังไม่เด้งกลับ base (15 < 29)
        var beforeReset = new MatEconomySnapshot(
            MarketDay: 2, EconDay: 1,
            SoldToday: new Dictionary<string, int> { ["mat_gold_string"] = 1400 },
            MarketPrices: new Dictionary<string, int> { ["mat_gold_string"] = 15, ["mat_opt_stone"] = 50000 },
            MatBases: new Dictionary<string, int> { ["mat_gold_string"] = 29, ["mat_opt_stone"] = 50000 },
            BagCounts: new Dictionary<string, int>(),
            StoreCounts: new Dictionary<string, int> { ["mat_gold_string"] = 1200, ["mat_opt_stone"] = 99 },
            BossMatIds: new HashSet<string>());
        Assert.False(beforeReset.IsDayReset("mat_gold_string"));
        Assert.Equal(0, MatQuotaPlanner.ResetSellableStorePieces(s, beforeReset));

        // เซิร์ฟเวอร์รีเซ็ตครบ: ราคากลับมา 29 (>= base)
        var afterReset = beforeReset with
        {
            MarketPrices = new Dictionary<string, int> { ["mat_gold_string"] = 29, ["mat_opt_stone"] = 50000 }
        };
        Assert.True(afterReset.IsDayReset("mat_gold_string"));
        Assert.Equal(1200, MatQuotaPlanner.ResetSellableStorePieces(s, afterReset));
    }

    [Fact]
    public void PickBestMap_RespectsMinMonsterLv_And_RanksBySpawnsTimesRemainingEv()
    {
        var s = new AppSettings
        {
            MatQuotaOn = true,
            MatQuotaMinPercent = 80, // 1400
            MatQuotaStoreAuto = true, // 1400
            MatQuotaAutoFindMap = true,
            MatQuotaMinMonsterLv = 70,
            LevelRangeOn = true,
            LevelAbove = 5,
        };
        var book = new List<MapInfo>
        {
            new("ป่า", "แมปเวลน้อยแต่ดรอปแรง", 25, 40)
            {
                Spawns = 50,
                MatDrops = [new("mat_low", "ของเวลต่ำ", 30, 0.5, true)]
            },
            new("เมือง", "แมปกลาง", 70, 82)
            {
                Spawns = 30,
                MatDrops = [new("mat_mid", "ของกลาง", 20, 0.25, true)] // 30 * 5 = 150
            },
            new("", "แดนปีศาจแดง · Elite Zone", 92, 99)
            {
                Id = "elitezone",
                Spawns = 32,
                MatDrops = [new("mat_elite", "กรวดดาว", 95, 0.30, true)]
            },
            new("เหมือง", "ชั้นลึกในดันเจี้ยน", 90, 99)
            {
                Id = "dun1",
                Dungeon = true,
                Spawns = 45,
                MatDrops = [new("mat_dun", "แร่ดัน", 95, 0.30, true)]
            },
            new("เมือง", "ย่านวิหาร", 92, 99)
            {
                Spawns = 39,
                MatDrops = [new("mat_gold_string", "เชือกทอง", 29, 0.30, true)] // 39 * 8.7 = 339.3
            },
        };
        var econ = new MatEconomySnapshot(
            1, 1,
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            new Dictionary<string, int>());

        var pick = MatQuotaPlanner.PickBestMap(book, s, econ, charLv: 99, new Dictionary<string, DateTimeOffset>(), T0);
        Assert.NotNull(pick);
        Assert.Equal("ย่านวิหาร", pick!.Name);
    }

    [Fact]
    public async Task Engine_OffByDefault_NeverRotates_EvenWhenSaturated()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-mq-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var world = new FakeWorld(clock)
            {
                Level = 95,
                Book =
                [
                    new("เหมือง", FakeWorld.Main, 62, 72) { Spawns = 30, MatDrops = [new("mat_a", "แร่เอ", 20, 0.3, true)] },
                    new("เหมือง", FakeWorld.Backup1, 62, 72) { Spawns = 30, MatDrops = [new("mat_b", "แร่บี", 20, 0.3, true)] },
                ],
                MatEcon = new MatEconomySnapshot(
                    1, 1,
                    new Dictionary<string, int> { ["mat_a"] = 2000 },
                    new Dictionary<string, int>(),
                    new Dictionary<string, int>(),
                    new Dictionary<string, int>(),
                    new Dictionary<string, int> { ["mat_a"] = 2000 }),
            };
            var s = new AppSettings
            {
                MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main },
                BackupEnabled = true,
                BackupMaps = [new() { Region = "เหมือง", Name = FakeWorld.Backup1 }],
                LevelRangeOn = false,
                MatQuotaOn = false,
            };
            var engine = new Engine(world, clock, s, new StateStore(Path.Combine(dir, "state.json")), new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "boot"));

            for (int i = 0; i < 4; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await engine.TickAsync(CancellationToken.None); }
            Assert.Equal(FakeWorld.Main, engine.CurrentTarget.Name);
            Assert.Equal(FarmGoal.Main, engine.State.Goal);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Engine_RotateMapOff_StaysOnMainEvenWhenSaturated_StillSetsQuotaNote()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-mq-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var world = new FakeWorld(clock)
            {
                Level = 95,
                Book =
                [
                    new("เหมือง", FakeWorld.Main, 62, 72) { Spawns = 30, MatDrops = [new("mat_a", "แร่เอ", 20, 0.3, true)] },
                    new("เหมือง", FakeWorld.Backup1, 62, 72) { Spawns = 30, MatDrops = [new("mat_b", "แร่บี", 20, 0.3, true)] },
                ],
                MatEcon = new MatEconomySnapshot(
                    1, 1,
                    new Dictionary<string, int> { ["mat_a"] = 1400 },
                    new Dictionary<string, int> { ["mat_a"] = 16 },
                    new Dictionary<string, int> { ["mat_a"] = 20 },
                    new Dictionary<string, int>(),
                    new Dictionary<string, int> { ["mat_a"] = 1400 }),
            };
            var s = new AppSettings
            {
                MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main },
                BackupEnabled = true,
                BackupMaps = [new() { Region = "เหมือง", Name = FakeWorld.Backup1 }],
                LevelRangeOn = false,
                MatQuotaOn = true,
                MatQuotaMinPercent = 80,
                MatQuotaRotateMap = false,
                MatQuotaAutoFindMap = true,
            };
            var engine = new Engine(world, clock, s, new StateStore(Path.Combine(dir, "state.json")), new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "boot"));

            for (int i = 0; i < 4; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await engine.TickAsync(CancellationToken.None); }
            Assert.Equal(FakeWorld.Main, engine.CurrentTarget.Name);
            Assert.Equal(FarmGoal.Main, engine.State.Goal);
            Assert.False(engine.State.QuotaBackup);
            Assert.Null(engine.State.QuotaMap);
            Assert.Contains("แร่เอ", engine.State.QuotaNote);

            // กลับกรณีเปิด RotateMap แล้วย้ายไป Backup จากโควต้า -> ปิด MatQuotaOn หรือ ปิด MatQuotaRotateMap ต้องกลับแมปหลักทันที
            s.MatQuotaRotateMap = true;
            clock.Advance(TimeSpan.FromSeconds(35));
            await engine.TickAsync(CancellationToken.None);
            Assert.Equal(FarmGoal.Backup, engine.State.Goal);
            Assert.True(engine.State.QuotaBackup);

            s.MatQuotaOn = false;
            clock.Advance(TimeSpan.FromSeconds(5));
            await engine.TickAsync(CancellationToken.None);
            Assert.Equal(FarmGoal.Main, engine.State.Goal);
            Assert.False(engine.State.QuotaBackup);
            Assert.Equal(FakeWorld.Main, engine.CurrentTarget.Name);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Engine_QuotaSaturation_RotatesBackupThenAutoMap_AndResetsOnNewDayWithStoreSell()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-mq-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var book = new List<MapInfo>
            {
                new("เหมือง", FakeWorld.Main, 62, 72) { Spawns = 30, MatDrops = [new("mat_main", "วัตถุดิบหลัก", 20, 0.3, true)] },
                new("เหมือง", FakeWorld.Backup1, 62, 72) { Spawns = 30, MatDrops = [new("mat_bak1", "วัตถุดิบสำรอง", 22, 0.3, true)] },
                new("เมือง", "ย่านโกดังริมน้ำ", 74, 86) { Spawns = 35, MatDrops = [new("mat_auto", "วัตถุดิบออโต้", 28, 0.3, true)] },
            };
            var world = new FakeWorld(clock)
            {
                Level = 95,
                Book = book,
                MatEcon = new MatEconomySnapshot(
                    MarketDay: 1, EconDay: 1,
                    SoldToday: new Dictionary<string, int> { ["mat_main"] = 1400 },
                    MarketPrices: new Dictionary<string, int> { ["mat_main"] = 16, ["mat_bak1"] = 22 },
                    MatBases: new Dictionary<string, int> { ["mat_main"] = 20, ["mat_bak1"] = 22, ["mat_auto"] = 28 },
                    BagCounts: new Dictionary<string, int>(),
                    StoreCounts: new Dictionary<string, int> { ["mat_main"] = 1400 }),
            };
            var s = new AppSettings
            {
                MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main },
                BackupEnabled = true,
                BackupMaps = [new() { Region = "เหมือง", Name = FakeWorld.Backup1 }],
                LevelRangeOn = false,
                MatQuotaOn = true,
                MatQuotaMinPercent = 80, // 1400
                MatQuotaStoreAuto = true, // 1400
                MatQuotaSellFromStore = true,
                MatQuotaAutoFindMap = true,
                MatQuotaMinMonsterLv = 70,
            };
            var engine = new Engine(world, clock, s, new StateStore(Path.Combine(dir, "state.json")), new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "boot"));

            // 1) Main map อิ่มตัวแล้ว -> สลับไป Backup1
            clock.Advance(TimeSpan.FromSeconds(5));
            await engine.TickAsync(CancellationToken.None);
            Assert.Equal(FarmGoal.Backup, engine.State.Goal);
            Assert.True(engine.State.QuotaBackup);
            Assert.Equal(FakeWorld.Backup1, engine.CurrentTarget.Name);

            // 2) Backup1 อิ่มตัวตามไปด้วย -> หาแมปต่ออัตโนมัติ (เลือก ย่านโกดังริมน้ำ)
            world.MatEcon = world.MatEcon with
            {
                SoldToday = new Dictionary<string, int> { ["mat_main"] = 1400, ["mat_bak1"] = 1400 },
                StoreCounts = new Dictionary<string, int> { ["mat_main"] = 1400, ["mat_bak1"] = 1400 },
            };
            clock.Advance(TimeSpan.FromSeconds(35));
            await engine.TickAsync(CancellationToken.None);
            Assert.Null(engine.State.BossKey);
            Assert.False(engine.State.QuotaBackup);
            Assert.Equal("ย่านโกดังริมน้ำ", engine.State.QuotaMap?.Name);
            Assert.Equal("ย่านโกดังริมน้ำ", engine.CurrentTarget.Name);

            // 3) ขึ้นวันใหม่ (MarketDay = 2, soldToday = 0, ราคา = base) -> กลับแมปหลัก และสั่ง ShopTrip เพื่อเบิกคลังขาย
            world.MatEcon = new MatEconomySnapshot(
                MarketDay: 2, EconDay: 1,
                SoldToday: new Dictionary<string, int> { ["mat_main"] = 1400, ["mat_bak1"] = 1400 },
                MarketPrices: new Dictionary<string, int> { ["mat_main"] = 20, ["mat_bak1"] = 22 },
                MatBases: new Dictionary<string, int> { ["mat_main"] = 20, ["mat_bak1"] = 22, ["mat_auto"] = 28 },
                BagCounts: new Dictionary<string, int>(),
                StoreCounts: new Dictionary<string, int> { ["mat_main"] = 1400, ["mat_bak1"] = 1400 });
            clock.Advance(TimeSpan.FromSeconds(35));
            var rep = await engine.TickAsync(CancellationToken.None);
            Assert.Null(engine.State.QuotaMap);
            Assert.Equal(FakeWorld.Main, engine.CurrentTarget.Name);
            var shop = Assert.IsType<ShopTripCmd>(rep.Sent);
            Assert.Equal(80, shop.Plan.MatQuotaMinPercent);
            Assert.True(shop.Plan.MatQuotaSellFromStore);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task DeathGuard_WhenNoBackupAndAutoFindMapOn_RotatesToNextQuotaMapInsteadOfResting()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-mq-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var book = new List<MapInfo>
            {
                new("เหมือง", FakeWorld.Main, 62, 72) { Spawns = 30, MatDrops = [new("mat_main", "วัตถุดิบหลัก", 20, 0.3, true)] },
                new("เมือง", "ย่านโกดังริมน้ำ", 74, 86) { Spawns = 35, MatDrops = [new("mat_auto", "วัตถุดิบออโต้", 28, 0.3, true)] },
            };
            var world = new FakeWorld(clock)
            {
                Level = 95,
                Book = book,
                MatEcon = new MatEconomySnapshot(1, 1, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>()),
            };
            var s = new AppSettings
            {
                MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main },
                BackupEnabled = false,
                BackupMaps = [],
                LevelRangeOn = false,
                MaxDeaths = 2,
                DeathWindowMinutes = 10,
                MapRestMinutes = 30,
                MatQuotaOn = true,
                MatQuotaMinPercent = 80,
                MatQuotaAutoFindMap = true,
                MatQuotaMinMonsterLv = 70,
            };
            var engine = new Engine(world, clock, s, new StateStore(Path.Combine(dir, "state.json")), new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "boot"));

            clock.Advance(TimeSpan.FromSeconds(5));
            await engine.TickAsync(CancellationToken.None);
            Assert.Equal(FakeWorld.Main, engine.CurrentTarget.Name);

            // ตายครบ 2 ครั้งที่แมปหลัก (ไม่มีแมปรอง แต่เปิดหาแมปฟาร์มต่อ) -> ย้ายไปแมปฟาร์มถัดไปทันที ไม่พักที่แคมป์
            for (int d = 0; d < 2; d++)
            {
                world.Hp = 0;
                world.AutoOn = false;
                world.Screen = GameScreen.Dead;
                clock.Advance(TimeSpan.FromSeconds(5));
                await engine.TickAsync(CancellationToken.None);
                world.Screen = GameScreen.InGame;
                world.Map = FakeWorld.Main;
                world.Hp = 981;
                world.AutoOn = true;
                clock.Advance(TimeSpan.FromSeconds(5));
                await engine.TickAsync(CancellationToken.None);
            }
            Assert.Null(engine.State.RestUntilUtc);
            Assert.Equal("ย่านโกดังริมน้ำ", engine.State.QuotaMap?.Name);
            Assert.Equal("ย่านโกดังริมน้ำ", engine.CurrentTarget.Name);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExcludeMobElements_SkipsEverywhereWhenEnabled_AllowsWhenDisabled()
    {
        var darkMap = new MapInfo("ที่ราบสูง", "สุสานมืด", 88, 95)
        {
            Id = "dark_map", Spawns = 42, ExpPct = 100, Elements = ["มืด"],
            MatDrops = [new("mat_dark", "ผงมืด", 35, 0.3, true)],
        };
        var lightMap = new MapInfo("เมือง", "ทุ่งแสง", 86, 94)
        {
            Id = "light_map", Spawns = 36, ExpPct = 90, Elements = ["ศักดิ์สิทธิ์"],
            MatDrops = [new("mat_light", "ผงแสง", 25, 0.25, true)],
        };
        var s = new AppSettings
        {
            ExcludeMobElementsOn = true,
            ExcludeMobElements = ["มืด"],
            MatQuotaMinPercent = 80,
            MatQuotaMinMonsterLv = 70,
            ExpTestMaps = 5,
            MoneyTestMaps = 5,
            ExpTestList = ["สุสานมืด", "ทุ่งแสง"],
            MoneyTestList = ["สุสานมืด", "ทุ่งแสง"],
        };
        var econ = new MatEconomySnapshot(1, 1, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var book = new List<MapInfo> { darkMap, lightMap };

        // 1. MatQuotaPlanner.PickBestMap ข้ามแมปธาตุมืดเมื่อเปิดใช้
        Assert.Equal("ทุ่งแสง", MatQuotaPlanner.PickBestMap(book, s, econ, 95, new Dictionary<string, DateTimeOffset>(), T0)?.Name);

        // 2. ExpTestPlan & MoneyTestPlan ข้ามทั้งลิสต์ที่ติ๊กและที่เลือกอัตโนมัติ
        Assert.Equal(["ทุ่งแสง"], ExpTestPlan.Pick(book, s, 92).Select(m => m.Name));
        Assert.Equal(["ทุ่งแสง"], MoneyTestPlan.Pick(book, s, 92).Select(m => m.Name));

        // 3. MapChooser.Choose (AutoPickMap) ข้ามแมปธาตุมืด
        var advice = new MapAdvice(50, [
            new MapCandidate("สุสานมืด", "ที่ราบสูง", 88, 95, 100, true, null),
            new MapCandidate("ทุ่งแสง", "เมือง", 86, 94, 90, true, null),
        ], book);
        var ctx = new ChooseContext(92, null, 10, new Dictionary<string, MapStat>(), book, ExcludeElements: s.ExcludeMobElements);
        Assert.Equal("ทุ่งแสง", MapChooser.Choose(advice, "แมปเดิม", 70, 80, [], ctx)?.Name);

        // 4. ปิดสวิตช์ = กลับมาเลือกแมปธาตุมืดได้ปกติ
        s.ExcludeMobElementsOn = false;
        Assert.Equal("สุสานมืด", MatQuotaPlanner.PickBestMap(book, s, econ, 95, new Dictionary<string, DateTimeOffset>(), T0)?.Name);
        Assert.Equal(["สุสานมืด", "ทุ่งแสง"], ExpTestPlan.Pick(book, s, 92).Select(m => m.Name));

        // 5. Engine: BackupMaps ข้ามแมปธาตุมืดทั้งรอบสำรองและหนีบอส (ไปแมปถัดไปที่ไม่ใช่มืด)
        var dir = Path.Combine(Path.GetTempPath(), "ncm-excl-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var mainDark = new MapInfo("ที่ราบสูง", FakeWorld.Main, 85, 92) { Id = "main", Elements = ["มืด"] };
            var bakDark = new MapInfo("ที่ราบสูง", "สำรองมืด", 80, 88) { Id = "bak_dark", Elements = ["มืด"] };
            var bakWind = new MapInfo("ทุ่งลม", "สำรองลม", 80, 88) { Id = "bak_wind", Elements = ["ลม"] };
            var world = new FakeWorld(clock) { Level = 90, Book = [mainDark, bakDark, bakWind] };
            world.MapLevels["สำรองมืด"] = (80, 88);
            world.MapLevels["สำรองลม"] = (80, 88);
            var es = new AppSettings
            {
                MainMap = new() { Region = "ที่ราบสูง", Name = FakeWorld.Main },
                BackupEnabled = true,
                BackupMaps = [new() { Region = "ที่ราบสูง", Name = "สำรองมืด" }, new() { Region = "ทุ่งลม", Name = "สำรองลม" }],
                LevelRangeOn = false,
                ExcludeMobElementsOn = true,
                ExcludeMobElements = ["มืด"],
            };
            var engine = new Engine(world, clock, es, new StateStore(Path.Combine(dir, "state.json")), new EventLog(Path.Combine(dir, "logs"), clock, es.Log, "boot"));
            for (int i = 0; i < 6; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await engine.TickAsync(CancellationToken.None); }
            Assert.Equal(FarmGoal.Backup, engine.State.Goal);
            Assert.Equal("สำรองลม", engine.CurrentTarget.Name);

            // ปิดธาตุหลักเพื่อให้ CheckMainLevel กลับแมปหลัก แล้วมีบอสเกิดที่แมปหลัก -> AvoidBoss ต้องข้าม สำรองมืด ไป สำรองลม ด้วย
            mainDark = mainDark with { Elements = ["ลม"] };
            world.Book = [mainDark, bakDark, bakWind];
            engine.RequestMapBookRefresh();
            var at = clock.UtcNow.AddMinutes(1);
            world.Bosses.Add(new BossInfo("b:1", "b1", "บอสทดสอบ", 90, FakeWorld.Main, FakeWorld.Main, false, at.AddMinutes(-5), at.AddMinutes(25), at.AddMinutes(85)));
            es.AvoidBoss = true;
            engine.RequestBossRefresh();
            for (int i = 0; i < 6; i++) { clock.Advance(TimeSpan.FromSeconds(10)); await engine.TickAsync(CancellationToken.None); }
            Assert.Equal("สำรองลม", engine.CurrentTarget.Name);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SellableStorePieces_CountsAllMaterialsBelowDailyQuotaAtMinPercent()
    {
        var s = new AppSettings { MatQuotaOn = true, MatQuotaMinPercent = 70, MatQuotaSellFromStore = true }; // quota = 1,900
        var econ = new MatEconomySnapshot(
            MarketDay: 2, EconDay: 2,
            SoldToday: new Dictionary<string, int> { ["mat_raptor_claw"] = 62, ["mat_gold_string"] = 1900 },
            MarketPrices: new Dictionary<string, int> { ["mat_raptor_claw"] = 19, ["mat_wolf_fur"] = 7, ["mat_gold_string"] = 20 },
            MatBases: new Dictionary<string, int> { ["mat_raptor_claw"] = 19, ["mat_wolf_fur"] = 7, ["mat_gold_string"] = 29 },
            BagCounts: new Dictionary<string, int> { ["mat_raptor_claw"] = 40 },
            StoreCounts: new Dictionary<string, int> { ["mat_raptor_claw"] = 12609, ["mat_wolf_fur"] = 18550, ["mat_gold_string"] = 3000 });

        // mat_raptor_claw: 1900 - 62 - 40 = 1798 | mat_wolf_fur: 1900 | mat_gold_string: sold 1900 ครบแล้ว = 0
        Assert.Equal(1798 + 1900, MatQuotaPlanner.SellableStorePieces(s, econ));
    }
}
