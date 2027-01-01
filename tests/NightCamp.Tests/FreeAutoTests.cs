using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>No Premium: the app shops at ลุงโกโก้ itself, sets the AUTO potion threshold and picks maps by EXP%.</summary>
public sealed class FreeAutoTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-free-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly DateTimeOffset Start = new(2026, 12, 8, 23, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups, AutoPickMap = true, MaxDeaths = 2 };

    const string Canyon = "ใจกลางหุบผา";
    const string Oasis = "โอเอซิสแห้งขอด";
    const string Meteor = "ปล่องดาวตก ชั้น 3";

    public FreeAutoTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
        _w.MapLevels[Canyon] = (70, 80);
        _w.MapLevels[Oasis] = (70, 80);
        _w.FarmMaps.Add(Canyon);
        _w.FarmMaps.Add(Oasis);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    (Engine, EventLog) NewEngine()
    {
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "boot");
        return (new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log), log);
    }

    /// <summary>Map checks only happen in the safe camp (the map panel stops AUTO drinking).</summary>
    void StartAtCamp()
    {
        _w.Map = FakeWorld.Camp;
        _w.AutoOn = false;
    }

    async Task Run(Engine e, TimeSpan d)
    {
        var end = _clock.UtcNow + d;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<JsonObject> Events(string type) =>
        EventLog.ReadAll(Path.Combine(_dir, "logs")).Where(e => e["type"]!.ToString() == type).ToList();

    static MapAdvice Advice(int? here) => new(here,
    [
        new MapCandidate(Meteor, "แดนใต้สีแดง", 72, 78, 97, false, "ชั้นในดันเจี้ยน/ไม่มีหมุด"),
        new MapCandidate(Canyon, "แดนใต้สีแดง", 70, 80, 93, true, null),
        new MapCandidate(Oasis, "แดนใต้สีแดง", 70, 80, 91, true, null),
    ]);

    [Fact]
    public async Task RedReserve_BuysLargeOnTop_AndReserveDoesNotCountAsLeft()
    {
        Assert.True(new AppSettings().RedReserveOn);
        _s.AutoPickMap = false;
        _s.RedReserveLarge = 30;
        _s.MinRedPotions = 40;
        _w.Vit = 38;           // ยาหลัก = ยากลาง
        _w.Hp = 900;
        _w.RedPotions = 60;    // รวม 60 แต่เป็นยาใหญ่ 30 = ยาหลักเหลือ 30 < 40 → ต้องกลับร้าน
        _w.RedLarge = 30;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(_s.BuyRedTo + 30, trip.Buy["red_m"]);
        Assert.Equal(30, trip.Reserve["red_l"]);
    }

    [Fact]
    public void GearKeepKinds_OldLegendSwitch_KeepsLegendNonWeapons_UntilGridIsSet()
    {
        var s = new AppSettings();
        Assert.Contains("hat|legend", s.GearKeepKinds());
        Assert.Contains("acc|legend", s.GearKeepKinds());
        Assert.DoesNotContain("weapon|legend", s.GearKeepKinds());
        s.KeepLegendArmor = false;
        Assert.Empty(s.GearKeepKinds());
        s.KeepGearKinds = ["hat|epic"];
        Assert.Equal(["hat|epic"], s.GearKeepKinds());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LongOpenPage_RestartsBrowserOnlyAtCamp_ThenFarmsAgain(bool on)
    {
        _s.AutoPickMap = false;
        _s.BrowserRestartOn = on;
        _s.BrowserRestartHours = 5;
        _s.KeepGearKinds = ["acc|epic"];
        _s.KeepWeaponTypes = ["katana", "nodachi"];
        _s.KeepItems = [new("robe_grasshopper", "ชุดมาสคอตตั๊กแตน")];
        _s.KeepBestWeaponOnly = true; _s.KeepBestWeaponCount = 3; _s.SellWeaponsFromStore = true;
        _s.CharacterName = "Rush Bullet"; _s.CharacterSlot = 0;
        _w.PageLoadedAt = _clock.UtcNow - TimeSpan.FromHours(6);
        var (e, log) = NewEngine();
        // ฟาร์มอยู่ในแมป: ไม่ปิดเบราว์เซอร์ตรงนั้น
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(0, _w.BrowserRestarts);
        // ยาใกล้หมด → กลับร้านที่แคมป์ → ปิด-เปิดเบราว์เซอร์ครั้งเดียว → เข้าเกมแล้วกลับไปฟาร์ม
        _w.RedPotions = 30;
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(["acc|epic"], trip.KeepGearKinds);
        Assert.Equal(["katana", "nodachi"], trip.KeepWeaponTypes);
        Assert.Equal(["robe_grasshopper"], trip.KeepItemIds);
        Assert.True(trip.KeepBestWeaponOnly && trip.SellWeaponsFromStore);
        Assert.Equal(3, trip.KeepBestWeaponCount);
        Assert.Equal(on ? 1 : 0, _w.BrowserRestarts);
        Assert.Equal(on ? 1 : 0, Events("browser_restart").Count);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Equal(GameScreen.InGame, _w.Screen);
    }

    [Fact]
    public async Task RedReserve_Off_OrMainIsLarge_NoReserve()
    {
        _s.AutoPickMap = false;
        _w.RedPotions = 30;    // ไม่รู้ VIT = ยาหลักเป็นยาใหญ่อยู่แล้ว
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(_s.BuyRedTo, trip.Buy["red_l"]);
        Assert.Empty(trip.Reserve);
    }

    [Fact]
    public async Task LowPotions_ShopsAtCocoItself_ThenFarmsAgain()
    {
        _s.AutoPickMap = false;
        _w.RedPotions = 30;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        log.Dispose();

        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(_s.BuyRedTo, trip.Buy["red_l"]); // no VIT known -> plan defaults to large bottles
        Assert.True(trip.SellOffClassWeapons && trip.SellWrongElementWeapons && trip.KeepWeaponElement == "fire");
        Assert.False(trip.KeepBestWeaponOnly || trip.SellWeaponsFromStore); // ปิดไว้ตั้งต้น
        Assert.DoesNotContain(_w.Commands, c => c.cmd is BuySuppliesCmd); // Premium not used
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task PotionsRunOutAgainSoon_ShopsAgainWithoutWaitingRetryTime()
    {
        _s.AutoPickMap = false;
        _w.RedPotions = 30;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Single(_w.ShopTrips);
        _w.RedPotions = 5; // ใช้ยาหมดเร็ว ภายใน 10 นาที
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(2, _w.ShopTrips.Count);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task WornGear_GoesToShopToRepair()
    {
        _s.AutoPickMap = false;
        _w.Durability = 19;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        log.Dispose();
        // ของใกล้พังต่ำกว่าเกณฑ์ซ่อม: กลับไปซ่อมเองครั้งเดียว ไม่รอให้กระเป๋าหนัก
        Assert.Single(_w.ShopTrips);
        Assert.Equal(100, _w.Durability);
    }

    [Fact]
    public async Task HeavyBagAgainSoon_ShopsAgainWithoutWaitingRetryTime()
    {
        _s.AutoPickMap = false;
        _w.Weight = 3000;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Single(_w.ShopTrips);
        _w.Weight = 3000; // เก็บของเต็มอีกภายใน 10 นาที
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(2, _w.ShopTrips.Count);
    }

    [Fact]
    public async Task StillHeavyAfterShop_WaitsRetryTime_NoLoop()
    {
        _s.AutoPickMap = false;
        _w.Weight = 3000;
        _w.WeightAfterShop = 3000; // ขายแล้วยังหนัก (ยา/ของที่เก็บไว้)
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Single(_w.ShopTrips);
        Assert.Contains(Events("problem"), ev => ev["code"]?.ToString() == "shop-still");
    }

    [Fact]
    public async Task StoppedDuringShop_RestartShopsRightAway_NoWaitAtCamp()
    {
        _s.AutoPickMap = false;
        _w.RedPotions = 0;
        _w.StopDuringShop = true;
        var (e, log) = NewEngine();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(e, TimeSpan.FromMinutes(1)));
        e.Shutdown("กดหยุด"); // ปุ่มหยุดบันทึกสถานะลงไฟล์
        log.Dispose();
        Assert.Empty(_w.ShopTrips);
        var (e2, log2) = NewEngine(); // กดเริ่มฟาร์มใหม่
        await Run(e2, TimeSpan.FromMinutes(2));
        log2.Dispose();
        Assert.Single(_w.ShopTrips);
        Assert.DoesNotContain(Events("problem"), ev => ev["code"]?.ToString() == "shop-still");
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task Boosts_OneAtATime_NextOnlyAfterExpiry()
    {
        _s.AutoPickMap = false;
        _s.UseExpBoost = true;
        _s.UseDropBoost = true; // job ปิดไว้
        _w.BoostHave = new() { ["exp"] = 3, ["job"] = 3, ["drop"] = 3 };
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal(["exp", "drop"], _w.BoostsUsed);
        await Run(e, TimeSpan.FromMinutes(20));
        Assert.Equal(2, _w.BoostsUsed.Count); // ยังไม่หมดเวลา ไม่ใช้ซ้อน
        await Run(e, TimeSpan.FromMinutes(10));
        log.Dispose();
        Assert.Equal(["exp", "drop", "exp", "drop"], _w.BoostsUsed);
        Assert.Equal(3, _w.BoostHave["job"]);
    }

    [Fact]
    public async Task Boosts_KeepInBag_StopsAtKeep_EvenAfterRestart()
    {
        _s.AutoPickMap = false;
        _s.UseExpBoost = true;
        _s.BoostKeep["exp"] = 3; // มี 5 ใบ เก็บไว้ 3 = ใช้แค่ 2 ใบ
        _w.BoostHave = new() { ["exp"] = 5 };
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40)); // ใช้ไป 2 ใบ (ใบที่ 2 ตอนนาที 30)
        log.Dispose();
        Assert.Equal(["exp", "exp"], _w.BoostsUsed);
        var (e2, log2) = NewEngine(); // ปิดเปิดแอปใหม่ = ไม่นับใหม่ เพราะดูจากกระเป๋าจริง
        await Run(e2, TimeSpan.FromMinutes(70));
        log2.Dispose();
        Assert.Equal(2, _w.BoostsUsed.Count);
        Assert.Equal(3, _w.BoostHave["exp"]);
        Assert.True(_s.UseExpBoost);
    }

    [Fact]
    public async Task Boosts_SlowServer_NoDoubleSpend()
    {
        _s.AutoPickMap = false;
        _s.UseExpBoost = true;
        _w.BoostHave = new() { ["exp"] = 5, ["job"] = 0, ["drop"] = 0 };
        _w.BoostServerSlow = true; // ใช้แล้วเกมไม่ขึ้นเวลา
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Single(_w.BoostsUsed);
    }

    [Fact]
    public async Task Boosts_NotUsedAtCamp()
    {
        _s.AutoPickMap = false;
        _s.UseExpBoost = true;
        _w.BoostHave = new() { ["exp"] = 2, ["job"] = 0, ["drop"] = 0 };
        StartAtCamp();
        var (e, log) = NewEngine();
        await e.TickAsync(CancellationToken.None);
        Assert.Empty(_w.BoostsUsed);
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Single(_w.BoostsUsed);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task OtherPlayerStays_HopsChannel_ThenFarmsAgain()
    {
        _s.AutoPickMap = false;
        _w.OthersOnMap = 1;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        log.Dispose();
        Assert.Equal(1, _w.ChannelHops);
        Assert.Equal(4, _w.Channel);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task PasserBy_NoHop()
    {
        _s.AutoPickMap = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(1));
        _w.OthersOnMap = 1;
        await Run(e, TimeSpan.FromSeconds(30));
        _w.OthersOnMap = 0;
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(0, _w.ChannelHops);
    }

    [Fact]
    public async Task InParty_NoHop()
    {
        _s.AutoPickMap = false;
        _w.OthersOnMap = 2;
        _w.InParty = true;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        log.Dispose();
        Assert.Equal(0, _w.ChannelHops);
    }

    [Fact]
    public async Task HopAllowInParty_HopsWhenStrangerPresent()
    {
        _s.AutoPickMap = false;
        _s.HopAllowInParty = true;
        _w.InParty = true;
        _w.OthersOnMap = 0; // มีแต่คนในตี้ (ไม่นับ)
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(0, _w.ChannelHops);

        _w.OthersOnMap = 1; // คนนอกตี้เข้ามา
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(1, _w.ChannelHops);
    }

    [Fact]
    public async Task HopMinOthers_WaitsUntilThresholdMet()
    {
        _s.AutoPickMap = false;
        _s.HopMinOthers = 2;
        _w.OthersOnMap = 1; // ยังไม่ถึงเกณฑ์ 2 คน
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(0, _w.ChannelHops);

        _w.OthersOnMap = 2; // ถึงเกณฑ์แล้ว
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        var hop = Assert.IsType<ChangeChannelCmd>(_w.Commands.Select(c => c.cmd).OfType<ChangeChannelCmd>().First());
        Assert.Equal(2, hop.MinOthers);
        Assert.Equal(1, _w.ChannelHops);
    }

    [Fact]
    public async Task CrowdAgainAfterHop_WaitsCooldown()
    {
        _s.AutoPickMap = false;
        _w.OthersOnMap = 1;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(1, _w.ChannelHops);
        _w.OthersOnMap = 1; // CH ใหม่ก็มีคนเข้ามา
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(1, _w.ChannelHops);
        // ระหว่างพัก (5 นาทีนับจากย้ายเสร็จ) ฟาร์มต่อ แต่บอกบนจอว่ารออยู่ (เจ้าของ 15 ธ.ค. 2026: ดูเหมือนแอปไม่ย้าย)
        var r = await e.TickAsync(CancellationToken.None);
        Assert.Contains("ย้าย CH ได้หลัง", r.Plan);
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(2, _w.ChannelHops);
    }

    [Fact]
    public async Task HopCooldown_CountsFromHopDone_NotFromLeaving()
    {
        // เกมนับ 5 นาทีจากตอนย้ายเสร็จ: ถ้านับจากตอนเริ่มกลับฐาน (ก่อนย้ายจริง ~1 นาที) จะไปถึงฐานแล้วโดนเกมปฏิเสธ
        _s.AutoPickMap = false;
        _s.HopCooldownMinutes = 5;
        _w.OthersOnMap = 1;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(1, _w.ChannelHops);
        Assert.Equal(_w.LastHopAt, e.State.LastHopUtc);
    }

    [Fact]
    public async Task NoBetterChannel_DoesNotBurnHopCooldown_AndHopsWhenBetterOpensOrStrangerJoins()
    {
        _s.AutoPickMap = false;
        _s.HopCooldownMinutes = 10;
        _w.OthersOnMap = 1;
        _w.ChannelNoBetter = true; // ทุก CH มีคน ≥ 1 คนเท่ากัน
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(0, _w.ChannelHops);
        Assert.Null(e.State.LastHopUtc); // ไม่ผลาญคูลดาวน์ 10 นาที

        // มีคนนอกตี้เพิ่มเข้า CH เรา (1 → 2 คน) ขณะที่ CH อื่นมี 1 คน -> ปลดรอและเช็กย้ายทันทีไม่ต้องรอครบ 45 วิหรือ 10 นาที
        _w.ChannelNoBetter = false;
        _w.OthersOnMap = 2;
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(1, _w.ChannelHops);
    }

    [Fact]
    public async Task MaxLevel_ExpMax_StillLogsProgressAndGold()
    {
        // เลเวล 99: เกมขึ้น "EXP MAX" แทน % · เดิมอ่านไม่ออก = ไม่จด progress เลย หน้าสรุปไม่มีเงิน
        _s.AutoPickMap = false;
        _w.ExpMax = true;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40));
        log.Dispose();
        var p = Events("progress");
        Assert.True(p.Count >= 2);
        Assert.All(p, x => Assert.NotNull(x["gold"]));
        var sum = NightSummary.FromDirectory(Path.Combine(_dir, "logs"))!;
        Assert.NotNull(sum.GoldGained);
    }

    [Fact]
    public async Task AutoWontTurnOn_DoesNotStandOnMap_DeathsNotBlamedOnMap_RestsThenFarms()
    {
        _s.AutoPickMap = false;
        _w.AutoBlocked = true;
        StartAtCamp();
        var (e, log) = NewEngine();
        // เปิด AUTO ไม่ติดครบ 3 ครั้ง: ไม่ยืนในแมปมอน วาร์ปกลับแคมป์ระหว่างรอ
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.NotEmpty(Events("safe_warp"));
        Assert.Equal(FakeWorld.Camp, _w.Map);
        // ตายระหว่างเปิด AUTO ไม่ติด 2 ครั้ง = ตายเพราะระบบ: ไม่โทษแมป · พักที่แคมป์แล้วลองใหม่
        _w.DieAndRespawnAtCamp(_clock.UtcNow);
        await Run(e, TimeSpan.FromSeconds(30));
        _w.DieAndRespawnAtCamp(_clock.UtcNow);
        await Run(e, TimeSpan.FromSeconds(30));
        Assert.All(Events("dead"), x => Assert.Contains("AUTO ไม่ติด", x["cause"]!.ToString()));
        Assert.DoesNotContain(Events("death_guard"), x => x["action"]!.ToString() == "main_unsafe");
        Assert.Contains(Events("death_guard"), x => x["action"]!.ToString() == "rest");
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        _w.AutoBlocked = false;
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task GameIgnoresCommands_ReloadsPage_InsteadOfLoopingForHours()
    {
        // หน้าเกมเพี้ยน: กด Z แล้ว AUTO ไม่เปิด วนอยู่อย่างนั้นจนกว่าจะรีโหลดหน้าเกม (จอ 2 เคยค้างแบบนี้ 4 ชม.ครึ่ง)
        _s.AutoPickMap = false;
        _w.AutoBlocked = true;
        _w.ReloadFixesAuto = true;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(45));
        log.Dispose();
        Assert.Equal(1, _w.Reloads);
        Assert.Contains(Events("page_recover"), x => x["reason"]!.ToString().Contains("เกมไม่ทำตามคำสั่ง"));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task AppReopenedAtCamp_ReloadsPageOnce_ThenFarms()
    {
        // เปิดแอปใหม่ทั้งที่หน้าเกมเปิดค้าง: เกมไม่ทำตามคำสั่งจนกว่าจะรีโหลด (จอ 1 ตาย 10 ครั้ง จอ 2 ตาย 3 ครั้งก่อนระบบเดิมรีโหลดให้)
        _s.AutoPickMap = false;
        StartAtCamp();
        var (e1, log1) = NewEngine();
        await Run(e1, TimeSpan.FromMinutes(10));
        log1.Dispose();
        Assert.Equal(0, _w.Reloads); // เปิดครั้งแรก ไม่รีโหลด
        StartAtCamp();
        _w.AutoBlocked = true;
        _w.ReloadFixesAuto = true;
        var (e2, log2) = NewEngine();
        await Run(e2, TimeSpan.FromMinutes(10));
        log2.Dispose();
        Assert.Equal(1, _w.Reloads);
        Assert.Contains(Events("page_recover"), x => x["reason"]!.ToString().Contains("เปิดแอปใหม่"));
        Assert.Empty(Events("dead"));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task AutoFailsOnceInAWhile_NoReload()
    {
        _s.AutoPickMap = false;
        StartAtCamp();
        var (e, log) = NewEngine();
        for (int i = 0; i < 4; i++)
        {
            _w.AutoBlocked = true;
            await Run(e, TimeSpan.FromSeconds(20)); // ล้มครั้งเดียว แล้วกลับมาเปิดติด ฟาร์มต่อ
            _w.AutoBlocked = false;
            await Run(e, TimeSpan.FromMinutes(10));
        }
        log.Dispose();
        Assert.Equal(0, _w.Reloads);
        Assert.Empty(Events("page_recover"));
    }

    [Fact]
    public async Task UnvisitedMain_WarpsNearThenWalks_ThenFarms()
    {
        _s.AutoPickMap = false;
        _w.Unvisited.Add(FakeWorld.Main);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal(1, _w.Walks);
        Assert.NotEmpty(Events("walk_route"));
        Assert.Empty(Events("recover_fail"));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Null(e.State.WalkTo);
        // ระหว่างเดิน (ไม่ใช่แมปเป้าหมาย AUTO ปิด) ไม่วาร์ปกลับแคมป์
        Assert.DoesNotContain(_w.Commands, c => c.cmd is WarpToCampCmd);
        // ถึงแมปแล้ว AUTO ปิด: คำสั่งแรกต้องเป็นเปิด AUTO (เคยตั้งค่า AUTO ในเกมก่อน ยืนเฉยให้มอนรุมจนตาย)
        var arrived = _w.Commands.First(c => c.cmd is TravelCmd).at + TimeSpan.FromSeconds(150);
        Assert.IsType<SetAutoCmd>(_w.Commands.First(c => c.at >= arrived).cmd);
        Assert.True(((SetAutoCmd)_w.Commands.First(c => c.at >= arrived).cmd).On);
    }

    [Fact]
    public async Task RepairEveryTrip_GoesIntoTheShopPlan()
    {
        _s.AutoPickMap = false;
        _s.RepairEveryTrip = true;
        _w.Weight = _w.WeightMax; // กระเป๋าเต็ม = กลับไปขาย
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        var trip = _w.Commands.Select(c => c.cmd).OfType<ShopTripCmd>().First();
        Assert.True(trip.Plan.RepairEveryTrip);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KeepCraftMats_GoesIntoTheShopPlan(bool on)
    {
        _s.AutoPickMap = false;
        _s.KeepCraftMats = on;
        _w.Weight = _w.WeightMax; // กระเป๋าเต็ม = กลับไปขาย
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(on, _w.Commands.Select(c => c.cmd).OfType<ShopTripCmd>().First().Plan.KeepCraftMats);
    }

    [Theory]
    [InlineData(false, 20, 0)]  // ปิดไว้ = ไม่ต้ม
    [InlineData(true, 20, 20)]
    [InlineData(true, 0, 5)]    // ไฟล์ตั้งค่าแก้มือ: อย่างน้อยหนึ่งหม้อ
    [InlineData(true, 999, 100)]
    public async Task BrewSwift_GoesIntoTheShopPlan(bool on, int to, int want)
    {
        _s.AutoPickMap = false;
        (_s.BrewSwift, _s.BrewSwiftTo) = (on, to);
        _w.Weight = _w.WeightMax; // กระเป๋าเต็ม = กลับไปขาย
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(want, _w.Commands.Select(c => c.cmd).OfType<ShopTripCmd>().First().Plan.BrewSwiftTo);
    }

    const string BossMapName = "ลานบอส";

    BossInfo AddBoss(TimeSpan liveFor, TimeSpan startsIn = default)
    {
        _s.AutoPickMap = false;
        _s.BossHuntOn = true;
        _s.BossPicks.Add(new BossPick { Key = "bossmap:king", Name = "ราชาทดสอบ", Lv = 80, MapName = BossMapName });
        _w.MapLevels[BossMapName] = (70, 80);
        var start = _clock.UtcNow + startsIn;
        var b = new BossInfo("bossmap:king", "king", "ราชาทดสอบ", 80, BossMapName, BossMapName, false,
            start - TimeSpan.FromSeconds(1), start + liveFor, start + TimeSpan.FromHours(2));
        _w.Bosses.Add(b);
        return b;
    }

    [Fact]
    public async Task Mail_NonStopBossHunting_StillChecksOnTheWay_NotWhileFightingTheBoss()
    {
        (_s.MailAuto, _s.MailAutoAt) = (true, 150);
        _w.MailOpen = 190;
        AddBoss(TimeSpan.FromHours(2));
        StartAtCamp();
        var (e, log) = NewEngine();
        int Sent() => _w.Commands.Select(c => c.cmd).OfType<MailCmd>().Count();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(1, Sent()); // มีบอสเป็นเป้าตั้งแต่รอบแรก ก็ยังได้ตรวจระหว่างทาง
        Assert.True(e.State.BossEverSeen);
        await Run(e, TimeSpan.FromMinutes(30));
        log.Dispose();
        Assert.Equal(1, Sent()); // ตีบอสอยู่ ไม่เปิดกล่อง
    }

    static SeasonInfo SeasonAt(string kind, int need, bool firstClaimable = false) => new("ซีซัน 1", null, false,
    [
        new SeasonStep(1, "kill", "ล่ามอนสเตอร์ 300 ตัว", 300, 300, true, true, firstClaimable, "ยาแดงกลาง ×50"),
        new SeasonStep(2, kind, kind, 0, need, true, false, false, "5,000 ทอง"),
        new SeasonStep(3, "kill", "ล่ามอนสเตอร์ 1,000 ตัว", 0, 1000, false, false, false, "กล่อง"),
    ]);

    BossInfo SeasonBoss(string id, int lv, string map, bool live, TimeSpan? startsIn = null)
    {
        _w.MapLevels[map] = (lv - 5, lv);
        var start = _clock.UtcNow + (startsIn ?? TimeSpan.Zero) - TimeSpan.FromSeconds(1);
        var b = live
            ? new BossInfo(map + ":" + id, id, "บอส " + id, lv, map, map, false, start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2))
            : new BossInfo(map + ":" + id, id, "บอส " + id, lv, map, map, false, start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2));
        _w.Bosses.Add(b);
        return b;
    }

    [Fact]
    public async Task Season_BossStep_HuntsLowestLiveBossWithinLevel_AndClaimsReward()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("boss", 1, firstClaimable: true);
        SeasonBoss("big", 90, "ลานบอสใหญ่", live: true);                              // เกินเลเวลเรา (70) + 5
        SeasonBoss("mid", 60, "ลานบอสกลาง", live: true);                              // ← ตัวนี้
        SeasonBoss("tiny", 30, "ลานบอสจิ๋ว", live: false, startsIn: TimeSpan.FromHours(1)); // ต่ำสุดแต่ยังไม่เกิด
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal("ลานบอสกลาง", _w.Map);
        Assert.Equal("ลานบอสกลาง:mid", e.CurrentBoss?.Key);
        Assert.Equal([1], _w.SeasonClaims);
        Assert.Contains("บอส mid", e.SeasonStatus());
    }

    [Fact]
    public async Task Season_BossTooStrong_GivesUpAfterTries_ThenNextBoss()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _s.SeasonBossTries = 2;
        _w.Season = SeasonAt("boss", 1);
        SeasonBoss("a", 50, "ลานบอสเอ", live: true);
        SeasonBoss("b", 60, "ลานบอสบี", live: true);
        _w.DeadlyMaps.Add("ลานบอสเอ");
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(12));
        log.Dispose();
        Assert.Equal(70, e.State.SeasonBossGaveUp["ลานบอสเอ:a"]);
        Assert.Single(Events("season_boss"), ev => ev["action"]?.ToString() == "give_up");
        Assert.Equal("ลานบอสบี", _w.Map);
    }

    [Fact]
    public async Task Season_HandStep_TellsOnce_AndFarmsNormally()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("daily", 3);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Single(Events("problem"), ev => ev["code"]?.ToString() == "season-hand");
        Assert.Contains("ต้องทำเอง", e.SeasonStatus());
    }

    [Fact]
    public async Task Season_LifeStep_WarpsToCamp_WorksAtSafeFarm_ThenBackToFarming()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("wood", 5);
        _w.Map = FakeWorld.Main;
        _w.AutoOn = true;
        var (e, log) = NewEngine();
        // ฟาร์มอยู่ (AUTO เปิด): วาร์ปกลับแคมป์ (ไม่ปิด AUTO กลางการสู้) แล้วเดินไปฟาร์มหิ่งห้อย ไม่เปิด AUTO ที่นั่น
        for (int i = 0; i < 12 && _w.Map != FakeWorld.LifeFarm; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Contains(_w.Commands, c => c.cmd is WarpToCampCmd);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is SetAutoCmd { On: false });
        Assert.Equal(FakeWorld.LifeFarm, _w.Map);
        Assert.Equal("wood", _w.LifeJob);
        Assert.False(_w.AutoOn);
        Assert.Contains("ตัดไม้", e.SeasonStatus());
        // ครบ 5 ชิ้น: รับรางวัล หยุดตัวทำงาน แล้วกลับไปฟาร์มแมปหลักเอง
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal([2], _w.SeasonClaims);
        Assert.Null(_w.LifeJob);
        Assert.Equal(1, _w.LifeStops);
        Assert.Null(e.State.LifeJob);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Contains(Events("season_life"), ev => ev["action"]?.ToString() == "start");
        Assert.Contains(Events("season_life"), ev => ev["action"]?.ToString() == "stop");
        Assert.DoesNotContain(Events("problem"), ev => ev["code"]?.ToString() is "season-hand" or "no-progress");
    }

    [Fact]
    public async Task Season_CookStep_DoneByWorkerAtSafeFarm()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("cook", 3);
        StartAtCamp();
        var (e, log) = NewEngine();
        for (int i = 0; i < 12 && _w.Map != FakeWorld.LifeFarm; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("cook", _w.LifeJob);
        Assert.Contains("ทำอาหาร", e.SeasonStatus());
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal([2], _w.SeasonClaims);
        Assert.Null(_w.LifeJob);
        Assert.DoesNotContain(Events("problem"), ev => ev["code"]?.ToString() == "season-hand");
    }

    [Fact]
    public async Task Season_CookBlockedByLevel_TrainsFarmFirst_ThenCooks()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("cook", 3);
        _w.CookNeed = new LifeNeed("farm", 4, "ปลูกสมุนไพรฮีลทำปลาเสียบไม้ย่าง");
        StartAtCamp();
        var (e, log) = NewEngine();
        for (int i = 0; i < 12 && _w.LifeJob != "farm"; i++) await Run(e, TimeSpan.FromSeconds(10));
        // ทำอาหารบอกว่าติดเลเวลปลูกผัก: ไปฝึกปลูกผักก่อน
        Assert.Equal("farm", _w.LifeJob);
        Assert.Contains("ติดเลเวล", e.SeasonStatus());
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        // ถึงเลเวลแล้วกลับไปทำอาหารจนครบ
        Assert.True(_w.LifeLv["farm"] >= 4);
        Assert.Equal([2], _w.SeasonClaims);
        Assert.Contains(Events("season_life"), ev => ev["action"]?.ToString() == "need" && ev["skill"]?.ToString() == "farm");
        Assert.Contains(Events("life_lv"), ev => ev["skill"]?.ToString() == "farm");
    }

    [Fact]
    public async Task LifeTrain_TrainsToTargets_ThenFarmsMonsters()
    {
        _s.AutoPickMap = false;
        _s.LifeTrainOn = true;
        _s.LifeTrainFarm = 3;
        _s.LifeTrainMine = 2;
        _s.LifeTrainWood = 0;
        _s.LifeTrainFish = 0;
        _w.Map = FakeWorld.Main;
        _w.AutoOn = true;
        var (e, log) = NewEngine();
        for (int i = 0; i < 12 && _w.Map != FakeWorld.LifeFarm; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Contains(_w.Commands, c => c.cmd is WarpToCampCmd);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is SetAutoCmd { On: false });
        Assert.Equal("farm", _w.LifeJob);
        Assert.Contains("ฝึกปลูกผัก", e.LifeTrainStatus());
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.True(_w.LifeLv["farm"] >= 3);
        Assert.True(_w.LifeLv["mine"] >= 2);
        Assert.Equal(1, _w.LifeLv["wood"]);
        Assert.Contains(_w.Commands, c => c.cmd is LifeWorkCmd { Skill: "mine" });
        Assert.DoesNotContain(_w.Commands, c => c.cmd is LifeWorkCmd { Skill: "wood" or "fish" });
        Assert.Null(_w.LifeJob);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Contains("ครบเป้า", e.LifeTrainStatus());
    }

    [Fact]
    public async Task LifeFarm_ContinuousSkill_StaysAtLifeFarm()
    {
        _s.AutoPickMap = false;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _w.Map = FakeWorld.Main;
        _w.AutoOn = true;
        var (e, log) = NewEngine();
        for (int i = 0; i < 12 && _w.Map != FakeWorld.LifeFarm; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("mine", _w.LifeJob);
        Assert.Contains("ขุดแร่", e.LifeFarmStatus());
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal("mine", _w.LifeJob);
        Assert.Equal(FakeWorld.LifeFarm, _w.Map);
        Assert.True(_w.LifeLv["mine"] > 1);
    }

    [Fact]
    public async Task LifeFarm_Priority_SeasonThenTrainThenContinuous()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _s.LifeTrainOn = true;
        _s.LifeTrainFarm = 2;
        _s.LifeTrainMine = 0;
        _s.LifeTrainWood = 0;
        _s.LifeTrainFish = 0;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _w.Season = SeasonAt("wood", 3);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromSeconds(20));
        Assert.Equal("wood", _w.LifeJob);
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal([2], _w.SeasonClaims);
        Assert.True(_w.LifeLv["farm"] >= 2);
        Assert.Equal("mine", _w.LifeJob);
        Assert.Contains("ขุดแร่", e.LifeFarmStatus());
        log.Dispose();
    }

    [Fact]
    public async Task LifeFarm_HeavyBag_ReturnsToCampThenResumes()
    {
        _s.AutoPickMap = false;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _s.ShopWeightPercent = 80;
        _s.BuyPotions = false;
        _w.Map = FakeWorld.LifeFarm;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromSeconds(20));
        Assert.Equal("mine", _w.LifeJob);
        _w.Weight = 3000;
        for (int i = 0; i < 12 && _w.LifeJob != null; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Null(_w.LifeJob);
        for (int i = 0; i < 12 && _w.ShopTrips.Count == 0; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Single(_w.ShopTrips);
        for (int i = 0; i < 12 && _w.LifeJob != "mine"; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("mine", _w.LifeJob);
        log.Dispose();
    }

    [Fact]
    public async Task LifeFarm_PicksHighestExpSpot_HopsChannelWhenDepleted_FallsBackToMainOnCooldown()
    {
        _s.AutoPickMap = false;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _s.LifeFarmTargetLv = 0;
        _w.MapLevels["แมปฟักทอง"] = (1, 10);
        _w.LifeSpots =
        [
            new LifeSpot("homefarm", FakeWorld.LifeFarm, "แคมป์", "mine", 2, 20, 3, false),
            new LifeSpot("pumpkin", "แมปฟักทอง", "ทุ่ง", "mine", 8, 80, 5, true),
        ];
        StartAtCamp();
        var (e, log) = NewEngine();
        // 1) เลือกแมปฟักทอง (EXP 80 > 20) แล้วเดินทางไปขุด
        for (int i = 0; i < 12 && _w.Map != "แมปฟักทอง"; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("แมปฟักทอง", _w.Map);
        await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("mine", _w.LifeJob);

        // 2) จุดฟาร์มหมด -> ย้าย CH (ForDepleted = true)
        var ch0 = _w.Channel;
        _w.LifeDepleted = true;
        await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal(ch0 + 1, _w.Channel);
        Assert.Contains(_w.Commands, c => c.cmd is ChangeChannelCmd { ForDepleted: true });

        // 3) กลับไปแมปฟักทองใน CH ใหม่ แล้วหมดอีก + ติดคูลดาวน์ย้าย CH -> กลับไปฟาร์มแมปหลักรอ
        for (int i = 0; i < 12 && _w.Map != "แมปฟักทอง"; i++) await Run(e, TimeSpan.FromSeconds(10));
        _w.LifeDepleted = true;
        _w.ChannelHopCooldownSec = 120;
        await Run(e, TimeSpan.FromSeconds(10));
        Assert.Null(_w.LifeJob);
        for (int i = 0; i < 12 && _w.Map != FakeWorld.Main; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);

        // 4) ครบคูลดาวน์ -> กลับไปขุดที่แมปฟักทองต่อ
        _w.ChannelHopCooldownSec = 0;
        _w.LifeDepleted = false;
        await Run(e, TimeSpan.FromSeconds(130));
        for (int i = 0; i < 12 && _w.Map != "แมปฟักทอง"; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal("แมปฟักทอง", _w.Map);
        log.Dispose();
    }

    [Fact]
    public async Task LifeFarm_StopsAtTargetLevel_ReturnsToMainMap()
    {
        _s.AutoPickMap = false;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _s.LifeFarmTargetLv = 3;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.True(_w.LifeLv["mine"] >= 3);
        Assert.Null(_w.LifeJob);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Contains("ครบเป้า", e.LifeFarmStatus());
        log.Dispose();
    }

    [Fact]
    public async Task LifeFarm_TravelFailure_SkipsBlockedSpotAndFallsBackToNext()
    {
        _s.AutoPickMap = false;
        _s.LifeFarmOn = true;
        _s.LifeFarmSkill = "mine";
        _w.FailTravelTo.Add("ถ้ำแร่ลึก");
        _w.LifeSpots =
        [
            new LifeSpot("deep_cave", "ถ้ำแร่ลึก", "เหมือง", "mine", 10, 100, 4, true),
            new LifeSpot("homefarm", FakeWorld.LifeFarm, "แคมป์", "mine", 2, 20, 3, false),
        ];
        StartAtCamp();
        var (e, log) = NewEngine();
        for (int i = 0; i < 12 && _w.Map != FakeWorld.LifeFarm; i++) await Run(e, TimeSpan.FromSeconds(10));
        Assert.Equal(FakeWorld.LifeFarm, _w.Map);
        Assert.Equal("mine", _w.LifeJob);
        log.Dispose();
    }

    [Fact]
    public async Task Season_LifeStep_AppStopOrPause_ReleasesInGameWorker()
    {
        _s.AutoPickMap = false;
        _s.SeasonOn = true;
        _w.Season = SeasonAt("fish", 50);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(1));
        Assert.Equal("fish", _w.LifeJob);
        // ที่ฟาร์มหิ่งห้อย (ไม่มีมอน) ไม่กินยา แม้เลือดลดเองเหลือ 15%
        var before = _w.Commands.Count;
        _w.Hp = 150;
        await Run(e, TimeSpan.FromSeconds(30));
        Assert.DoesNotContain(_w.Commands.Skip(before), c => c.cmd is DrinkPotionCmd);
        // พักแอป (ดูอย่างเดียว): ปล่อยตัวทำงานในเกม
        e.ObserveOnly = true;
        await e.TickAsync(default);
        Assert.Null(_w.LifeJob);
        // เลิกพัก: ทำต่อ · กดหยุดแอป: ปล่อยอีกครั้ง
        e.ObserveOnly = false;
        await Run(e, TimeSpan.FromSeconds(30));
        Assert.Equal("fish", _w.LifeJob);
        await e.ReleaseGameAsync(default);
        log.Dispose();
        Assert.Null(_w.LifeJob);
        Assert.Equal(2, _w.LifeStops);
        Assert.Equal(FakeWorld.LifeFarm, _w.Map);
    }

    [Fact]
    public async Task Season_Off_DoesNotHuntOrClaim()
    {
        _s.AutoPickMap = false;
        _w.Season = SeasonAt("boss", 1, firstClaimable: true);
        SeasonBoss("mid", 60, "ลานบอสกลาง", live: true);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Empty(_w.SeasonClaims);
        Assert.Null(e.SeasonStatus());
    }

    [Fact]
    public async Task BossLive_HuntsIt_ThenBackToMainWhenRoundEnds()
    {
        AddBoss(TimeSpan.FromMinutes(10));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.True(_w.BossHunts > 0);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "seen");
        // ระหว่างล่าบอสไม่ย้าย CH และไม่วาร์ปหนีเพราะไม่มีความคืบหน้า
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal(BossMapName, _w.Map);
        // หมดรอบเกิด: กลับไปฟาร์มแมปหลัก
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Null(e.CurrentBoss);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "end");
    }

    [Fact]
    public async Task BossFighting_HigherPickSpawns_FinishesThisOneFirst()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        // ตัวที่ลำดับมาก่อน เกิดทีหลังระหว่างกำลังตีตัวแรก
        _s.BossPicks.Insert(0, new BossPick { Key = "bigmap:emperor", Name = "จักรพรรดิทดสอบ", Lv = 85, MapName = "ลานบอสใหญ่" });
        _w.MapLevels["ลานบอสใหญ่"] = (75, 85);
        var start = _clock.UtcNow + TimeSpan.FromMinutes(4);
        _w.Bosses.Add(new BossInfo("bigmap:emperor", "emperor", "จักรพรรดิทดสอบ", 85, "ลานบอสใหญ่", "ลานบอสใหญ่", false,
            start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2)));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "seen");
        // ตัวที่มาก่อนเกิดแล้ว แต่ยังตีตัวนี้อยู่ ห้ามทิ้งไป
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.Equal(BossMapName, _w.Map);
        Assert.Equal("bossmap:king", e.CurrentBoss?.Key);
        Assert.DoesNotContain(Events("boss_hunt"), ev => ev["action"]?.ToString() == "start" && ev["key"]?.ToString() == "bigmap:emperor");
        // ตัวนี้ล้มแล้ว: ค่อยไปตัวที่มาก่อน
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "end" && ev["key"]?.ToString() == "bossmap:king" && ev["reason"]?.ToString() == "ข้ามแล้ว");
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "start" && ev["key"]?.ToString() == "bigmap:emperor");
    }

    [Fact]
    public async Task BossOnTheWay_UserReordersPicks_KeepsGoingToTheSameOne()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _w.BossOnMap = "แมปอื่น"; // ไปถึงแล้วยังไม่เห็นตัว
        var start = _clock.UtcNow - TimeSpan.FromSeconds(1);
        _w.MapLevels["ลานบอสใหญ่"] = (75, 85);
        _w.Bosses.Add(new BossInfo("bigmap:emperor", "emperor", "จักรพรรดิทดสอบ", 85, "ลานบอสใหญ่", "ลานบอสใหญ่", false,
            start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2)));
        _s.BossPicks.Add(new BossPick { Key = "bigmap:emperor", Name = "จักรพรรดิทดสอบ", Lv = 85, MapName = "ลานบอสใหญ่" });
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromSeconds(8));
        Assert.Equal("bossmap:king", e.CurrentBoss?.Key);
        // ผู้ใช้สลับลำดับกลางทาง: ไปตัวเดิมต่อ ไม่สลับไปมา
        for (int i = 0; i < 3; i++)
        {
            _s.BossPicks.Reverse();
            await Run(e, TimeSpan.FromSeconds(3));
        }
        log.Dispose();
        Assert.Equal("bossmap:king", e.CurrentBoss?.Key);
        Assert.DoesNotContain(Events("boss_hunt"), ev => ev["action"]?.ToString() == "start" && ev["key"]?.ToString() == "bigmap:emperor");
    }

    [Fact]
    public async Task FightingABossOnTheMap_PickSpawns_FinishesTheFightFirst()
    {
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(FakeWorld.Main, _w.Map);
        // AUTO กำลังตีบอสของแมป (ไม่อยู่ในลิสต์) แล้วบอสในลิสต์เกิด
        _w.FightingBoss = ("dragon_mom", "แม่มังกรทดสอบ");
        AddBoss(TimeSpan.FromMinutes(30));
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(FakeWorld.Main, _w.Map);
        // ตีจบแล้ว: ค่อยไปล่าบอสในลิสต์
        _w.FightingBoss = null;
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(BossMapName, _w.Map);
    }

    [Fact]
    public async Task FightingAnyBoss_NeedsShop_FinishesTheFightBeforeGoingToCamp()
    {
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(FakeWorld.Main, _w.Map);
        // ตีบอสอยู่ (บอสไหนก็ได้ ไม่อยู่ในลิสต์ล่า) แล้วกระเป๋าหนักจนต้องกลับไปขาย: ไม่วาร์ปกลับแคมป์กลางการตี
        _w.FightingBoss = ("sb_lumen", "ตาลูเมนทดสอบ");
        _w.Weight = _w.WeightMax - 10;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(FakeWorld.Main, _w.Map);
        // ตีจบแล้ว: ค่อยไปขาย
        _w.FightingBoss = null;
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Contains(Events("action"), ev => ev["step"]?.ToString() == "shop");
    }

    [Fact]
    public async Task HuntBoss_TellsTheGameWhenThisRoundStarted()
    {
        // เจ้าของ 16 ธ.ค. 2026: ข่าว "แชนแนลนี้ล้มบอสแล้ว" ของรอบก่อนทำให้ข้ามบอสรอบนี้ทั้งที่เห็นบอสเลือดเต็ม (เงินหมดค่าวาร์ป)
        StartAtCamp();
        var b = AddBoss(TimeSpan.FromMinutes(30));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        var hunt = _w.Commands.Select(c => c.cmd).OfType<HuntBossCmd>().First();
        Assert.Equal(b.Start, hunt.RoundStart);
    }

    [Fact]
    public async Task FightingHuntedBoss_BagHeavy_FinishesTheFightBeforeGoingToCamp()
    {
        // เจ้าของ 16 ธ.ค. 2026: ตีบอสในลิสต์ล่าเหลือเลือด 71% แอปวาร์ปกลับแคมป์ไปขายของ
        StartAtCamp();
        AddBoss(TimeSpan.FromMinutes(30));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.FightingBoss = ("king", "ราชาทดสอบ");
        _w.Weight = _w.WeightMax * 85 / 100;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        Assert.DoesNotContain(Events("action"), ev => ev["step"]?.ToString() == "shop");
        // ยาแดงใกล้หมดจริงระหว่างตี: กลับไปซื้อ
        _w.RedPotions = 3;
        await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        Assert.Contains(Events("action"), ev => ev["step"]?.ToString() == "shop");
    }

    [Fact]
    public async Task BossOutsideHours_FarmsMain_NeverGoes()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _s.BossHoursOn = true; _s.BossHoursFrom = "08:00"; _s.BossHoursTo = "22:00"; // ตอนนี้ 23:00
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Null(e.CurrentBoss);
        Assert.Equal(0, _w.BossHunts);
        Assert.DoesNotContain(Events("boss_hunt"), ev => ev["action"]?.ToString() == "start");
    }

    [Fact]
    public async Task BossHoursEnd_MidHunt_BackToMain()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _s.BossHoursOn = true; _s.BossHoursFrom = "08:00"; _s.BossHoursTo = "23:04"; // ตอนนี้ 23:00 · หมดช่วงอีก 4 นาที
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Null(e.CurrentBoss);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "end" && ev["reason"]?.ToString() == "นอกช่วงเวลาล่าบอส");
    }

    [Fact]
    public async Task BossMapUnreachable_SkipsBossAfterTries_FarmsMainInsteadOfWaiting()
    {
        AddBoss(TimeSpan.FromMinutes(25));
        _w.FailTravelTo.Add(BossMapName);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        // วาร์ปไปแมปบอสไม่ได้ครบรอบ = ข้ามบอสตัวนี้ ไปฟาร์มแมปหลักเลย ไม่พักรอ 5 นาทีแล้วลองใหม่ซ้ำ
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Null(e.CurrentBoss);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip" && ev["reason"]!.ToString().StartsWith("ไปแมปบอสไม่ได้"));
        Assert.DoesNotContain(Events("recover_fail"), ev => ev["step"]?.ToString() == "travel");
    }

    [Fact]
    public async Task BossNotLiveYet_FarmsMain_ThenGoesWhenItSpawns()
    {
        AddBoss(TimeSpan.FromMinutes(30), startsIn: TimeSpan.FromMinutes(6));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.Equal(FakeWorld.Main, _w.Map);
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(BossMapName, _w.Map);
    }

    [Fact]
    public async Task BossSpawns_WhileRoomNameFlickers_WarpsWithinSeconds()
    {
        // ดันเจี้ยน: ชื่อบนจอสลับ "ห้องบอส" กับชื่อแมปไปมา แต่แมปเดิม · เวลารอก่อนวาร์ปต้องไม่เริ่มนับใหม่ทุกครั้งที่ชื่อสลับ
        _w.RoomFlickerMap = FakeWorld.Main;
        AddBoss(TimeSpan.FromMinutes(30), startsIn: TimeSpan.FromMinutes(6));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal(FakeWorld.Main, _w.Map);
        await Run(e, TimeSpan.FromSeconds(90));
        log.Dispose();
        Assert.Equal(BossMapName, _w.Map);
    }

    [Fact]
    public async Task BossKillsFast_Twice_SkipsItFor24Hours_BackToMain_NoMainDeathGuard()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _w.AmbushMap = BossMapName;
        _w.AmbushDrainAutoOn = 60_000; // ตายในรอบเดียวหลังเปิด AUTO
        _w.RespawnHp = 981;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        Assert.Equal(2, _w.Deaths);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
        // ไม่ใช่แค่รอบนี้: ไม่ไปหาบอสที่ฆ่าเราไวอีก 24 ชม. (รอบเกิดหน้าก็ไม่ไป)
        Assert.True(e.State.BossSkip.Values.Single() - Start > TimeSpan.FromHours(23), $"skip until {e.State.BossSkip.Values.Single() - Start}");
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Null(e.State.RestUntilUtc);
        Assert.Equal(FarmGoal.Main, e.State.Goal);
    }

    [Fact]
    public async Task BossNeverSeen_SkipsAfterFiveMinutes_NoChannelHop()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _w.BossVisible = false;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(12));
        log.Dispose();
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Equal(0, _w.ChannelHops);
    }

    [Fact]
    public async Task BossNotAtSpawn_WhileAutoPullsAway_GoesBackToFarmQuickly()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _w.BossVisible = false; // ถูกล้มไปก่อนเราไปถึง
        _w.BossSpotWander = true; // AUTO พาออกห่างจุดเกิด แอปพาเดินกลับ สลับกันทุกรอบ
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip" && ev["reason"]?.ToString()?.Contains("ถึงจุดเกิดบอสแล้วไม่เจอ") == true);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task BossKilled_SkipsAndFarmsMain_NoChannelHop()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.BossKilled = true; // คนอื่นล้มบอสไปแล้ว
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(0, _w.ChannelHops);
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task BossHunt_GameAutoHitsBossOnly_ThenBackToSettings()
    {
        _s.ManageGameAuto = true;
        _s.AutoBoss = false;
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        _w.BossHp = 4;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        var applied = _w.Commands.Select(c => c.cmd).OfType<ApplyGameAutoCmd>().Select(a => a.Config).ToList();
        int on = applied.FindIndex(a => a.BossOnly);
        Assert.True(on >= 0, "ล่าบอสแล้วต้องตั้ง AUTO ให้ตีเฉพาะบอส");
        Assert.True(applied[on].Boss && applied[on].Retaliate);
        var back = applied.Skip(on + 1).FirstOrDefault(a => !a.BossOnly);
        Assert.NotNull(back);
        Assert.False(back!.Boss);
    }

    [Fact]
    public async Task Santa_NearRange_WidensUntilHeDies_ThenRestores()
    {
        _s.ManageGameAuto = true;
        _s.AutoRange = "near";
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.Equal("near", AppliedAuto()[^1].Range);
        _w.SantaSeen = true;
        await Run(e, TimeSpan.FromSeconds(40));
        Assert.True(AppliedAuto()[^1] is { Range: "map", Santa: true, SantaChase: true });
        _w.SantaSeen = false;
        await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        Assert.True(AppliedAuto()[^1] is { Range: "near", SantaChase: false });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Santa_FightHoldsShopTrip_OnlyWhenTicked(bool ticked)
    {
        _s.ManageGameAuto = true;
        _s.AutoSanta = ticked;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.All(AppliedAuto(), a => Assert.Equal(ticked, a.Santa));
        _w.SantaSeen = _w.SantaFight = true;
        _w.Weight = _w.WeightMax - 10;
        int before = _w.Commands.Count;
        await Run(e, TimeSpan.FromMinutes(2));
        bool left = _w.Commands.Skip(before).Any(c => c.cmd is ShopTripCmd);
        Assert.Equal(!ticked, left);
        _w.SantaSeen = _w.SantaFight = false;
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Contains(_w.Commands.Skip(before), c => c.cmd is ShopTripCmd);
    }

    [Fact]
    public async Task Santa_BossSpawns_KillsSantaFirst_ThenIgnoresSantaOnBossMap()
    {
        _s.ManageGameAuto = true;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        _w.SantaSeen = _w.SantaFight = true;
        AddBoss(TimeSpan.FromMinutes(40));
        _w.BossHp = 40;
        await Run(e, TimeSpan.FromMinutes(2));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.DoesNotContain(AppliedAuto(), a => a.BossOnly);
        _w.SantaSeen = _w.SantaFight = false;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.SantaSeen = _w.SantaFight = true;
        await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        Assert.True(AppliedAuto()[^1] is { BossOnly: true, Santa: false });
    }

    List<GameAutoConfig> AppliedAuto() => _w.Commands.Select(c => c.cmd).OfType<ApplyGameAutoCmd>().Select(a => a.Config).ToList();

    [Fact]
    public async Task KeepBuffs_UntickedWhileFarming_AreTickedAgain()
    {
        _s.ManageGameAuto = true;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        int before = AppliedAuto().Count;
        Assert.True(before > 0 && AppliedAuto().All(a => a.KeepBuffs));
        await Run(e, TimeSpan.FromMinutes(10));
        Assert.Equal(before, AppliedAuto().Count); // ติ๊กครบอยู่แล้ว ไม่เปิดหน้าต่าง AUTO ซ้ำ
        _w.BuffsOff = 2; // เรียนบัฟใหม่ หรือมีคนเอาติ๊กออก
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal(0, _w.BuffsOff);
        Assert.Equal(before + 1, AppliedAuto().Count);
    }

    [Fact]
    public async Task KeepBuffs_TickDoesNotStick_IsNotRetriedNonStop()
    {
        _s.ManageGameAuto = true;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        int before = AppliedAuto().Count;
        _w.BuffsOff = 1; _w.BuffsStuck = true;
        await Run(e, TimeSpan.FromMinutes(30));
        log.Dispose();
        Assert.InRange(AppliedAuto().Count - before, 1, 7);
    }

    [Theory]
    [InlineData(false, true, "all")]   // ปิดสวิตช์บัฟ
    [InlineData(true, true, "basic")]  // ตีธรรมดาอย่างเดียว: เกมไม่ร่ายบัฟอยู่แล้ว
    [InlineData(true, false, "all")]   // ไม่ให้แอปตั้ง AUTO
    public async Task KeepBuffs_LeftAlone_WhenTurnedOff(bool keep, bool manage, string skills)
    {
        _s.ManageGameAuto = manage; _s.AutoKeepBuffs = keep; _s.AutoSkillMode = skills;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        int before = AppliedAuto().Count;
        _w.BuffsOff = 2; _w.BuffsStuck = true;
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        Assert.Equal(before, AppliedAuto().Count);
    }

    [Theory]
    [InlineData(30, 0.3)]
    [InlineData(0, 0.0)]   // ตั้ง "ไม่ใช้ยาแดง" ไว้: ตอนล่าบอสยังกินที่ 70%
    public async Task BossPotion_On_GameDrinksAt70WhileHunting_ThenBack(int farmAt, double farm)
    {
        _w.Vit = 38;
        _s.BossPotionOn = true; _s.AutoHpPercent = farmAt;
        AddBoss(TimeSpan.FromMinutes(30), startsIn: TimeSpan.FromMinutes(6));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal(farm, _w.AutoHp);
        _w.BossHp = 4;
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.Equal(BossMapName, _w.Map);
        Assert.Equal(0.7, _w.AutoHp);
        // ตั้งก่อนออกเดินทาง ไม่ใช่ไปถึงแล้วค่อยตั้ง
        var cmds = _w.Commands;
        int set = cmds.FindIndex(c => c.cmd is SetAutoPotionCmd { HpFraction: > 0.6 });
        Assert.True(set >= 0 && set < cmds.FindIndex(c => c.cmd is TravelCmd t && t.Map.Name == BossMapName));
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(4)); // ไม่ต้องรอครบ 5 นาทีจากตั้งครั้งก่อน
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Equal(farm, _w.AutoHp);
    }

    static WeaponSet Set(int no, string el, bool on = false, int[]? free = null, string? why = null, Dictionary<int, int>? cost = null) => new(no, "ดาบ" + no, el, on, free ?? [1, 2, 3], why, cost);
    static readonly Dictionary<string, double> FireBoss = new() { ["น้ำ"] = 1.3, ["ไฟ"] = 0.25, ["ดิน"] = 0.5, ["ลม"] = 1, ["ไม่มีธาตุ"] = 0.65, ["พิษ"] = 1.25 };
    static int? Pick(int main, params WeaponSet[] sets) => PickBy(new AppSettings { BossSetMain = main }.BossSetRank, false, sets);
    static int? PickBy(string order, bool pay, params WeaponSet[] sets) =>
        BossSet.Pick(sets, order, pay, new BossInfo("k", "b", "บอส", 1, "m", "m", false, null, null, null) { Hits = FireBoss })?.No;

    [Fact]
    public void BossSet_MainSetUnlessAnotherElementIsClearlyStronger()
    {
        Assert.Equal(2, Pick(1, Set(1, "ลม", true), Set(2, "น้ำ"), Set(3, "พิษ")));       // แพ้ธาตุ
        Assert.Equal(3, Pick(1, Set(1, "ไฟ", true), Set(2, "ดิน"), Set(3, "ลม")));        // บอสต้านเซ็ตหลัก
        Assert.Equal(1, Pick(1, Set(1, "พิษ", true), Set(2, "น้ำ")));                      // แรงกว่านิดเดียว ไม่เปลี่ยน
        Assert.Equal(3, Pick(3, Set(1, "น้ำ", true), Set(3, "น้ำ")));                      // เท่ากัน = เซ็ตหลัก
        Assert.Equal(1, Pick(1, Set(1, "ไฟ", true), Set(2, "น้ำ", why: "เลเวลไม่ถึง")));
        Assert.Equal(1, Pick(1, Set(1, "ไฟ", true, [1]), Set(2, "น้ำ")));                  // ไปแล้วต้องถอดรูน
        Assert.Equal(1, Pick(1, Set(1, "ไฟ", true), Set(2, "น้ำ", free: [2])));            // กลับแล้วต้องถอดรูน
        Assert.Equal(2, Pick(3, Set(1, "ไฟ"), Set(2, "ลม", true)));                       // เซ็ตหลักว่าง = เซ็ตที่ใส่อยู่
        Assert.Null(Pick(1, Set(1, "ไฟ"), Set(2, "น้ำ")));
        // ยังไม่รู้ธาตุบอส = เซ็ตหลัก
        Assert.Equal(1, BossSet.Pick([Set(1, "ไฟ", true), Set(2, "น้ำ")], "123", false, new BossInfo("k", "b", "บอส", 1, "m", "m", false, null, null, null))!.No);
    }

    [Fact]
    public void BossSet_WeakSetsFollowThePlayersOrder()
    {
        WeaponSet[] sets = [Set(1, "ไฟ", true), Set(2, "น้ำ"), Set(3, "พิษ")]; // บอสแพ้น้ำกับพิษ เซ็ตอันดับ 1 ไม่ตรง
        Assert.Equal(2, PickBy("123", false, sets));
        Assert.Equal(3, PickBy("132", false, sets));
        Assert.Equal(3, PickBy("321", false, sets));
        // แพ้ทั้งคู่ แรงไม่เท่ากัน: ยังตามลำดับ
        var boss = new BossInfo("k", "b", "บอส", 1, "m", "m", false, null, null, null, null, "ไฟ", ["น้ำ", "พิษ"]) { Hits = new Dictionary<string, double> { ["น้ำ"] = 1.6, ["พิษ"] = 1.1, ["ไฟ"] = 0.25 } };
        Assert.Equal(3, BossSet.Pick(sets, "132", false, boss)!.No);
        // ไม่มีเซ็ตที่แพ้: อันดับต้นสุดที่บอสไม่ต้าน
        Assert.Equal(3, PickBy("231", false, Set(1, "ลม", true), Set(2, "ดิน"), Set(3, "ลม")));
        // ตั้งไว้แต่เซ็ตหลักของรุ่นเก่า / ลำดับเสีย
        Assert.Equal("213", new AppSettings { BossSetMain = 2 }.BossSetRank);
        Assert.Equal("321", new AppSettings { BossSetMain = 2, BossSetOrder = "321" }.BossSetRank);
        Assert.Equal("123", new AppSettings { BossSetOrder = "11" }.BossSetRank);
    }

    [Fact]
    public void BossSet_RuneCost_BlocksTheSwapUnlessAllowed()
    {
        // มังกรลาวาของจริง: ใส่เซ็ตไฟอยู่ เซ็ตพิษตรงกว่าแต่รูนต่างกัน
        WeaponSet[] sets = [Set(1, "พิษ", free: [1], cost: new() { [3] = 8000 }), Set(3, "ไฟ", true, [3], cost: new() { [1] = 4500 })];
        var boss = new BossInfo("k", "b", "บอส", 1, "m", "m", false, null, null, null) { Hits = FireBoss };
        Assert.Equal(3, PickBy("123", false, sets));
        Assert.Equal(1, PickBy("123", true, sets));
        Assert.Equal(1, BossSet.Blocked(sets, "123", false, boss)!.No);
        Assert.Null(BossSet.Blocked(sets, "123", true, boss));
        Assert.Equal((4500, 0), (BossSet.Cost(sets, 1), BossSet.Cost(sets, 3)));
        // อ่านราคาไม่ได้ = ไม่สลับแม้ยอมเสียเหรียญ
        Assert.Equal(3, PickBy("123", true, Set(1, "พิษ"), Set(3, "ไฟ", true, [3])));
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task BossSet_PaysForRunesOnlyWhenTicked(bool pay, int worn)
    {
        _s.BossSetOn = true; _s.BossSetPay = pay;
        var b = AddBoss(TimeSpan.FromMinutes(30));
        _w.Bosses[0] = b with { Hits = FireBoss };
        _w.Sets = [Set(1, "พิษ", free: [1], cost: new() { [3] = 8000 }), Set(3, "ไฟ", true, [3], cost: new() { [1] = 4500 })];
        _w.BossHp = 4;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal((BossMapName, worn), (_w.Map, _w.SetWorn));
        Assert.Equal(pay, _w.Commands.Any(c => c.cmd is WearSetCmd { Pay: true }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)] // เกมไม่ให้สลับช่วงแรก: เดินทางต่อ แล้วลองใหม่จนได้
    public async Task BossSet_WearsTheStrongSet_ThenTheMainSetBackAtTheFarm(int fails)
    {
        _s.BossSetOn = true;
        var b = AddBoss(TimeSpan.FromMinutes(30), startsIn: TimeSpan.FromMinutes(6));
        _w.Bosses[0] = b with { Hits = FireBoss };
        _w.Sets = [Set(1, "ไฟ", true), Set(2, "น้ำ")];
        _w.SetsByMap[BossMapName] = 1; // เกมจำเซ็ต 1 ไว้ที่แมปบอส
        _w.SetSwapFails = fails;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.DoesNotContain(_w.Commands, c => c.cmd is WearSetCmd); // ยังไม่ล่า = ไม่ยุ่งกับเซ็ต
        _w.BossHp = 4;
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal((BossMapName, 2), (_w.Map, _w.SetWorn));
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal((FakeWorld.Main, 1), (_w.Map, _w.SetWorn));
        Assert.False(e.State.BossSetAway);
    }

    [Fact]
    public async Task BossSet_InCombat_WaitsAtTheBossMapBeforeFighting_AndComesBackToMainSet()
    {
        _s.BossSetOn = true;
        var b = AddBoss(TimeSpan.FromMinutes(30), startsIn: TimeSpan.FromMinutes(6));
        _w.Bosses[0] = b with { Hits = FireBoss };
        _w.Sets = [Set(1, "ไฟ", true), Set(2, "น้ำ")];
        _w.SetNeedsCalm = true; // ฟาร์มอยู่แล้ววาร์ปไปตีต่อเลย: เดิมไม่มีจังหวะให้สลับ
        _w.BossHp = 4;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal((FakeWorld.Main, true), (_w.Map, _w.AutoOn));
        for (int i = 0; i < 60 && _w.BossHunts == 0; i++) await Run(e, TimeSpan.FromSeconds(_s.TickSeconds));
        Assert.Equal((BossMapName, 2), (_w.Map, _w.SetWorn)); // ใส่เซ็ตเสร็จก่อนไปหาบอส
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.Equal((FakeWorld.Main, 1, true), (_w.Map, _w.SetWorn, _w.AutoOn));
        log.Dispose();
    }

    [Fact]
    public async Task BossSet_GameNeverAllows_StillFightsTheBoss()
    {
        _s.BossSetOn = true;
        var b = AddBoss(TimeSpan.FromMinutes(30));
        _w.Bosses[0] = b with { Hits = FireBoss };
        _w.Sets = [Set(1, "ไฟ", true), Set(2, "น้ำ")];
        _w.SetInCombatAlways = true;
        _w.BossHp = 4;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal((BossMapName, 1), (_w.Map, _w.SetWorn));
        Assert.True(_w.BossHunts > 0);
    }

    [Fact]
    public async Task BossSet_Off_NeverSwaps()
    {
        var b = AddBoss(TimeSpan.FromMinutes(30));
        _w.Bosses[0] = b with { Hits = FireBoss };
        _w.Sets = [Set(1, "ไฟ", true), Set(2, "น้ำ")];
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal((BossMapName, 1), (_w.Map, _w.SetWorn));
    }

    [Fact]
    public async Task BossPotion_Off_KeepsTheFarmDrinkPoint()
    {
        _w.Vit = 38;
        _s.AutoHpPercent = 30;
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        log.Dispose();
        Assert.Equal(BossMapName, _w.Map);
        Assert.Equal(0.3, _w.AutoHp);
    }

    [Theory]
    [InlineData(true, 66, true, false)]   // AUTO ของเกมกินที่ 70% อยู่แล้ว แอปไม่กินซ้ำ
    [InlineData(true, 55, true, true)]    // ต่ำกว่า 60% = แอปช่วยกิน
    [InlineData(true, 66, false, true)]   // ตั้งในเกมไม่ได้ = แอปกินเองที่ 70%
    [InlineData(false, 55, true, false)]  // ไม่ติ๊ก = เหมือนเดิม
    public async Task BossPotion_AppDrinksWhenTheGameDoesNot(bool on, int hp, bool gameSet, bool drinks)
    {
        _w.Vit = 38;
        _s.BossPotionOn = on; _s.AutoHpPercent = 30; _s.ManageGameAutoPotion = gameSet;
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(4));
        Assert.Equal(BossMapName, _w.Map);
        Assert.True(_w.AutoOn);
        int before = _w.Commands.Count;
        _w.Hp = 981 * hp / 100;
        await e.TickAsync(CancellationToken.None);
        log.Dispose();
        Assert.Equal(drinks, _w.Commands.Skip(before).Any(c => c.cmd is DrinkPotionCmd));
    }

    [Fact]
    public async Task BossRest_AfterTheSetHours_FinishesThisBoss_ThenRestsAndHuntsAgain()
    {
        _s.BossRestOn = true; _s.BossRestAfterHours = 1; _s.BossRestMinutes = 30;
        AddBoss(TimeSpan.FromHours(4));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(70));
        Assert.Equal(BossMapName, _w.Map); // เกินชั่วโมงแล้วแต่ตัวเดิมยังไม่จบ
        Assert.Null(e.State.BossRestUntilUtc);
        e.State.BossSkip.Clear();
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(3));
        _w.BossKilled = false; e.State.BossSkip.Clear(); // บอสเกิดใหม่ระหว่างพัก
        await Run(e, TimeSpan.FromMinutes(5));
        Assert.True(e.BossResting(_clock.UtcNow));
        Assert.Equal(FakeWorld.Main, _w.Map);
        await Run(e, TimeSpan.FromMinutes(30));
        log.Dispose();
        Assert.False(e.BossResting(_clock.UtcNow));
        Assert.Equal(BossMapName, _w.Map);
        Assert.Equal(["start", "end"], Events("boss_rest").Select(x => x["action"]!.ToString()));
    }

    [Fact]
    public async Task Guard_FewerRedThanTheMinimum_BuysBeforeLeavingCamp()
    {
        _s.AutoPickMap = false; _s.MinRedPotions = 40; _s.DungeonMinRed = 60;
        _w.RedPotions = 50;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Contains(_w.Commands, c => c.cmd is ShopTripCmd);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task Guard_CannotBuyEnough_FarmsButDoesNotGoToTheBoss()
    {
        _s.MinRedPotions = 40; _s.DungeonMinRed = 60;
        _w.RedPotions = 50; _w.ShopWorks = false; // เงินไม่พอ: ไปร้านแล้วยาไม่เพิ่ม
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is TravelCmd t && t.Map.Name == BossMapName);
    }

    [Fact]
    public async Task Guard_BossDeathsReachTheLimit_SkipsThatBoss()
    {
        _s.BossQuickDeathLimit = 99; _s.MaxDeaths = 2;
        AddBoss(TimeSpan.FromMinutes(60));
        _w.DeadlyMaps.Add(BossMapName);
        _w.RespawnHp = 900;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        Assert.Equal(2, e.State.BossDeaths["bossmap:king"]);
        Assert.True(e.State.BossSkip.ContainsKey("bossmap:king"));
    }

    [Fact]
    public async Task BossHuntEnds_FarmMapGetsGameAutoRightAway()
    {
        // จบล่าบอสแล้ววาร์ปกลับแมปฟาร์ม: ตั้ง AUTO ของแมปนั้น (เลือกมอน) ทันทีที่ถึง ไม่รอ 1 นาทีนับจากตั้งครั้งก่อนที่แมปบอส
        _s.ManageGameAuto = true;
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        _w.BossHp = 4;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(FakeWorld.Main, _w.Map);
        var cmds = _w.Commands;
        int end = cmds.FindLastIndex(c => c.cmd is ApplyGameAutoCmd { Config.BossOnly: true });
        Assert.True(end >= 0, "ล่าบอสแล้วต้องตั้ง AUTO ให้ตีเฉพาะบอส");
        int go = cmds.FindIndex(end, c => c.cmd is TravelCmd tc && tc.Map.Name == FakeWorld.Main);
        Assert.True(go >= 0, "จบล่าบอสแล้วต้องเดินทางกลับแมปหลัก");
        // ถึงแมปหลัก = เปิด AUTO ก่อน แล้วตั้ง AUTO (เลือกมอน) รอบตรวจถัดไปเลย
        int on = cmds.FindIndex(go, c => c.cmd is SetAutoCmd { On: true });
        Assert.True(on >= 0, "ถึงแมปหลักแล้วต้องเปิด AUTO");
        var apply = cmds.Skip(on + 1).FirstOrDefault(c => c.cmd is ApplyGameAutoCmd);
        Assert.NotNull(apply.cmd);
        Assert.True(apply.at - cmds[on].at <= TimeSpan.FromSeconds(10), $"ตั้ง AUTO ช้าไป {(apply.at - cmds[on].at).TotalSeconds:0} วิหลังเปิด AUTO ที่แมปหลัก");
    }

    [Fact]
    public async Task BossGoneAtLowHp_SkipsWithinSeconds()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        _w.BossHp = 4;
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(BossMapName, _w.Map);
        _w.BossKilled = true; // ล้มบอสแล้ว (เห็นเลือดเหลือ 4% ก่อนหาย)
        await Run(e, TimeSpan.FromSeconds(30));
        log.Dispose();
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
    }

    [Fact]
    public async Task BossDownNotice_SkipsWithoutWaiting()
    {
        AddBoss(TimeSpan.FromMinutes(30));
        _w.BossVisible = false;
        _w.BossDownHere = true; // คนอื่นในแชนแนลนี้ล้มไปก่อนเราไปถึง
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip" && ev["reason"]?.ToString() == "เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว");
    }

    [Fact]
    public async Task BossTableDownHere_IsNotHunted()
    {
        var b = AddBoss(TimeSpan.FromMinutes(30));
        _w.Bosses[0] = b with { DownHere = true };
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Equal(0, _w.BossHunts);
        Assert.True(e.State.BossSkip.ContainsKey(b.Key));
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task NewNight_KeepsKilledBoss_DoesNotHuntItAgain()
    {
        var b = AddBoss(TimeSpan.FromMinutes(30));
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        _w.BossKilled = true;
        await Run(e, TimeSpan.FromMinutes(3));
        e.Shutdown("กดหยุด");
        log.Dispose();
        Assert.True(e.State.BossSkip.ContainsKey(b.Key));
        new StateStore(Path.Combine(_dir, "state.json")).NewNight(_clock.UtcNow);
        _w.BossKilled = false; // ตารางบอสยังบอกว่ารอบนี้อยู่ (ห้องอื่น/CH อื่นยังไม่ล้ม)
        var (e2, log2) = NewEngine();
        int hunts = _w.BossHunts;
        await Run(e2, TimeSpan.FromMinutes(3));
        log2.Dispose();
        Assert.True(e2.State.BossSkip.ContainsKey(b.Key));
        Assert.Equal(hunts, _w.BossHunts);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    BossInfo AddRoamingBoss(params string[] area)
    {
        _s.AutoPickMap = false;
        _s.BossHuntOn = true;
        _s.BossPicks.Add(new BossPick { Key = "root:roam", Name = "บอสย่านทดสอบ", Lv = 80, MapName = area[0] });
        foreach (var m in area) _w.MapLevels[m] = (70, 80);
        var start = _clock.UtcNow;
        var b = new BossInfo("root:roam", "roam", "บอสย่านทดสอบ", 80, area[0], area[0], true,
            start - TimeSpan.FromSeconds(1), start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2),
            [.. area.Select((m, i) => new BossSpot(m, m, 3 - i))]);
        _w.Bosses.Add(b);
        return b;
    }

    [Fact]
    public async Task RoamingBoss_ChecksAreaMapsInOrder_AndHuntsWhereItIs()
    {
        AddRoamingBoss("ย่านแมปเอ", "ย่านแมปบี", "ย่านแมปซี");
        _w.BossOnMap = "ย่านแมปบี";
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal("ย่านแมปบี", _w.Map);
        Assert.Single(Events("boss_hunt"), ev => ev["action"]?.ToString() == "next_map");
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "seen");
        Assert.DoesNotContain(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
    }

    [Fact]
    public async Task RoamingBoss_NotInAnyAreaMap_SkipsAfterChecking_AllOfThem()
    {
        AddRoamingBoss("ย่านแมปเอ", "ย่านแมปบี", "ย่านแมปซี");
        _w.BossVisible = false;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        log.Dispose();
        Assert.Equal(2, Events("boss_hunt").Count(ev => ev["action"]?.ToString() == "next_map"));
        Assert.Contains(Events("boss_hunt"), ev => ev["action"]?.ToString() == "skip");
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task StartAfterHalt_ClearsHalt_AndFarmsMain()
    {
        _s.AutoPickMap = false;
        StartAtCamp();
        var (e, log) = NewEngine();
        e.State.HaltReason = "ตาย 3 ครั้ง";
        await Run(e, TimeSpan.FromSeconds(30));
        Assert.Equal(FakeWorld.Camp, _w.Map); // หยุดอยู่
        Assert.True(e.ClearHaltOnStart());
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.Null(e.State.HaltReason);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.False(e.ClearHaltOnStart());
    }

    [Fact]
    public async Task TooHeavyForGameAuto_StaysAtCamp_NoDeathLoop()
    {
        _s.AutoPickMap = false;
        _w.Weight = 3400;          // 93% of 3650: AUTO ของเกมหยุด
        _w.WeightAfterShop = 3400; // ขายแล้วยังหนัก
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Single(_w.ShopTrips);
        Assert.Equal(FakeWorld.Camp, _w.Map);
        Assert.Contains(Events("problem"), ev => ev["code"]?.ToString() == "too-heavy");
    }

    [Fact]
    public async Task HeavyBag_TriggersShopTrip()
    {
        _s.AutoPickMap = false;
        _w.Weight = 3000; // 82% of 3650 (เกณฑ์ตั้งต้น 80%)
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Single(_w.ShopTrips);
        Assert.Equal(400, _w.Weight);
    }

    [Fact]
    public async Task SmartPotionPlan_SetsGameAutoTo70_AndBuysOnlyMedium()
    {
        _s.AutoPickMap = false;
        _s.RedReserveOn = false; // (ปิดยาใหญ่สำรอง: เทสต์นี้ดูแค่ขนาดหลัก)
        _w.Vit = 38;           // large bottle would heal 1,242 > max HP
        _w.Hp = 900;
        _w.RedPotions = 30;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(0.7, _w.AutoHp);
        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(_s.BuyRedTo, trip.Buy["red_m"]);
        Assert.False(trip.Buy.ContainsKey("red_l")); // ซื้อเฉพาะที่ตั้ง ไม่แถมยาใหญ่
        Assert.Single(Events("auto_potion"));
    }

    [Fact]
    public async Task LowExpMap_MovesToBestUsableMap_SkippingDungeonFloor()
    {
        _w.Advice = Advice(61);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();

        var pick = Assert.Single(Events("map_pick"));
        Assert.Equal(Canyon, pick["to"]!.ToString());
        Assert.Equal(Canyon, e.State.AutoMain!.Name);
        Assert.Equal(Canyon, _w.Map);
        Assert.True(_w.AutoOn);

    }

    [Fact]
    public async Task GoodExpMap_Stays_AndRechecksOnlyOnLevelOrInterval()
    {
        _w.Advice = Advice(85);
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Empty(Events("map_pick"));
        Assert.Equal(1, _w.AdviceReads);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task PickedMapKillsTwice_IsRejected_AndNextMapIsUsed()
    {
        _w.Advice = Advice(61);
        _w.DeadlyMaps.Add(Canyon);
        _w.RespawnHp = 900;
        StartAtCamp();
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(30));
        log.Dispose();
        Assert.Contains(Events("death_guard"), x => x["action"]!.ToString() == "map_rejected" && x["map"]!.ToString() == Canyon);
        Assert.Equal(Oasis, e.State.AutoMain!.Name);
        Assert.Equal(Oasis, _w.Map);
    }

    [Fact]
    public async Task MainMapChanged_WarpsStraightFromOldMap_NoWaitNoCamp()
    {
        // เจ้าของ 15 ธ.ค. 2026: เปลี่ยนแมปหลักจากเหมืองมด B3 เป็นหลุมดาว 2 แล้วแอปยืนรอ 90 วิ (นับแมปเก่าเป็นแมปไม่รู้จัก) ก่อนวาร์ปกลับแคมป์
        _s.AutoPickMap = false;
        _s.BackupMaps = [];
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        Assert.Equal(FakeWorld.Main, e.State.FarmingMap);
        var before = _w.Commands.Count;

        _s.MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Backup2 };
        var changed = _clock.UtcNow;
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();

        var after = _w.Commands.Skip(before).ToList();
        Assert.DoesNotContain(after, c => c.cmd is WarpToCampCmd);
        var travel = Assert.Single(after, c => c.cmd is TravelCmd);
        Assert.True(((TravelCmd)travel.cmd).FromField);
        Assert.True(travel.at - changed < TimeSpan.FromSeconds(15), $"ออกเดินทางหลังเปลี่ยนแมป {travel.at - changed}");
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task MainMapChanged_WhileOnBackup_SwitchesToNewMainAndClearsCooldown()
    {
        _s.AutoPickMap = false;
        _s.BackupEnabled = true;
        _s.BackupMaps = [new MapRef { Region = "เหมือง", Name = FakeWorld.Backup1 }];
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(1));
        e.State.Goal = FarmGoal.Backup;
        e.State.BackupDeadlineUtc = _clock.UtcNow + TimeSpan.FromMinutes(30);
        e.State.CooldownUntilUtc = _clock.UtcNow + TimeSpan.FromMinutes(5);
        e.State.StuckStep = "travel";
        _w.Map = FakeWorld.Backup1;

        _s.MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Backup2 };
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();

        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Null(e.State.BackupDeadlineUtc);
        Assert.Equal(FakeWorld.Backup2, _w.Map);
    }
}

