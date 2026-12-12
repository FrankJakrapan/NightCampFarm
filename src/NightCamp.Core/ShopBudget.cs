namespace NightCamp.Core;

/// <summary>
/// เงินที่ใช้ซื้อของที่ร้านได้ · เงินที่กันไว้คิดครั้งเดียวก่อนเริ่มซื้อ แล้วใช้ยอดเดิมทุกรอบ
/// (เคยคิด 10% ของเงินที่เหลือใหม่ทุกรอบซื้อ เงินเลยหมดเกลี้ยง ไม่เหลือค่าวาร์ปกลับแคมป์ ยาหมดกลางแมปมอนแล้วตาย)
/// </summary>
public static class ShopBudget
{
    /// <summary>ค่าวาร์ปกลับแคมป์ 3 ครั้ง (ครั้งละ 20)</summary>
    public const int WarpKeep = 60;

    /// <summary>ซื้อ/ต้มยา: กัน 10% ของที่มี (ไม่เกินเงินสำรอง) ตัวเงินน้อยยังซื้อยาได้ แต่เหลือค่าวาร์ปกลับเสมอ</summary>
    public static long KeepForPotions(long gold, int goldReserve) => Math.Max(Math.Min(goldReserve, gold / 10), WarpKeep);

    /// <summary>ของที่ไม่จำเป็น (ขนนก): กันเงินสำรองเต็มจำนวน ให้เหลือซื้อยารอบหน้าและค่าวาร์ป</summary>
    public static long KeepForExtras(int goldReserve) => Math.Max(goldReserve, WarpKeep);

    /// <summary>ซื้อได้กี่ชิ้นโดยเงินไม่ต่ำกว่าที่กันไว้</summary>
    public static int Affordable(long gold, long keep, int price, int want) =>
        price <= 0 || want <= 0 ? 0 : (int)Math.Clamp((gold - keep) / price, 0, want);
}
