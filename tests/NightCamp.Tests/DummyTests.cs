using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Tests;

public class DummyTests
{
    static DpsStats Stats(long damage = 1000) => new() { Damage = damage, DotDamage = 100, CritDamage = 600, Hits = 5, Crits = 2, Misses = 5, ActiveSeconds = 10, MaxCrit = new(400, "ฟันไฟ"), MaxHit = new(120, "ตีปกติ") };

    [Fact]
    public void Rows_SplitCritFromNormalHits_WithoutDot()
    {
        var rows = DummyStore.Rows(Stats()).ToDictionary(r => r.Name);
        Assert.Equal("300", rows["คริเฉลี่ย"].Value);       // 600 / 2
        Assert.Equal("100", rows["ไม่คริเฉลี่ย"].Value);     // (1000 - 100 - 600) / 3
        Assert.Equal("50%", rows["พลาด"].Note);
        Assert.Equal("40%", rows["อัตราคริ"].Value);
        Assert.Equal("ฟันไฟ", rows["คริแรงสุด"].Note);
    }

    [Fact]
    public void Rows_NothingLanded_ShowsDashes()
    {
        var rows = DummyStore.Rows(new DpsStats { Misses = 4, ActiveSeconds = 8 }).ToDictionary(r => r.Name);
        Assert.Equal("–", rows["ไม่คริเฉลี่ย"].Value);
        Assert.Equal("100%", rows["พลาด"].Note);
    }

    [Fact]
    public void Store_KeepsLatestPerDummyAndCharacter()
    {
        var dir = Directory.CreateTempSubdirectory("dummy").FullName;
        try
        {
            var path = DummyStore.PathNextTo(Path.Combine(dir, "state.json"));
            var t = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
            Assert.Empty(DummyStore.Latest(DummyStore.Load(path)));
            Assert.True(DummyStore.Put(path, new("dummy_plain", "ก", t, 30, true, Stats(1))));
            Assert.True(DummyStore.Put(path, new("dummy_plain", "ข", t.AddMinutes(1), 30, true, Stats(2))));
            Assert.True(DummyStore.Put(path, new("dummy_plain", "ก", t.AddMinutes(2), 30, true, Stats(3))));
            Assert.Equal(2, DummyStore.Load(path).Count);
            Assert.Equal(3, Assert.Single(DummyStore.Latest(DummyStore.Load(path))).Stats.Damage);
            File.WriteAllText(path, "{เสีย");
            Assert.Empty(DummyStore.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Parse_UsesTestClock_NotGapBasedTime()
    {
        const string js = """{"why":"full","secs":30,"hit":true,"dps":{"Damage":9000,"CritDamage":10,"Hits":3,"ActiveSeconds":30,"Now":0,"Elements":[],"Skills":[{"Name":"ก","Damage":1,"Hits":1,"Max":1},{"Name":"ข","Damage":8999,"Hits":2,"Max":5000}]}}""";
        var (why, hit) = CdpGame.ParseDummy(js, DateTimeOffset.UtcNow);
        Assert.Equal("full", why);
        Assert.Equal(300, hit.Stats!.Average);
        Assert.Equal("ข", hit.Stats.Skills[0].Name);
        Assert.Null(CdpGame.ParseDummy("""{"why":null,"secs":0,"hit":false,"dps":{}}""", DateTimeOffset.UtcNow).Hit.Stats);
    }
}
