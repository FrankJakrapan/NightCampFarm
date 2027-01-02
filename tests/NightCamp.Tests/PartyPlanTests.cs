using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ช่องเสียบส่วนเสริมของปาร์ตี้: ลูกตี้ทำตามแผนที่ได้มา ไม่ว่าส่วนเสริมจะคิดแผนยังไง</summary>
public sealed class PartyPlanTests : IDisposable
{
    const string BossMap = "ลานบอส";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-pp-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new(2026, 12, 24, 15, 0, 0, TimeSpan.FromHours(7)));
    readonly FakeWorld _w;
    readonly AppSettings _s;
    readonly Engine _e;
    readonly Fake _party = new();
    readonly BossInfo _boss;

    sealed class Fake : IPartyExtra
    {
        public bool Remote { get; set; }
        public PartyLeaderState? Leader; public FollowPlan? Next; public LeaderView? Seen; public bool WasStopped;
        public (string Text, bool Hold) Waiting { get; set; } = ("รอ", true);
        public PartyLeaderState? GetLeader(DateTimeOffset now) => Leader is { } l ? l with { UpdatedUtc = now } : null;
        public PartyLeaderState Publish(PartyLeaderState state, LeaderView view) { Seen = view; return state with { Extra = "x" }; }
        public FollowPlan? Plan(PartyLeaderState leader, DateTimeOffset now) => Next;
        public void Stopped(DateTimeOffset now) => WasStopped = true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public PartyPlanTests()
    {
        Directory.CreateDirectory(_dir);
        var start = _clock.UtcNow;
        _boss = new("king:k", "king", "บอส king", 80, BossMap, BossMap, false, start, start + TimeSpan.FromMinutes(30), start + TimeSpan.FromHours(2));
        _w = new(_clock) { Selected = 0, Level = 95, Channel = 35, InParty = true, Map = FakeWorld.Camp, AutoOn = false };
        _w.MapLevels[BossMap] = (70, 80);
        _w.Bosses.Add(_boss);
        _s = new() { CharacterName = "JuuJuu", MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main }, AutoPickMap = false, LevelRangeOn = false, PartySync = PartySyncMode.Follower };
        _e = new(_w, _clock, _s, new StateStore(Path.Combine(_dir, "s.json")), new EventLog(Path.Combine(_dir, "l"), _clock, _s.Log, "l")) { PartySync = new(Path.Combine(_dir, "p.json")), Party = _party };
    }

    static MapRef Map(string name) => new() { Region = "เหมือง", Name = name };
    PartyLeaderState Lead() => new("Rush Bullet", "35", Map(BossMap), BossMap, null, true, false, true, true, _clock.UtcNow);

    async Task<bool> Until(Func<bool> done, int ticks)
    {
        for (int i = 0; i < ticks && !done(); i++) { _clock.Advance(TimeSpan.FromSeconds(5)); await _e.TickAsync(default); }
        return done();
    }

    [Fact]
    public async Task Follower_WaitsFarmsJoinsBossAndReturns()
    {
        _party.Remote = true; _w.Map = FakeWorld.Backup1;
        await Until(() => false, 3);
        Assert.Equal(FakeWorld.Backup1, _w.Map); // ยังไม่ได้คำตอบแรก: อยู่เฉย ๆ

        _party.Leader = Lead(); _party.Next = new(Map(FakeWorld.Main), "รอ");
        Assert.True(await Until(() => _w.Map == FakeWorld.Main, 30));
        Assert.True(_e.State.FollowsPlan); Assert.Null(_e.CurrentBoss);

        _w.BossVisible = true;
        _party.Next = _party.Next with { Boss = _boss, BossMap = Map(BossMap) };
        Assert.True(await Until(() => _w.Map == BossMap, 30));
        Assert.Equal("king", _e.CurrentBoss?.BossId);

        _party.Next = new(Map(FakeWorld.Main), "รอ");
        Assert.True(await Until(() => _w.Map == FakeWorld.Main, 30));
        Assert.Null(_e.CurrentBoss);
    }

    [Fact]
    public async Task NoPlan_FollowsLeaderLikeBefore()
    {
        _party.Remote = true; _party.Leader = Lead();
        Assert.True(await Until(() => _w.Map == BossMap, 30));
        Assert.False(_e.State.FollowsPlan);
    }

    [Fact]
    public async Task Leader_PublishesWhatTheAddOnReturns_AndTellsItToStop()
    {
        _s.PartySync = PartySyncMode.Leader;
        Assert.True(await Until(() => _w.Map == FakeWorld.Main, 30));
        Assert.Equal(FakeWorld.Main, _party.Seen!.FarmMap.Name);
        Assert.Equal("x", _e.PartySync!.GetLeader(null, "อีกคน", _clock.UtcNow)?.Extra);
        _e.StopPartySync();
        Assert.True(_party.WasStopped);
    }

    [Fact]
    public void AppWorksWithoutAddOn() => Assert.True(new AppSettings().Extras.Count == 0 && Extras.IsSetting("s.x") && !Extras.IsSetting("key"));

    public void Dispose()
    {
        _e.Shutdown("จบเทส");
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
