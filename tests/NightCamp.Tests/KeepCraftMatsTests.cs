using NightCamp.Core;

namespace NightCamp.Tests;

public class KeepCraftMatsTests
{
    const string Shard = "mat_vp_star_knight_armor_shard";

    static MatEconomySnapshot Econ() => new(
        1, 1,
        new Dictionary<string, int>(),
        new Dictionary<string, int> { [Shard] = 95, ["mat_rat_tail"] = 22 },
        new Dictionary<string, int> { [Shard] = 95, ["mat_rat_tail"] = 22 },
        new Dictionary<string, int>(),
        new Dictionary<string, int> { [Shard] = 40, ["mat_rat_tail"] = 100 },
        CraftMatIds: new HashSet<string> { Shard });

    [Theory]
    [InlineData(true, 100)]
    [InlineData(false, 140)]
    public void StoredCraftMats_AreNotCountedForSale(bool keep, int want)
    {
        var s = new AppSettings { KeepCraftMats = keep, MatQuotaOn = true };
        Assert.Equal(want, MatQuotaPlanner.SellableStorePieces(s, Econ()));
        Assert.Equal(want, MatQuotaPlanner.ResetSellableStorePieces(s, Econ()));
    }

    [Fact]
    public void Map_IsFull_WithoutWaitingForCraftMats()
    {
        var map = new MapInfo("วิหาร", "สวนรูปปั้นขาว", 80, 90)
        {
            Spawns = 20,
            MatDrops = [new(Shard, "เศษเกราะอัศวินดาว", 95, 0.3, true), new("mat_rat_tail", "หางหนู", 22, 0.3, true)],
        };
        var econ = Econ() with
        {
            SoldToday = new Dictionary<string, int> { ["mat_rat_tail"] = 1400 },
            StoreCounts = new Dictionary<string, int> { ["mat_rat_tail"] = 1400 },
        };
        Assert.True(MatQuotaPlanner.IsMapSaturated(map, new AppSettings(), econ));
        Assert.False(MatQuotaPlanner.IsMapSaturated(map, new AppSettings { KeepCraftMats = false }, econ));
        Assert.Equal(0, MatQuotaPlanner.ScoreMap(map, new AppSettings(), econ));
    }

    [Fact]
    public void OldSettingsFile_KeepsCraftMats() =>
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.KeepCraftMats);

    [Fact]
    public void SoldItems_ListsOnlyWhatWentDown()
    {
        var before = new Dictionary<string, int> { ["หางหนู"] = 1500, ["ดาบ"] = 2, ["ด้ายแดง"] = 7 };
        var after = new Dictionary<string, int> { ["หางหนู"] = 100, ["ด้ายแดง"] = 7, ["ยา"] = 5 };
        var sold = SoldItems.Diff(before, after);
        Assert.Equal(["หางหนู ×1,400", "ดาบ ×2"], sold);
        Assert.Equal("หางหนู ×1,400, ดาบ ×2", SoldItems.Short(sold));
        Assert.Equal("หางหนู ×1,400 และอีก 1 อย่าง", SoldItems.Short(sold, 1));
        Assert.Null(SoldItems.Short(SoldItems.Diff(before, before)));
    }
}
