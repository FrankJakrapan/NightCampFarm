using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightCamp.Core;

public sealed class LogOptions
{
    public long MaxFileBytes { get; set; } = 1024 * 1024;
    public int MaxDays { get; set; } = 7;
    public long MaxTotalBytes { get; set; } = 10 * 1024 * 1024;
    /// <summary>Same problem repeated within this window is folded into one "repeat" record.</summary>
    public int RepeatFlushMinutes { get; set; } = 15;
}

public sealed class AppSettings
{
    public string Server { get; set; } = "Stardust";
    public string CharacterName { get; set; } = "";
    /// <summary>ตัวละครช่องที่เท่าไหร่บนหน้าเลือกตัว (1 = ซ้ายสุด) · 0 = หาจากชื่อ</summary>
    public int CharacterSlot { get; set; } = 1;

    /// <summary>แมปหลัก · ว่าง = ผู้ใช้ยังไม่ได้เลือก (ไม่ใส่แมปตั้งต้นให้ เพราะเลเวลตัวละครแต่ละคนไม่เท่ากัน)</summary>
    public MapRef MainMap { get; set; } = new();
    [JsonIgnore] public bool HasMainMap => !string.IsNullOrWhiteSpace(MainMap?.Name);
    /// <summary>In-game coordinate of the main spot, kept for reference/restoring the Premium farm point.</summary>
    public string MainSpot { get; set; } = "(1035, 593)";

    public bool BackupEnabled { get; set; } = true;
    public List<MapRef> BackupMaps { get; set; } = [];
    public int BackupMinutes { get; set; } = 40;
    /// <summary>หนีบอส: แมปที่จะฟาร์มมีบอสเกิด → ไปแมปสำรองที่ไม่มีบอสก่อน แล้วกลับเมื่อหมดรอบ (ต้องเปิดแมปสำรอง)</summary>
    public bool AvoidBoss { get; set; }
    /// <summary>บอสที่เลเวลต่ำกว่าตัวเราเกินเท่านี้ ไม่ต้องหนี</summary>
    public int AvoidBossLvBelow { get; set; } = 10;

