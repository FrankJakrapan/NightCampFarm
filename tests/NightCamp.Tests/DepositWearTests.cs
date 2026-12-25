using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ฝากของที่เลือกเข้าคลัง และแท็บสวมใส่</summary>
public sealed class DepositWearTests
{
    static BagItem Gear(long u, string name = "ดาบ", bool store = false, WearCompare? cmp = null) =>
        new() { U = u, Id = "g" + u, Name = name, InStore = store, Slot = "weapon", SlotName = "อาวุธ", Compare = cmp };
    static BagMaterial Mat(string id, long n, bool store = false, bool locked = false) => new(id, id, null, n, store, 1) { Locked = locked };

    [Fact]
    public void LockedGearAndMaterials_CanBeDeposited_WornSetAndStoredCannot()
    {
        Assert.True(DepositPick.Can(Gear(1) with { Kept = true }));
        Assert.True(DepositPick.Can(Mat("m", 5, locked: true)));
        Assert.False(DepositPick.Can(Gear(1) with { Worn = true }));
        Assert.False(DepositPick.Can(Gear(1) with { InSet = true }));
        Assert.False(DepositPick.Can(Gear(1, store: true)));
        Assert.False(DepositPick.Can(Mat("m", 5, store: true)));
    }

    [Fact]
    public void Result_CountsWhatReachedTheStore_AndNamesWhatStayed()
    {
        List<DepositPick> picks = [DepositPick.Of(Gear(1)), DepositPick.Of(Gear(2, "หอก")), DepositPick.Of(Gear(3)), DepositPick.Of(Mat("ore", 9))];
        // 1 เข้าคลัง · 2 ยังอยู่ · 3 หายไปก่อน (ขายไปแล้ว) · แร่เข้าคลัง
        var after = new BagSnapshot { Items = [Gear(1, store: true), Gear(2, "หอก")], Materials = [Mat("ore", 30, store: true)], StoreUsed = 50, StoreCap = 50 };
        var r = DepositResult.Check(picks, after, null);
        Assert.Equal(2, r.Done);
        Assert.Equal(["หอก"], r.Left);
        Assert.Contains("คลังเต็ม 50/50", r.Text);
    }

    [Fact]
    public void Result_AllIn_HasNoNote()
    {
        var r = DepositResult.Check([DepositPick.Of(Gear(1))], new BagSnapshot { Items = [Gear(1, store: true)], StoreUsed = 50, StoreCap = 50 }, "รอบแรกช้า");
        Assert.Equal((1, 0, null), (r.Done, r.Left.Count, r.Note));
    }

    [Fact]
    public void Wear_ListsBetterPiecesBestFirst_AndSkipsSameWorseAndUnwearable()
    {
        var bag = new BagSnapshot
        {
            Equip = [new("weapon", "อาวุธ", 1, "g1", "ดาบ"), new("hat", "หมวก", 0, "hat", "หมวกฟาง")],
            Items =
            [
                Gear(1) with { Worn = true }, Gear(2, cmp: new("weapon", 4, 5, 0)), Gear(3, store: true, cmp: new("weapon", 12, 14, 0)),
                Gear(4, cmp: new("weapon", 1.5, 1, 0)), Gear(5, cmp: new("weapon", -8, -8, 0)), Gear(6, cmp: new("weapon", 40, 40, 0, "ต้อง Base Lv 60")),
                Gear(7, cmp: new("cape", 3, 0, 3)) with { Slot = "cape", SlotName = "ผ้าคลุม" },
            ],
        };
        var rows = WearAdvice.Rows(bag);
        Assert.Equal(["weapon", "hat", "cape"], rows.Select(r => r.Key));
        Assert.Equal([3L, 2L], rows[0].Better.Select(i => i.U));
        Assert.Equal(1, rows[0].Worn!.U);
        Assert.Equal(("หมวกฟาง", true, 0), (rows[1].Name, rows[1].Worn == null, rows[1].Better.Count));
        Assert.Equal((null, "ผ้าคลุม"), (rows[2].Name, rows[2].SlotName));
    }

    [Fact]
    public void UnlockedMaterial_CanBeSold_LockedCannot()
    {
        var m = Mat("ore", 9, locked: true).WithLock(false);
        Assert.Equal((false, true, 9L), (m.Locked, m.CanSell, m.Quote));
        m = m.WithLock(true);
        Assert.Equal((true, false), (m.Locked, m.CanSell));
        Assert.False((Mat("quest", 1, locked: true) with { Price = 0 }).WithLock(false).CanSell); // ลุงโกโก้ไม่รับ
    }

    [Fact]
    public void OtherSet_IsComparedWithItsOwnPieces_NotTheWornOnes()
    {
        WearCompare C(double power) => new("weapon", power, power, 0);
        var bag = new BagSnapshot
        {
            Equip = [new("weapon", "อาวุธ", 1, "g1", "ดาบ")],
            // 1 ใส่อยู่ · 2 อยู่ในเซ็ต 2 (แย่กว่าที่ใส่ 10) · 3 แย่กว่าที่ใส่ แต่ดีกว่าของเซ็ต 2 · 4 ดีกว่าไม่ชัด
            Items = [Gear(1) with { Worn = true }, Gear(2, cmp: C(-10)), Gear(3, cmp: C(-4)), Gear(4, cmp: C(-9))],
        };
        var set = new GearSet(2, "ตีบอส", false, [new("weapon", "อาวุธ", 2, "g2", "ดาบ")]);
        var row = Assert.Single(WearAdvice.Rows(bag, set));
        Assert.Equal([(1L, 10d), (3L, 6d)], row.Better.Select(i => (i.U, i.Compare!.Power)));
        Assert.Empty(WearAdvice.Rows(bag, set with { Slots = [] }));
        // ไม่รู้ว่าชิ้นไหน: โชว์ชื่อ แต่ไม่เดาว่าอะไรดีกว่า
        Assert.Empty(Assert.Single(WearAdvice.Rows(bag, set with { Slots = [new("weapon", "อาวุธ", 0, "g2", "ดาบ")] })).Better);
    }

    [Fact]
    public void Wear_OldBagFileWithoutWornData_IsEmpty() => Assert.Empty(WearAdvice.Rows(new BagSnapshot { Items = [Gear(1)] }));
}
