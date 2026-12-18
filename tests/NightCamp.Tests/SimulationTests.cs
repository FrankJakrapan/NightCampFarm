using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>8-hour nights on a virtual clock against the simulated game.</summary>
public sealed class SimulationTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-test-" + Guid.NewGuid().ToString("N")[..8]);
    // 23:00 UTC; settings use UTC so local times in asserts read directly.
    static readonly DateTimeOffset Start = new(2026, 12, 8, 23, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);
    readonly FakeWorld _w;
    // Legacy (Premium) behaviour for the original scenarios; free-AUTO tests switch these on.
    readonly AppSettings _s = new() { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, TimeZoneId = "UTC", UsePremiumShop = true, AutoPickMap = false, ManageGameAutoPotion = false, ManageGameAuto = false, MaxDeaths = 2, BackupMinutes = 35, CharacterName = "Rush Bullet", CharacterSlot = 0 };

    string StatePath => Path.Combine(_dir, "state.json");
    string LogDir => Path.Combine(_dir, "logs");

    public SimulationTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    (Engine engine, EventLog log) NewEngine()
    {
        var log = new EventLog(LogDir, _clock, _s.Log, "boot");
        return (new Engine(_w, _clock, _s, new StateStore(StatePath), log), log);
    }

    async Task Run(Engine e, TimeSpan duration)
    {
        var end = _clock.UtcNow + duration;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<JsonObject> Events(string? type = null) =>
        EventLog.ReadAll(LogDir).Where(e => type == null || e["type"]!.ToString() == type).ToList();

    static DateTimeOffset T(JsonObject e) => DateTimeOffset.Parse(e["t"]!.ToString());
    DateTimeOffset At(int h, int m) => new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero).AddHours(h).AddMinutes(m) is var d && h < 12 ? d.AddDays(1) : d;

    [Fact]
    public async Task NormalFarm_EightHours_SendsNothing()
    {
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(8));
        e.Shutdown("end");
        log.Dispose();

        Assert.Empty(_w.Commands);
        var sum = NightSummary.FromDirectory(LogDir)!;
        Assert.True(sum.FarmByMap[FakeWorld.Main] > TimeSpan.FromHours(7.9), sum.FarmByMap[FakeWorld.Main].ToString());
        Assert.Equal(0, sum.RecoverFail);
    }

    [Fact]
    public async Task PauseWhileClosingWindow_StopsPressingAtOnce_LeavesWindowOpen()
    {
        // ไอดี 2 (16 ธ.ค. 2026): แอปเริ่มกด Esc ปิดหน้าต่าง ผู้ใช้กดพักหลังจากนั้น 1 วิ แอปยังกดต่ออีก 9 วิ แย่งหน้าต่างที่ผู้ใช้เปิด
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(1));
        var runner = new Runner(e, _clock, _s);
        var started = new TaskCompletionSource();
        _w.SlowClose = async ct => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); };
        _w.OpenWindow = "สกิล";
        var tick = e.TickAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        runner.Paused = true; // กดพักระหว่างกำลังปิด
        var r = await tick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.ObserveOnly);
        Assert.Equal("สกิล", _w.OpenWindow);
        _w.SlowClose = null;
        await e.TickAsync(CancellationToken.None); // พักอยู่: ไม่ปิดซ้ำ
        log.Dispose();
        Assert.Equal("สกิล", _w.OpenWindow);
        Assert.Contains(Events("action_cancelled"), ev => ev["reason"]?.ToString() == "กดพัก");
    }

    [Fact]
    public async Task StuckWindow_IsClosed_AndItsNameIsLogged()
    {
        // ไอดี 2: การ์ดคำขอเป็นเพื่อนเด้งขึ้น กด Esc ไม่ปิด ค้างอยู่ครึ่งชั่วโมง · บันทึกไม่ได้บอกว่าหน้าต่างอะไร
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(1));
        _w.OpenWindow = "คำขอเป็นเพื่อน Rush Bullet ขอเป็นเพื่อนกับคุณ";
        await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        Assert.Null(_w.OpenWindow);
        var ev = Assert.Single(Events("close_windows"));
        Assert.Contains("คำขอเป็นเพื่อน", ev["windows"]!.ToString());
        Assert.Empty(Events("recover_fail"));
    }

    [Fact]
    public async Task SellTripsAtCamp_AreOnlyWatched()
    {
        for (int h = 1; h < 8; h++) _w.SellTrip(Start.AddHours(h), TimeSpan.FromMinutes(4));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(8));
        log.Dispose();
        Assert.Empty(_w.Commands);
        Assert.Equal(FarmGoal.Main, e.State.Goal);
    }

    [Fact]
    public async Task StopAfterDeath_FarmsBackup35Minutes_ThenReturnsMain()
    {
        _w.StopAtCamp(Start.AddHours(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(8));
        e.Shutdown("end");
        log.Dispose();

        var timer = Events("backup_timer").Single();
        var confirmedBackup = T(Events("farm_confirmed").First(x => x["map"]!.ToString() == FakeWorld.Backup1));
        Assert.Equal(confirmedBackup, T(timer));
        Assert.Equal(T(timer).AddMinutes(35), DateTimeOffset.Parse(timer["deadline"]!.ToString()));

        var ordered = T(Events("main_return_ordered").Single());
        Assert.InRange(ordered - T(timer), TimeSpan.FromMinutes(35), TimeSpan.FromMinutes(35) + TimeSpan.FromSeconds(30));
        var mainOk = Events("main_confirmed").Single();
        Assert.True(T(mainOk) > ordered); // confirmation is logged separately from the order

        // AUTO was switched on exactly once per arrival, with the Premium warp-back switch handled.
        var autoOns = _w.Commands.Select(c => c.cmd).OfType<SetAutoCmd>().Where(c => c.On).ToList();
        Assert.Equal(2, autoOns.Count);
        Assert.False(autoOns[0].WarpBack); // backup: off
        Assert.True(autoOns[1].WarpBack);  // main: restored
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task ReturnToMain_WarpsStraightFromBackup_NoCampStop()
    {
        _w.StopAtCamp(Start.AddHours(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(3));
        log.Dispose();

        // คำสั่งหลังถึงแมปสำรอง (เปิด AUTO ครั้งแรก) จนกลับแมปหลัก
        var after = _w.Commands.Select(c => c.cmd).SkipWhile(c => c is not SetAutoCmd).Skip(1).ToList();
        Assert.DoesNotContain(after, c => c is WarpToCampCmd);
        Assert.Contains(after, c => c is TravelCmd { FromField: true } t && t.Map.Name == FakeWorld.Main);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task ReturnToMain_NoWarpButton_GoesViaCamp()
    {
        _w.StopAtCamp(Start.AddHours(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(1.5));
        _w.Unvisited.Add(FakeWorld.Main);
        await Run(e, TimeSpan.FromHours(1.5));
        log.Dispose();

        // คำสั่งหลังถึงแมปสำรอง (เปิด AUTO ครั้งแรก) จนกลับแมปหลัก
        var after = _w.Commands.Select(c => c.cmd).SkipWhile(c => c is not SetAutoCmd).Skip(1).ToList();
        Assert.Contains(after, c => c is TravelCmd { FromField: true });
        Assert.Contains(after, c => c is WarpToCampCmd);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task WrongCharacterOnReturn_SelectsByNameBeforeEntering()
    {
        _w.Disconnect(Start.AddHours(2), TimeSpan.FromMinutes(1), selectedOnReturn: 0);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(3));
        log.Dispose();

        var cmds = _w.Commands.Select(c => c.cmd).ToList();
        Assert.Equal(2, cmds.OfType<NextCharacterCmd>().Count());
        var enterIdx = cmds.FindIndex(c => c is EnterGameCmd);
        Assert.True(enterIdx > cmds.FindLastIndex(c => c is NextCharacterCmd));
        Assert.Equal(GameScreen.InGame, _w.Screen);
        Assert.Equal("Rush Bullet", FakeWorld.Characters[_w.Selected]);
        // Disconnect during the main round without camp evidence keeps the main goal.
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task SlotNoLongerExists_EntersWithLastPlayedCharacterByName()
    {
        // ลบตัวละครไป ตัวที่เล่นเลื่อนช่อง: ช่องที่ตั้งไว้ไม่มีแล้ว ไม่ตั้งชื่อไว้ = เข้าด้วยตัวที่เล่นอยู่ล่าสุด ไม่ค้างหน้าเลือกตัว
        _s.CharacterName = ""; _s.CharacterSlot = 4;
        _w.ShowCharNames = true;
        _w.Disconnect(Start.AddHours(1), TimeSpan.FromMinutes(1), selectedOnReturn: 0);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();

        Assert.Equal(GameScreen.InGame, _w.Screen);
        Assert.Equal("Rush Bullet", FakeWorld.Characters[_w.Selected]);
        Assert.Contains(_w.Commands, c => c.cmd is EnterGameCmd { Character: "Rush Bullet" });
        Assert.DoesNotContain(Events("recover_fail"), x => x["step"]?.ToString() == "select-char");
    }

    [Fact]
    public async Task EnteringBySlot_RemembersSlotWithCharacter()
    {
        // เข้าเกมด้วยช่อง 3 แล้วจดช่องไว้กับตัวนั้น: ภายหลังลำดับในหน้าเลือกตัวเลื่อน ตั้งค่ายังช่อง 3 = ยังเลือกตัวนี้ตามชื่อ
        _s.CharacterName = ""; _s.CharacterSlot = 3;
        _w.ShowCharNames = true;
        _w.Disconnect(Start.AddHours(1), TimeSpan.FromMinutes(1), selectedOnReturn: 0);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();

        Assert.Equal(GameScreen.InGame, _w.Screen);
        Assert.Equal("Rush Bullet", e.State.Character);
        Assert.Equal(3, e.State.CharacterSlot);
    }

    [Fact]
    public async Task DisconnectDuringBackup_DeadlineDoesNotMove_AndDownTimeIsExcluded()
    {
        // Example from the brief: backup confirmed ~23:40, dropped 23:52, back 23:53, must start returning 00:15.
        _w.StopAtCamp(At(23, 39).AddSeconds(5));
        _w.Disconnect(At(23, 52), TimeSpan.FromMinutes(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        e.Shutdown("end");
        log.Dispose();

        var timer = Events("backup_timer").Single();
        var deadline = DateTimeOffset.Parse(timer["deadline"]!.ToString());
        Assert.InRange(T(timer), At(23, 39), At(23, 41));
        Assert.Equal(T(timer).AddMinutes(35), deadline);
        var ordered = T(Events("main_return_ordered").Single());
        Assert.InRange(ordered, deadline, deadline.AddSeconds(30));

        var sum = NightSummary.FromDirectory(LogDir)!;
        var backup = sum.FarmByMap[FakeWorld.Backup1];
        var wall = ordered - T(timer);
        Assert.True(backup < wall - TimeSpan.FromMinutes(1), $"backup farm {backup} must exclude the drop (wall {wall})");
        Assert.True(sum.Disconnected >= TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task DeadlinePassesWhileDisconnected_GoesStraightToMain()
    {
        _w.StopAtCamp(Start.AddMinutes(30));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(45)); // backup confirmed ~23:31, deadline ~00:06
        var deadline = e.State.BackupDeadlineUtc!.Value;
        _w.Disconnect(deadline.AddMinutes(-5), TimeSpan.FromMinutes(12));
        await Run(e, TimeSpan.FromMinutes(60));
        log.Dispose();

        var goal = Events("goal").Last();
        Assert.Equal("Main", goal["goal"]!.ToString());
        Assert.Contains("ระหว่างหลุด", goal["reason"]!.ToString());
        var afterReconnect = _w.Commands.Where(c => c.at > deadline.AddMinutes(7)).Select(c => c.cmd).OfType<TravelCmd>().First();
        Assert.Equal(FakeWorld.Main, afterReconnect.Map.Name);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task AppRestartMidBackup_ResumesSameDeadlineFromDisk()
    {
        _w.StopAtCamp(Start.AddMinutes(10));
        var (e1, log1) = NewEngine();
        await Run(e1, TimeSpan.FromMinutes(25));
        var deadline = e1.State.BackupDeadlineUtc!.Value;
        log1.Dispose(); // app closed (no Shutdown: simulates a crash)

        _clock.Advance(TimeSpan.FromMinutes(3)); // app down for 3 minutes
        var (e2, log2) = NewEngine();
        Assert.Equal(FarmGoal.Backup, e2.State.Goal);
        Assert.Equal(deadline, e2.State.BackupDeadlineUtc);
        Assert.Null(e2.State.Pending);
        await Run(e2, TimeSpan.FromMinutes(60));
        log2.Dispose();

        Assert.Single(Events("resume"));
        var ordered = T(Events("main_return_ordered").Single());
        Assert.InRange(ordered, deadline, deadline.AddSeconds(30));
    }

    [Fact]
    public async Task UnknownScreen_SendsNoInput_AndFoldsRepeats()
    {
        _w.UnknownScreen(Start.AddHours(1), TimeSpan.FromMinutes(20));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();

        Assert.DoesNotContain(_w.Commands, c => c.at >= Start.AddHours(1) && c.at < Start.AddHours(1).AddMinutes(20));
        var problems = Events("problem").Where(p => p["code"]!.ToString() == "unknown-screen").ToList();
        var repeats = Events("repeat").Where(p => p["code"]!.ToString() == "unknown-screen").ToList();
        Assert.True(problems.Count <= 3, $"problem lines {problems.Count}");
        Assert.True(repeats.Sum(r => (int)r["count"]!) > 200);
    }

    [Fact]
    public async Task RepeatedFailures_RespectRetryLimit_AndLogRotationCaps()
    {
        _s.Log.MaxFileBytes = 2048;
        _s.Log.MaxTotalBytes = 8 * 1024;
        _w.AlwaysFailTravel = true;
        _w.StopAtCamp(Start.AddMinutes(5));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(8));
        log.Dispose();

        var files = Directory.GetFiles(LogDir, "*.jsonl");
        Assert.True(files.Length >= 2, "rotated");
        Assert.True(files.Sum(f => new FileInfo(f).Length) <= _s.Log.MaxTotalBytes + _s.Log.MaxFileBytes);
        Assert.All(files, f => Assert.True(new FileInfo(f).Length <= _s.Log.MaxFileBytes));

        // Never more than MaxAttempts travel tries before each cooldown.
        var travels = _w.Commands.Where(c => c.cmd is TravelCmd).Select(c => c.at).ToList();
        for (int i = 0; i + _s.MaxAttemptsPerStep < travels.Count; i++)
            Assert.True(travels[i + _s.MaxAttemptsPerStep] - travels[i] >= TimeSpan.FromMinutes(_s.StepCooldownMinutes));
        Assert.Equal("travel", e.State.StuckStep);
    }

    [Fact]
    public void Restart_ClearsOldNoBackupReason()
    {
        var store = new StateStore(StatePath);
        store.SaveIfChanged(new RunState { Goal = FarmGoal.Main, GoalReason = "ไม่มีแมปสำรองที่ผ่านเงื่อนไข" });
        var (e, log) = NewEngine();
        log.Dispose();
        Assert.Null(e.State.GoalReason);
    }

    [Fact]
    public async Task AllBackupsRejected_ReasonNamesEachMapAndWhy()
    {
        _s.BackupMaps = [new() { Region = "เมืองหอระฆัง", Name = "ย่านโกดังริมน้ำ" }];
        _w.StopAtCamp(Start.AddMinutes(5));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Contains("แมปสำรองใช้ไม่ได้", e.State.GoalReason);
        Assert.Contains("ย่านโกดังริมน้ำ (เลเวลมอนเกินช่วงที่รับได้", e.State.GoalReason);
    }

    [Fact]
    public async Task MainAboveLevelWindow_FarmsBackup_ThenReturnsWhenRangeOff()
    {
        var (e, log) = NewEngine();
        e.State.MapBook = [new MapInfo("แดนใต้สีแดง", FakeWorld.Main, 80, 85), new MapInfo("แดนใต้สีแดง", FakeWorld.Backup1, 62, 72)];
        await Run(e, TimeSpan.FromMinutes(15));
        Assert.Equal(FarmGoal.Backup, e.State.Goal);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        Assert.Contains("เกินช่วงที่รับได้", e.State.GoalReason);
        _s.LevelRangeOn = false;
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task BackupOutsideLevelWindow_IsSkipped()
    {
        _s.BackupMaps = [new() { Region = "เมืองหอระฆัง", Name = "ย่านโกดังริมน้ำ" }, new() { Region = "แดนใต้สีแดง", Name = FakeWorld.Backup2 }];
        _w.StopAtCamp(Start.AddMinutes(5));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(20));
        log.Dispose();
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.Contains(Events("problem"), p => p["code"]!.ToString() == "backup-rejected");
    }

    [Fact]
    public async Task DeathOnBackup_ReturnsToBackupWithRemainingTime()
    {
        _w.StopAtCamp(Start.AddMinutes(5));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(15));
        var deadline = e.State.BackupDeadlineUtc!.Value;
        _w.DieAndRespawnAtCamp(_clock.UtcNow);
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        Assert.Equal(deadline, e.State.BackupDeadlineUtc);
        Assert.Single(Events("dead"));
    }

    [Fact]
    public async Task DeathScreen_ReturnsToCamp_RestsBeforeTravel()
    {
        _w.RedPotions = 0; _w.ShopWorks = false; // no potions and the shop is unavailable: rest path
        _w.DieAndRespawnAtCamp(Start.AddHours(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(1) + TimeSpan.FromMinutes(10));
        log.Dispose();
        var cmds = _w.Commands.Where(c => c.at >= Start.AddHours(1)).Select(c => c.cmd).ToList();
        int back = cmds.FindIndex(c => c is ReturnToCampCmd);
        int travel = cmds.FindIndex(c => c is TravelCmd);
        // ยาแดงหมดและซื้อไม่ได้: กลับแคมป์ ลองซื้อยา แล้วไม่ออกไปฟาร์มจนกว่าจะซื้อยาได้
        Assert.True(back >= 0 && travel < 0, string.Join(",", cmds.Select(c => c.GetType().Name)));
        Assert.Contains(cmds, c => c is BuySuppliesCmd or ShopTripCmd);
        Assert.NotEqual(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task RestThatDoesNotHeal_StaysAtCampAndReportsStuck()
    {
        _w.RedPotions = 0; _w.ShopWorks = false; // no potions and the shop is unavailable: rest path
        _w.RestHeals = false;
        _w.DieAndRespawnAtCamp(Start.AddMinutes(10));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(40));
        log.Dispose();
        Assert.DoesNotContain(_w.Commands, c => c.cmd is TravelCmd && c.at > Start.AddMinutes(10));
        Assert.Equal(FakeWorld.Camp, _w.Map);
        Assert.NotNull(e.State.StuckStep);
    }

    [Fact]
    public async Task MainMapKillsTwice_SwitchesToBackupAndStaysThere()
    {
        _w.DeadlyMaps.Add(FakeWorld.Main);
        _w.DieAndRespawnAtCamp(Start.AddMinutes(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(3));
        log.Dispose();
        Assert.Contains(Events("death_guard"), x => x["action"]!.ToString() == "main_unsafe");
        // แมปหลักพักเท่าเวลาแมปสำรอง: ครบแล้วกลับไปลองแมปหลักอีก ไม่ขยายเวลาสำรอง
        Assert.Empty(Events("backup_extended"));
        Assert.NotEmpty(Events("main_return_ordered"));
    }

    [Fact]
    public async Task EveryMapKills_RestsAtCamp_ThenTriesMainAgain_NeverHalts()
    {
        _w.DeadlyMaps.Add(FakeWorld.Main);
        _w.DeadlyMaps.Add(FakeWorld.Backup1);
        _w.DeadlyMaps.Add(FakeWorld.Backup2);
        var (e, log) = NewEngine();
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        await Run(e, TimeSpan.FromHours(4));
        log.Dispose();
        Assert.Null(e.State.HaltReason);
        var rests = Events("death_guard").Where(x => x["action"]!.ToString() == "rest").ToList();
        Assert.True(rests.Count >= 2, $"rests={rests.Count}");
        Assert.Equal([15, 30], rests.Take(2).Select(x => (int)x["minutes"]!));
        // ระหว่างพักไม่ออกเดินทาง · พักครบแล้วกลับไปลองแมปหลักเอง
        var r0 = T(rests[0]);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is TravelCmd && c.at > r0 && c.at < r0 + TimeSpan.FromMinutes(15));
        Assert.Contains(_w.Commands, c => c.cmd is TravelCmd t && t.Map.Name == FakeWorld.Main && c.at >= r0 + TimeSpan.FromMinutes(15));
        Assert.True(_w.Deaths <= 6 * (rests.Count + 1), $"deaths={_w.Deaths}");
    }

    [Fact]
    public async Task HitOnTheWayWithAutoOff_TurnsAutoOnToFightBack()
    {
        _s.TravelFightBack = true;
        _w.AmbushOnTheWay("ทางรางลงห้องสูบน้ำ", Start);
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(8));
        log.Dispose();
        // The app drinks on the way; it only fights back when HP is very low, so no warp loop here.
        Assert.Equal(0, _w.Deaths);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task HitOnTheWay_FightBackOff_DrinksAndKeepsWalking_NeverStopsToFight()
    {
        // ค่าเริ่มต้น: ไม่หยุดสู้ระหว่างเดินทาง กินยาแล้วเดินต่อจนถึงแมปฟาร์ม
        Assert.False(_s.TravelFightBack);
        _w.RedPotions = 60;
        _w.AmbushOnTheWay("ทางรางลงห้องสูบน้ำ", Start);
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(8));
        log.Dispose();
        Assert.Empty(Events("fight_back"));
        Assert.NotEmpty(Events("potion"));
        Assert.Equal(0, _w.Deaths);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GameAuto_BossSwitch_FollowsSetting_DefaultOff(bool attackBoss)
    {
        Assert.False(new AppSettings().AutoBoss);
        _s.ManageGameAuto = true;
        _s.AutoBoss = attackBoss;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        var applied = _w.Commands.Select(c => c.cmd).OfType<ApplyGameAutoCmd>().ToList();
        Assert.NotEmpty(applied);
        Assert.All(applied, a => Assert.Equal(attackBoss, a.Config.Boss));
    }

    [Fact]
    public async Task SummaryPopsWhileWalking_ClosesItRightAway_AndArrives()
    {
        _w.Unvisited.Add(FakeWorld.Main);
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        _w.SummaryOnWalk = true;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(5));
        log.Dispose();
        var closed = Events("summary_closed");
        Assert.NotEmpty(closed);
        var walkAt = _w.Commands.First(c => c.cmd is TravelCmd).at;
        Assert.True(T(closed[0]) - walkAt < TimeSpan.FromSeconds(10), $"closed {T(closed[0]) - walkAt} after the walk started");
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task HitOnTheWay_DrinksRedPotionsWhileWalking()
    {
        _w.RedPotions = 60;
        _w.AmbushDrainAutoOn = 2400;
        _w.AmbushOnTheWay("ทางรางลงห้องสูบน้ำ", Start);
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(3));
        log.Dispose();
        Assert.NotEmpty(Events("potion"));
        Assert.True(_w.RedPotions < 60);
        Assert.Equal(0, _w.Deaths);
        // potions are drunk while the travel step is still pending (no travel retry caused by them)
        Assert.DoesNotContain(Events("problem"), x => x["code"]?.ToString() == "step-retry:travel");
    }

    [Fact]
    public async Task LowHpAtCampWithPotions_DrinksThenTravels_NoRest()
    {
        _w.RedPotions = 10;
        _w.DieAndRespawnAtCamp(Start.AddMinutes(1));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Equal(0, _w.RestPresses);
        Assert.Contains(_w.Commands, c => c.cmd is DrinkPotionCmd);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task NoRedPotions_GoesShoppingThenFarms()
    {
        _w.RedPotions = 0;
        _w.Map = FakeWorld.Camp; _w.AutoOn = false;
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(6));
        log.Dispose();
        Assert.Single(_w.Commands, c => c.cmd is BuySuppliesCmd);
        Assert.Equal(150, _w.RedPotions);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task ObserveOnly_NeverSendsInput()
    {
        _w.StopAtCamp(Start.AddMinutes(5));
        _w.Disconnect(Start.AddMinutes(30), TimeSpan.FromMinutes(1));
        var (e, log) = NewEngine();
        e.ObserveOnly = true;
        await Run(e, TimeSpan.FromHours(1));
        log.Dispose();
        Assert.Empty(_w.Commands);
        Assert.Contains(Events("observe_only"), x => x["plan"]!.ToString().Contains("จะทำ"));
    }

    [Fact]
    public async Task LoginScreen_IsRecovered()
    {
        _w.Disconnect(Start.AddHours(1), TimeSpan.FromSeconds(30), toLogin: true);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();
        Assert.Contains(_w.Commands, c => c.cmd is SubmitLoginCmd);
        Assert.Equal(GameScreen.InGame, _w.Screen);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task LoginKeepsFailing_ThreeTriesThenWaits30Minutes()
    {
        _w.Disconnect(Start.AddMinutes(10), TimeSpan.FromHours(3), toLogin: true);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();
        var logins = _w.Commands.Where(c => c.cmd is SubmitLoginCmd).Select(c => c.at).ToList();
        Assert.True(logins.Count >= 6, $"logins={logins.Count}");
        // ลองติดกันได้ 3 ครั้ง แล้วเว้นอย่างน้อย 30 นาทีก่อนรอบถัดไป
        for (int i = 0; i + 3 < logins.Count; i++)
            Assert.True(logins[i + 3] - logins[i] >= Engine.EntryRetryWait, $"{i}: {logins[i + 3] - logins[i]}");
        Assert.True(logins[2] - logins[0] < TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task EnterButtonLockedForever_ReloadsPageAndGetsBackIn()
    {
        _w.Disconnect(Start.AddHours(1), TimeSpan.FromSeconds(30));
        _w.AtTime(Start.AddHours(1), () => _w.EnterLocked = true);
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromHours(2));
        log.Dispose();
        var reload = _w.Commands.FirstOrDefault(c => c.cmd is ReloadPageCmd);
        Assert.NotNull(reload.cmd);
        Assert.True(reload.at - Start.AddHours(1) <= TimeSpan.FromMinutes(4), $"reload at {reload.at - Start.AddHours(1)}");
        Assert.Equal(GameScreen.InGame, _w.Screen);
    }

    [Fact]
    public void ServerDown_ReloadsThreeTimesThenEvery30Minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(3), Engine.ServerDownWait(0));
        Assert.Equal(TimeSpan.FromMinutes(3), Engine.ServerDownWait(2));
        Assert.Equal(TimeSpan.FromMinutes(30), Engine.ServerDownWait(3));
        Assert.Equal(TimeSpan.FromMinutes(30), Engine.ServerDownWait(10));
    }
}
