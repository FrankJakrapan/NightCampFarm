using System.Text.Json.Serialization;

namespace NightCamp.Core;

/// <summary>ของที่ผู้ใช้เลือกฝากเข้าคลัง · U = เลขประจำชิ้น (วัสดุ: เลขแถว) · วัสดุฝากทั้งกอง</summary>
public sealed record DepositPick(long U, string Id, string Name, bool Material = false)
{
    public static bool Can(BagItem i) => i is { InStore: false, Worn: false, InSet: false };
    public static bool Can(BagMaterial m) => m is { InStore: false, Count: > 0 };
    public static DepositPick Of(BagItem i) => new(i.U, i.Id, i.Name);
    public static DepositPick Of(BagMaterial m) => new(m.U, m.Id, m.Name, true);
}

/// <summary>ผลการฝากของที่เลือก · Left = ชื่อที่ยังอยู่ในกระเป๋า</summary>
public sealed record DepositResult(int Done, IReadOnlyList<string> Left, string? Note = null)
{
    /// <summary>ดูจากกระเป๋าที่อ่านใหม่หลังฝาก: อยู่ในคลังแล้ว = สำเร็จ · ไม่อยู่ที่ไหนเลย (ขาย/ใช้ไปก่อน) ไม่นับทั้งสองทาง</summary>
    public static DepositResult Check(IReadOnlyList<DepositPick> picks, BagSnapshot after, string? note)
    {
        var gearBag = after.Items.Where(i => !i.InStore).Select(i => i.U).ToHashSet();
        var gearStore = after.Items.Where(i => i.InStore).Select(i => i.U).ToHashSet();
        var matBag = after.Materials.Where(m => !m.InStore && m.Count > 0).Select(m => m.Id).ToHashSet();
        var matStore = after.Materials.Where(m => m.InStore && m.Count > 0).Select(m => m.Id).ToHashSet();
        var left = picks.Where(p => p.Material ? matBag.Contains(p.Id) : gearBag.Contains(p.U)).ToList();
        int done = picks.Except(left).Count(p => p.Material ? matStore.Contains(p.Id) : gearStore.Contains(p.U));
        if (left.Any(p => !p.Material) && after.StoreCap > 0 && after.StoreUsed >= after.StoreCap) note = $"คลังเต็ม {after.StoreUsed}/{after.StoreCap} ชิ้น";
        return new(done, left.Select(p => p.Name).ToList(), left.Count > 0 ? note : null);
    }

    [JsonIgnore]
    public string Text => (Done > 0 ? $"ฝากเข้าคลังแล้ว {Done} รายการ" : "ไม่มีของเข้าคลัง")
        + (Left.Count > 0 ? $" · ยังอยู่ในกระเป๋า {Left.Count} รายการ: {string.Join(", ", Left.Take(3))}{(Left.Count > 3 ? " ..." : "")}" : "")
        + (Note != null ? $" ({Note})" : "");
}