public sealed class PotionPlannerTests
{
    [Fact]
    public void HighVit_LargeOverheals_PicksMediumAt70()
    {
        var p = PotionPlanner.Make(1054, 38, "smart", 30);
        Assert.Equal("red_m", p.Best.Size.Id);
        Assert.Equal(0.7, p.Best.DrinkAt);
        Assert.Equal(304, p.Best.Heal);
    }

    [Fact]
    public void LargeThatWastesOver10Percent_IsNotPicked()
    {
        var p = PotionPlanner.Make(1084, 42, "smart", 30);
        Assert.Equal("red_m", p.Best.Size.Id);
        Assert.True(p.Best.WastePercent <= 10);
    }

    [Fact]
    public void TooCostly_PicksEasierMapNearCharLevel()
    {
        var a = new MapAdvice(93, [
            new MapCandidate("ใจกลางหุบผา", "south", 78, 84, 93, true, null),
            new MapCandidate("ง่ายไป", "woods", 40, 48, 30, true, null),
            new MapCandidate("พอดี", "south", 66, 72, 60, true, null),
            new MapCandidate("ง่ายกว่านิด", "south", 70, 76, 70, true, null),
        ]);
        var cat = a.Candidates.Select(c => new MapInfo(c.Region, c.Name, c.LvMin!.Value, c.LvMax!.Value)).ToList();
        var x = new ChooseContext(74, 78, 10, new Dictionary<string, MapStat>(), cat);
        var p = MapChooser.Choose(a, "ใจกลางหุบผา", 70, 80, ["ใจกลางหุบผา"], x);
        Assert.Equal("ง่ายกว่านิด", p!.Name);
    }

