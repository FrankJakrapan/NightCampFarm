using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>เช็คอิน/งานรายวัน แผนอัปสเตตัส สกิล รูน และมูลค่ารูน</summary>
public sealed class DailyBuildTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("nc-daily").FullName;
    readonly ManualClock _clock = new(DateTimeOffset.Parse("2026-12-30T08:00:00Z"));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0 };

    public DailyBuildTests() => _w = new FakeWorld(_clock) { Screen = GameScreen.InGame, AutoOn = true, Map = TestMaps.Main.Name };

    public void Dispose() => Directory.Delete(_dir, true);

    async Task Run(int minutes)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "test");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log);
        for (int i = 0; i < minutes * 6; i++) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(10)); }
    }

    static DailyRow Row(string tab, string key, string state = "claim", string sub = "") => new(tab, tab, key, key, sub, 1, 1, "", state);

    [Fact]
    public void Daily_ItemQuestsOnlyWhenAllowed()
    {
        var box = new DailySnapshot(_clock.UtcNow, "h", [Row("checkin", "ck-today"), Row("daily", "dq-1"), Row("daily", "dq-2", sub: "กระดานรายวัน · ส่งจากกระเป๋าหรือคลังแคมป์"),
            Row("daily", "wo-0"), Row("daily", "dq-3", "go"), Row("festival", "f1")]);
        Assert.Equal(["ck-today", "dq-1"], box.Wanted(new(true, true)).Select(r => r.Key));
        Assert.Equal(["ck-today"], box.Wanted(new(true)).Select(r => r.Key));
        Assert.Equal(["ck-today", "dq-1", "dq-2", "wo-0"], box.Wanted(new(true, true, true)).Select(r => r.Key));
        Assert.Equal(["f1"], box.Wanted(new(Keys: ["f1", "dq-3"])).Select(r => r.Key));
        Assert.Empty(box.Wanted(new()));
    }

    [Fact]
    public async Task Daily_OffByDefault_AndChecksEveryTenMinutes()
    {
        await Run(12);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is DailyCmd or BuildCmd);
        _s.DailyCheckIn = true;
        await Run(25);
        Assert.InRange(_w.Commands.Count(c => c.cmd is DailyCmd { CheckIn: true, Quests: false }), 2, 3);
    }

    static BuildSnapshot Snap(int str = 10, int intel = 40, double? cap = 52, int statLeft = 50, int skillLeft = 3, int fire = 2, int ball = 0, string? rune = null) => new(DateTimeOffset.UnixEpoch, "h", "นักเวท", 40, 20, cap, statLeft, skillLeft,
        [new("str", "แรง", str, str + 2, 2), new("int", "ปัญญา", intel, intel + 5, 5)],
        [new("fire", "ไฟ", "นักเวท", fire, 10, [], false, [new(5, rune), new(10, null)], ["heavy"]), new("ball", "ลูกไฟ", "นักเวท", ball, 5, [new("fire", 3)], false, [], [])],
        [new("heavy", "รูนหนัก")], [new(1, "heavy", 1, "รูนหนัก I", "", "", false), new(2, "heavy", 3, "รูนหนัก III", "", "", true)]);

    [Fact]
    public void Stats_FollowOrder_StopAtCap_AndWaitForPoints()
    {
        var p = new BuildPlan { StatOrder = ["int", "str"] };
        Assert.Equal("int", p.NextStat(Snap(intel: 46))!.Id);     // 51 + 1 = 52 พอดีเพดาน
        Assert.Equal("str", p.NextStat(Snap(intel: 47))!.Id);     // 52 แล้ว เกินเพดานถ้าอัปอีก
        Assert.Null(p.NextStat(Snap(statLeft: 4)));               // แต้มไม่พอ INT = รอ ไม่เอาไปลง STR
        Assert.Null(p.NextStat(Snap(cap: null)));                 // ไม่รู้เพดาน = ไม่อัป
        Assert.Null(p.NextStat(Snap(str: 99, intel: 99, cap: 200)));
    }

    [Fact]
    public void Skills_AddNeededFirst_AndStopAtTarget()
    {
        var p = new BuildPlan();
        p.AddSkill(Snap(), "ball", 4);
        Assert.Equal([("fire", 3), ("ball", 4)], p.SkillQueue.Select(g => (g.Id, g.Level)));
        Assert.Equal("fire", p.NextSkill(Snap())!.Id);
        Assert.Equal("ball", p.NextSkill(Snap(fire: 3))!.Id);
        Assert.Null(p.NextSkill(Snap(fire: 3, ball: 4)));
        Assert.Null(p.NextSkill(Snap(skillLeft: 0)));
        p.AddSkill(Snap(), "ball", 99);
        Assert.Equal(5, p.SkillQueue.Single(g => g.Id == "ball").Level);
    }

    [Fact]
    public void Runes_OnlyOpenEmptySlots_BestTierFirst()
    {
        var p = new BuildPlan { Runes = [new() { Skill = "fire", Slot = 0, Kind = "heavy" }] };
        Assert.Null(p.NextRune(Snap(fire: 4)));
        Assert.Equal(2, p.NextRune(Snap(fire: 5))!.Value.Piece.Id);
        Assert.Null(p.NextRune(Snap(fire: 5, rune: "รูนหนัก I")));
    }

    [Fact]
    public async Task Build_RunsWhenLevelRises_NotEveryTick()
    {
        _s.BuildPlans[FakeWorld.Characters[_w.Selected]] = new() { StatAuto = true, StatOrder = ["int"] };
        _w.Level = 40;
        await Run(5);
        Assert.Single(_w.Commands, c => c.cmd is BuildCmd { Stats: true, Skills: false });
        _w.Level = 41;
        await Run(2);
        Assert.Equal(2, _w.Commands.Count(c => c.cmd is BuildCmd));
    }

    [Fact]
    public void Runes_WorthSkipsBound_AndFallsBackToAsk()
    {
        var s = new RuneSnapshot(_clock.UtcNow, "h", 200, [new("bl_runebox", "กล่องรูน", 3, 2)], Snap().Runes,
            new Dictionary<string, MarketPrice> { ["rune:bl_rune_heavy_1"] = new(100, 1, 1, 1, 5), ["rune:bl_rune_heavy_3"] = new(900, 1, 1, 1, 5) },
            new Dictionary<string, MarketAsk> { ["mat:bl_runebox"] = new(40, 1, 1) });
        Assert.Equal(300, s.Worth);
        Assert.Equal([3, 1], s.Groups.Select(g => g.Tier));
        Assert.Equal(1, s.Groups[0].Bound);
    }

    [Fact]
    public void RuneHelp_PlainWords_ThenGameWords_AndWornIconsAreNotPriced()
    {
        RunePiece P(string kind, string words, string text) => new(0, kind, 2, kind, words, "", false, text);
        Assert.Contains("แรงขึ้น", RuneHelp.About(P("heavy", "ดาเมจ +33%", "ดาเมจ +30%")));
        Assert.Equal("ได้ผล: ดาเมจ +33%", RuneHelp.Effect(P("heavy", "ดาเมจ +33%", "ดาเมจ +30%")));
        Assert.Equal("คำของเกม", RuneHelp.About(P("newkind", "+5%", "คำของเกม")));
        Assert.Equal("", RuneHelp.About(P("newkind", "คำของเกม", "คำของเกม"))); // ไม่พูดซ้ำบรรทัดบน
        var s = new RuneSnapshot(_clock.UtcNow, "h", 200, [], [], Worn: [new("fire", "ไฟ", 0, P("heavy", "", ""))]);
        Assert.Empty(s.Keys);
        Assert.Equal(["rune:bl_rune_heavy_2", "skill:fire"], s.IconKeys);
    }

    [Fact]
    public void Swaps_OnlyFilledSlotsWithAnotherRuneOrHigherTier()
    {
        RunePiece P(long id, string kind, int tier) => new(id, kind, tier, $"{kind} {tier}", "", "", false);
        BuildSnapshot S(params RuneSlot[] slots) => Snap() with { Skills = [new("s", "ไฟ", "ก", 10, 10, [], false, slots, ["heavy", "swift"])], Runes = [P(1, "heavy", 2), P(2, "swift", 1)] };
        var p = new BuildPlan { Runes = [new() { Skill = "s", Slot = 0, Kind = "heavy" }, new() { Skill = "s", Slot = 1, Kind = "swift" }] };
        var two = p.Swaps(S(new(5, "ว่องไว III", "swift", 3, 8000), new(10, "หนัก I", "heavy", 1, 500)));
        Assert.Equal([(0, 1L, 8000d), (1, 2L, 500d)], two.Select(x => (x.Slot, x.Piece.Id, x.Cost)));
        Assert.Single(p.Swaps(S(new(5, "หนัก I", "heavy", 1, 500), new(10, null))));                 // ขั้นสูงกว่าในถุง
        Assert.Empty(p.Swaps(S(new(5, "หนัก II", "heavy", 2, 2000), new(10, "ว่องไว I", "swift", 1, 500))));
        Assert.Empty(p.Swaps(S(new(11, "ว่องไว III", "swift", 3, 0), new(10, null))));                // ช่องล็อกอยู่
    }

    [Fact]
    public void Skills_GroupedByClass_GeneralLast_WithIconKeys()
    {
        BuildSkill K(string id, string cls, params RuneSlot[] s) => new(id, id, cls, 0, 5, [], false, s, []);
        var b = Snap() with { Skills = [K("rest", "ทั่วไป"), K("fire", "นักเวท", new RuneSlot(3, "หนัก II", "heavy", 2)), K("storm", "จอมเวท")], Kinds = [new("swift", "ว่องไว")] };
        Assert.Equal(["นักเวท", "จอมเวท", "ทั่วไป"], b.Classes.Select(g => g.Key));
        Assert.Equal(["skill:rest", "skill:fire", "skill:storm", "rune:bl_rune_heavy_2", "rune:bl_rune_swift_1"], b.IconKeys);
    }
}
