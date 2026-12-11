namespace NightCamp.Core;

public sealed record PotionSize(string Id, string Name, int Amount, int Price);

/// <summary>
/// เลือกขนาดยาแดงและจุดกิน (ตัวเลือกใน AUTO ของเกม 30/50/70%) ให้ได้ HP ต่อเหรียญมากที่สุด
/// โดยไม่ฟื้นเกินหลอดทิ้ง: ยาฟื้น = ปริมาณ × (1 + VIT/100) แต่ใช้ได้จริงไม่เกิน HP ที่ขาด
/// </summary>
public static class PotionPlanner
{
    public static readonly PotionSize[] Red =
    [
        new("red", "ยาแดงเล็ก", 60, 5),
        new("red_m", "ยาแดงกลาง", 220, 16),
        new("red_l", "ยาแดงใหญ่", 900, 38),
    ];

    public static readonly double[] AutoOptions = [0.3, 0.5, 0.7];

    /// <summary>ยาฟ้า: ฟื้น SP × (1 + INT/100) · ตัวเลือกใน AUTO ของเกม 20/40%</summary>
    public static readonly PotionSize[] Blue =
    [
        new("blue", "ยาฟ้าเล็ก", 60, 3),
        new("blue_m", "ยาฟ้ากลาง", 200, 9),
        new("blue_l", "ยาฟ้าใหญ่", 390, 22),
    ];

    public static readonly double[] SpOptions = [0.2, 0.4];

    /// <summary>แผนยาฟ้า: เลือกขนาด × จุดกิน ที่ได้ SP ต่อเหรียญมากที่สุด (คุ้มพอกันเลือกกินเร็วกว่า)</summary>
    public static Plan MakeSp(int maxSp, int intStat, string mode = "smart", int maxWastePercent = 10, double? fixedAt = null)
    {
        var sizes = mode switch
        {
            "small" => Blue.Where(r => r.Id == "blue"),
            "medium" => Blue.Where(r => r.Id == "blue_m"),
            "large" => Blue.Where(r => r.Id == "blue_l"),
            _ => Blue,
        };
        var all = new List<Choice>();
        foreach (var s in sizes)
            foreach (var o in fixedAt is { } f ? [f] : SpOptions)
            {
                int heal = Heal(s, intStat);
                int used = Math.Min(heal, (int)Math.Round(maxSp * (1 - o)));
                all.Add(new Choice(s, o, heal, used, (double)used / s.Price, heal > 0 ? 100.0 * (heal - used) / heal : 0));
            }
        var pool = all.Where(c => c.WastePercent <= maxWastePercent).ToList();
        if (pool.Count == 0) pool = all;
        double top = pool.Max(c => c.HpPerGold);
        var best = pool.Where(c => c.HpPerGold >= top * 0.9)
            .OrderByDescending(c => c.DrinkAt).ThenByDescending(c => c.HpPerGold).First();
        var explain = $"SP เต็ม {maxSp:N0} · INT {intStat} → {best.Size.Name} ฟื้น {best.Heal:N0} · กินเมื่อ SP ต่ำกว่า {best.DrinkAt * 100:0}% " +
                      $"· ใช้จริง {best.Used:N0}/ขวด · {best.HpPerGold:0.0} SP ต่อเหรียญ · เสียเปล่า {best.WastePercent:0}%";
        return new Plan(best, all, explain);
    }

    public sealed record Choice(PotionSize Size, double DrinkAt, int Heal, int Used, double HpPerGold, double WastePercent);

    public sealed record Plan(Choice Best, IReadOnlyList<Choice> All, string Explain);

    public static int Heal(PotionSize s, int vit) => (int)Math.Round(s.Amount * (1 + vit / 100.0));

    /// <param name="fixedAt">ผู้ใช้เลือกจุดกินเอง (0.3/0.5/0.7) = ใช้จุดนั้น เลือกแค่ขนาดที่คุ้มสุด</param>
    public static Plan Make(int maxHp, int vit, string mode, int floorPercent, int maxWastePercent = 10, double? fixedAt = null)
    {
        var sizes = mode switch
        {
            "small" => Red.Where(r => r.Id == "red"),
            "medium" => Red.Where(r => r.Id == "red_m"),
            "large" => Red.Where(r => r.Id == "red_l"),
            _ => Red,
        };
        var opts = fixedAt is { } f ? [f] : AutoOptions.Where(o => o * 100 >= floorPercent - 0.001).DefaultIfEmpty(AutoOptions[^1]).ToArray();
        var all = new List<Choice>();
        foreach (var s in sizes)
            foreach (var o in opts)
            {
                int heal = Heal(s, vit);
                int deficit = (int)Math.Round(maxHp * (1 - o));
                int used = Math.Min(heal, deficit);
                all.Add(new Choice(s, o, heal, used, (double)used / s.Price, heal > 0 ? 100.0 * (heal - used) / heal : 0));
            }
        // ไม่เอาขนาดที่ฟื้นเกินที่ขาดจนเสียเปล่าเกินเกณฑ์ (ถ้ามีตัวเลือกอื่น)
        var pool = all.Where(c => c.WastePercent <= maxWastePercent).ToList();
        if (pool.Count == 0) pool = all;
        double top = pool.Max(c => c.HpPerGold);
        // คุ้มพอ ๆ กัน (ห่างไม่เกิน 10%) ให้เลือกกินเร็วกว่า = ปลอดภัยกว่า
        var best = pool.Where(c => c.HpPerGold >= top * 0.9)
            .OrderByDescending(c => c.DrinkAt).ThenByDescending(c => c.HpPerGold).First();
        var explain = $"HP เต็ม {maxHp:N0} · VIT {vit} → {best.Size.Name} ฟื้น {best.Heal:N0} · กินเมื่อ HP ต่ำกว่า {best.DrinkAt * 100:0}% " +
                      $"(ขาด {maxHp * (1 - best.DrinkAt):N0}) · ใช้จริง {best.Used:N0}/ขวด · {best.HpPerGold:0.0} HP ต่อเหรียญ · เสียเปล่า {best.WastePercent:0}%";
        return new Plan(best, all, explain);
    }
}
