using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แท็บ ของที่เก็บไว้: ค้นชื่ออุปกรณ์ เลือกทั้งชุด และเก็บรายชื่อลงไฟล์</summary>
public sealed class GearCatalogTests
{
    static GearCatalog Book() => new()
    {
        At = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero),
        Items =
        [
            new("ax_mantis", "ขวานแขนตั๊กแตนตำข้าว", "weapon", "rare", 40, null),
            new("top_of_lt_mantis", "เสื้อตั๊กแตนตำข้าว", "top", "epic", 70, "lt_mantis"),
            new("pants_of_lt_mantis", "กางเกงตั๊กแตนตำข้าว", "pants", "epic", 70, "lt_mantis"),
            new("acc_of_lt_mantis", "กำไลใบมีดตั๊กแตน", "acc", "epic", 70, "lt_mantis"),
            new("hat_grasshopper", "ฮู้ดตั๊กแตน", "hat", "fashion", 0, null),
            new("bw_rhino", "ธนูด้วงแรดยักษ์", "weapon", "rare", 50, null),
        ],
    };

    [Fact]
    public void Search_MatchesAllWords_NameStartFirstThenHigherLevel()
    {
        var hits = Book().Search("ตั๊กแตน");
        Assert.Equal(5, hits.Count);
        Assert.Equal("ฮู้ดตั๊กแตน", hits[^1].Name); // ไม่ได้ขึ้นต้นด้วยคำค้น และเลเวลต่ำสุด
        Assert.Equal(["acc_of_lt_mantis"], Book().Search("ตั๊กแตน กำไล").Select(g => g.Id));
        Assert.Equal(["bw_rhino"], Book().Search("RHINO").Select(g => g.Id)); // ค้นรหัสได้ ไม่สนตัวพิมพ์
        Assert.Empty(Book().Search("   "));
    }

    [Fact]
    public void SetOf_ReturnsEveryPieceOfTheSet()
    {
        var book = Book();
        var top = book.Items.Single(g => g.Id == "top_of_lt_mantis");
        Assert.Equal(["top_of_lt_mantis", "pants_of_lt_mantis", "acc_of_lt_mantis"], book.SetOf(top).Select(g => g.Id));
        Assert.Equal(["ax_mantis"], book.SetOf(book.Items[0]).Select(g => g.Id));
    }

    [Fact]
    public void Store_RoundTrips_AndBadFileIsNull()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-gear-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var path = GearCatalogStore.PathIn(dir);
            Assert.Null(GearCatalogStore.Load(path));
            GearCatalogStore.Save(path, Book());
            var back = GearCatalogStore.Load(path)!;
            Assert.Equal(Book().Items, back.Items);
            File.WriteAllText(path, "{oops");
            Assert.Null(GearCatalogStore.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void KeepItems_SurviveSettingsSaveAndLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-keep-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            new AppSettings { KeepItems = [new("robe_grasshopper", "ชุดมาสคอตตั๊กแตน")] }.Save(path);
            Assert.Equal([new KeptItem("robe_grasshopper", "ชุดมาสคอตตั๊กแตน")], AppSettings.Load(path).KeepItems);
        }
        finally { Directory.Delete(dir, true); }
    }
}
