using NightCamp.Cdp;

namespace NightCamp.Tests;

public sealed class GpuListTests
{
    static readonly Gpu Onboard = new("8086:3E9B", "Intel UHD", "0,1", 128, false);
    static readonly Gpu Card = new("10DE:1C20", "GTX 1060", "0,2", 6000, true);

    [Theory]
    [InlineData(null, "10DE:1C20")]        // ยังไม่เคยเลือก = การ์ดแยก
    [InlineData("8086:3E9B", "8086:3E9B")]
    [InlineData("10DE:1C20", "10DE:1C20")]
    [InlineData("1002:FFFF", "10DE:1C20")] // การ์ดที่เลือกไว้ถูกถอดไปแล้ว
    [InlineData("auto", null)]
    public void ResolvesChoice(string? choice, string? expected) =>
        Assert.Equal(expected, GpuList.Resolve([Onboard, Card], choice)?.Id);

    [Fact]
    public void SingleGpu_NotChosen_LeavesItToWindows() =>
        Assert.Null(GpuList.Resolve([Onboard], null));
}