    [Fact]
    public void MeasuredExpPerHour_BeatsHigherExpPercent()
    {
        var a = new MapAdvice(93, [
            new MapCandidate("สูงแต่ฆ่าช้า", "south", 70, 80, 93, true, null),
            new MapCandidate("ต่ำแต่ฆ่าไว", "south", 62, 72, 85, true, null),
        ]);
        var stats = new Dictionary<string, MapStat>
        {
            ["สูงแต่ฆ่าช้า"] = new() { Level = 74, Minutes = 30, Exp = 2 },
            ["ต่ำแต่ฆ่าไว"] = new() { Level = 74, Minutes = 30, Exp = 4 },
        };
        var x = new ChooseContext(74, null, 10, stats, null);
        Assert.Equal("ต่ำแต่ฆ่าไว", MapChooser.Choose(a, "สูงแต่ฆ่าช้า", 70, 80, [], x)!.Name);
        Assert.Null(MapChooser.Choose(a, "ต่ำแต่ฆ่าไว", 70, 80, [], x));
    }

    [Fact]
    public void MeasuredCurrent_TriesUntriedGoodMap()
    {
        var a = new MapAdvice(93, [
            new MapCandidate("A", "south", 70, 80, 93, true, null),
            new MapCandidate("B", "south", 70, 80, 91, true, null),
        ]);
        var stats = new Dictionary<string, MapStat> { ["A"] = new() { Level = 74, Minutes = 20, Exp = 1 } };
        var p = MapChooser.Choose(a, "A", 70, 80, [], new ChooseContext(74, null, 10, stats, null));
        Assert.Equal("B", p!.Name);
    }

