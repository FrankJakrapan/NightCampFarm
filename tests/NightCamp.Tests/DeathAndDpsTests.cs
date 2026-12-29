using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ตายเพราะตัวอะไร · รีเซ็ตค่าสรุป · พักหลังตายครบ · DPS</summary>
public class DeathAndDpsTests : IDisposable
{
    static readonly DateTimeOffset Start = new(2026, 12, 8, 14, 0, 0, TimeSpan.Zero);
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-dd-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(Start);
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, TimeZoneId = "UTC", UsePremiumShop = true, AutoPickMap = false, ManageGameAutoPotion = false, ManageGameAuto = false, MaxDeaths = 2, DeathWindowMinutes = 60 };

    string StatePath => Path.Combine(_dir, "state.json");
    string LogDir => Path.Combine(_dir, "logs");

    public DeathAndDpsTests()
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

    static JsonObject E(int min, string type, params (string K, JsonNode V)[] f)
    {
        var o = new JsonObject { ["t"] = Start.AddMinutes(min).ToString("O"), ["sid"] = "s", ["type"] = type };
        foreach (var (k, v) in f) o[k] = v;
        return o;
    }

    [Fact]
    public async Task Death_LogsKiller_AndSummaryNamesIt()
    {
        _w.Killer = new KillerInfo("ราชาเห็ด", 44, "boss");
        _w.DieAndRespawnAtCamp(Start.AddMinutes(10));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(12));
        log.Dispose();
        var sum = NightSummary.FromDirectory(LogDir)!;
        var d = Assert.Single(sum.DeathNotes);
        Assert.Equal("บอส ราชาเห็ด (Lv 44)", d.Killer);
        Assert.Equal(FakeWorld.Main, d.Map);
        Assert.Contains("บอส ราชาเห็ด (Lv 44): 1 ครั้ง", sum.ToThaiText(TimeZoneInfo.Utc));
    }

    [Fact]
    public void Summary_GroupsDeathsByKiller_UnknownLast()
    {
        var sum = NightSummary.Build([
            E(1, "dead", ("map", "ก"), ("cause", "สู้แพ้ (AUTO ทำงาน)")), // log เก่า ไม่มีชื่อ
            E(2, "dead", ("map", "ก"), ("cause", "สู้แพ้ (AUTO ทำงาน)")),
            E(3, "dead", ("map", "ก"), ("by", "หมาป่า"), ("by_lv", 30)),
            E(4, "dead", ("map", "ข"), ("by", "งู"), ("by_kind", "elite"), ("cause", "กระเป๋าหนัก 91% AUTO ของเกมหยุด")),
            E(5, "dead", ("map", "ข"), ("by", "หมาป่า"), ("by_lv", 31)),
        ], "s");
        Assert.Equal(5, sum.Deaths);
        Assert.Equal(["หมาป่า (Lv 31)", "มอนพิเศษ งู", "ไม่ทราบว่าโดนตัวอะไร"], sum.DeathsByKiller.Select(k => k.Killer));
        Assert.Equal([2, 1, 2], sum.DeathsByKiller.Select(k => k.Notes.Count));
        Assert.Equal("ก", sum.DeathNotes[0].Where);
        Assert.Equal("ข · กระเป๋าหนัก 91% AUTO ของเกมหยุด", sum.DeathNotes[3].Where);
    }

    [Fact]
    public void BossKills_LatestKilledBossComesFirst()
    {
        var t = new DateTimeOffset(2026, 12, 26, 1, 0, 0, TimeSpan.Zero);
        var sum = new NightSummary { BossKills = [(t, "ก", null, 1), (t.AddMinutes(1), "ก", null, 1), (t.AddMinutes(2), "ข", null, 1), (t.AddMinutes(3), "ค", null, 1), (t.AddMinutes(4), "ข", null, 1)] };
        Assert.Equal([("ข", 2), ("ค", 1), ("ก", 2)], sum.BossKillsByName.Select(k => (k.Name, k.Count)));
        Assert.Equal([t.AddMinutes(2), t.AddMinutes(4)], sum.BossKillsByName[0].Times.Select(x => x.At));
    }

    [Fact]
    public async Task BossKills_OnlyNewOnesCountForTheRun_TotalsAreKept()
    {
        var me = _w.BossKills[FakeWorld.Characters[_w.Selected]] = new() { ["ราชาเห็ด"] = 7, ["มังกร"] = 2 };
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        me["ราชาเห็ด"] = 8; await Run(e, TimeSpan.FromMinutes(1));
        me["ราชาเห็ด"] = 9; me["งูยักษ์"] = 1; await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        var sum = NightSummary.FromDirectory(LogDir)!;
        Assert.Equal([("ราชาเห็ด", 2), ("งูยักษ์", 1)], sum.BossKillsByName.Select(k => (k.Name, k.Count)));
        Assert.Equal(3, sum.BossKillTotal);
        Assert.Contains("ล้มบอส 3 ครั้ง: ราชาเห็ด 2 · งูยักษ์ 1", sum.ToThaiText(TimeZoneInfo.Utc));
        var kept = new StateStore(StatePath).Load()!.BossKills!;
        Assert.Equal((9, 2, 1), (kept["id_ราชาเห็ด"].Count, kept["id_มังกร"].Count, kept["id_งูยักษ์"].Count));

        // เปิดรอบใหม่: ที่ล้มตอนแอปปิดอยู่เข้ายอดรวม แต่ไม่ใช่ของรอบนี้
        me["มังกร"] = 5;
        (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        log.Dispose();
        Assert.Equal(5, e.State.BossKills!["id_มังกร"].Count);
        Assert.Equal(3, EventLog.ReadAll(LogDir).Count(x => x["type"]?.ToString() == "boss_kill"));
    }

    [Fact]
    public async Task BossKills_OtherCharactersNumbers_AreNotLoggedAsKills()
    {
        var me = _w.BossKills[FakeWorld.Characters[_w.Selected]] = new() { ["ราชาเห็ด"] = 7 };
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(2));
        me.Clear(); me["มังกร"] = 40; // ข้อมูลคนละชุด: เลขเดิมหายไป
        await Run(e, TimeSpan.FromMinutes(1));
        me["มังกร"] = 41;
        await Run(e, TimeSpan.FromMinutes(1));
        log.Dispose();
        var one = Assert.Single(NightSummary.FromDirectory(LogDir)!.BossKills);
        Assert.Equal(("มังกร", 1), (one.Name, one.N));
    }

    [Fact]
    public void BossKills_Since_CountsOnlyAfterReset()
    {
        var sum = NightSummary.Build([E(0, "session_start"), E(5, "boss_kill", ("boss", "a"), ("name", "ก"), ("n", 1)), E(40, "boss_kill", ("boss", "a"), ("name", "ก"), ("n", 2), ("map", "ข")), E(50, "potion")], "s", Start.AddMinutes(30));
        Assert.Equal((Start.AddMinutes(40), "ก", "ข", 2), Assert.Single(sum.BossKills));
    }

    static JsonObject[] ResetNight() =>
    [
        E(0, "session_start"), E(0, "farm_confirmed", ("map", "ก")),
        E(1, "progress", ("lv", "50"), ("exp", "10"), ("gold", "1000"), ("kills", "100")),
        E(5, "dead", ("map", "ก"), ("by", "งู")), E(6, "potion"),
        E(20, "progress", ("lv", "50"), ("exp", "30"), ("gold", "5000"), ("kills", "300")),
        E(25, "shop_trip", ("sold", 700), ("paid_potions", 200)),   // ยอดเงินยังไม่ขยับตอนรีเซ็ต
        // ---- รีเซ็ตนาทีที่ 30 ----
        E(40, "progress", ("lv", "50"), ("exp", "45"), ("gold", "5900"), ("kills", "380")),
        E(50, "dead", ("map", "ก"), ("by", "หมาป่า")),
        E(60, "farm_end", ("map", "ก")),
    ];

    [Fact]
    public void Summary_Since_CountsFromResetWithoutLosingState()
    {
        var sum = NightSummary.Build(ResetNight(), "s", Start.AddMinutes(30));
        Assert.Equal(Start.AddMinutes(30), sum.Start);
        Assert.Equal(TimeSpan.FromMinutes(30), sum.FarmByMap["ก"]); // ฟาร์มต่อเนื่องอยู่ตอนกดรีเซ็ต
        Assert.Equal((1, 0, 0), (sum.Deaths, sum.Potions, sum.ShopTrips));
        Assert.Equal("หมาป่า", sum.DeathNotes[0].By);
        Assert.Equal((50, 30.0), sum.First);
        Assert.Equal(80, sum.Kills);
        // 5000 + 700 - 200 = 5500 ตอนรีเซ็ต → 5900
        Assert.Equal((400L, 400L, 0L, 0L), (sum.GoldGained!.Value, sum.GoldEarned, sum.GoldSpent, sum.Sold));
    }

    [Fact]
    public void Summary_Since_BeforeSessionOrAfterLastEvent()
    {
        var whole = NightSummary.Build(ResetNight(), "s", Start.AddMinutes(-5));
        Assert.Null(whole.Since); // รอบใหม่เริ่มหลังรีเซ็ต = นับทั้งรอบ
        Assert.Equal(2, whole.Deaths);
        var empty = NightSummary.Build(ResetNight(), "s", Start.AddMinutes(90));
        Assert.Equal((0, 0L, TimeSpan.Zero), (empty.Deaths, empty.GoldGained!.Value, empty.FarmTotal));
        Assert.Equal(empty.Start, empty.End);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeathRest_RestsThenReturnsToSameMap(bool on)
    {
        _s.DeathRestOn = on;
        _s.DeathRestMinutes = 7;
        _w.DieAndRespawnAtCamp(Start.AddMinutes(20));
        _w.DieAndRespawnAtCamp(Start.AddMinutes(40));
        var (e, log) = NewEngine();
        await Run(e, TimeSpan.FromMinutes(39));
        Assert.Null(e.State.RestUntilUtc); // ตายครั้งเดียวยังไม่พัก
        await Run(e, TimeSpan.FromMinutes(5));
        if (!on)
        {
            Assert.Null(e.State.RestUntilUtc);
            Assert.Equal(FarmGoal.Backup, e.State.Goal);
            log.Dispose();
            return;
        }
        Assert.InRange(e.State.RestUntilUtc!.Value, Start.AddMinutes(47), Start.AddMinutes(48));
        Assert.Equal(FakeWorld.Camp, _w.Map);
        await Run(e, TimeSpan.FromMinutes(15));
        log.Dispose();
        Assert.Null(e.State.RestUntilUtc);
        Assert.Equal(FarmGoal.Main, e.State.Goal);
        Assert.Equal(FakeWorld.Main, _w.Map);
    }

    static DpsStats Batch(long hit, long crit, double active) => new()
    {
        Since = Start, Last = Start, Damage = hit + crit, Hits = 2, Crits = 1, ActiveSeconds = active, Now = 10, Best10 = hit, BestSecond = hit + crit,
        MaxHit = new(hit, "ตีปกติ"), MaxCrit = new(crit, "ฟัน"),
        Elements = [new("ธาตุพิษ", hit, 1, hit), new("พิษ (ต่อเนื่อง)", crit, 1, crit)], Skills = [new("ตีปกติ", hit, 1, hit)],
    };

    [Fact]
    public void Dps_Merge_SumsAndKeepsPeaks()
    {
        var d = Batch(100, 900, 4).Merge(Batch(300, 500, 6) with { Last = Start.AddMinutes(1), Now = 25 });
        Assert.Equal((1800L, 180.0, 50.0), (d.Damage, d.Average, d.CritPercent));
        Assert.Equal((300L, 900L, 1000L, 25.0), (d.MaxHit!.Damage, d.MaxCrit!.Damage, d.BestSecond, d.Now));
        Assert.Equal(new DpsSlice("พิษ (ต่อเนื่อง)", 1400, 2, 900), d.Elements[0]);
        Assert.Equal(1800, d.PoisonDamage);
        Assert.Equal((Start, Start.AddMinutes(1)), (d.Since!.Value, d.Last!.Value));
        Assert.Equal(0, new DpsStats().Average);
    }

    [Fact]
    public async Task Dps_SavedPerCharacter_ResetClearsFile()
    {
        var file = DpsStore.PathNextTo(StatePath);
        var (e, log) = NewEngine();
        _w.NextDps = Batch(100, 900, 4);
        await Run(e, TimeSpan.FromMinutes(1));
        Assert.Equal((1000L, 0.0), (e.Dps!.Damage, e.Dps.Now)); // หยุดตีแล้ว DPS ตอนนี้ = 0
        e.Shutdown("กดหยุด"); log.Dispose();
        new StateStore(StatePath).NewNight(_clock.UtcNow); // เริ่มคืนใหม่ไม่ล้าง DPS

        var (e2, log2) = NewEngine();
        Assert.Equal(1000, e2.Dps!.Damage);
        Assert.Equal(900, e2.Dps.MaxCrit!.Damage);
        e2.ResetDps();
        Assert.Null(e2.Dps);
        Assert.False(File.Exists(file));
        e2.Shutdown("กดหยุด"); log2.Dispose();
        Assert.False(File.Exists(file));

        // ย้ายตามตัวละคร
        var store = new StateStore(StatePath);
        DpsStore.Save(file, Batch(1, 2, 3));
        store.Keep("ก");
        Assert.False(File.Exists(file));
        store.Take("ก");
        Assert.Equal(3, DpsStore.Load(file)!.Damage);
    }

    [Fact]
    public void DpsSets_SaveReplaceDelete_AndFollowTheCharacter()
    {
        var file = DpsSets.PathNextTo(StatePath);
        Assert.Empty(DpsSets.Load(file));
        Assert.True(DpsSets.Put(file, 10, Batch(100, 900, 4), Start));
        Assert.True(DpsSets.Put(file, 1, Batch(1, 2, 3), Start));
        Assert.False(DpsSets.Put(file, 0, Batch(1, 2, 3), Start));
        Assert.False(DpsSets.Put(file, 11, Batch(1, 2, 3), Start));
        Assert.Equal([1, 10], DpsSets.Load(file).Select(x => x.Slot));
        var ten = DpsSets.Load(file)[1];
        Assert.Equal((Start, 250.0, 0.0, 900L), (ten.At, ten.Stats.Average, ten.Stats.Now, ten.Stats.MaxCrit!.Damage));

        // เซฟทับเปลี่ยนเฉพาะช่องนั้น · ลบแล้วช่องอื่นยังอยู่ · เริ่มนับใหม่ไม่ล้าง
        DpsSets.Put(file, 1, Batch(5, 5, 1), Start.AddHours(1));
        Assert.Equal([10.0, 250.0], DpsSets.Load(file).Select(x => x.Stats.Average));
        DpsStore.Save(DpsStore.PathNextTo(StatePath), null);
        DpsSets.Put(file, 1, null, Start);
        Assert.Equal(10, Assert.Single(DpsSets.Load(file)).Slot);

        // ย้ายตามตัวละคร
        var store = new StateStore(StatePath);
        store.Keep("ก");
        Assert.Empty(DpsSets.Load(file));
        store.Take("ก");
        Assert.Single(DpsSets.Load(file));

        File.WriteAllText(file, "เสีย");
        Assert.Empty(DpsSets.Load(file));
    }
}
