using System.Text.Json;

namespace NightCamp.Core;

/// <summary>หน้าตาเมนูซ้ายและหน้าแรกที่ผู้เล่นจัดเอง เก็บใน data\menu.json (แยกจาก settings.json ของระบบฟาร์ม)</summary>
public sealed class MenuPrefs
{
    /// <summary>ลำดับหมวดในเมนูซ้าย</summary>
    public List<string> Groups { get; set; } = [];
    /// <summary>หมวดที่พับไว้</summary>
    public List<string> Folded { get; set; } = [];
    /// <summary>เมนูย่อยของตั้งค่ากางอยู่</summary>
    public bool SettingsOpen { get; set; }
    /// <summary>ย่อเมนูเหลือแต่ไอคอน · null = ตามความกว้างหน้าต่าง</summary>
    public bool? SideCompact { get; set; }
    /// <summary>การ์ดบนหน้าแรกตามลำดับ · null = ชุดเริ่มต้น</summary>
    public List<string>? Home { get; set; }

    public static MenuPrefs Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<MenuPrefs>(File.ReadAllText(path)) is { } p)
            {
                p.Groups ??= [];
                p.Folded ??= [];
                return p;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>ลำดับที่บันทึกไว้ ตัดชื่อที่ไม่มีแล้วออก · ของที่เพิ่มมาในเวอร์ชันใหม่ต่อท้าย</summary>
    public static List<string> Order(IEnumerable<string> saved, IReadOnlyList<string> all) =>
        [.. saved.Where(all.Contains).Concat(all).Distinct()];

    /// <summary>เลื่อนไปหน้า (-1) หรือหลัง (+1) หนึ่งช่อง · สุดขอบแล้วอยู่ที่เดิม</summary>
    public static void Move(List<string> list, string key, int by)
    {
        int at = list.IndexOf(key), to = at + by;
        if (at < 0 || to < 0 || to >= list.Count) return;
        (list[at], list[to]) = (list[to], list[at]);
    }
}
