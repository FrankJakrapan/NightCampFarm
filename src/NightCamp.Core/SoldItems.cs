namespace NightCamp.Core;

/// <summary>ของที่ขายไปในรอบร้าน หาจากจำนวนก่อนและหลังขาย (นับกระเป๋ารวมคลัง: เบิกคลังมาขายก็เห็น ฝากคลังไม่นับเป็นขาย)</summary>
public static class SoldItems
{
    /// <summary>ชื่อ → จำนวนที่หายไป เรียงจากมากไปน้อย เช่น "หางหนูคลอง ×120"</summary>
    public static IReadOnlyList<string> Diff(IReadOnlyDictionary<string, int> before, IReadOnlyDictionary<string, int> after) =>
        [.. before.Select(x => (Name: x.Key, N: x.Value - after.GetValueOrDefault(x.Key)))
            .Where(x => x.N > 0)
            .OrderByDescending(x => x.N).ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => $"{x.Name} ×{x.N:N0}")];

    /// <summary>ข้อความสั้นสำหรับหน้าจอ (ครบทุกชื่ออยู่ใน log) · ไม่ได้ขายอะไร = null</summary>
    public static string? Short(IReadOnlyList<string>? items, int max = 5) =>
        items is not { Count: > 0 } ? null
        : string.Join(", ", items.Take(max)) + (items.Count > max ? $" และอีก {items.Count - max} อย่าง" : "");
}
