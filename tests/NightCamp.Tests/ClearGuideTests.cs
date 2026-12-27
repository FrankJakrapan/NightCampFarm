using NightCamp.Core;

namespace NightCamp.Tests;

public class ClearGuideTests
{
    [Fact]
    public void EveryStepHasPicturesForBothThemes()
    {
        Assert.Equal(5, ClearGuide.Steps.Count);
        foreach (var s in ClearGuide.Steps)
            foreach (var light in new[] { true, false })
            {
                using var png = ClearGuide.Picture(s.Image, light);
                Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], new BinaryReader(png).ReadBytes(4));
            }
    }

    [Fact]
    public void GuideShowsTheRealDefaultPrice() =>
        Assert.Contains(new ClearRules().MarketBelow.ToString("N0"), ClearGuide.Steps[1].Text);
}
