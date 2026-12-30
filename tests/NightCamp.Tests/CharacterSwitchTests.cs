using System.Reflection;
using System.Runtime.CompilerServices;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>เปลี่ยนตัวละคร: ข้อมูลของแต่ละตัวต้องแยกกัน และกลับมาเล่นตัวเดิมแล้วของเดิมยังอยู่</summary>
public sealed class CharacterSwitchTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-char-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new(2026, 12, 8, 23, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups, AutoPickMap = false };
    string StatePath => Path.Combine(_dir, "state.json");
    const string A = "Rush Bullet", B = "JuuJuu";

    public CharacterSwitchTests() { Directory.CreateDirectory(_dir); _w = new FakeWorld(_clock) { Level = 62 }; }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    (Engine, EventLog) NewEngine(SellList? list = null)
    {
        var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "boot");
        return (new Engine(_w, _clock, _s, new StateStore(StatePath), log) { SellList = list ?? new() }, log);
    }

    async Task Run(Engine e, double minutes)
    {
        var end = _clock.UtcNow + TimeSpan.FromMinutes(minutes);
        while (_clock.UtcNow < end) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds)); }
    }

    void Play(string name, int level) { _w.Selected = Array.IndexOf(FakeWorld.Characters, name); _w.Level = level; }

    [Fact]
    public async Task SwitchWhileRunning_StartsClean_AndComesBackToOwnData()
    {
        var (e, log) = NewEngine();
        await Run(e, 15);
        Assert.Equal(A, e.State.Character);
        e.State.LastShopResult = "ขายของตัวแรก";
        e.State.RejectedMaps["แมปของตัวแรก"] = _clock.UtcNow.AddHours(5);
        e.State.LifeLv["wood"] = 9;
        e.State.BossList = [new BossInfo("k", "b", "บอส", 50, "m", "แมป", false, null, null, null)];
        e.State.BossListUtc = _clock.UtcNow;
        ExpTestStore.Save(ExpTestStore.PathNextTo(StatePath), new ExpTestReport { Level = 62 });
        Assert.Equal(62, e.LastExpTest!.Level);
        var sid = e.State.SessionId;
        Assert.NotEmpty(e.State.MapStats);
        Assert.NotNull(e.Economy.GoldPerHour(TimeSpan.FromHours(1)));

        Play(B, 14);
        await e.TickAsync(CancellationToken.None);
        Assert.Equal(B, e.State.Character);
        Assert.NotEqual(sid, e.State.SessionId);
        Assert.Null(e.State.LastShopResult);
        Assert.Empty(e.State.MapStats);
        Assert.Empty(e.State.RejectedMaps);
        Assert.Empty(e.State.LifeLv);
        Assert.Null(e.LastExpTest);
        Assert.Null(e.Economy.GoldPerHour(TimeSpan.FromHours(1)));
        Assert.NotNull(e.State.BossList); // ตารางบอสเป็นของเซิร์ฟเวอร์ ใช้ร่วมกัน
        Assert.Equal(B, new StateStore(StatePath).Load()!.Character);
        e.State.LastShopResult = "ขายของตัวสอง";

        Play(A, 62);
        await e.TickAsync(CancellationToken.None);
        Assert.Equal(sid, e.State.SessionId);
        Assert.Equal("ขายของตัวแรก", e.State.LastShopResult);
        Assert.True(e.State.RejectedMaps.ContainsKey("แมปของตัวแรก"));
        Assert.Equal(62, e.LastExpTest!.Level);

        Play(B, 14);
        await e.TickAsync(CancellationToken.None);
        Assert.Equal("ขายของตัวสอง", e.State.LastShopResult);
        Assert.Null(e.LastExpTest);
        log.Dispose();
    }

    [Fact]
    public async Task SwitchWhileStopped_IsNoticedOnNextStart()
    {
        var (e, log) = NewEngine();
        await Run(e, 5);
        e.State.LastShopResult = "ขายของตัวแรก";
        e.Shutdown("กดหยุด"); log.Dispose();

        Play(B, 14);
        var (e2, log2) = NewEngine();
        await Run(e2, 1);
        Assert.Equal(B, e2.State.Character);
        Assert.Null(e2.State.LastShopResult);
        log2.Dispose();
    }

    [Fact]
    public async Task NameMissing_KeepsCurrentCharacter()
    {
        var (e, log) = NewEngine();
        await Run(e, 1);
        _w.HideName = true;
        await Run(e, 1);
        Assert.Equal(A, e.State.Character);
        log.Dispose();
    }

    /// <summary>state.json จากเวอร์ชันก่อนไม่มีชื่อตัว และอาจมีผลวัดของหลายตัวปนกัน</summary>
    [Theory]
    [InlineData(14, true)]
    [InlineData(62, false)]
    public async Task OldFileWithoutName_KeptOnlyWhenLevelFits(int level, bool kept)
    {
        var old = new RunState { MapBookLv = 14, LastShopResult = "ของเก่า" };
        old.MapStats["แมปเลเวลสูง"] = new MapStat { Level = 62, Minutes = 30 };
        old.MapStats["แมปเลเวลต่ำ"] = new MapStat { Level = 13, Minutes = 30 };
        new StateStore(StatePath).SaveIfChanged(old);
        Play(A, level);
        var (e, log) = NewEngine();
        await e.TickAsync(CancellationToken.None);
        Assert.Equal(A, e.State.Character);
        Assert.Equal(kept ? "ของเก่า" : null, e.State.LastShopResult);
        Assert.Equal(kept, e.State.MapStats.ContainsKey("แมปเลเวลต่ำ"));
        Assert.False(e.State.MapStats.ContainsKey("แมปเลเวลสูง"));
        log.Dispose();
    }

    [Fact]
    public async Task NewNight_ThenOtherCharacter_DoesNotMixFiles()
    {
        var (e, log) = NewEngine();
        await Run(e, 2);
        ExpTestStore.Save(ExpTestStore.PathNextTo(StatePath), new ExpTestReport { Level = 62 });
        e.Shutdown("กดหยุด"); log.Dispose();
        new StateStore(StatePath).NewNight(_clock.UtcNow);

        Play(B, 14);
        var (e2, log2) = NewEngine();
        await e2.TickAsync(CancellationToken.None);
        Assert.Null(e2.LastExpTest);
        Play(A, 62);
        await e2.TickAsync(CancellationToken.None);
        Assert.Equal(62, e2.LastExpTest!.Level);
        log2.Dispose();
    }

    [Fact]
    public void SellList_ShowsAndSellsOnlyCurrentCharacter()
    {
        var path = Path.Combine(_dir, "sell.json");
        var l = new SellList(path) { Owner = A };
        l.Add([new SellPick(1, "a", "ดาบ", A, 10)]);
        l.Order(SellWhen.Now);
        l.Owner = B;
        Assert.Empty(l.Picks);
        Assert.Empty(l.Ordered);
        Assert.Equal(SellWhen.NotYet, l.When);
        l.Add([new SellPick(2, "b", "โล่", B, 20)]);
        l.Order(SellWhen.NextTrip);
        Assert.Equal(2, Assert.Single(l.Ordered).U);
        l.Clear();
        l.Owner = A;
        Assert.Equal(1, Assert.Single(l.Picks).U);      // ลิสต์ของตัวแรกยังอยู่
        Assert.Equal(SellWhen.NotYet, l.When);          // แต่ไม่พาไปขายเองทันทีที่สลับกลับมา
        Assert.Equal(1, Assert.Single(new SellList(path).Picks).U);
    }

    /// <summary>ช่องในหน่วยความจำของ Engine ที่ใช้ร่วมกันทุกตัวได้ · นอกนั้นต้องถูกล้างใน ForgetCharacter</summary>
    static readonly string[] Shared =
    [
        "_game", "_clock", "_s", "_store", "_log", "<State>k__BackingField", "<ObserveOnly>k__BackingField", "<SellList>k__BackingField", "<MarketQueue>k__BackingField", "StoreChecked", "MailRead", "DailyRead", "BuildRead",
        "_storeCheck", "_testRequest", "_testRequestMoney", "_testOther", "_obsMapId", "_obsLevel", "<MapsAppliedAt>k__BackingField",
        "_pageBadSince", "_pageFixAt", "_pageFixes", "_browserRestartAt", "_deafAt", "_deafFixAt", "_deafFixes", "_reloadAfterReopen", // หน้าเกม ไม่ใช่ของตัวละคร
        "_wikiTriedAt", "_wikiLoaded", "_wikiRefresh", "_monLoaded", "_monRefresh", "_monTriedAt", "<MonBook>k__BackingField",
        "<BossReadError>k__BackingField", "_bossRefresh", "_bossTriedAt", "_bossSightings", "_bossNews",
        "_bookRefresh", "_seasonRefresh", // ตั้งใจสั่งอ่านใหม่ทันทีหลังเปลี่ยนตัว
        "_dpsLock", "_pauseCut", "_pauseLock", // ปุ่มพักของแอป ไม่ใช่ของตัวละคร
        "_enterWant", // ตัวที่แอปเพิ่งกดเข้าเล่น ต้องอยู่ข้ามการเปลี่ยนตัวไปจดช่องให้ตัวใหม่
        "<PartySync>k__BackingField", "<PartyCloud>k__BackingField", // ไฟล์เชื่อม 2 จอที่ใช้ร่วมกันระหว่างตัวละคร
    ];

    /// <summary>เพิ่มตัวแปรใหม่ใน Engine แล้วลืมล้างตอนเปลี่ยนตัว = เทสนี้ไม่ผ่าน</summary>
    [Fact]
    public void EveryEngineField_IsClearedOnSwitch_OrListedAsShared()
    {
        var (e, log) = NewEngine();
        var (fresh, log2) = NewEngine();
        var fields = typeof(Engine).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Where(f => !Shared.Contains(f.Name)).ToList();
        Assert.True(fields.Count > 30);
        foreach (var f in fields.Where(f => !f.IsInitOnly)) f.SetValue(e, Dirty(f.FieldType, f.GetValue(fresh)));
        foreach (var f in fields.Where(f => f.IsInitOnly))
        {
            var t = f.FieldType.GetGenericArguments();
            var c = f.GetValue(e)!;
            c.GetType().GetMethod("Add", t)!.Invoke(c, [.. t.Select(x => Dirty(x, null))]);
        }
        typeof(Engine).GetMethod("ForgetCharacter", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, null);
        var left = fields.Where(f => !Same(f.GetValue(e), f.GetValue(fresh))).Select(f => f.Name).ToList();
        Assert.True(left.Count == 0, "ยังเป็นของตัวเดิม: " + string.Join(", ", left));
        log.Dispose(); log2.Dispose();
    }

    static object Dirty(Type t, object? normal)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(bool)) return !(normal as bool? ?? false);
        if (t == typeof(int)) return 77;
        if (t == typeof(string)) return "ของตัวเดิม";
        if (t == typeof(DateTimeOffset)) return DateTimeOffset.UnixEpoch.AddDays(1);
        if (t.IsEnum) return Enum.GetValues(t).GetValue(0)!;
        if (t.IsInterface) return Array.CreateInstance(t.GetGenericArguments()[0], 1);
        return t.IsValueType ? Activator.CreateInstance(t)! : RuntimeHelpers.GetUninitializedObject(t);
    }

    static bool Same(object? a, object? b) => a switch
    {
        Economy => a is Economy x && x.GoldPerHour(TimeSpan.FromHours(1)) == null && typeof(Economy).GetField("_s", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(x) is System.Collections.ICollection { Count: 0 },
        string => Equals(a, b),
        System.Collections.IEnumerable n => !n.Cast<object>().Any(),
        _ => Equals(a, b),
    };
}
