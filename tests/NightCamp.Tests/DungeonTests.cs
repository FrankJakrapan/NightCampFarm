using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ลงดันเจี้ยนรายวันและแดนฝันร้าย: ครบรอบของวันแล้วกลับไปฟาร์ม อยู่ในห้องไม่มีงานอื่นพาออก</summary>
public sealed class DungeonTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-dun-" + Guid.NewGuid().ToString("N")[..8]);
    // 03:00 UTC = 10:00 เวลาไทย · ขึ้นวันใหม่ของเกมที่ 17:00 UTC
    static readonly DateTimeOffset Start = new(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);
    readonly FakeWorld _w;
    readonly AppSettings _s = new()
    {
        TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups,
        AutoPickMap = false, DungeonOn = true,
    };

    public DungeonTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock) { Level = 85, Dungeon = FakeWorld.NewDay(85) };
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

    async Task Run(Engine e, TimeSpan d)
    {
        var end = _clock.UtcNow + d;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    async Task RunUntil(Engine e, Func<bool> done, TimeSpan max)
    {
        var end = _clock.UtcNow + max;
        while (!done())
        {
            Assert.True(_clock.UtcNow < end, "รอนานเกินไป");
            await Run(e, TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<EnterDungeonCmd> Entered => [.. _w.Commands.Select(c => c.cmd).OfType<EnterDungeonCmd>()];
    List<JsonObject> Events(string action) => EventLog.ReadAll(Path.Combine(_dir, "logs"))
        .Where(e => e["type"]!.ToString() == "dungeon" && e["action"]?.ToString() == action).ToList();

    void NothingPulledTheHeroOut() => Assert.All(_w.RoomCommands, c =>
        Assert.True(c is SetAutoCmd { On: true } or OpenDungeonChestCmd or LeaveDungeonCmd or CloseWindowsCmd or DrinkPotionCmd or ReturnToCampCmd, "สั่งในห้อง: " + c.Title));

    [Fact]
    public void OffByDefault_AndTheGameDayTurnsAtBangkokMidnight()
    {
        var s = new AppSettings();
        Assert.False(s.DungeonOn);
        Assert.False(s.NightmareOn);
        Assert.Equal(0, s.DungeonTicketsPerTier);
        Assert.Equal("2026-12-25", Dungeons.DayOf(new(2026, 12, 25, 16, 59, 0, TimeSpan.Zero)));
        Assert.Equal("2026-12-26", Dungeons.DayOf(new(2026, 12, 25, 17, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void TodayTable_ShowsRunsLeft_AndForgetsYesterday()
    {
        var now = Start;
        var st = new RunState { SessionId = "x", StartedUtc = now, Dungeon = FakeWorld.NewDay(70, tickets: 5, nmTickets: 36), DungeonUtc = now, DungeonDay = Dungeons.DayOf(now) };
        st.DungeonToday["easy"] = new() { Runs = 2, Cleared = 1, Failed = 1, Last = "10:32 ผ่าน (8 นาที)" };
        var (head, rows) = DungeonToday.Of(st, _s, now);
        Assert.Contains("ตั๋วรีดัน 5 ใบ", head);
        Assert.Equal(["เหลือ 3/3 รอบ", "เหลือ 2/2 รอบ", "ต้อง Lv 80", "ต้อง Lv 90"], rows.Select(r => r.Left));
        Assert.Equal("ผ่าน 1 · ไม่ผ่าน 1 · ล่าสุด 10:32 ผ่าน (8 นาที)", rows[0].Result);
        Assert.Equal([true, true, false, false], rows.Select(r => r.Picked));
        // ข้ามเที่ยงคืน: ค่าเมื่อวานใช้ไม่ได้แล้ว
        (_, rows) = DungeonToday.Of(st, _s, now.AddHours(15));
        Assert.All(rows, r => Assert.Equal("ยังไม่ได้อ่าน", r.Left));
        Assert.Equal("", rows[0].Result);
        Assert.Equal(4, DungeonToday.Of(null, _s, now).Rows.Count);
    }

    [Fact]
    public void Settings_AndTodaysResults_SurviveSaving()
    {
        var path = Path.Combine(_dir, "state.json");
        var st = new RunState { SessionId = "x", StartedUtc = Start, Dungeon = FakeWorld.NewDay(85, 5, 36), DungeonUtc = Start, DungeonDay = "2026-12-25", DungeonRun = new() { Tier = "hard", StartUtc = Start } };
        st.DungeonToday["hard"] = new() { Runs = 1, Failed = 1 };
        Assert.True(new StateStore(path).SaveIfChanged(st));
        var back = new StateStore(path).Load()!;
        Assert.Equal(1, back.DungeonToday["hard"].Failed);
        Assert.Equal("hard", back.DungeonRun!.Tier);
        Assert.Equal(3, back.Dungeon!.Daily.Count);
        Assert.Equal(36, back.Dungeon.NightmareTickets);
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(new AppSettings { DungeonOn = true, DungeonTiers = ["hard"] }))!;
        Assert.Equal(["hard"], s.DungeonTiers);
    }

    [Fact]
    public async Task Off_NeverEnters()
    {
        _s.DungeonOn = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Empty(Entered);
        Assert.Null(e.DungeonStatus());
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task ClearsEveryFreeRun_OpensChests_ThenFarmsAgain()
    {
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(80));
        log.Dispose();
        Assert.Equal(["easy", "easy", "easy", "normal", "normal", "hard"], Entered.Select(c => c.Tier));
        Assert.All(Entered, c => Assert.False(c.UseTicket));
        Assert.Equal(6, _w.Chests);
        NothingPulledTheHeroOut();
        Assert.Equal(3, e.State.DungeonToday["easy"].Cleared);
        Assert.Equal(1, e.State.DungeonToday["hard"].Cleared);
        Assert.Null(e.State.DungeonRun);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Equal(6, Events("end").Count(x => x["ok"]!.GetValue<bool>()));
        Assert.Contains("เศษเนื้อ", Events("end")[0]["loot"]!.ToString());
    }

    [Fact]
    public async Task SkipsTiersNotPicked_AndTiersAboveOurLevel()
    {
        _w.Level = 70;
        _w.Dungeon = FakeWorld.NewDay(70);
        _s.DungeonTiers = ["normal", "hard"];
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40));
        log.Dispose();
        Assert.Equal(["normal", "normal"], Entered.Select(c => c.Tier));
        Assert.Contains("ยาก (ต้อง Lv 80)", e.DungeonStatus());
    }

    [Fact]
    public async Task DyingInside_StopsThatTierForToday_KeepsTheFarmMap_AndTriesAgainTomorrow()
    {
        _s.DungeonTiers = ["easy"];
        _w.DungeonDeaths = 2; _s.MaxDeaths = 2;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40));
        Assert.Equal(2, Entered.Count);
        Assert.Equal(2, e.State.DungeonToday["easy"].Failed);
        Assert.Contains("พักถึงพรุ่งนี้", e.DungeonStatus());
        // ตายในดันไม่ใช่ความผิดของแมปฟาร์ม
        Assert.Null(e.State.RestUntilUtc);
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Equal(FakeWorld.Main, _w.Map);

        _clock.Advance(new DateTimeOffset(2026, 12, 25, 17, 1, 0, TimeSpan.Zero) - _clock.UtcNow);
        _w.Dungeon = FakeWorld.NewDay(85);
        await Run(e, TimeSpan.FromMinutes(40));
        log.Dispose();
        Assert.Equal(5, Entered.Count);
        Assert.Equal(3, e.State.DungeonToday["easy"].Cleared);
        Assert.Equal(0, e.State.DungeonToday["easy"].Failed);
        Assert.Equal(2, EventLog.ReadAll(Path.Combine(_dir, "logs")).Count(x => x["type"]!.ToString() == "dead" && x["cause"]!.ToString() == "ลงดันเจี้ยน"));
    }

    [Fact]
    public async Task Tickets_AreUsedOnlyAfterFreeRuns_HardestFirst_UpToTheLimit()
    {
        _w.Dungeon = FakeWorld.NewDay(85, tickets: 3);
        _s.DungeonTiers = ["normal", "hard"];
        _s.DungeonTicketsPerTier = 2;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(80));
        log.Dispose();
        Assert.Equal(["normal", "normal", "hard", "hard+", "hard+", "normal+"], Entered.Select(c => c.Tier + (c.UseTicket ? "+" : "")));
        Assert.Equal(0, _w.Dungeon!.DailyTickets);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task Refused_GoesBackToFarm_AndRetriesLessOften()
    {
        _w.DungeonRefuses = "ออกจากปาร์ตี้ก่อน";
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(60));
        log.Dispose();
        Assert.Equal(3, Entered.Count);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Contains("ลองใหม่", e.DungeonStatus());
    }

    [Fact]
    public async Task FewPotions_ShopsBeforeEntering()
    {
        _s.MinRedPotions = 20;
        _s.DungeonMinRed = 60;
        _w.RedPotions = 45;
        var (e, log) = NewEngine();
        await RunUntil(e, () => Entered.Count > 0, TimeSpan.FromMinutes(10));
        log.Dispose();
        Assert.Single(_w.ShopTrips);
        Assert.True(_w.RedPotions >= 60);
    }

    [Fact]
    public async Task FewPotions_AndTheShopCannotHelp_StaysFarming()
    {
        _s.MinRedPotions = 20;
        _w.RedPotions = 45;
        _w.ShopWorks = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(45));
        log.Dispose();
        Assert.Empty(Entered);
        Assert.InRange(_w.Commands.Count(c => c.cmd is ShopTripCmd), 1, 3);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task InsideTheRoom_ShopWeightAndBossHuntWait()
    {
        _s.DungeonTiers = ["hard"];
        _s.ShopWeightPercent = 80;
        var (e, log) = NewEngine();
        await RunUntil(e, () => _w.Room != null, TimeSpan.FromMinutes(5));
        _w.Weight = 3500;
        _w.RedPotions = 5;
        _s.BossHuntOn = true;
        await RunUntil(e, () => _w.Room == null, TimeSpan.FromMinutes(15));
        NothingPulledTheHeroOut();
        Assert.Empty(_w.ShopTrips);
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.NotEmpty(_w.ShopTrips);
        Assert.Equal(1, e.State.DungeonToday["hard"].Cleared);
    }

    [Fact]
    public async Task EnteredByHand_IsLookedAfter_EvenWhenOff()
    {
        _s.DungeonOn = false;
        _w.EnterRoom(Dungeons.Daily, "normal");
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        NothingPulledTheHeroOut();
        Assert.Equal(1, _w.Chests);
        Assert.Equal(1, e.State.DungeonToday["normal"].Cleared);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task RestartingTheAppMidRun_FinishesTheSameRun()
    {
        _s.DungeonTiers = ["hard"];
        var (e, log) = NewEngine();
        await RunUntil(e, () => _w.Room is { Prep: false }, TimeSpan.FromMinutes(5));
        log.Dispose();
        var (e2, log2) = NewEngine();
        await Run(e2, TimeSpan.FromMinutes(15));
        log2.Dispose();
        Assert.Single(Entered);
        NothingPulledTheHeroOut();
        Assert.Equal(1, e2.State.DungeonToday["hard"].Runs);
        Assert.Equal(1, e2.State.DungeonToday["hard"].Cleared);
    }

    [Fact]
    public async Task ObserveOnly_PressesNothing()
    {
        _w.EnterRoom(Dungeons.Daily, "easy");
        var (e, log) = NewEngine();
        e.ObserveOnly = true;
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Empty(_w.Commands);
    }

    [Fact]
    public async Task Nightmare_RotatesScenes_KeepsTickets_AndEmptiesTheRewardBox()
    {
        _s.DungeonOn = false;
        _s.NightmareOn = true;
        _s.NightmareTier = 3;
        _s.NightmareRuns = 5;
        _s.NightmareKeepTickets = 4;
        _w.Level = 95;
        _w.Dungeon = FakeWorld.NewDay(95, nmTickets: 12, box: 20);
        _w.DungeonDeaths = 1; // ล้มหนึ่งครั้งแล้วฟื้นที่ทางเข้า สู้ต่อจนผ่าน
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40));
        log.Dispose();
        Assert.Equal([("3", "carnival"), ("3", "sea")], Entered.Select(c => (c.Tier, c.Scene!)));
        Assert.Equal(6, _w.Dungeon!.NightmareTickets);
        Assert.Equal(0, _w.Dungeon.NightmareBox);
        Assert.Equal(2, e.State.DungeonToday[Dungeons.Nightmare].Cleared);
        NothingPulledTheHeroOut();
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task Nightmare_FullBoxAndFullBag_DoesNotKeepWarpingHome()
    {
        _s.DungeonOn = false;
        _s.NightmareOn = true;
        _w.Level = 95;
        _w.BagFull = true;
        _w.Dungeon = FakeWorld.NewDay(95, nmTickets: 12, box: 20);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(25));
        log.Dispose();
        Assert.Empty(Entered);
        Assert.Single(_w.Commands, c => c.cmd is ClaimNightmareBoxCmd);
        Assert.Single(_w.Commands, c => c.cmd is WarpToCampCmd);
        Assert.Contains("กล่องรางวัลเต็ม", e.DungeonStatus());
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task Nightmare_WaitsWhileInAParty()
    {
        _s.DungeonOn = false;
        _s.NightmareOn = true;
        _w.Level = 95;
        _w.InParty = true;
        _w.Dungeon = FakeWorld.NewDay(95, nmTickets: 12);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(10));
        log.Dispose();
        Assert.Empty(Entered);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }
}
