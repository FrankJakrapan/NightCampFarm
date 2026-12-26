using NightCamp.Core;
using Xunit;

namespace NightCamp.Tests;

public sealed class ThemePaletteTests
{
    [Theory]
    [InlineData("#11151C", 0x11, 0x15, 0x1C)]
    [InlineData("ff9a52", 0xFF, 0x9A, 0x52)]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC)]
    [InlineData("#80112233", 0x11, 0x22, 0x33)]
    public void TryParseHex_ValidFormats_ReturnExpectedRgb(string input, byte r, byte g, byte b)
    {
        Assert.True(ThemePalette.TryParseHex(input, out var rgb));
        Assert.Equal(r, rgb.R);
        Assert.Equal(g, rgb.G);
        Assert.Equal(b, rgb.B);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#ZZZZZZ")]
    public void TryParseHex_InvalidFormats_ReturnFalse(string? input)
    {
        Assert.False(ThemePalette.TryParseHex(input, out _));
    }

    [Fact]
    public void Build_DarkBaseBrightAccent_DerivesLightTextAndDarkAccentFg()
    {
        var map = ThemePalette.Build("#0A0D12", "#FF9A52");
        Assert.Equal("#0A0D12", map["WindowBg"]);
        Assert.Equal("#FF9A52", map["Accent"]);
        Assert.Equal("#EDF0F5", map["Ink"]);
        Assert.Equal("#1E1404", map["AccentFg"]);
        Assert.Equal(map["Accent"], map["CheckBoxCheckBackgroundFillChecked"]);
    }

    [Fact]
    public void Build_LightBaseDeepAccent_DerivesDarkInkAndWhiteAccentFg()
    {
        var map = ThemePalette.Build("#FAF6EE", "#1E40AF");
        Assert.Equal("#FAF6EE", map["WindowBg"]);
        Assert.Equal("#1B2130", map["Ink"]);
        Assert.Equal("#1E40AF", map["Accent"]);
        Assert.Equal("#FFFFFF", map["AccentFg"]);
    }
}
