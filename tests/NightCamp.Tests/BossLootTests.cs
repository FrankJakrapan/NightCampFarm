using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ล้มบอสแล้วเก็บของที่ดรอปก่อนไปต่อ</summary>
public sealed class BossLootTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("nc-loot").FullName;
    readonly ManualClock _clock = new(DateTimeOffset.Parse("2026-12-30T08:00:00Z"));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0 };

    public BossLootTests()
    {
        _w = new FakeWorld(_clock) { Screen = GameScreen.InGame, AutoOn = true };
        _s.AutoPickMap = false; _s.BossHuntOn = true;
        _s.BossPicks.Add(new BossPick { Key = "bossmap:king", Name = "ราชาทดสอบ", Lv = 80, MapName = "ลานบอส" });
        _w.MapLevels["ลานบอส"] = (70, 80);
        var at = _clock.UtcNow;
        _w.Bosses.Add(new BossInfo("bossmap:king", "king", "ราชาทดสอบ", 80, "ลานบอส", "ลานบอส", false, at.AddSeconds(-1), at.AddMinutes(40), at.AddHours(2)));
        _w.Map = TestMaps.Main.Name;
    }

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>ไปถึงและตีบอสอยู่ แล้วบอสตาย · คืนวินาทีจากบอสตายถึงเลิกเก็บของ (0 = ไม่ได้รอเก็บ)</summary>
    async Task<double> StayAfterKill(int drops, bool stuck = false)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "test");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log);
        async Task Tick() { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(2)); }
        for (int i = 0; i < 90 && _w.BossHunts == 0; i++) await Tick();
        Assert.Equal("ลานบอส", _w.Map);
        _w.FightingBoss = ("king", "ราชาทดสอบ");
        for (int i = 0; i < 8; i++) await Tick();
        _w.FightingBoss = null; _w.BossKilled = true; _w.BossDownHere = true; _w.BossDrops = drops; _w.DropsStuck = stuck;
        var died = _clock.UtcNow;
        for (int i = 0; i < 90 && _w.Map == "ลานบอส"; i++) await Tick();
        Assert.NotEqual("ลานบอส", _w.Map);
        return _w.Commands.Where(c => c.cmd is LootDropsCmd { Stop: true }).Select(c => (c.at - died).TotalSeconds).LastOrDefault();
    }

    [Fact]
    public async Task PicksUpEverythingBeforeLeaving()
    {
        var stay = await StayAfterKill(6);
        Assert.Equal(0, _w.BossDrops);
        Assert.InRange(stay, 10, 30);
        Assert.Contains(_w.Commands, c => c.cmd is LootDropsCmd { Stop: true });
    }

    [Fact]
    public async Task NothingDropped_LeavesSoon() => Assert.InRange(await StayAfterKill(0), 0, 8);

    [Fact]
    public async Task DropOutOfReach_LeavesWhenTimeIsUp()
    {
        _s.BossLootSeconds = 20;
        Assert.InRange(await StayAfterKill(3, stuck: true), 18, 26);
    }

    [Theory]
    [InlineData(0, "near")]
    [InlineData(30, "off")]
    public async Task SwitchedOff_NeverWaits(int seconds, string loot)
    {
        _s.BossLootSeconds = seconds; _s.AutoLoot = loot;
        await StayAfterKill(5);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is LootDropsCmd);
    }
}
