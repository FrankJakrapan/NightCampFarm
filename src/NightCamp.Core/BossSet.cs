namespace NightCamp.Core;

/// <summary>
/// เซ็ตที่มีอาวุธในเกม (ปุ่ม G) · Element = ธาตุของอาวุธ (ภาษาไทยตามเกม) · On = ใส่อยู่ · Why = ใส่ตอนนี้ไม่ได้เพราะอะไร
/// FreeTo = สลับจากเซ็ตนี้ไปเซ็ตไหนได้โดยไม่ต้องถอดรูน (ถอดรูนเสียเหรียญ)
/// </summary>
public sealed record WeaponSet(int No, string Weapon, string Element, bool On, IReadOnlyList<int> FreeTo, string? Why = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string ElementText => Element is "ไม่มีธาตุ" or "ไร้ธาตุ" ? Element : "ธาตุ" + Element;
}

/// <summary>เลือกเซ็ตไปตีบอสจากธาตุอาวุธ: เซ็ตหลักเป็นตัวตั้งต้น ใช้เซ็ตอื่นเมื่อธาตุตีบอสตัวนั้นแรงกว่าชัดเจน</summary>
public static class BossSet
{
    /// <summary>ต้องแรงกว่าเซ็ตหลักอย่างน้อยเท่านี้ (0.2 = 20% ของดาเมจปกติ) ถึงจะเปลี่ยน</summary>
    public const double Margin = 0.2;

    /// <summary>เซ็ตหลัก · ใส่ไม่ได้หรือต้องเสียเหรียญถอดรูน = เซ็ตที่ใส่อยู่ · null = ไม่รู้ว่าใส่เซ็ตไหน</summary>
    public static WeaponSet? Home(IReadOnlyList<WeaponSet> sets, int main) =>
        sets.FirstOrDefault(s => s.On) is not { } worn ? null : Usable(sets, worn).FirstOrDefault(s => s.No == main) ?? worn;

    /// <summary>เซ็ตที่จะใส่ไปตีบอสตัวนี้</summary>
    public static WeaponSet? Pick(IReadOnlyList<WeaponSet> sets, int main, BossInfo boss)
    {
        if (Home(sets, main) is not { } home) return null;
        var worn = sets.First(s => s.On);
        // ต้องกลับมาเซ็ตหลักได้ฟรีด้วย ไม่งั้นจบบอสแล้วเสียเหรียญ
        var best = Usable(sets, worn).Where(s => s.No == home.No || s.FreeTo.Contains(home.No)).OrderByDescending(s => Power(boss, s.Element)).First();
        return Power(boss, best.Element) - Power(boss, home.Element) >= Margin - 0.001 ? best : home;
    }

    /// <summary>ธาตุนี้ตีบอสได้กี่เท่า (1 = ปกติ) · ไม่มีข้อมูล = 1</summary>
    public static double Power(BossInfo boss, string element) => boss.Hits?.GetValueOrDefault(element, 1) ?? 1;

    static IEnumerable<WeaponSet> Usable(IReadOnlyList<WeaponSet> sets, WeaponSet worn) =>
        sets.Where(s => s.On || s.Why == null && worn.FreeTo.Contains(s.No));
}
