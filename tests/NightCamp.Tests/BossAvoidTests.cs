using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>หนีบอส: แมปที่ฟาร์มมีบอสเกิด → ไปแมปสำรองที่ไม่มีบอส แล้วกลับเมื่อหมดรอบหรือบอสถูกล้ม (ตัวละครในโลกจำลอง Lv 70)</summary>
public sealed class BossAvoidTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-avoid-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly DateTimeOffset Start = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);
    readonly ManualClock _clock = new(Start);
    readonly FakeWorld _w;
    readonly AppSettings _s = new()
    {
        TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups, AutoPickMap = false, AvoidBoss = true,
    };
    readonly Engine _e;
    readonly EventLog _log;

    public BossAvoidTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
        _log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "boot");
        _e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), _log);
    }

    public void Dispose() { _log.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    async Task RunTo(double minutes)
    {
        while (_clock.UtcNow < Start.AddMinutes(minutes))
        {
            await _e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<JsonObject> Events(string type) => EventLog.ReadAll(Path.Combine(_dir, "logs")).Where(e => e["type"]!.ToString() == type).ToList();

    BossInfo Fixed(string map, double startMin, int lv = 80, string id = "king")
    {
        var at = Start.AddMinutes(startMin);
        // ก่อนเกิด ตารางของเกมยังเป็นรอบก่อน: รอบถัดไปอยู่ใน Next
        var b = startMin > 0
            ? new BossInfo("bossmap:" + id, id, "ราชา" + id, lv, map, map, false, at.AddMinutes(-100), at.AddMinutes(-70), at)
            : new BossInfo("bossmap:" + id, id, "ราชา" + id, lv, map, map, false, at, at.AddMinutes(30), at.AddMinutes(100));
        _w.Bosses.Add(b);
        if (startMin > 0) _w.AtTime(at, () => _w.Bosses[_w.Bosses.FindIndex(x => x.Key == b.Key)] = b with { Start = at, End = at.AddMinutes(30), Next = at.AddMinutes(100) });
        return b;
    }

    BossInfo Roaming(params string[] area)
    {
        var b = new BossInfo("root:falk", "falk", "ฟัลค์", 75, area[0], area[0], true, Start, Start.AddMinutes(30), Start.AddMinutes(100), [.. area.Select(m => new BossSpot(m, m, 1))]);
        _w.Bosses.Add(b);
        return b;
    }

    [Fact]
    public async Task FixedBoss_LeavesBeforeSpawn_ReturnsAfterRound_GoalUntouched()
    {
        Fixed(FakeWorld.Main, 20);
        await RunTo(18.5);
        Assert.Equal(FakeWorld.Main, _w.Map);
        await RunTo(20);
        Assert.Equal(FakeWorld.Backup1, _w.Map); // ออกก่อนเกิด
        Assert.Equal(FarmGoal.Main, _e.State.Goal);
        Assert.Equal(FakeWorld.Main, _e.State.Avoid!.From);
        await RunTo(49);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        Assert.True(_w.AutoOn);
        await RunTo(55);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Null(_e.State.Avoid);
        Assert.Equal(["start", "end"], Events("boss_avoid").Select(x => x["action"]!.ToString()));
    }

    [Fact]
    public async Task SwitchOff_Or_WeakBoss_Or_BossWeHunt_Stays()
    {
        _s.AvoidBoss = false;
        Fixed(FakeWorld.Main, -1);
        await RunTo(5);
        Assert.Equal(FakeWorld.Main, _w.Map);

        _s.AvoidBoss = true;
        _w.Bosses.Clear();
        Fixed(FakeWorld.Main, -1, lv: 55); // Lv 70 − 10 = หนีตั้งแต่ Lv 60
        await RunTo(10);
        Assert.Equal(FakeWorld.Main, _w.Map);
        _s.AvoidBossLvBelow = 20;
        await RunTo(15);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        Assert.False(new AppSettings().AvoidBoss); // ผู้ใช้ติ๊กเปิดเอง
    }

    [Fact]
    public async Task BossKilledInOurChannel_ReturnsEarly()
    {
        var b = Fixed(FakeWorld.Main, 0);
        await RunTo(5);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        _w.Bosses[0] = b with { DownHere = true };
        await RunTo(10);
        Assert.Equal(FakeWorld.Main, _w.Map);
        await RunTo(30);
        Assert.Single(Events("boss_avoid"), x => x["action"]!.ToString() == "start");
    }

    [Fact]
    public async Task BackupWithBoss_IsSkipped_AndChangedWhenBossSpawnsThereLater()
    {
        Fixed(FakeWorld.Main, 0);
        Fixed(FakeWorld.Backup1, 3, id: "ant");
        await RunTo(5);
        Assert.Equal(FakeWorld.Backup2, _w.Map); // แมปสำรองแรกกำลังจะมีบอส
    }

    [Fact]
    public async Task NoSafeBackup_StaysAndSaysSoOnce()
    {
        Fixed(FakeWorld.Main, 0);
        Fixed(FakeWorld.Backup1, 0, id: "ant");
        Fixed(FakeWorld.Backup2, 0, id: "bee");
        await RunTo(10);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.Contains("ไม่มีแมปสำรองที่ปลอดบอส", _e.AvoidNote);
        Assert.Single(Events("problem"), x => x["code"]!.ToString() == "boss-avoid-none");
        await RunTo(33);
        Assert.Null(_e.AvoidNote);
    }

    [Fact]
    public async Task EasierThanLevelRange_IsFineWhileFleeing_HarderIsNot()
    {
        // ตัวละคร Lv 70 · รับมอน 65–72: แมปสำรองแรกสูงเกิน แมปที่สองง่ายกว่าช่วง
        (_s.LevelRangeOn, _s.LevelBelow, _s.LevelAbove) = (true, 5, 2);
        _w.MapLevels[FakeWorld.Main] = (66, 72); _w.MapLevels[FakeWorld.Backup1] = (70, 80); _w.MapLevels[FakeWorld.Backup2] = (50, 60);
        _w.Book = [.. _w.MapLevels.Select(m => new MapInfo("แดนใต้สีแดง", m.Key, m.Value.lo, m.Value.hi))];
        Fixed(FakeWorld.Main, 5);
        await RunTo(10);
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.Equal(FarmGoal.Main, _e.State.Goal);
    }

    [Fact]
    public async Task RoamingBoss_OnlyWhenAnnouncedHere_OrSeen()
    {
        Roaming(FakeWorld.Main, FakeWorld.Backup1);
        await RunTo(4);
        Assert.Equal(FakeWorld.Main, _w.Map); // อยู่ในย่าน แต่ยังไม่รู้ว่ามาแมปนี้
        _w.BossNews = [new("falk", FakeWorld.Main, FakeWorld.Main)];
        await RunTo(7);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        _w.BossNews = [new("falk", FakeWorld.Backup1, FakeWorld.Backup1)]; // บอสย้ายมาแมปที่หลบอยู่: แมปหลักปลอดภัยแล้ว
        await RunTo(11);
        Assert.Equal(FakeWorld.Main, _w.Map);
        _w.BossNews = [];
        _w.BossesNear = ["falk"]; // เห็นตัวใกล้ ๆ โดยไม่มีประกาศ
        await RunTo(11.2);
        _w.BossesNear = [];
        await RunTo(14);
        Assert.Equal(FakeWorld.Backup1, _w.Map);
        await RunTo(35);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    [Fact]
    public async Task CannotReachBackup_TriesNextOne_WithoutBlamingMain()
    {
        _w.FailTravelTo.Add(FakeWorld.Backup1);
        Fixed(FakeWorld.Main, 0);
        await RunTo(10);
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.Equal(FarmGoal.Main, _e.State.Goal);
        Assert.Contains(Events("problem"), x => x["code"]!.ToString() == "boss-avoid-rejected");
    }

    [Fact]
    public async Task DyingOnDetour_SwitchesDetour_MainNotPunished()
    {
        Fixed(FakeWorld.Main, 0);
        for (int i = 0; i < 3; i++)
            _w.AtTime(Start.AddMinutes(5 + 4 * i), () => { if (_w.Map == FakeWorld.Backup1) { _w.Hp = 0; _w.AutoOn = false; _w.Screen = GameScreen.Dead; } });
        await RunTo(18);
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.Equal(FarmGoal.Main, _e.State.Goal);
        Assert.Null(_e.State.MainUnsafeUntilUtc);
        Assert.Empty(_e.State.Deaths);
    }

    [Fact]
    public async Task ExpTest_IsNotInterrupted()
    {
        Fixed(FakeWorld.Main, 0);
        _e.State.TestQueue = [new MapInfo("แดนใต้สีแดง", FakeWorld.Main, 62, 72)];
        _e.State.TestIndex = 0;
        await RunTo(3);
        Assert.Null(_e.State.Avoid);
        Assert.Empty(Events("boss_avoid"));
    }
}
