using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ล่าบอสปาร์ตี้: หัวตี้หาบอสก่อน เจอแล้วค่อยเรียกลูกตี้</summary>
public sealed class PartyBossTests : IDisposable
{
    const string BossMap = "ลานบอส", Lead = "Rush Bullet";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-pb-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new(2026, 12, 24, 15, 0, 0, TimeSpan.FromHours(7)));
    readonly PartySyncStore _sync;
    readonly FakeWorld _w1, _w2;
    readonly AppSettings _s1, _s2;
    readonly Engine _e1, _e2;

    public PartyBossTests()
    {
        Directory.CreateDirectory(_dir);
        _sync = new(Path.Combine(_dir, "party-sync.json"));
        var start = _clock.UtcNow + TimeSpan.FromMinutes(3);
        BossInfo B(string id, string map) => new(id + ":k", id, "บอส " + id, 80, map, map, false, start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2));
        FakeWorld W(int slot)
        {
            var w = new FakeWorld(_clock) { Selected = slot, Level = 95, Channel = 35, InParty = true, Map = FakeWorld.Camp, AutoOn = false, BossVisible = false };
            w.MapLevels[BossMap] = (70, 80);
            w.MapLevels["ลานอื่น"] = (70, 80);
            w.Bosses.Add(B("king", BossMap));
            w.Bosses.Add(B("other", "ลานอื่น"));
            return w;
        }
        AppSettings S(string name, PartySyncMode mode) => new()
        {
            CharacterName = name, MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main }, AutoPickMap = false,
            LevelRangeOn = false, PartySync = mode, PartyBossHunt = true, PartyLeaderName = mode == PartySyncMode.Follower ? Lead : "",
        };
        _w1 = W(2); _w2 = W(0);
        _s1 = S(Lead, PartySyncMode.Leader); _s1.BossHuntOn = true;
        _s1.BossPicks.Add(new() { Key = "king:k", Name = "บอส king", Lv = 80, MapName = BossMap });
        _s2 = S("JuuJuu", PartySyncMode.Follower);
        // รายการของลูกตี้คนละตัวกับหัวตี้: ต้องไม่ไปตามรายการตัวเอง
        _s2.BossHuntOn = true;
        _s2.BossPicks.Add(new() { Key = "other:k", Name = "บอส other", Lv = 80, MapName = "ลานอื่น" });
        _e1 = E(_w1, _s1, "1"); _e2 = E(_w2, _s2, "2");
    }

    Engine E(FakeWorld w, AppSettings s, string id) =>
        new(w, _clock, s, new StateStore(Path.Combine(_dir, $"s{id}.json")), new EventLog(Path.Combine(_dir, "l" + id), _clock, s.Log, id)) { PartySync = _sync };

    async Task<bool> Until(Func<bool> done, int ticks)
    {
        for (int i = 0; i < ticks && !done(); i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(5));
            await _e1.TickAsync(default);
            await _e2.TickAsync(default);
        }
        return done();
    }

    /// <summary>ทั้งคู่ฟาร์มอยู่ แล้วหัวตี้ไปถึงแมปบอส</summary>
    async Task LeaderAtBoss()
    {
        Assert.True(await Until(() => _w1.Map == FakeWorld.Main && _w2.Map == FakeWorld.Main, 30));
        Assert.True(await Until(() => _w1.Map == BossMap, 60));
    }

    [Fact]
    public async Task Follower_FarmsUntilLeaderSeesBoss_ThenJoins_AndGoesBackAfter()
    {
        await LeaderAtBoss();
        await Until(() => false, 1);
        Assert.Equal(FakeWorld.Main, _w2.Map);
        Assert.Null(_e2.CurrentBoss);

        _w1.BossVisible = _w2.BossVisible = true;
        Assert.True(await Until(() => _w2.Map == BossMap, 12));
        Assert.Equal("king", _e2.CurrentBoss?.BossId);
        Assert.True(await Until(() => _w2.BossHunts > 0, 6));

        _w1.BossKilled = _w2.BossKilled = true;
        Assert.True(await Until(() => _w1.Map == FakeWorld.Main && _w2.Map == FakeWorld.Main, 60));
        Assert.Null(_e2.CurrentBoss);
    }

    [Fact]
    public async Task BossNotFound_FollowerNeverWarps()
    {
        await LeaderAtBoss();
        var visited = new HashSet<string?>();
        await Until(() => { visited.Add(_w2.Map); return false; }, 90);
        Assert.Equal(FakeWorld.Main, _w1.Map);
        Assert.Equal([FakeWorld.Main], visited);
    }

    [Fact]
    public async Task AreaBoss_FollowerGoesToTheMapWhereItWasFound()
    {
        const string second = "ย่านสอง";
        foreach (var w in new[] { _w1, _w2 })
        {
            w.MapLevels[second] = (70, 80);
            w.Bosses[0] = w.Bosses[0] with { Area = [new(BossMap, BossMap, 1), new(second, second, 1)] };
            w.BossOnMap = second;
            w.BossVisible = true;
        }
        var visited = new HashSet<string?>();
        Assert.True(await Until(() => { visited.Add(_w2.Map); return _w2.Map == second; }, 120));
        Assert.DoesNotContain(BossMap, visited);
    }

    [Fact]
    public async Task OnlyOneScreenOn_FollowsLikeBefore()
    {
        _s1.PartyBossHunt = false;
        await LeaderAtBoss();
        Assert.True(await Until(() => _w2.Map == BossMap, 12));
    }

    [Fact]
    public async Task WrongChannelAtBoss_FollowerMovesToLeadersChannel()
    {
        await LeaderAtBoss();
        _w1.BossVisible = _w2.BossVisible = true;
        Assert.True(await Until(() => _w2.Map == BossMap, 12));
        _w2.Channel = 7;
        Assert.True(await Until(() => _w2.Channel == 35, 12));
        Assert.Equal(BossMap, _w2.Map);
    }

    [Fact]
    public async Task FollowerGivesUpOnBoss_GoesBackToFarm_WhileLeaderKeepsFighting()
    {
        await LeaderAtBoss();
        _w1.BossVisible = _w2.BossVisible = true;
        Assert.True(await Until(() => _w2.Map == BossMap, 12));
        _e2.State.BossSkip["king:k"] = _clock.UtcNow + TimeSpan.FromMinutes(20);
        Assert.True(await Until(() => _w2.Map == FakeWorld.Main, 12));
        await Until(() => false, 12);
        Assert.Equal(BossMap, _w1.Map);
        Assert.Equal(FakeWorld.Main, _w2.Map);
    }

    [Fact]
    public void OffByDefault() => Assert.False(new AppSettings().PartyBossHunt);

    public void Dispose()
    {
        _e1.Shutdown("จบเทส"); _e2.Shutdown("จบเทส");
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
