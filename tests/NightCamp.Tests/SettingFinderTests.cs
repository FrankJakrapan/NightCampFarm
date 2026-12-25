using NightCamp.Core;

namespace NightCamp.Tests;

public class SettingFinderTests
{
    static readonly SettingEntry[] All =
    [
        new("ดื่มยาแดงเมื่อ HP ต่ำกว่า", "ตั้งค่า › ยา › ดื่มเมื่อไหร่"),
        new("เติมยาให้ครบทุกครั้งที่กลับ", "ตั้งค่า › ยา › ซื้อและต้มยา", "ซื้อยาแดง ยาฟ้า"),
        new("ยาแดงให้ครบ", "ตั้งค่า › ยา › ซื้อและต้มยา"),
        new("ระยะล่า", "ตั้งค่า › การต่อสู้", "ทั้งแมพ รัศมีรอบตัว"),
        new("ล่าบอส", "ล่าบอส"),
    ];

    static string[] Names(string q, int max = 8) => [.. SettingFinder.Find(All, q, max).Select(i => All[i].Name)];

    [Fact]
    public void NameFirst_ThenDescription() =>
        Assert.Equal(["ยาแดงให้ครบ", "ดื่มยาแดงเมื่อ HP ต่ำกว่า", "เติมยาให้ครบทุกครั้งที่กลับ"], Names("ยาแดง"));

    [Fact]
    public void WordsPeopleSay_FindTheWordsOnScreen()
    {
        Assert.Equal(Names("ยาแดง"), Names("ยาเลือด"));
        Assert.Equal(["ระยะล่า"], Names("ทั้งแมป"));
        Assert.Equal(["ดื่มยาแดงเมื่อ HP ต่ำกว่า"], Names("hp"));
    }

    [Fact]
    public void EveryWordMustMatch() => Assert.Equal(["ยาแดงให้ครบ"], Names("ยาแดง ให้ครบ ซื้อ")[..1]);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ไม่มีคำนี้")]
    public void NothingToShow(string q) => Assert.Empty(Names(q));

    [Fact]
    public void KeepsToTheLimit() => Assert.Equal(2, Names("ยา", 2).Length);
}