    [Fact]
    public void Restock_UsesMeasuredUsage()
    {
        var e = new Economy();
        var t = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        for (int i = 0; i <= 120; i++) // 1 hour, a potion every 30 s = 120/h
            e.Add(t.AddSeconds(30 * i), new Observation { Screen = GameScreen.InGame, Gold = 1000 + i, Level = 74, ExpPercent = i / 10.0, RedPotions = 300 - i });
        Assert.Equal(120, e.UsedPerHour(TimeSpan.FromHours(2), false)!.Value, 1);
        Assert.Equal(12, e.ExpPerHour(TimeSpan.FromHours(2))!.Value, 1);
    }

    [Fact]
    public void ForcedLarge_RespectsSafetyFloor()
    {
        var p = PotionPlanner.Make(1054, 38, "large", 50);
        Assert.Equal("red_l", p.Best.Size.Id);
        Assert.Equal(0.5, p.Best.DrinkAt);
    }

    [Fact]
    public void MapChooser_FallsBackToBetterMapBelowTarget()
    {
        var a = new MapAdvice(55, [new MapCandidate("A", "r", 1, 2, 75, true, null), new MapCandidate("B", "r", 1, 2, 60, true, null)]);
        Assert.Equal("A", MapChooser.Choose(a, "cur", 70, 80, [])!.Name);
        Assert.Null(MapChooser.Choose(a with { TargetExpPercent = 72 }, "cur", 70, 80, []));
    }
}

