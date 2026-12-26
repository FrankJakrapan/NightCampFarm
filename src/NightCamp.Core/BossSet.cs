namespace NightCamp.Core;

/// <summary>
/// เซ็ตที่มีอาวุธในเกม (ปุ่ม G) · Element = ธาตุของอาวุธ (ภาษาไทยตามเกม) · On = ใส่อยู่ · Why = ใส่ตอนนี้ไม่ได้เพราะอะไร
/// FreeTo = สลับจากเซ็ตนี้ไปเซ็ตไหนได้โดยไม่ต้องถอดรูน · CostTo = ไปเซ็ตไหนเสียค่าถอดรูนกี่เหรียญ (ไม่มีเลขเซ็ต = ไม่รู้ราคา)
/// </summary>
public sealed record WeaponSet(int No, string Weapon, string Element, bool On, IReadOnlyList<int> FreeTo, string? Why = null, IReadOnlyDictionary<int, int>? CostTo = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string ElementText => Element is "ไม่มีธาตุ" or "ไร้ธาตุ" ? Element : "ธาตุ" + Element;
}

/// <summary>
/// เลือกเซ็ตไปตีบอสจากธาตุอาวุธ: เซ็ตที่บอสแพ้ธาตุมาก่อน ตรงหลายเซ็ต = ตามลำดับที่ผู้เล่นตั้ง
/// ไม่มีเซ็ตที่บอสแพ้ = เซ็ตอันดับต้นสุดที่ไม่ได้เบากว่าเซ็ตแรงสุดชัดเจน
/// </summary>
public static class BossSet
{
    /// <summary>ต่างกันอย่างน้อยเท่านี้ (0.2 = 20% ของดาเมจปกติ) ถึงนับว่าแรงกว่าชัดเจน</summary>
    public const double Margin = 0.2;

    /// <summary>ลำดับเซ็ตที่เลือกได้ทั้งหมด (ตัวแรก = เซ็ตหลัก)</summary>
    public static readonly IReadOnlyList<string> Orders = ["123", "132", "213", "231", "312", "321"];

    /// <summary>เซ็ตหลัก = อันดับต้นสุดที่ใส่ได้ · null = ไม่รู้ว่าใส่เซ็ตไหนอยู่</summary>
    public static WeaponSet? Home(IReadOnlyList<WeaponSet> sets, string order, bool pay) => Usable(sets, order, pay).FirstOrDefault();

    /// <summary>เซ็ตที่จะใส่ไปตีบอสตัวนี้ · pay = ยอมเสียเหรียญถอดรูน</summary>
    public static WeaponSet? Pick(IReadOnlyList<WeaponSet> sets, string order, bool pay, BossInfo boss)
    {
        if (Home(sets, order, pay) is not { } home) return null;
        // ต้องกลับมาเซ็ตหลักได้ด้วยเงื่อนไขเดียวกัน ไม่งั้นจบบอสแล้วเสียเหรียญ
        var can = Usable(sets, order, pay).Where(s => s.No == home.No || CanGo(s, home.No, pay)).ToList();
        double best = can.Max(s => Power(boss, s.Element));
        return can.FirstOrDefault(s => IsWeak(boss, s.Element)) ?? can.First(s => best - Power(boss, s.Element) < Margin - 0.001);
    }

    /// <summary>เซ็ตที่จะได้ใช้ถ้ายอมเสียเหรียญถอดรูน · null = ไม่ต่างจากที่เลือกอยู่</summary>
    public static WeaponSet? Blocked(IReadOnlyList<WeaponSet> sets, string order, bool pay, BossInfo boss) =>
        !pay && Pick(sets, order, true, boss) is { } want && Pick(sets, order, false, boss)?.No != want.No ? want : null;

    /// <summary>ค่าถอดรูนถ้าสลับจากเซ็ตที่ใส่อยู่ไปเซ็ตนี้ · 0 = ฟรี · null = ไม่รู้</summary>
    public static int? Cost(IReadOnlyList<WeaponSet> sets, int no) =>
        sets.FirstOrDefault(s => s.On) is not { } worn ? null : worn.No == no || worn.FreeTo.Contains(no) ? 0 : worn.CostTo?.TryGetValue(no, out var c) == true ? c : null;

    public static bool IsWeak(BossInfo boss, string element) => boss.WeakTo?.Contains(element) == true || Power(boss, element) >= 1 + Margin;

    /// <summary>ธาตุนี้ตีบอสได้กี่เท่า (1 = ปกติ) · ไม่มีข้อมูล = 1</summary>
    public static double Power(BossInfo boss, string element) => boss.Hits?.GetValueOrDefault(element, 1) ?? 1;

    static bool CanGo(WeaponSet from, int to, bool pay) => from.FreeTo.Contains(to) || pay && from.CostTo?.ContainsKey(to) == true;

    /// <summary>เซ็ตที่ใส่ได้ตอนนี้ เรียงตามลำดับที่ตั้ง</summary>
    static IEnumerable<WeaponSet> Usable(IReadOnlyList<WeaponSet> sets, string order, bool pay) =>
        sets.FirstOrDefault(s => s.On) is not { } worn ? []
            : sets.Where(s => s.On || s.Why == null && CanGo(worn, s.No, pay)).OrderBy(s => order.IndexOf((char)('0' + s.No)));
}