    /// <summary>ล่าบอส: บอสที่เลือกเกิดเมื่อไหร่ไปตี (ไล่ตามลำดับ) ไม่มีตัวไหนเกิดก็ฟาร์มแมปหลัก</summary>
    public bool BossHuntOn { get; set; }
    public List<BossPick> BossPicks { get; set; } = [];
    /// <summary>ตายไว (ภายใน BossQuickDeathSeconds วิหลังถึงแมปบอส) ติดกันกี่ครั้งแล้วไม่ไปหาบอสตัวนั้นอีก 24 ชม.
    /// (ชื่อใหม่แทน BossQuickDeaths ที่เคยเป็น 5: ไฟล์ตั้งค่าเดิมเก็บ 5 ไว้ ชื่อใหม่เลยได้ค่าใหม่ 2 ทุกเครื่อง)</summary>
    public int BossQuickDeathLimit { get; set; } = 2;
    public int BossQuickDeathSeconds { get; set; } = 60;
    /// <summary>ถึงแมปบอสแล้วไม่เห็นบอสเลยกี่นาที (หรือเห็นแล้วหายไป 90 วิ) = บอสแชนแนลนี้ถูกล้มแล้ว/ไม่อยู่ ข้ามไปตัวถัดไป</summary>
    public int BossLostMinutes { get; set; } = 5;
    /// <summary>ถึงจุดเกิดบอสแล้วไม่เห็นบอสกี่วิ = บอสถูกล้มไปแล้ว กลับไปฟาร์มเลย (รอให้มอนรอบจุดเกิดโหลดก่อน)</summary>
    public int BossSpotGiveUpSeconds { get; set; } = 20;
    /// <summary>ล่าบอส: วาร์ปแต่ละครั้งห่างกันอย่างน้อยกี่วิ (ถึงแมปแล้วอ่านข้อมูลมอนก่อน · กันวาร์ปรัว ๆ ดูผิดปกติ)</summary>
    public int BossWarpGapSeconds { get; set; } = 10;
    /// <summary>ล้มบอสแล้วอยู่เดินเก็บของที่ดรอปไม่เกินกี่วิก่อนไปต่อ (เก็บครบก่อนก็ไปเลย) · 0 = ไม่รอ</summary>
    public int BossLootSeconds { get; set; } = 30;
    /// <summary>ระหว่างไปตีบอส กินยาแดงที่ 70% แทนจุดกินตอนฟาร์ม · จบแล้วกลับเป็นค่าเดิม</summary>
    public bool BossPotionOn { get; set; }
    /// <summary>ไปตีบอสด้วยเซ็ตในเกมที่ธาตุอาวุธเหมาะกับบอสตัวนั้น · ตรงหลายเซ็ตใช้ตามลำดับ BossSetOrder ("213" = เซ็ต 2 ดีที่สุด และเป็นเซ็ตที่กลับมาใส่เมื่อล่าจบ)</summary>
    public bool BossSetOn { get; set; }
    /// <summary>เซ็ตหลักของ v2.7.0–2.8.1 · ใช้เมื่อยังไม่เคยตั้งลำดับ</summary>
    public int BossSetMain { get; set; } = 1;
    public string BossSetOrder { get; set; } = "";
    /// <summary>ยอมเสียเหรียญถอดรูนตอนสลับเซ็ต (เซ็ตที่ใส่รูนต่างกัน)</summary>
    public bool BossSetPay { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string BossSetRank => BossSet.Orders.Contains(BossSetOrder) ? BossSetOrder : BossSet.Orders.First(o => o[0] == '0' + Math.Clamp(BossSetMain, 1, 3));
    /// <summary>ล่าบอสเฉพาะช่วงเวลา (เวลาเครื่อง HH:mm) · นอกช่วง = ไม่ไปหาบอส ฟาร์มแมปหลัก · เริ่มมากกว่าจบ = ข้ามเที่ยงคืน · เท่ากัน = ทั้งวัน</summary>
    /// <summary>ล่าบอสต่อเนื่องครบ BossRestAfterHours ชั่วโมง แล้วพักล่าบอส BossRestMinutes นาที (ฟาร์มแมปหลัก) · บอสที่กำลังตีอยู่ตีให้จบก่อน</summary>
    public bool BossRestOn { get; set; }
    public int BossRestAfterHours { get; set; } = 2;
    public int BossRestMinutes { get; set; } = 30;
    public bool BossHoursOn { get; set; }
    public string BossHoursFrom { get; set; } = "08:00";
    public string BossHoursTo { get; set; } = "00:00";

    /// <summary>"8:00" / "08:00" / "8" → เวลาในวัน · อ่านไม่ได้ = null</summary>
    public static TimeSpan? ParseClock(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (int.TryParse(s, out var h)) return h is >= 0 and <= 24 ? TimeSpan.FromHours(h % 24) : null;
        return TimeSpan.TryParseExact(s, [@"h\:mm", @"hh\:mm", @"h\.mm", @"hh\.mm"], System.Globalization.CultureInfo.InvariantCulture, out var t)
            && t < TimeSpan.FromDays(1) ? t : null;
    }

    /// <summary>ตอนนี้ (เวลาเครื่อง) อยู่ในช่วงล่าบอสไหม · ปิดช่วงเวลาไว้หรือเวลาที่ตั้งอ่านไม่ได้ = ล่าได้ตลอด</summary>
    public bool BossHoursAllow(TimeSpan timeOfDay)
    {
        if (!BossHoursOn || ParseClock(BossHoursFrom) is not { } from || ParseClock(BossHoursTo) is not { } to || from == to) return true;
        return from < to ? timeOfDay >= from && timeOfDay < to : timeOfDay >= from || timeOfDay < to;
    }
    /// <summary>
    /// จำกัดช่วงเลเวลมอน (LevelBelow/LevelAbove): แมปสำรองที่เกินช่วงจะข้าม · แมปหลักเกินช่วง = ไปฟาร์มแมปสำรองที่อยู่ในช่วงแทน
    /// · ปิด = ไปได้ทุกเลเวล (ฟาร์มกับปาร์ตี้ที่ไปแมปเลเวลสูงได้)
    /// </summary>
    public bool LevelRangeOn { get; set; } = true;
    public int LevelBelow { get; set; } = 9;
    public int LevelAbove { get; set; } = 2;

    /// <summary>HUD zone names that mean "at camp".</summary>
    public List<string> CampNames { get; set; } = ["ลานกองไฟ", "ค่ายกลางป่า", "ลานตลาด", "ลานกิลด์", "ลานฝึก", "ลานนัดพบ", "เนินดูดาว"];
    /// <summary>อยู่แคมป์/ระหว่างทางโดย AUTO ปิด รอเท่านี้ก่อนสั่งเดินทาง (เผื่อ Premium กำลังขายของแล้ววาร์ปกลับเอง)</summary>
    public int CampIdleGraceSeconds { get; set; } = 120;
    public int RouteIdleGraceSeconds { get; set; } = 45;
    /// <summary>บันทึกเลเวล/EXP/เงิน/น้ำหนัก/ยา ลง log ทุกกี่นาที</summary>
    public int ProgressLogMinutes { get; set; } = 15;

    public bool AllowWarp { get; set; } = true;
    public bool AutoLogin { get; set; } = true;
    /// <summary>Switch the Premium "warp to saved spot" off on backup maps and back on at main.</summary>
    public bool ManagePremiumWarpBack { get; set; } = true;

    public int TickSeconds { get; set; } = 3;
    /// <summary>เว้นระหว่างกดปุ่มในเกม (วินาที): สุ่มใหม่ในช่วงนี้ทุกครั้ง ไม่ให้เว้นเท่ากันเป๊ะทุกรอบ</summary>
    public double ClickDelayMinSec { get; set; } = 1.0;
    public double ClickDelayMaxSec { get; set; } = 2.0;
    /// <summary>เว้นระหว่างกดในหน้าต่างแผนที่ (M → ภูมิภาค → หมุด → วาร์ป) สุ่มในช่วงนี้ · ช้ากว่าปุ่มอื่น: เกมต้องเปิดหน้าต่าง/เลื่อนแผนที่ให้เสร็จ</summary>
    public double MapDelayMinSec { get; set; } = 1.5;
    public double MapDelayMaxSec { get; set; } = 2.5;
    /// <summary>No EXP/gold/weight change for this long while AUTO is on = stuck.</summary>
    public int StuckMinutes { get; set; } = 5;
    /// <summary>AUTO on at camp (selling/resting) is tolerated this long.</summary>
    public int CampAutoMaxMinutes { get; set; } = 10;
    /// <summary>AUTO on at an unrelated map (Premium travelling) is tolerated this long.</summary>
    public int OffTargetGraceSeconds { get; set; } = 90;
    /// <summary>Do not leave for a farm map below this HP%; rest first (arriving weak got the character killed in testing).</summary>
    public int MinTravelHpPercent { get; set; } = 70;
    /// <summary>ระหว่างเดินทาง ถ้า HP ต่ำกว่านี้และ AUTO ปิด จะเปิด AUTO ให้สู้กลับ</summary>
    public int FightBackHpPercent { get; set; } = 80;
    /// <summary>
    /// เปิด = ระหว่างเดินทาง (ไปแมปฟาร์ม/ไปหาบอส) ถ้าเลือดน้อยจะหยุดเปิด AUTO สู้มอนจนเลือดกลับมาก่อนแล้วค่อยเดินต่อ
    /// ปิด (ค่าเริ่มต้น) = ไม่หยุดสู้ กินยาแดงตามที่ตั้งไว้แล้วเดินต่อให้ถึงเร็วที่สุด
    /// </summary>
    public bool TravelFightBack { get; set; }
    /// <summary>HP ต่ำกว่านี้ (%) กินยาแดงเอง ทั้งตอนเดินทางและฟาร์ม · 0 = ปิด</summary>
    public int PotionHpPercent { get; set; } = 45;
    /// <summary>ตอนไม่ได้ฟาร์มด้วย AUTO (เดินทาง/ไปหาบอส/หน้าต่างเปิด) กินยาแดงเมื่อ HP ต่ำกว่านี้ (%) · 0 = ใช้จุดเดียวกับ AUTO (ค่าเดิม)</summary>
    public int TravelPotionHpPercent { get; set; }
    public int PotionCooldownSeconds { get; set; } = 2;
    /// <summary>ยาแดงรวมต่ำกว่านี้ = กลับไปซื้อยา · 0 = ปิด</summary>
    public int MinRedPotions { get; set; } = 40;
    public int ShopRetryMinutes { get; set; } = 10;
    /// <summary>กันตายซ้ำ ใช้ทั้งฟาร์ม ล่าบอส และดันเจี้ยน (การ์ด "กันตายซ้ำ"): แมปฟาร์มตายครบใน DeathWindowMinutes = ย้าย/พัก ·
    /// บอสตายครบในรอบเกิดเดียว = ข้ามตัวนั้น · ดันระดับเดียวไม่ผ่านครบ = เลิกลงวันนั้น</summary>
    public int MaxDeaths { get; set; } = 3;
    public int DeathWindowMinutes { get; set; } = 60;
    /// <summary>ตายครบ MaxDeaths ใน DeathWindowMinutes แล้วพักที่แคมป์ DeathRestMinutes ก่อน แล้วกลับไปฟาร์มแมปเดิม · false = ย้ายแมปตามเดิม (แมปสำรอง/แมปใหม่)</summary>
    public bool DeathRestOn { get; set; }
    public int DeathRestMinutes { get; set; } = 10;
    /// <summary>กดรีเซ็ตค่าในหน้าสรุปเมื่อไหร่: สรุปนับตั้งแต่เวลานี้ (ไฟล์ log ไม่ถูกลบ) · null = นับทั้งรอบ</summary>
    public DateTimeOffset? SummarySinceUtc { get; set; }
    /// <summary>หลังเลิกแมปหลักเพราะตายซ้ำ จะอยู่แมปสำรองนานเท่านี้</summary>
    public int MainUnsafeHours { get; set; } = 3;
    public int MaxAttemptsPerStep { get; set; } = 3;
    public int StepCooldownMinutes { get; set; } = 5;

    // ---------- ร้านลุงโกโก้ (ใช้ AUTO ฟรี ไม่พึ่ง Premium) ----------
    /// <summary>true = สั่ง Premium "ไปร้านเลย" แบบเดิม · false = แอปเดินไปขาย/ซื้อยาที่ลุงโกโก้เอง</summary>
    public bool UsePremiumShop { get; set; } = false;
    public MapRef CampMap { get; set; } = new() { Region = "ป่ากองไฟ", Name = "ค่ายกลางป่า" };
    /// <summary>กระเป๋าหนักถึงกี่ % ให้กลับไปขายของ</summary>
    public int ShopWeightPercent { get; set; } = 80;
    /// <summary>ซื้อยาเพิ่มที่ลุงโกโก้ (เหมือน AUTO Premium ของเกม)</summary>
    public bool BuyPotions { get; set; } = true;
    /// <summary>ต้มยาเองก่อนขายของ (วัสดุมอนถูกสุด 2 ชิ้น + เงินครึ่งราคา ต่อ 10 ขวด) · วัสดุไม่พอค่อยซื้อส่วนที่ขาด</summary>
    public bool BrewPotions { get; set; } = true;
    /// <summary>ต้มยาว่องไวไปพร้อมรอบต้มยา (วัสดุมอน 30 ชิ้น + 500 เหรียญ ต่อ 5 ขวด) · AUTO ของเกมดื่มให้เองเมื่อบัฟหมด</summary>
    public bool BrewSwift { get; set; }
    /// <summary>ยาว่องไวให้มีในตัวครบกี่ขวด (ขวดละ 10 นาที)</summary>
    public int BrewSwiftTo { get; set; } = 10;

    // ---------- ใบคูณ (ร้านเพชร): ใช้ใบใหม่เมื่อใบเดิมหมดเวลา ----------
    public bool UseExpBoost { get; set; }
    public bool UseJobBoost { get; set; }
    public bool UseDropBoost { get; set; }
    public bool UseBoost(string kind) => kind switch { "exp" => UseExpBoost, "job" => UseJobBoost, "drop" => UseDropBoost, _ => false };
    public void SetBoost(string kind, bool on) { if (kind == "exp") UseExpBoost = on; else if (kind == "job") UseJobBoost = on; else if (kind == "drop") UseDropBoost = on; }
    /// <summary>เก็บไว้ในกระเป๋ากี่ใบ (ชนิด → จำนวน) · ใช้เฉพาะตอนมีมากกว่านี้ · ดูจากจำนวนในกระเป๋าจริง ปิด/เปิดแอปหรือสวิตช์ก็ไม่นับใหม่ · ไม่มี/0 = ใช้จนหมด</summary>
    public Dictionary<string, int> BoostKeep { get; set; } = [];
    public int BoostKeepOf(string kind) => BoostKeep.GetValueOrDefault(kind);

    // ---------- เชื่อม 2 จอ (เล่นตี้ตามกัน) ----------
    public PartySyncMode PartySync { get; set; } = PartySyncMode.Off;
    /// <summary>ชื่อตัวละครหัวตี้ที่จะตาม · เว้นว่าง = จับหัวตี้ที่เปิดอยู่อีกจอให้อัตโนมัติ</summary>
    public string PartyLeaderName { get; set; } = "";
    /// <summary>ลองใช้ปุ่ม "วาร์ป" ในหน้า เพื่อน (กด P → เพื่อน → วาร์ป) เพื่อตามหัวตี้ก่อนวาร์ปแมปปกติ</summary>
    public bool PartyWarpViaFriend { get; set; } = true;
    /// <summary>ลูกตี้ย้าย CH ตามหัวตี้อัตโนมัติเมื่ออยู่นอก CH หัวตี้</summary>
    public bool PartyFollowChannel { get; set; } = true;
    /// <summary>หัวตี้กับลูกตี้อยู่คนละเครื่อง: เชื่อมผ่านห้องบน Cloudflare (<see cref="PartyCloud"/>) แทนไฟล์ในเครื่อง</summary>
    public bool PartyCloudOn { get; set; }
    /// <summary>(หัวตี้) ที่อยู่เซิร์ฟเวอร์ห้อง</summary>
    public string PartyCloudServer { get; set; } = "";
    /// <summary>(หัวตี้) รหัสลับสำหรับส่งสถานะ · ห้ามส่งให้ใคร เพื่อนใช้รหัสห้องที่คำนวณจากตัวนี้</summary>
    public string PartyCloudKey { get; set; } = "";
    /// <summary>(ลูกตี้) รหัสห้องที่ได้จากหัวตี้</summary>
    public string PartyCloudInvite { get; set; } = "";
    /// <summary>เปิดใช้พรีเซ็ทปาร์ตี้ + ชวน/รับตี้กลับอัตโนมัติเมื่อปาร์ตี้หลุด</summary>
    public bool PartyAutoRejoin { get; set; }
    /// <summary>(ฝั่งหัวตี้) รายชื่อลูกตี้ที่จะชวนกลับอัตโนมัติ คั่นด้วยจุลภาค เช่น "Z3ez"</summary>
    public string PartyInviteNames { get; set; } = "";
    /// <summary>พรีเซ็ทกติกาของดรอป (f=ใครเจอคนนั้นได้, t=ผลัดกันรับ, r=สุ่ม, l=หัวตี้เก็บ)</summary>
    public string PartyLootPreset { get; set; } = "t";
    /// <summary>พรีเซ็ทกติกา EXP (o=ต่างคนต่างได้, e=แบ่งเท่ากัน)</summary>
    public string PartyExpPreset { get; set; } = "e";
    /// <summary>พรีเซ็ทออโต้ในตี้ (s=แยกตี, g=เกาะกลุ่ม)</summary>
    public string PartyGroupPreset { get; set; } = "g";
    /// <summary>พรีเซ็ทรอหัวตี้ที่หลุด (วินาที): 0 / 60 / 120 / 180 / 240 / 300</summary>
    public int PartyWaitPreset { get; set; } = 180;

    // ---------- ย้าย CH เมื่อมีคนอื่นในแมปฟาร์ม ----------
    public bool ChannelHop { get; set; } = true;
    /// <summary>ย้าย CH แม้กำลังอยู่ในปาร์ตี้ (ไม่นับสมาชิกปาร์ตี้เป็นคนอื่น · นับเฉพาะคนนอกตี้)</summary>
    public bool HopAllowInParty { get; set; } = false;
    /// <summary>มีคนอื่นในแมปฟาร์มตั้งแต่กี่คน</summary>
    public int HopMinOthers { get; set; } = 1;
    /// <summary>เจอต่อเนื่องนานกี่วินาทีถึงย้าย (คนเดินผ่านไม่นับ)</summary>
    public int HopAfterSeconds { get; set; } = 60;
    /// <summary>กลับฐานแล้วรอกี่วินาทีก่อนย้าย (ให้พ้นการต่อสู้)</summary>
    public int HopWaitAtCampSeconds { get; set; } = 60;
    /// <summary>ย้ายแล้ว/ไปดูแล้วไม่มี CH ว่าง รออย่างน้อยกี่นาทีก่อนย้ายอีก (เกมให้ย้ายห่างกัน 5 นาที)</summary>
    public int HopCooldownMinutes { get; set; } = 5;
    /// <summary>ยาแดงให้ครบกี่ขวด (ขนาดที่เลือก)</summary>
    public int BuyRedTo { get; set; } = 100;
    /// <summary>เก็บยาแดงใหญ่สำรองไว้ด้วย (นอกจากยาขนาดหลัก): เกมกินยาขนาดหลักตามปกติ เลือดต่ำกว่า 30% เกมหยิบยาใหญ่เอง</summary>
    public bool RedReserveOn { get; set; } = true;
    /// <summary>จำนวนยาแดงใหญ่สำรอง (ไม่นับรวมตอนเช็กว่าต้องกลับไปซื้อยา)</summary>
    public int RedReserveLarge { get; set; } = 30;
    /// <summary>ยาฟ้าให้ครบกี่ขวด · 0 = ไม่ซื้อ</summary>
    public int BuyBlueTo { get; set; } = 100;
    /// <summary>ยาฟ้ารวมต่ำกว่านี้ = กลับไปซื้อ</summary>
    public int MinBluePotions { get; set; } = 15;
    /// <summary>เหลือเงินไว้อย่างน้อยเท่านี้หลังซื้อยา</summary>
    public int GoldReserve { get; set; } = 5000;
    /// <summary>หลังขาย ฝากของที่เหลือเข้าคลังแคมป์ทั้งหมด: อุปกรณ์ที่ไม่ได้ใส่ + วัสดุ (ของดรอป การ์ดมอน ของอาชีพเสริม เมล็ด) · คลังไม่คิดน้ำหนัก
    /// ตอนจะใช้ (ทำอาหาร ปลูกผัก ยา) แอปเบิกจากคลังก่อน ไม่พอค่อยหา/ซื้อใหม่</summary>
    public bool DepositKeptGear { get; set; } = true;
    /// <summary>ฝากการ์ด (bl_card_) เข้าคลังแคมป์ตอนกลับร้าน · แยกจาก DepositKeptGear: ปิดฝากของอื่นแต่ฝากการ์ดได้ หรือเก็บการ์ดไว้ในตัวได้
    /// null = ยังไม่เคยตั้ง: ตาม DepositKeptGear เหมือนเดิม (เดิมการ์ดฝากไปพร้อมของอื่น)</summary>
    public bool? DepositCards { get; set; }
    public int RepairBelowPercent { get; set; } = 50; // 0 = ไม่ซ่อม
    /// <summary>กลับไปร้านเมื่อไหร่ซ่อมทุกครั้ง ไม่สนความทนที่ตั้ง (ของเต็ม 100% อยู่แล้วไม่ไปหาป๋าหมูหริ่ง)</summary>
    public bool RepairEveryTrip { get; set; }
    /// <summary>ใบชุบในตัวให้เหลือเท่านี้ ที่เกินขายตอนเข้าร้าน (ล็อกไว้ในกระเป๋า = ฝากคลังแทน) · ขาดเบิกจากคลังมาเติม · 0 = ไม่ยุ่ง</summary>
    public int KeepReviveLeaves { get; set; } = 100;
    /// <summary>ขนนกไออุ่นให้มีในตัวเท่านี้ (ซื้อที่ร้านลุงโกโก้ตอนเข้าร้าน 800 coins/อัน) · หมดแรงแล้วไม่เสีย EXP 1% · 0 = ไม่ซื้อ</summary>
    public int KeepFeathers { get; set; } = 20;

    // ---------- ตัวกรองการขาย ----------
    public bool SellMonsterMaterials { get; set; } = true;
    /// <summary>ไม่ขายของจากบอส (อุปกรณ์/ชุด/หมวกบอส และวัสดุที่ดรอปจากบอสเท่านั้น) · ของที่เหลือฝากคลังตามปกติ</summary>
    public bool KeepBossItems { get; set; } = true;
    /// <summary>ไม่ขายวัสดุที่ใช้คราฟผ้าคลุม (อ่านสูตรจากเกม) ทั้งในกระเป๋าและคลัง และไม่เอาไปต้มยา</summary>
    public bool KeepCraftMats { get; set; } = true;

    // ---------- คุมราคาขายวัสดุ + ตุนคลัง + ย้ายแมปอัตโนมัติ ----------
    /// <summary>เปิดระบบขายวัสดุตาม % ราคาที่ตั้งไว้ แล้วเก็บส่วนเกินเข้าคลังจนครบจำนวน ก่อนสลับไปแมปอื่น (ปิด = ฟาร์มและขายตามปกติ)</summary>
    public bool MatQuotaOn { get; set; }
    /// <summary>ขายวัสดุแต่ละชนิดเฉพาะตอนราคารับซื้อยังได้อย่างน้อยกี่ % ของราคาเต็ม (40–100 · เช่น 80% = ขายได้ 1,400 ชิ้น/วัน, 73% = 1,750 ชิ้น/วัน)</summary>
    public int MatQuotaMinPercent { get; set; } = 80;
    /// <summary>คำนวณเพดานเก็บเข้าคลังต่อชนิดอัตโนมัติจาก % ราคา (400 + (100 - %) × 50 = โควต้า 1 วันเต็มสำหรับขายวันถัดไป)</summary>
    public bool MatQuotaStoreAuto { get; set; } = true;
    /// <summary>จำนวนชิ้นเป้าหมายในคลังต่อชนิดเมื่อปิด Auto (เช่น 2,000 ชิ้น)</summary>
    public int MatQuotaStoreCap { get; set; } = 2000;
    /// <summary>ขึ้นวันใหม่ (รีเซ็ต 00:00 น. และราคาเกมกลับมา >= 100%): เบิกวัสดุจากคลังมาขายลุงโกโก้ตามโควต้า % ของวันนั้น</summary>
    public bool MatQuotaSellFromStore { get; set; } = true;
    /// <summary>เมื่อแมปหลักเต็มโควต้า (ขายถึง % + เก็บเข้าคลังครบ) ให้สลับไปแมปสำรอง / หาแมปต่อ (ปิด = หยุดขายแล้วฝากคลังต่อที่แมปเดิม ไม่ย้ายแมป)</summary>
    public bool MatQuotaRotateMap { get; set; } = true;
    /// <summary>เมื่อแมปหลักและแมปสำรองครบโควต้า (หรือไม่ได้ตั้งแมปสำรอง) ให้หาแมปที่คุ้มค่าฟาร์มต่ออัตโนมัติ</summary>
    public bool MatQuotaAutoFindMap { get; set; } = true;
    /// <summary>หาแมปใหม่อัตโนมัติ: เลเวลมอนต่ำสุดของแมปที่จะไปฟาร์ม (ดูจาก LvMax ของมอนในแมป · เช่น 70)</summary>
    public int MatQuotaMinMonsterLv { get; set; } = 70;
    /// <summary>วัตถุดิบที่ไม่ขายแม้ขึ้นต้นด้วย mat_ (หินออฟ หินขัดเกรด)</summary>
    public List<string> KeepMaterialIds { get; set; } = ["mat_opt_stone", "mat_polish"];
    /// <summary>ขายอาวุธที่อาชีพเราใส่ไม่ได้ทั้งหมด</summary>
    public bool SellOffClassWeapons { get; set; } = true;
    /// <summary>ขายอาวุธสายเราที่ไม่ใช่ธาตุ KeepWeaponElement</summary>
    public bool SellWrongElementWeapons { get; set; } = true;
    /// <summary>fire water earth wind poison holy shadow ghost undead neutral</summary>
    public string KeepWeaponElement { get; set; } = "fire";
    /// <summary>ชุด/เครื่องประดับ: เก็บชิ้นที่มีออปชันตั้งแต่กี่แถว (ต่ำกว่านี้ขาย) · 0 = ไม่ขายชุดเลย · 5 = ขายชุดทั้งหมด</summary>
    public int KeepArmorMinRows { get; set; } = 2;
    public bool KeepLuckTop { get; set; } = true;
    /// <summary>ค่าเดิม (ก่อนมีตารางชนิด×ระดับ): ใช้ตั้งค่าเริ่มของ KeepGearKinds เท่านั้น</summary>
    public bool KeepLegendArmor { get; set; } = true;
    /// <summary>
    /// อุปกรณ์ "ชนิด|ระดับ" ที่ไม่ขายเลย เช่น "hat|legend" (ชนิด = ช่องใส่ในเกม · ระดับ = common rare epic legend fashion)
    /// null = ยังไม่เคยตั้ง: เก็บชุดระดับตำนานทุกชนิดตาม KeepLegendArmor เดิม
    /// </summary>
    public List<string>? KeepGearKinds { get; set; }
    /// <summary>อาวุธชื่อเดียวกันเก็บไว้ N ชิ้นที่ดีที่สุด (คะแนนชิ้นสูงสุด) ที่เหลือขาย ทับกฎเก็บอื่นของอาวุธ
    /// ไม่ขายเลย: ชิ้นที่ใส่อยู่/อยู่ในชุดสลับ อาวุธบอส ชิ้นที่ล็อกในเกม และชิ้นที่รอวางขายในตลาดกลาง</summary>
    public bool KeepBestWeaponOnly { get; set; }
    /// <summary>จำนวนชิ้นต่อชื่ออาวุธที่จะเก็บไว้เมื่อเปิด KeepBestWeaponOnly (1–20)</summary>
    public int KeepBestWeaponCount { get; set; } = 1;
    /// <summary>ขายอาวุธที่อยู่ในคลังด้วย (ตามกฎอาวุธทั้งหมด) · เบิกจากคลังมาขายตอนกลับแคมป์ · false = ขายเฉพาะในกระเป๋า</summary>
    public bool SellWeaponsFromStore { get; set; }
    /// <summary>ชนิดอาวุธในเกม (wtype) ที่ไม่ขายเลย ทุกระดับ ทุกสาย ทุกธาตุ เช่น "katana" "nodachi"</summary>
    public List<string> KeepWeaponTypes { get; set; } = [];
    /// <summary>อุปกรณ์ที่เลือกเก็บไว้ทีละชนิด (ค้นชื่อในแท็บ ของที่เก็บไว้) ไม่ขายเลย ไม่ว่ากฎอื่นจะว่าอย่างไร</summary>
    public List<KeptItem> KeepItems { get; set; } = [];
    /// <summary>กฎของแท็บเคลียร์ของ (เลือกของเข้าลิสต์ขายเอง ไม่เกี่ยวกับการขายอัตโนมัติตอนกลับแคมป์) · บันทึกทันทีที่แก้</summary>
    public ClearRules ClearRules { get; set; } = new();
    /// <summary>รับจดหมายเองเมื่อในกล่องมีถึง MailAutoAt ฉบับ (เต็มที่ 200)</summary>
    public bool MailAuto { get; set; }
    public int MailAutoAt { get; set; } = 180;
    /// <summary>รับอัตโนมัติแล้วลบฉบับที่อ่านและรับแล้วด้วย (ฉบับที่รับแล้วยังนับอยู่ในกล่อง)</summary>
    public bool MailAutoDelete { get; set; } = true;
    /// <summary>รับเองระหว่างฟาร์ม: เช็คอินประจำวัน · งานรายวันที่ทำครบแล้ว · รวมงานที่ต้องส่งของจากกระเป๋าหรือคลัง</summary>
    public bool DailyCheckIn { get; set; }
    public bool DailyQuests { get; set; }
    public bool DailyUseItems { get; set; }
    /// <summary>แผนอัปสเตตัส สกิล และรูน แยกตามชื่อตัวละคร</summary>
    public Dictionary<string, BuildPlan> BuildPlans { get; set; } = [];

    /// <summary>ชนิดอาวุธในเกม (wtype) กับชื่อไทยตามเกม · เรียงตามตารางในเกม</summary>
    public static readonly (string Id, string Name)[] WeaponTypes =
    [
        ("sword", "ดาบ"), ("gsword", "ดาบใหญ่"), ("spear", "หอก"), ("lance", "หอกยาว"), ("axe", "ขวาน"), ("gaxe", "ขวานยักษ์"),
        ("hammer", "ค้อนยักษ์"), ("mace", "กระบอง"), ("dagger", "มีดคู่"), ("katar", "คาทาร์"), ("bow", "ธนู"), ("xbow", "หน้าไม้"),
        ("staff", "คทา"), ("orb", "ออร์บ"), ("lantern", "ตะเกียง"), ("book", "คัมภีร์"), ("knuckle", "สนับมือ"), ("qstaff", "ไม้พลอง"),
        ("huuma", "ดาวยักษ์"), ("dsword", "ดาบคู่"), ("bell", "กระดิ่งวิญญาณ"), ("instrument", "เครื่องดนตรี"), ("whip", "แส้"),
        ("pistol", "ปืนพกคู่"), ("shotgun", "ลูกซอง"), ("scythe", "เคียวใหญ่"), ("sickle", "เคียวคู่"), ("puppet", "ไม้เชิดหุ่น"),
        ("wire", "ด้ายเหล็ก"), ("torch", "คบเพลิง"), ("katana", "คาตานะ"), ("nodachi", "โนดาจิ"),
    ];

    /// <summary>ชนิดอุปกรณ์ในเกม (ช่องใส่) เรียงตามตารางในหน้าตัวกรองการขาย</summary>
    public static readonly (string Id, string Name)[] GearSlots =
    [
        ("weapon", "อาวุธ"), ("shield", "โล่"), ("hat", "หมวก"), ("glasses", "แว่น"), ("hair", "ทรงผม"), ("top", "เสื้อ"),
        ("pants", "กางเกง+รองเท้า"), ("robe", "ชุดยาว"), ("cape", "ผ้าคลุม"), ("acc", "เครื่องประดับ"), ("tool", "เครื่องมือ"),
    ];
    /// <summary>ระดับของอุปกรณ์ (ต่ำไปสูง แล้วแฟชั่น)</summary>
    public static readonly (string Id, string Name)[] GearGrades =
        [("common", "ธรรมดา"), ("rare", "หายาก"), ("epic", "มหากาพย์"), ("legend", "ตำนาน"), ("fashion", "แฟชั่น")];

    /// <summary>"ชนิด|ระดับ" ที่ไม่ขาย (แปลงค่าเดิม "เก็บชุดระดับตำนาน" ให้ถ้ายังไม่เคยตั้งตาราง)</summary>
    public List<string> GearKeepKinds() => KeepGearKinds
        ?? (KeepLegendArmor ? GearSlots.Where(s => s.Id != "weapon").Select(s => s.Id + "|legend").ToList() : []);

    // ---------- ยา ----------
    /// <summary>smart = คำนวณขนาดยา+จุดกินจาก HP สูงสุดและ VIT · small / medium / large = บังคับขนาด</summary>
    public string PotionPlan { get; set; } = "smart"; // smart|small|medium|large
    /// <summary>แผนอัตโนมัติไม่ใช้ขนาดยาที่ฟื้นเกินที่ขาดจนเสียเปล่าเกินนี้ (%)</summary>
    public int MaxPotionWastePercent { get; set; } = 10;
    /// <summary>ฟาร์มแล้วใช้ยาแดงเกินนี้ต่อนาที = มอนเก่งเกิน เปลืองเงิน → ย้ายไปแมปมอนเวลต่ำลง (0 = ปิด)</summary>
    public double MaxPotionsPerMinute { get; set; } = 6;
    /// <summary>แมปที่ง่ายลง: มอนเวลต่ำกว่าเวลตัวละครได้ไม่เกินนี้</summary>
    public int EasierMapMaxLevelBelow { get; set; } = 10;
    /// <summary>ฟาร์มแมปละกี่นาทีถึงเอาผลวัด EXP/ชม. ไปเทียบกับแมปอื่น</summary>
    public int MapTrialMinutes { get; set; } = 20;
    /// <summary>แมปที่ตายซ้ำ/เปลืองยาเกิน/ทางไปอันตราย พักกี่นาทีก่อนกลับไปลองใหม่</summary>
    public int MapRestMinutes { get; set; } = 35;
    /// <summary>ปุ่มทดสอบ EXP: ลองฟาร์มกี่แมป แมปละกี่นาที</summary>
    public int ExpTestMaps { get; set; } = 10;
    public double ExpTestMinutes { get; set; } = MinExpTestMinutes;
    /// <summary>สั้นกว่านี้ผลแกว่งจนแยกแมปที่ใกล้กันไม่ออก</summary>
    public const double MinExpTestMinutes = 5;
    /// <summary>เมนูทดสอบแมป EXP: แมปที่ติ๊กไว้ (ทดสอบก่อนตามลำดับที่ติ๊ก) แล้วแอปเลือกที่เหลือจนครบ ExpTestMaps · ว่าง = แอปเลือกเองทั้งหมด</summary>
    public List<string> ExpTestList { get; set; } = [];
    /// <summary>แมปที่แอปเลือกเอง: true = เลเวลมอนตัวสูงสุดของแมปต้องอยู่ในช่วง ExpTestLvMin–ExpTestLvMax · false = ตามเลเวลตัวละคร</summary>
    public bool ExpTestLvOn { get; set; }
    public int ExpTestLvMin { get; set; } = 1;
    public int ExpTestLvMax { get; set; } = 99;
    /// <summary>ทดสอบเสร็จ: เอาแมปอันดับ 1 ไปตั้งเป็นแมปหลัก อันดับถัดไปเป็นแมปสำรอง (ExpTestBackups แมป)</summary>
    public bool ExpTestApply { get; set; }
    public int ExpTestBackups { get; set; } = 2;
    /// <summary>ทดสอบแมป EXP เองทุก ๆ กี่เลเวล (นับจากเลเวลตอนทดสอบครั้งล่าสุด / ตอนเปิดตัวเลือกนี้) · 0 = ปิด</summary>
    public int ExpTestEveryLv { get; set; }
    /// <summary>เมนูทดสอบแมปเงิน: ตั้งค่าแบบเดียวกับทดสอบแมป EXP แต่แยกกัน (จัดอันดับตามเงินสุทธิต่อชั่วโมง)</summary>
    public int MoneyTestMaps { get; set; } = 5;
    public double MoneyTestMinutes { get; set; } = 10;
    public List<string> MoneyTestList { get; set; } = [];
    public bool MoneyTestLvOn { get; set; }
    public int MoneyTestLvMin { get; set; } = 1;
    public int MoneyTestLvMax { get; set; } = 99;
    public bool MoneyTestApply { get; set; }
    public int MoneyTestBackups { get; set; } = 2;
    public string SpPotionPlan { get; set; } = "smart";
    /// <summary>"ดื่มยาแดงเมื่อ HP ต่ำกว่า" ใน AUTO ของเกม: 0 = ไม่ใช้ / 30 / 50 / 70 (ตัวเลือกเดียวกับในเกม)</summary>
    public int AutoHpPercent { get; set; } = 70;
    /// <summary>"ดื่มยาฟ้าเมื่อ SP ต่ำกว่า" ใน AUTO ของเกม: 0 = ปิด / 20 / 40</summary>
    public int AutoSpPercent { get; set; } = 40;

    // ----- หน้าต่าง AUTO ของเกม (แอปไปตั้งในเกมให้ ตัวเลือกเดียวกับในเกม) -----
    /// <summary>ให้แอปตั้งหน้าต่าง AUTO ของเกมตามค่าด้านล่าง</summary>
    public bool ManageGameAuto { get; set; } = true;
    /// <summary>มอนสเตอร์: ตีทุกชนิดในแมป (กด "ทั้งหมด" ทุกครั้งที่ถึงแมป) · false = ตามที่เลือกในเกม</summary>
    public bool AutoAllMonsters { get; set; } = true;
    /// <summary>"ตีบอสด้วย" ในหน้าต่าง AUTO ของเกม ตอนฟาร์มปกติ · false = ไม่ตีบอสที่เกิดในแมป (บอสที่เลือกในแท็บล่าบอส แอปล็อกเป้าให้ตีอยู่ดี)</summary>
    public bool AutoBoss { get; set; }
    /// <summary>ใช้ทุกสกิล (all) · ไม่ตีธรรมดา รอสกิลอย่างเดียว (only) · ตีธรรมดาอย่างเดียว (basic)</summary>
    public string AutoSkillMode { get; set; } = "all";
    /// <summary>ช่องสกิลที่ไม่ให้ AUTO กด เช่น "f", "2:q"</summary>
    public List<string> AutoSkillOff { get; set; } = [];
    /// <summary>"บัฟค้างไว้" ในหน้าต่าง AUTO: ติ๊กทุกบัฟที่ไม่ได้อยู่ในแถบสกิลไว้ตลอด · false = ตามที่ติ๊กไว้ในเกม</summary>
    public bool AutoKeepBuffs { get; set; } = true;
    /// <summary>ระยะล่า: map = ทั้งแมพ · near = รัศมีรอบตัว</summary>
    public string AutoRange { get; set; } = "map";
    /// <summary>รัศมีล่า (หน่วยของเกม 200–2000)</summary>
    public int AutoRadius { get; set; } = 1300;
    public bool AutoNoSteal { get; set; }
    public bool AutoGroup { get; set; }
    public bool AutoFlee { get; set; }
    public bool AutoRetaliate { get; set; } = true;
    /// <summary>ฆ่าซานต้าต้องสาปที่เห็นในแมป (ช่วงกิจกรรม) ก่อนมอนอื่น</summary>
    public bool AutoSanta { get; set; } = true;
    public bool AutoQuest { get; set; }
    public bool AutoRise { get; set; }
    public bool AutoWarpOut { get; set; }
    public bool AutoStand { get; set; }
    public bool AutoRest { get; set; }
    /// <summary>เก็บของ: fight = ตีก่อนแล้วเก็บ · near = เก็บทันที · off = ไม่เก็บ</summary>
    public string AutoLoot { get; set; } = "near";
    /// <summary>ตั้ง "ดื่มยาแดงเมื่อ HP ต่ำกว่า" ใน AUTO ของเกมให้ตรงแผนเอง</summary>
    public bool ManageGameAutoPotion { get; set; } = true;

    // ---------- งดไปแมปมอนธาตุที่กำหนด (ทั้งระบบ) ----------
    /// <summary>รายชื่อธาตุมอนในเกม (ตรงกับ MapInfo.Elements) เรียงตามความเข้าใจง่าย</summary>
    public static readonly string[] MobElements =
    [
        "ไม่มีธาตุ", "ไฟ", "น้ำ", "ลม", "ดิน", "พิษ", "ศักดิ์สิทธิ์", "มืด", "วิญญาณ", "อมตะ",
    ];
    /// <summary>เปิด = ข้ามแมปที่มีมอนธาตุใน ExcludeMobElements ทั้งระบบ (แมปสำรอง, หาแมปโควต้า, หนีบอส, เลือกแมปอัตโนมัติ, ทดสอบ EXP/เงิน)</summary>
    public bool ExcludeMobElementsOn { get; set; }
    /// <summary>ธาตุมอนที่ไม่ต้องการไปฟาร์ม (เช่น "มืด", "วิญญาณ")</summary>
    public List<string> ExcludeMobElements { get; set; } = [];

    static string NormalizeMobElement(string e) => e.Trim() == "ไร้ธาตุ" ? "ไม่มีธาตุ" : e.Trim();

    /// <summary>ธาตุของมอนในแมปที่ตรงกับรายการงดไป (null = ปิดใช้งาน, ยังไม่ได้เลือกธาตุ, ไม่มีข้อมูลธาตุ, หรือไม่ตรง)</summary>
    public string? ExcludedMobElementOf(MapInfo? map)
    {
        if (!ExcludeMobElementsOn || ExcludeMobElements.Count == 0 || map?.Elements is not { Count: > 0 } els) return null;
        foreach (var el in els)
        {
            var ne = NormalizeMobElement(el);
            if (ExcludeMobElements.Any(x => string.Equals(NormalizeMobElement(x), ne, StringComparison.OrdinalIgnoreCase)))
                return el;
        }
        return null;
    }

    /// <summary>เหตุผลสั้น ๆ เมื่อแมปมีมอนธาตุที่ตั้งงดไว้</summary>
    public string? ExcludedMobElementReason(MapInfo? map) =>
        ExcludedMobElementOf(map) is { } el ? $"มีมอนธาตุ{el} (ตั้งงดไว้)" : null;

    // ---------- เลือกแมปเองตาม EXP% ของเกม ----------
    public bool AutoPickMap { get; set; } = false;
    /// <summary>แมปที่ฟาร์มอยู่ให้ EXP ต่ำกว่านี้ (%) = หาแมปใหม่</summary>
    public int MapMinExpPercent { get; set; } = 70;
    /// <summary>แมปใหม่ต้องให้ EXP อย่างน้อยเท่านี้ (%)</summary>
    public int MapTargetExpPercent { get; set; } = 80;
    public int MapCheckMinutes { get; set; } = 30;

    // ---------- Auto Season ----------
    /// <summary>ไล่ทำเควส Season Pass ทีละข้อ (ข้อที่แอปทำได้ทำให้ ข้อที่ทำไม่ได้บอกให้ทำเองแล้วฟาร์มต่อ)</summary>
    public bool SeasonOn { get; set; }
    /// <summary>กดรับรางวัลฟรีให้เองเมื่อทำข้อเสร็จ</summary>
    public bool SeasonClaim { get; set; } = true;
    /// <summary>ข้อล้มบอส: เลือกบอสเลเวลสูงกว่าเราได้ไม่เกินเท่านี้</summary>
    public int SeasonBossLvAbove { get; set; } = 5;
    /// <summary>ตีบอสตัวเดิมไม่ลงครบกี่ครั้ง แล้วเลือดบอสยังเกิน SeasonBossGiveUpHp% = ข้ามตัวนั้น (ลองใหม่เมื่อเลเวลขึ้น)</summary>
    public int SeasonBossTries { get; set; } = 10;
    public int SeasonBossGiveUpHp { get; set; } = 50;

    // ---------- สมุดวิชามอน ----------
    /// <summary>สลับการ์ดในปุ่ม 7 / 8 เก็บแต้มจากการกดใช้ให้ครบทุกใบในแต่ละวัน แล้วใส่การ์ดประจำ</summary>
    public bool ArtRotateOn { get; set; }
    /// <summary>การ์ดประจำของปุ่ม 7 และ 8 (รหัสการ์ด) · ว่าง = ไม่ได้ตั้ง</summary>
    public string ArtMain7 { get; set; } = "";
    public string ArtMain8 { get; set; } = "";
    /// <summary>การ์ดที่ไม่ต้องเก็บแต้ม</summary>
    public List<string> ArtSkip { get; set; } = [];
    /// <summary>ตอนล่าบอสใช้การ์ดประจำ แม้ยังเก็บแต้มไม่ครบ</summary>
    public bool ArtBossMain { get; set; } = true;

    // ---------- ดันเจี้ยน ----------
    /// <summary>ลงดันเจี้ยนรายวัน (โพรงเนื้อหนาม) ให้ครบรอบฟรีทุกวัน แล้วกลับไปฟาร์ม</summary>
    public bool DungeonOn { get; set; }
    /// <summary>ระดับที่ลง: easy / normal / hard (เลเวลไม่ถึงข้ามให้เอง)</summary>
    public List<string> DungeonTiers { get; set; } = ["easy", "normal", "hard"];
    /// <summary>รอบฟรีหมดแล้วใช้ตั๋วรีดันเพิ่มได้กี่ใบต่อระดับต่อวัน (0 = ไม่ใช้ · เกมให้ได้ไม่เกิน 3)</summary>
    public int DungeonTicketsPerTier { get; set; }
    /// <summary>ก่อนออกจากแคมป์ (ฟาร์ม ล่าบอส ดันเจี้ยน) ต้องมียาแดงอย่างน้อยเท่านี้ ไม่ถึงไปซื้อก่อน · 0 = ไม่บังคับ</summary>
    public int DungeonMinRed { get; set; } = 60;
    /// <summary>ลงแดนฝันร้าย (Lv 90+) · ใช้ตั๋วเท่าเลขขั้นต่อรอบ</summary>
    public bool NightmareOn { get; set; }
    public int NightmareTier { get; set; } = 1;
    /// <summary>carnival / sea / wax / mirror · rotate = สลับฉากทุกรอบ</summary>
    public string NightmareScene { get; set; } = Dungeons.RotateScene;
    /// <summary>ลงแดนฝันร้ายวันละไม่เกินกี่รอบ</summary>
    public int NightmareRuns { get; set; } = 3;
    /// <summary>เหลือตั๋วแดนฝันร้ายไว้อย่างน้อยกี่ใบ</summary>
    public int NightmareKeepTickets { get; set; }

    // ---------- ฝึกอาชีพเสริม ----------
    /// <summary>ฝึกเลเวลอาชีพเสริมที่ฟาร์มหิ่งห้อยให้ถึงเป้าก่อน แล้วค่อยฟาร์มมอนตามปกติ (Auto Season ติดเลเวลก็ฝึกให้เองแม้ปิดอยู่)</summary>
    public bool LifeTrainOn { get; set; }
    /// <summary>เลเวลเป้าของแต่ละอาชีพ (0 = ไม่ฝึก)</summary>
    public int LifeTrainFarm { get; set; } = 10;
    public int LifeTrainMine { get; set; } = 6;
    public int LifeTrainWood { get; set; }
    public int LifeTrainFish { get; set; }

    public int LifeTrainTarget(string skill) => skill switch
    {
        "farm" => LifeTrainFarm, "mine" => LifeTrainMine, "wood" => LifeTrainWood, "fish" => LifeTrainFish, _ => 0,
    };

    // ---------- ขุดอาชีพเสริมต่อเนื่อง ----------
    /// <summary>ทำอาชีพเสริมที่เลือกไปเรื่อย ๆ โดยเลือกแมปที่ได้ EXP สูงสุดก่อน (หมดแล้วย้าย CH / ติดคูลดาวน์กลับแมปหลักรอ)</summary>
    public bool LifeFarmOn { get; set; }
    /// <summary>อาชีพที่ขุดต่อเนื่อง: mine / wood / fish / farm</summary>
    public string LifeFarmSkill { get; set; } = "mine";
    /// <summary>เลเวลเป้าหมายของการขุดอาชีพเสริม (0 = ทำต่อเนื่องไม่จำกัด)</summary>
    public int LifeFarmTargetLv { get; set; }

    /// <summary>เปิดหน้าเกมนานเกิน BrowserRestartHours = ปิด-เปิดเบราว์เซอร์ใหม่ (ทำตอนยืนในแคมป์เท่านั้น) กันหน่วยความจำบวมจนเกมกระตุก/ค้าง</summary>
    public bool BrowserRestartOn { get; set; } = true;
    public int BrowserRestartHours { get; set; } = 5;

    /// <summary>หน้าต่างเล็กลอยตอนแอปถูกบังหรือย่ออยู่ · ตำแหน่งที่ลากไว้ล่าสุด (null = มุมขวาบน)</summary>
    public bool MiniWindowOn { get; set; } = true;
    public double? MiniLeft { get; set; }
    public double? MiniTop { get; set; }
    /// <summary>เด้งแจ้งเตือนของ Windows เมื่อฟาร์มมีปัญหา</summary>
    public bool AlertsOn { get; set; } = true;

    /// <summary>ชื่อของแอปชุดนี้ (เปิดหลายชุดคนละไอดี): โชว์ที่หัวหน้าต่าง หน้าต่างเล็ก และแจ้งเตือน · ว่าง = ไม่โชว์</summary>
    public string InstanceName { get; set; } = "";

    public int CdpPort { get; set; } = 9333;
    /// <summary>โฟลเดอร์โปรไฟล์ Edge ที่ล็อกอินเกมไว้ (ว่าง = โปรไฟล์ของแอป)</summary>
    public string? EdgeProfileDir { get; set; }
    public string EdgePath { get; set; } = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
    /// <summary>การ์ดจอที่ใช้เปิดเบราว์เซอร์เกม: ว่าง = การ์ดแยก (ถ้ามี) · "auto" = ให้ Windows เลือก · อื่น ๆ = รหัสการ์ด เช่น 10DE:1C20</summary>
    public string? BrowserGpu { get; set; }
    public string GameUrl { get; set; } = "https://play.nightcamp.app";
    public int MinViewportWidth { get; set; } = 700;

    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;

    public LogOptions Log { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings();
        s.ExpTestMinutes = Math.Max(s.ExpTestMinutes, MinExpTestMinutes); // ตั้งไว้ก่อนมีขั้นต่ำ
        return s;
    }

    public void Save(string path) => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
}

public static class AtomicFile
{
    /// <summary>Write to a temp file, flush to disk, then replace the target in one rename.</summary>
    public static void WriteAllText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
        {
            sw.Write(content);
            sw.Flush();
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}
