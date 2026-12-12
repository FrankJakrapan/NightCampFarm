using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แมปที่สถานการณ์จำลองใช้ (ค่าเริ่มต้นของแอปไม่มีแมปให้แล้ว)</summary>
static class TestMaps
{
    public static MapRef Main => new() { Region = "แดนใต้สีแดง", Name = "ห้องสูบน้ำเหมืองท่วม" };
    public static List<MapRef> Backups =>
    [
        new() { Region = "แดนใต้สีแดง", Name = "เหมืองลึกผลึกส้ม" },
        new() { Region = "แดนใต้สีแดง", Name = "โถงหินจีโอด" },
    ];
}
