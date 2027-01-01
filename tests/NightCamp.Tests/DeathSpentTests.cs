using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

public class DeathSpentTests
{
    static NightSummary Build(params string[] events) => NightSummary.Build(
        events.Select((e, i) => (JsonObject)JsonNode.Parse($"{{\"t\":\"2027-01-01T10:{i:00}:00+00:00\",{e}}}")!), "s");

    static string Gold(long g) => $"\"type\":\"progress\",\"gold\":{g}";
    const string Dead = "\"type\":\"dead\",\"map\":\"m\"";

    [Fact]
    public void DropAfterDeath_IsDeathCost_NotOtherSpending()
    {
        var n = Build(Gold(100_000), Dead, Gold(99_000), Gold(98_500));
        Assert.Equal(1_000, n.DeathSpent);
        Assert.Equal(500, n.OtherSpent);
        Assert.Equal(1_500, n.GoldSpent);
    }

    [Fact]
    public void BigDropAfterDeath_CountsAtMostTwoPercent()
    {
        var n = Build(Gold(100_000), Dead, Gold(50_000));
        Assert.Equal(2_000, n.DeathSpent);
        Assert.Equal(48_000, n.OtherSpent);
    }
}
