using System.Text.Json;

namespace NightCamp.Core;

/// <summary>อุปกรณ์หนึ่งชนิดในตารางของเกม (NC.ITEMS) · Set = รหัสชุดของเกม (ชิ้นที่ใส่ครบแล้วได้โบนัสชุด) null = ไม่อยู่ในชุด</summary>
public sealed record GearInfo(string Id, string Name, string Slot, string Rarity, int Lv, string? Set);

/// <summary>อุปกรณ์ที่ผู้ใช้เลือกเก็บไว้ทีละชนิด · เก็บชื่อไว้ด้วย จะได้โชว์ในลิสต์ได้แม้ยังไม่มีรายชื่อของจากเกม</summary>
public sealed record KeptItem(string Id, string Name);

/// <summary>รายชื่ออุปกรณ์ทั้งหมดของเกม ไว้ค้นชื่อในหน้า "ของที่เก็บไว้" · อ่านจากเกมแล้วเก็บเป็นไฟล์ ไม่ต้องเปิดเกมทุกครั้ง</summary>
public sealed class GearCatalog
{
    public DateTimeOffset At { get; set; }
    public List<GearInfo> Items { get; set; } = [];

    /// <summary>
    /// ค้นจากชื่อ (หรือรหัส) · หลายคำคั่นด้วยเว้นวรรค = ต้องมีครบทุกคำ ไม่สนตัวพิมพ์เล็กใหญ่
    /// เรียง: ชื่อที่ขึ้นต้นด้วยคำค้นก่อน แล้วเลเวลสูงไปต่ำ แล้วตามชื่อ
    /// </summary>
    public List<GearInfo> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        return [.. Items
            .Where(g => words.All(w => g.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || g.Id.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(g => g.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(g => g.Lv)
            .ThenBy(g => g.Name, StringComparer.Ordinal)];
    }

    /// <summary>ทุกชิ้นในชุดเดียวกับชิ้นนี้ (รวมตัวเอง) · ไม่อยู่ในชุด = แค่ตัวเอง</summary>
    public List<GearInfo> SetOf(GearInfo g) =>
        g.Set is { } set ? [.. Items.Where(x => x.Set == set)] : [g];
}

public static class GearCatalogStore
{
    public static string PathIn(string dataDir) => Path.Combine(dataDir, "items.json");

    public static GearCatalog? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<GearCatalog>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(string path, GearCatalog book)
    {
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(book)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