public sealed class TravelPotionTests
{
    [Fact]
    public async Task WalkingWithAutoOff_AppDrinksAtPlanPoint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-pot-" + Guid.NewGuid().ToString("N")[..6]);
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 8, 23, 0, 0, TimeSpan.Zero));
        var w = new FakeWorld(clock) { Map = "ปากเหมืองลึก", AutoOn = false, Hp = 640, Vit = 38 }; // 65%: above the old 45% line
        var s = new AppSettings { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, TimeZoneId = "UTC", AutoPickMap = false };
        using (var log = new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "t"))
        {
            var e = new Engine(w, clock, s, new StateStore(Path.Combine(dir, "state.json")), log);
            await e.TickAsync(CancellationToken.None);
        }
        Assert.Contains(w.Commands, c => c.cmd is DrinkPotionCmd);
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(30, false)]
    public async Task WalkingWithAutoOff_UsesTravelPotionSetting(int travelAt, bool drinks)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-pot-" + Guid.NewGuid().ToString("N")[..6]);
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 8, 23, 0, 0, TimeSpan.Zero));
        var w = new FakeWorld(clock) { Map = "ปากเหมืองลึก", AutoOn = false, Hp = 400, Vit = 38 }; // ~40%
        var s = new AppSettings { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, TimeZoneId = "UTC", AutoPickMap = false, TravelPotionHpPercent = travelAt };
        using (var log = new EventLog(Path.Combine(dir, "logs"), clock, s.Log, "t"))
        {
            var e = new Engine(w, clock, s, new StateStore(Path.Combine(dir, "state.json")), log);
            await e.TickAsync(CancellationToken.None);
        }
        Assert.Equal(drinks, w.Commands.Any(c => c.cmd is DrinkPotionCmd));
        Directory.Delete(dir, true);
    }
}
