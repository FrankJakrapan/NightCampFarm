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
    public void Sets_AverageRepeatedRounds_AndClearOnlyOneSlotOfOneCharacter()
    {
        var dir = Directory.CreateTempSubdirectory("dummy").FullName;
        try
        {
            var path = DummySets.PathNextTo(Path.Combine(dir, "state.json"));
            DummyRun Run(string who, long damage) => new("dummy_armored", who, DateTimeOffset.UnixEpoch, 30, true, Stats(damage));
            Assert.True(DummySets.Add(path, "A", Run("ก", 1000)));
            Assert.True(DummySets.Add(path, "A", Run("ก", 3000)));
            Assert.True(DummySets.Add(path, "B", Run("ก", 5000)));
            Assert.True(DummySets.Add(path, "A", Run("ข", 9000)));
            var a = DummySets.Load(path).Single(s => s.Slot == "A" && s.Character == "ก");
            Assert.Equal(2, a.Rounds);
            Assert.Equal(200, a.Stats.Average);   // 4000 ใน 20 วิ
            Assert.True(DummySets.Clear(path, "A", "ก"));
            Assert.Equal(["B:ก", "A:ข"], DummySets.Load(path).Select(s => $"{s.Slot}:{s.Character}"));
            File.WriteAllText(path, "{เสีย");
            Assert.Empty(DummySets.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Sets_Verdict_CallsSmallDifferenceClose_AndRowsFollowSlotOrder()
    {
        DummySet Set(string slot, long damage) => new(slot, "dummy_plain", "ก", DateTimeOffset.UnixEpoch, 1, Stats(damage));
        Assert.Contains("ชุดเดียว", DummySets.Verdict([Set("A", 1000)]));
        Assert.Equal("ชุด C กับ A ใกล้กัน (ต่าง 5%)", DummySets.Verdict([Set("C", 1050), Set("A", 1000)]));
        Assert.Null(DummySets.Best([Set("C", 1050), Set("A", 1000)]));
        Assert.Equal("C", DummySets.Best([Set("A", 500), Set("C", 2500), Set("B", 2000)]));
        Assert.Equal("ชุด C แรงสุด มากกว่าชุด B 25%", DummySets.Verdict([Set("A", 500), Set("C", 2500), Set("B", 2000)]));
        Assert.Equal(["100", null, "250"], DummySets.Rows([Set("C", 2500), Set("A", 1000)])[0].Values);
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
