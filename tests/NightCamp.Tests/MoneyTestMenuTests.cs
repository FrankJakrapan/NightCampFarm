using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>เมนูทดสอบแมปเงิน: นับเหรียญ + ของดรอป − ค่ายา · จัดอันดับตามเงินสุทธิ · แยกตั้งค่าและผลจากทดสอบแมป EXP</summary>
public sealed class MoneyTestMenuTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-moneytest-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly DateTimeOffset Start = new(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);
    const string Canyon = "ใจกลางหุบผา", Oasis = "โอเอซิสแห้งขอด";

    public MoneyTestMenuTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static MapInfo M(string name, int lo, int hi, int? exp = null) => new("ภูมิภาค", name, lo, hi) { ExpPct = exp, Id = name };

    static TestResult R(string name, long? money, double? red = 1, string? note = null) =>
        new(name, "ภูมิภาค", 60, 70, money == null ? null : 0.1, red, money == null ? null : 40, note) { MoneyPerMin = money, LootPerMin = money == null ? null : money - 40 + 16 };

    [Fact]
    public void Pick_UsesMoneySettings_NotExpSettings()
    {
        var s = new AppSettings
        {
            ExpTestMaps = 1, ExpTestList = ["A"],
            MoneyTestMaps = 2, MoneyTestList = ["C"], MoneyTestLvOn = true, MoneyTestLvMin = 50, MoneyTestLvMax = 60,
        };
        var book = new List<MapInfo> { M("A", 80, 90, 99), M("B", 45, 55, 90), M("C", 70, 80), M("D", 85, 95, 100) };
        Assert.Equal(["C", "B"], MoneyTestPlan.Pick(book, s, 90).Select(m => m.Name)); // ติ๊ก C ก่อน แล้วแอปเลือกจากช่วงมอน Lv 50–60
        Assert.Equal(["A"], ExpTestPlan.Pick(book, s, 90).Select(m => m.Name));           // ทดสอบ EXP ใช้ตั้งค่าของตัวเอง
    }

    [Fact]
    public void Rank_ByNetMoney_CostlyAfter_LossAndFailedLast_ThenApplySetsMaps()
    {
        var s = new AppSettings { MaxPotionsPerMinute = 6, MoneyTestBackups = 1, ExpTestBackups = 5 };
        var rep = new ExpTestReport
        {
            Results = [R("ได้น้อย", 100), R("ได้เยอะ", 900), R("เปลืองยา", 2000, red: 10), R("ขาดทุน", -50), R("ตาย", null, null, "ตาย")],
        };
        var ranked = MoneyTestPlan.Rank(rep.Results, s.MaxPotionsPerMinute);
        Assert.Equal(["ได้เยอะ", "ได้น้อย", "เปลืองยา", "ขาดทุน", "ตาย"], ranked.Select(x => x.R.Name));
        Assert.Equal([true, true, false, false, false], ranked.Select(x => x.Ok));
        Assert.Contains("ขาดทุน", ranked[3].Why);
        Assert.Equal("ตาย", ranked[4].Why);

        Assert.NotNull(MoneyTestPlan.Apply(s, rep));
        Assert.Equal("ได้เยอะ", s.MainMap.Name);
        Assert.Equal(["ได้น้อย"], s.BackupMaps.Select(b => b.Name)); // แมปสำรองตามจำนวนของเมนูเงิน ไม่ใช่ของเมนู EXP
        Assert.Equal("ได้เยอะ", rep.AppliedMain);
    }

    [Fact]
    public void Worth_IsCoinsPlusLootPlusPotionsAtShopPrice()
    {
        var o = new Observation
        {
            Gold = 1000, LootValue = 250,
            RedBySize = new Dictionary<string, int> { ["red_m"] = 10, ["red_l"] = 2 },
            BlueBySize = new Dictionary<string, int> { ["blue"] = 5 },
        };
        Assert.Equal(1000 + 250 + 10 * 16 + 2 * 38 + 5 * 3, MoneyTestPlan.Worth(o));
        Assert.Equal(1000 + 250 + 20 * 16, MoneyTestPlan.Worth(new Observation { Gold = 1000, LootValue = 250, RedPotions = 20 })); // ไม่รู้ขนาด: คิดเป็นยากลาง
        Assert.Null(MoneyTestPlan.Worth(new Observation { Gold = 1000 })); // อ่านของในกระเป๋าไม่ได้ = วัดเงินไม่ได้
    }

    Engine NewEngine(FakeWorld w, AppSettings s, out EventLog log)
    {
        log = new EventLog(Path.Combine(_dir, "logs"), _clock, s.Log, "boot");
        return new Engine(w, _clock, s, new StateStore(Path.Combine(_dir, "state.json")), log);
    }

    async Task Ticks(Engine e, AppSettings s, int n)
    {
        for (int i = 0; i < n; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(s.TickSeconds)); }
    }

    [Fact]
    public async Task Engine_RanksByNetMoney_NotExp_AppliesMaps_SavesOwnReport()
    {
        var w = new FakeWorld(_clock) { Loot = 0 };
        foreach (var m in new[] { Canyon, Oasis }) { w.MapLevels[m] = (60, 70); w.FarmMaps.Add(m); }
        w.ExpRates[Canyon] = 0.30; w.LootRates[Canyon] = 100;                       // EXP ดี ของน้อย
        w.ExpRates[Oasis] = 0.05; w.LootRates[Oasis] = 500; w.PotionRates[Oasis] = 2; // EXP น้อย ของเยอะ แต่ดื่มยา 2 ขวด/นาที
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            MoneyTestMaps = 2, MoneyTestList = [Canyon, Oasis], MoneyTestMinutes = 4, MoneyTestApply = true, MoneyTestBackups = 1,
        };
        var e = NewEngine(w, s, out var log);
        await Ticks(e, s, 10);
        e.RequestMoneyTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70), new MapInfo("แดนใต้สีแดง", Oasis, 60, 70)]);
        Assert.True(e.MoneyTestRunning);
        Assert.False(e.ExpTestRunning);
        var end = _clock.UtcNow + TimeSpan.FromMinutes(40);
        while (e.MoneyTestRunning && _clock.UtcNow < end) await Ticks(e, s, 1);
        log.Dispose();

        Assert.False(e.MoneyTestRunning);
        var rep = e.LastMoneyTest!;
        Assert.NotNull(rep.FinishedAt);
        var canyon = rep.Results.Single(r => r.Name == Canyon);
        var oasis = rep.Results.Single(r => r.Name == Oasis);
        Assert.InRange(canyon.MoneyPerMin!.Value, 125, 150);  // เหรียญ 40 + ของ 100
        Assert.InRange(oasis.MoneyPerMin!.Value, 480, 545);   // 40 + 500 − ยากลาง 2 ขวด (32)
        Assert.InRange(oasis.LootPerMin!.Value, 470, 510);
        Assert.InRange(oasis.PotionCostPerMin!.Value, 20, 45);
        Assert.True(canyon.ExpPerMin > oasis.ExpPerMin);
        Assert.Equal(Oasis, s.MainMap.Name);                   // อันดับเงิน ไม่ใช่อันดับ EXP
        Assert.Equal([Canyon], s.BackupMaps.Select(b => b.Name));
        Assert.Null(e.LastExpTest);                            // ผลทดสอบ EXP ไม่โดนทับ
        Assert.False(e.State.TestMoney);
        var saved = ExpTestStore.Load(ExpTestStore.MoneyPathNextTo(Path.Combine(_dir, "state.json")))!;
        Assert.Equal(Oasis, saved.AppliedMain);
        Assert.False(File.Exists(ExpTestStore.PathNextTo(Path.Combine(_dir, "state.json"))));
    }

    [Fact]
    public async Task Engine_ShopTripMidTest_LootSoldAtShop_IsNotCountedTwice()
    {
        var w = new FakeWorld(_clock) { Loot = 0 };
        w.MapLevels[Canyon] = (60, 70); w.FarmMaps.Add(Canyon);
        w.LootRates[Canyon] = 300;
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            MoneyTestMaps = 1, MoneyTestList = [Canyon], MoneyTestMinutes = 10,
        };
        var e = NewEngine(w, s, out var log);
        await Ticks(e, s, 10);
        e.RequestMoneyTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        int full = (int)(w.WeightMax * s.ShopWeightPercent / 100.0);
        double perTick = (full - w.WeightAfterShop) / 4.0 / 60 * s.TickSeconds; // กระเป๋าเต็มทุก 4 นาทีในแมป
        var t0 = _clock.UtcNow;
        while (e.MoneyTestRunning && _clock.UtcNow - t0 < TimeSpan.FromMinutes(40))
        {
            if (w.Map == Canyon) w.Weight += (int)Math.Ceiling(perTick);
            await Ticks(e, s, 1);
        }
        log.Dispose();
        Assert.True(EventLog.ReadAll(Path.Combine(_dir, "logs")).Count(ev => ev["type"]!.ToString() == "shop_trip") >= 2);
        var r = e.LastMoneyTest!.Results.Single();
        Assert.Null(r.Note);
        Assert.InRange(r.MoneyPerMin!.Value, 300, 380); // ขายของที่ร้านแล้วเหรียญเพิ่ม แต่ช่วงที่อยู่นอกแมปไม่นับ
    }

    [Fact]
    public async Task Engine_LootUnreadable_ResultHasNoMoney_AndIsNotPicked()
    {
        var w = new FakeWorld(_clock); // Loot = null: อ่านของในกระเป๋าไม่ได้
        w.MapLevels[Canyon] = (60, 70); w.FarmMaps.Add(Canyon);
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            MoneyTestMaps = 1, MoneyTestList = [Canyon], MoneyTestMinutes = 5, MoneyTestApply = true,
        };
        var e = NewEngine(w, s, out var log);
        await Ticks(e, s, 10);
        e.RequestMoneyTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        var end = _clock.UtcNow + TimeSpan.FromMinutes(20);
        while (e.MoneyTestRunning && _clock.UtcNow < end) await Ticks(e, s, 1);
        log.Dispose();
        var r = e.LastMoneyTest!.Results.Single();
        Assert.Null(r.MoneyPerMin);
        Assert.NotNull(r.GoldPerMin);
        Assert.Equal(FakeWorld.Main, s.MainMap.Name); // ไม่มีแมปที่วัดเงินได้ = ไม่เปลี่ยนแมปหลัก
        Assert.Equal("วัดเงินไม่ได้", MoneyTestPlan.Rank(e.LastMoneyTest.Results, s.MaxPotionsPerMinute).Single().Why);
    }

    [Fact]
    public async Task Engine_CancelMoneyTest_KeepsExpMenuUntouched_AndCanStartExpAfter()
    {
        var w = new FakeWorld(_clock) { Loot = 0 };
        w.MapLevels[Canyon] = (60, 70); w.FarmMaps.Add(Canyon);
        var s = new AppSettings
        {
            TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
            MoneyTestMaps = 1, MoneyTestList = [Canyon], MoneyTestMinutes = 10, ExpTestMaps = 1, ExpTestList = [Canyon], ExpTestMinutes = 5,
        };
        var e = NewEngine(w, s, out var log);
        await Ticks(e, s, 10);
        e.RequestMoneyTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        await Ticks(e, s, 20);
        Assert.NotNull(e.MoneyTestQueue);
        Assert.Null(e.ExpTestQueue);
        e.CancelMoneyTest();
        Assert.False(e.MoneyTestRunning);
        await Ticks(e, s, 2);
        Assert.True(e.LastMoneyTest!.Cancelled);
        Assert.False(e.State.TestMoney);
        e.RequestExpTest([new MapInfo("แดนใต้สีแดง", Canyon, 60, 70)]);
        Assert.True(e.ExpTestRunning);
        Assert.False(e.MoneyTestRunning);
        var end = _clock.UtcNow + TimeSpan.FromMinutes(20);
        while (e.ExpTestRunning && _clock.UtcNow < end) await Ticks(e, s, 1);
        log.Dispose();
        Assert.Single(e.LastExpTest!.Results);
        Assert.True(e.LastMoneyTest.Cancelled); // ผลทดสอบเงินที่ยกเลิกไว้ยังอยู่ ไม่โดนทดสอบ EXP ทับ
    }

    [Fact]
    public void CharacterSwitch_MovesMoneyReportWithTheCharacter()
    {
        var statePath = Path.Combine(_dir, "state.json");
        var store = new StateStore(statePath);
        ExpTestStore.Save(ExpTestStore.MoneyPathNextTo(statePath), new ExpTestReport { Level = 62 });
        store.Keep("ตัวแรก");
        Assert.False(File.Exists(ExpTestStore.MoneyPathNextTo(statePath)));
        Assert.True(store.HasKept("ตัวแรก"));
        store.Take("ตัวแรก");
        Assert.Equal(62, ExpTestStore.Load(ExpTestStore.MoneyPathNextTo(statePath))!.Level);
    }
}
