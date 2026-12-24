namespace NightCamp.Core;

/// <summary>ช่องที่ใส่ของอยู่ในเกม · U = เลขประจำชิ้น (0 = ของที่เกมไม่มีข้อมูลรายชิ้น)</summary>
public sealed record EquipSlot(string Key, string SlotName, long U, string Id, string Name);

/// <summary>เทียบกับชิ้นที่ใส่อยู่ในช่อง Key ด้วยตัวเทียบของเกมเอง (หน่วย %) · Power = โจมตี + ทน · Why = ใส่ตอนนี้ไม่ได้เพราะอะไร</summary>
public sealed record WearCompare(string Key, double Power, double Off, double Def, string? Why = null, bool DropsShield = false);

/// <summary>หนึ่งช่องในแท็บสวมใส่ · Worn null = ช่องว่าง หรือของที่เกมไม่มีข้อมูลรายชิ้น (ดูชื่อที่ Name)</summary>
public sealed record WearRow(string Key, string SlotName, string? Name, BagItem? Worn, IReadOnlyList<BagItem> Better);

public static class WearAdvice
{
    /// <summary>ต่างกันไม่เกินนี้เกมถือว่าพอ ๆ กัน (%)</summary>
    public const double Margin = 1.5;
    static readonly string[] Order = ["weapon", "shield", "hat", "glasses", "top", "robe", "pants", "shoes", "cape", "acc1", "acc2"];

    public static bool IsBetter(BagItem i) => i is { Worn: false, Compare: { Why: null } c } && c.Power > Margin;

    /// <summary>ทุกช่องที่ใส่ของอยู่ และช่องว่างที่มีของใส่ได้ · ชิ้นที่ดีกว่าเรียงจากดีที่สุด</summary>
    public static List<WearRow> Rows(BagSnapshot bag, int most = 3)
    {
        var better = bag.Items.Where(IsBetter).GroupBy(i => i.Compare!.Key)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.Compare!.Power).Take(most).ToList());
        var worn = bag.Equip.ToDictionary(e => e.Key);
        return worn.Keys.Union(better.Keys).OrderBy(k => Array.IndexOf(Order, k) is >= 0 and var n ? n : 99).Select(k =>
        {
            var e = worn.GetValueOrDefault(k);
            var list = better.GetValueOrDefault(k) ?? [];
            return new WearRow(k, e?.SlotName ?? list[0].SlotName, e?.Name, e is { U: > 0 } ? bag.Items.FirstOrDefault(i => i.U == e.U) : null, list);
        }).ToList();
    }
}
