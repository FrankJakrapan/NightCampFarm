namespace NightCamp.Core;

/// <summary>ช่องที่ใส่ของอยู่ในเกม · U = เลขประจำชิ้น (0 = ของที่เกมไม่มีข้อมูลรายชิ้น)</summary>
public sealed record EquipSlot(string Key, string SlotName, long U, string Id, string Name);

/// <summary>เซ็ตที่ตั้งไว้ในเกม (ปุ่ม G) · No = 1–3 · On = ใส่เซ็ตนี้อยู่ · Slots ว่าง = เซ็ตนี้ยังไม่ได้ตั้ง · ช่องที่ U = 0 = มีชื่อนี้หลายชิ้น เกมไม่บอกว่าชิ้นไหน</summary>
public sealed record GearSet(int No, string Name, bool On, List<EquipSlot> Slots);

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

    /// <summary>
    /// ช่องของเซ็ตที่ไม่ได้ใส่อยู่ · เกมเทียบทุกชิ้นกับของที่ใส่อยู่ตอนนี้ จึงเทียบกับของในเซ็ตด้วยส่วนต่างของสองค่านั้น (โดยประมาณ)
    /// </summary>
    public static List<WearRow> Rows(BagSnapshot bag, GearSet set, int most = 3)
    {
        if (set.On) return Rows(bag, most);
        var mine = set.Slots.Select(s => s.U).Where(u => u > 0).ToHashSet();
        return set.Slots.OrderBy(s => Array.IndexOf(Order, s.Key) is >= 0 and var n ? n : 99).Select(s =>
        {
            var piece = s.U > 0 ? bag.Items.FirstOrDefault(i => i.U == s.U) : null;
            WearCompare? now = piece is { Worn: true } ? new(s.Key, 0, 0, 0) : piece?.Compare is { } pc && pc.Key == s.Key ? pc : null;
            // ชิ้นที่ใส่อยู่ตอนนี้ก็เป็นตัวเลือกของเซ็ตนี้ได้ (ตัวมันเองคือ 0%)
            var worn = bag.Equip.FirstOrDefault(e => e.Key == s.Key);
            var better = now == null ? [] : bag.Items.Where(i => !mine.Contains(i.U))
                .Select(i => i.Worn && worn != null && worn.U == i.U ? i with { Compare = new(s.Key, 0, 0, 0) } : i)
                .Where(i => i.Compare is { Why: null } c && c.Key == s.Key && c.Power - now.Power > Margin)
                .Select(i => i with { Compare = i.Compare! with { Power = Math.Round(i.Compare.Power - now.Power, 1), Off = Math.Round(i.Compare.Off - now.Off, 1), Def = Math.Round(i.Compare.Def - now.Def, 1) } })
                .OrderByDescending(i => i.Compare!.Power).Take(most).ToList();
            return new WearRow(s.Key, s.SlotName, s.Name, piece, better);
        }).ToList();
    }
}
