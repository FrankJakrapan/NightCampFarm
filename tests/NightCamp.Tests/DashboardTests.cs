using System.Text.Json.Nodes;
using NightCamp.Core;
using Xunit;

namespace NightCamp.Tests;

public sealed class DashboardTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
    static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    static JsonObject E(double min, string type, params (string, JsonNode?)[] more)
    {
        var o = new JsonObject { ["t"] = T0.AddMinutes(min).ToString("O"), ["sid"] = "s", ["type"] = type };
        foreach (var (k, v) in more) o[k] = v;
        return o;
    }
    static JsonObject P(double min, int lv, double exp, long gold) => E(min, "progress", ("lv", lv), ("exp", exp), ("gold", gold));

    [Fact]
    public void Hours_SplitAcrossTheHour_CountLevelUps_AndIgnoreVaultMoves()
    {
        var run = DashboardRun.Build([
            P(30, 75, 98, 1000), P(60, 75, 99, 2000),
            // คาบเกี่ยว 10:59–11:30 ไม่มี · 11:00 → 12:30 แบ่ง 2:1 และข้ามเลเวล
            E(70, "vault_coin", ("op", "in"), ("coins", 1500), ("key", "a")), E(71, "vault_coin", ("op", "in"), ("coins", 1500), ("key", "a")),
            P(150, 76, 2, 3500),
        ], "s", Utc);
        Assert.Equal([10, 11, 12], run.Hours.Select(h => h.Start.Hour));
        Assert.Equal([1, 2, 1], run.Hours.Select(h => h.Exp));
        Assert.Equal([1000, 2000, 1000], run.Hours.Select(h => h.Gold)); // ฝากคลัง 1500 ไม่ใช่รายจ่าย
    }

    [Fact]
    public void Hours_GoldZeroWhileLoading_IsNotALoss_AndResetCutsTheOldPart()
    {
        var ev = new[] { P(0, 75, 0, 5000), P(20, 75, 2, 0), P(40, 75, 4, 6000) };
        Assert.Equal(1000, DashboardRun.Build(ev, "s", Utc).Hours.Single().Gold);
        var cut = DashboardRun.Build(ev, "s", Utc, T0.AddMinutes(30)).Hours.Single();
        Assert.Equal(1, cut.Exp);
    }

    [Fact]
    public void Events_NewestFirst_OnlyNews()
    {
        var ev = DashboardRun.Build([
            E(0, "farm_confirmed", ("map", "ก")), E(5, "dead", ("by", "หมาป่า"), ("map", "ก")), E(6, "farm_confirmed", ("map", "ก")),
            E(10, "shop_trip", ("sold", 2914)), P(11, 75, 1, 1), P(12, 76, 1, 1), E(20, "boss_kill", ("name", "มังกร"), ("n", 1)), E(21, "action"),
        ], "s", Utc).Events;
        Assert.Equal(["ฆ่าบอส มังกร", "อัปเป็น Lv 76", "กลับร้าน ขายได้ 2,914", "ตายเพราะ หมาป่า ที่ ก"], ev.Select(e => e.Text));
        Assert.True(ev[^1].Bad);
    }

    static Observation O(int red = 200, int blue = 200, int weight = 1000, long kills = 0, int job = 45, double jobPct = 0, double exp = 0) => new()
    {
        Screen = GameScreen.InGame, Level = 75, ExpPercent = exp, Gold = 1000, RedPotions = red, BluePotions = blue, Weight = weight, WeightMax = 5000,
        MinDurability = 98, Kills = kills, JobLevel = job, JobPercent = jobPct,
    };

    /// <summary>1 ชม.: ยาแดง -120 ยาฟ้า -60 น้ำหนัก +1000 (ขายของกลางทาง 1 ครั้ง) ฆ่า 3,000 EXP +6% Job ข้ามเลเวล +20%</summary>
    static (Economy, Observation) Hour()
    {
        var eco = new Economy();
        Observation o = O();
        for (int i = 0; i <= 60; i++)
            eco.Add(T0.AddMinutes(i), o = O(320 - i * 2, 260 - i, 3000 + i * 1000 / 60 - (i > 30 ? 2500 : 0), 100_000 + i * 50, i < 30 ? 45 : 46, i < 30 ? 90 + i / 3.0 : (i - 30) / 3.0, i * 0.1));
        return (eco, o);
    }

    [Fact]
    public void Rates_KillsJobAndWeight()
    {
        var (eco, _) = Hour();
        var h = TimeSpan.FromHours(1);
        Assert.Equal(3000, eco.KillsPerHour(h)!.Value, 0);
        Assert.Equal(20, eco.JobPerHour(h)!.Value, 1);
        Assert.InRange(eco.WeightPerHour(h)!.Value, 960, 1001); // ตอนขายของน้ำหนักลดฮวบ ไม่นับเป็นติดลบ
        Assert.Null(new Economy().KillsPerHour(h));
    }

    [Fact]
    public void Watch_TellsHowLongPotionsLast_AndWarns()
    {
        var (eco, o) = Hour(); // ยาแดง 200 ยาฟ้า 200
        var s = new AppSettings { MinRedPotions = 80, MinBluePotions = 150, RepairBelowPercent = 50, ShopWeightPercent = 80 };
        var rows = Dashboard.Watch(o, s, eco);
        Assert.Equal(new DashRow("ยาแดง 200 ขวด", "พออีก ~1 ชม.", DashLevel.Good), rows[0]);
        Assert.Equal(new DashRow("ยาฟ้า 200 ขวด", "พออีก ~50 นาที", DashLevel.Soon), rows[1]);
        Assert.Equal(new DashRow("ความทน 98%", "ยังไม่ต้องซ่อม", DashLevel.Good), rows[2]);
        Assert.Equal(DashLevel.Good, rows[3].Level);
        Assert.Equal("ยาฟ้าใกล้หมด", Dashboard.NextShop(o, s, eco)!.Value.Why);
        Assert.Equal(94.0 / 6, Dashboard.HoursToLevel(o, eco)!.Value, 1);

        Assert.Equal(DashLevel.Bad, Dashboard.Watch(O(red: 10), s, eco)[0].Level);
        Assert.Equal("รอข้อมูล", Dashboard.Watch(O(), s, new())[0].Value);
        Assert.All(Dashboard.Watch(null, s, null), r => Assert.Equal("–", r.Value));
    }

    static BossInfo B(string key, double? startMin, double? nextMin = null, IReadOnlyDictionary<string, double>? hits = null) =>
        new(key, key, key, 80, "m", "แมป", false, startMin is { } a ? T0.AddMinutes(a) : null, startMin is { } b ? T0.AddMinutes(b + 30) : null,
            nextMin is { } n ? T0.AddMinutes(n) : null) { Hits = hits };

    [Fact]
    public void NextBoss_OnlyPicked_SkipsKilledRound_AndTheOneBeingFought()
    {
        var s = new AppSettings { BossHuntOn = true, BossPicks = [new() { Key = "a" }, new() { Key = "b" }] };
        BossInfo[] list = [B("a", -5, 120), B("b", 20), B("c", 1)];
        Assert.Equal("a", Dashboard.NextBoss(list, s, null, T0)!.Value.Boss.Key);
        Assert.Equal("b", Dashboard.NextBoss(list, s, null, T0, current: "a")!.Value.Boss.Key);
        var skip = new Dictionary<string, DateTimeOffset> { ["a"] = T0.AddMinutes(25) };
        Assert.Equal("b", Dashboard.NextBoss(list, s, skip, T0)!.Value.Boss.Key);
        Assert.Equal(T0.AddMinutes(120), Dashboard.NextBoss([list[0]], s, skip, T0)!.Value.At);

        var rows = Dashboard.Queue(null, s, null, list, null, "a", T0, Utc);
        Assert.Equal(new DashRow("บอสb", "10:20 · อีก 20 นาที"), rows[0]);
        Assert.Equal("ปิดล่าบอสอยู่", Dashboard.Queue(null, new AppSettings { BossHuntOn = false }, null, list, null, null, T0, Utc)[0].Value);
    }

    [Fact]
    public void SetInUse_TellsElementAndPower()
    {
        WeaponSet[] sets = [new(1, "ดาบ", "ไฟ", false, []), new(2, "หอก", "น้ำ", true, [])];
        var boss = B("a", 0, hits: new Dictionary<string, double> { ["น้ำ"] = 1.3, ["ไฟ"] = 0.7 });
        Assert.Equal(new DashRow("ใช้เซ็ต 2 · ธาตุน้ำ", "ตีแรงขึ้น 1.3 เท่า", DashLevel.Good), Dashboard.SetInUse(sets, boss));
        Assert.Equal(DashLevel.Bad, Dashboard.SetInUse([sets[0] with { On = true }], boss)!.Level);
        Assert.Null(Dashboard.SetInUse(null, boss));
    }
}
