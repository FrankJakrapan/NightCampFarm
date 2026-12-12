using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แจ้งเตือนของ Windows: รอให้แอปแก้เองก่อน เตือนเรื่องละครั้ง ไม่ถี่จนรำคาญ</summary>
public sealed class AlertWatchTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);
    static DateTimeOffset At(double sec) => T0.AddSeconds(sec);
    static AlertInput In(GameScreen screen, DateTimeOffset now, RunState? st = null, bool autoLogin = true, int? red = 100, string? fault = null) =>
        new(new Observation { Screen = screen, RedPotions = red }, st ?? new RunState(), autoLogin, now, fault);

    [Fact]
    public void Normal_Farming_SaysNothing()
    {
        var w = new AlertWatch();
        for (int s = 0; s < 3600; s += 5) Assert.Null(w.Check(In(GameScreen.InGame, At(s)), At(s)));
    }

    [Fact]
    public void Login_WaitsForAutoLogin_ThenTellsOnce_AndAgainAfter30Minutes()
    {
        var w = new AlertWatch();
        var told = new List<int>();
        for (int s = 0; s <= 2000; s += 5) if (w.Check(In(GameScreen.Login, At(s)), At(s)) is { Key: "login" }) told.Add(s);
        Assert.Equal([90, 1890], told);

        var manual = new AlertWatch(); // ไม่ได้ให้แอปล็อกอินเอง: ไม่มีใครแก้ให้ บอกเร็วกว่า
        Assert.Null(manual.Check(In(GameScreen.Login, At(0), autoLogin: false), At(0)));
        Assert.Equal("login", manual.Check(In(GameScreen.Login, At(15), autoLogin: false), At(15))?.Key);
    }

    [Fact]
    public void ShortProblem_FixedByApp_IsNotTold_AndFlickerIsSameIncident()
    {
        var w = new AlertWatch();
        Assert.Null(w.Check(In(GameScreen.Blocked, At(0)), At(0)));
        Assert.Null(w.Check(In(GameScreen.InGame, At(20)), At(20))); // หายเองก่อน 30 วิ
        Assert.Null(w.Check(In(GameScreen.Blocked, At(40)), At(40))); // เริ่มนับใหม่
        Assert.Null(w.Check(In(GameScreen.Blocked, At(60)), At(60)));
        Assert.Equal("blocked", w.Check(In(GameScreen.Blocked, At(70)), At(70))?.Key);
        Assert.Null(w.Check(In(GameScreen.InGame, At(100)), At(100)));
        for (int s = 130; s < 300; s += 5) Assert.Null(w.Check(In(GameScreen.Blocked, At(s)), At(s))); // หายไม่ถึง 2 นาที = เรื่องเดิม

        for (int s = 300; s < 500; s += 5) w.Check(In(GameScreen.InGame, At(s)), At(s)); // หายจริง
        w.Check(In(GameScreen.Blocked, At(500)), At(500));
        Assert.Equal("blocked", w.Check(In(GameScreen.Blocked, At(530)), At(530))?.Key);
    }

    [Fact]
    public void OneAtATime_WorstFirst()
    {
        var w = new AlertWatch();
        var st = new RunState { HaltReason = "ตายครบ 5 ครั้ง", RestUntilUtc = At(600), RestReason = "ตาย 2 ครั้งใน 30 นาที" };
        Assert.Equal("halt", w.Check(In(GameScreen.InGame, At(0), st), At(0))?.Key);
        Assert.Equal("rest", w.Check(In(GameScreen.InGame, At(1), st), At(1))?.Key);
        Assert.Null(w.Check(In(GameScreen.InGame, At(2), st), At(2)));
        w.Reset();
        Assert.Equal("halt", w.Check(In(GameScreen.InGame, At(3), st), At(3))?.Key);
    }

    [Fact]
    public void Stuck_Silent_Fault_And_NoPotions()
    {
        var stuck = new RunState { StuckStep = "travel", StuckReason = "วาร์ปไม่ได้", CooldownUntilUtc = At(60) };
        Assert.Contains("วาร์ปไม่ได้", new AlertWatch().Check(In(GameScreen.InGame, At(0), stuck), At(0))!.Text);
        Assert.Null(new AlertWatch().Check(In(GameScreen.InGame, At(61), stuck), At(61))); // พ้นเวลาพักแล้ว กำลังลองใหม่

        Assert.Equal("silent", new AlertWatch().Check(In(GameScreen.InGame, At(0)), At(601))?.Key);

        var w = new AlertWatch();
        Assert.Null(w.Check(In(GameScreen.InGame, At(0), red: 0, fault: "ต่อหน้าเกมไม่ได้"), At(0)));
        Assert.Equal("fault", w.Check(In(GameScreen.InGame, At(60), red: 0, fault: "ต่อหน้าเกมไม่ได้"), At(60))?.Key);
        Assert.Equal("potion", w.Check(In(GameScreen.InGame, At(300), red: 0), At(300))?.Key);
    }

    [Fact]
    public void Settings_RaisesShortExpTestMinutes_KeepsLonger()
    {
        var path = Path.Combine(Path.GetTempPath(), "ncm-set-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            Assert.Equal(5, new AppSettings().ExpTestMinutes);
            new AppSettings { ExpTestMinutes = 3 }.Save(path);
            Assert.Equal(5, AppSettings.Load(path).ExpTestMinutes);
            new AppSettings { ExpTestMinutes = 8 }.Save(path);
            Assert.Equal(8, AppSettings.Load(path).ExpTestMinutes);
        }
        finally { File.Delete(path); }
    }
}
