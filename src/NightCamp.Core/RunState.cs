using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightCamp.Core;

public enum FarmGoal { Main, Backup }

public sealed class BoostHold
{
    public DateTimeOffset At { get; set; }
    public int HaveBefore { get; set; }
    /// <summary>ใบออกจากกระเป๋าแล้ว: อย่างน้อยถึงเวลานี้ (กดตอน At + 30 นาที)</summary>
    public DateTimeOffset? Until { get; set; }
}

public enum ExpectKind { ScreenLeaves, SelectedChanges, AutoIs, MapIs, HpAbove, RedAtLeast, AtCamp, PageLoaded }

/// <summary>A command that was sent and is waiting for its on-screen confirmation.</summary>
public sealed class PendingStep
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public ExpectKind Expect { get; set; }
    public string? Arg { get; set; }
    public DateTimeOffset IssuedUtc { get; set; }
    public DateTimeOffset ExpectByUtc { get; set; }
    public int Attempt { get; set; }
}

public sealed class ProgressSnapshot
{
    public string? Map { get; set; }
    public double? Exp { get; set; }
    public long? Gold { get; set; }
    public int? Weight { get; set; }
    public int? Level { get; set; }

    public static ProgressSnapshot From(Observation o) =>
        new() { Map = o.MapName, Exp = o.ExpPercent, Gold = o.Gold, Weight = o.Weight, Level = o.Level };

    public bool ProgressedTo(Observation o) =>
        (o.ExpPercent is { } e && Exp is { } e0 && Math.Abs(e - e0) > 0.0001) ||
        (o.Gold is { } g && Gold is { } g0 && g != g0) ||
        (o.Weight is { } w && Weight is { } w0 && w != w0) ||
        (o.Level is { } l && Level is { } l0 && l != l0);
}

/// <summary>Recovery state that must survive an app restart. Saved atomically on every change.</summary>
public sealed class RunState
{
    public int Version { get; set; } = 1;
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset StartedUtc { get; set; }
    /// <summary>ข้อมูลนี้เป็นของตัวละครไหน · null = ยังไม่เคยเห็นตัวในเกม หรือไฟล์จากเวอร์ชันก่อน</summary>
    public string? Character { get; set; }
    /// <summary>ช่องตัวละครในตั้งค่าตอนแอปกดเข้าเกมด้วยตัวนี้ · ตั้งค่ายังเป็นช่องเดิม = ยังต้องการตัวนี้ แม้ลำดับในหน้าเลือกตัวจะเลื่อน (ลบ/สร้างตัวอื่น)</summary>
    public int? CharacterSlot { get; set; }

    public FarmGoal Goal { get; set; } = FarmGoal.Main;
    /// <summary>ชื่อแมปหลักรอบก่อน (ถ้าผู้ใช้เปลี่ยนแมปหลักระหว่างฟาร์มสำรอง → กลับไปฟาร์มแมปหลักใหม่ทันที)</summary>
    public string? LastMainMap { get; set; }
    /// <summary>แมปที่วาร์ปไปแล้วเกมพาไปลงโซนข้างเคียง: ชื่อแมป → โซนที่ลง (ฟาร์มที่โซนนั้นเลย ไม่เดินต่อ)</summary>
    public Dictionary<string, string> WarpLanding { get; set; } = [];
    /// <summary>ใบคูณที่เพิ่งกดใช้: กันกดซ้ำตอนเกมยังไม่ขึ้นเวลา (แบบ AUTO Premium)</summary>
    public Dictionary<string, BoostHold> BoostHolds { get; set; } = [];
    public string? GoalReason { get; set; }
    public int BackupIndex { get; set; }
    /// <summary>ไปแมปสำรองเพราะแมปหลักเลเวลมอนเกินช่วงที่ตั้ง (กลับแมปหลักเองเมื่อเข้าช่วง)</summary>
    public bool MainOffLevel { get; set; }
    public DateTimeOffset? BackupStartedUtc { get; set; }
    public DateTimeOffset? BackupDeadlineUtc { get; set; }
    public DateTimeOffset? MainReturnOrderedUtc { get; set; }
    /// <summary>กำลังหลบบอสไปฟาร์มแมปอื่นชั่วคราว (null = ฟาร์มตามรอบปกติ) · เวลาที่ตายในแมปที่หลบไป</summary>
    public BossDetour? Avoid { get; set; }
    public List<DateTimeOffset> AvoidDeaths { get; set; } = [];

    public PendingStep? Pending { get; set; }
    public Dictionary<string, int> Attempts { get; set; } = [];
    public DateTimeOffset? CooldownUntilUtc { get; set; }
    public string? StuckStep { get; set; }
    public string? StuckReason { get; set; }

    public string? FarmingMap { get; set; }
    public DateTimeOffset? FarmingSinceUtc { get; set; }
    /// <summary>แมปที่เพิ่งฟาร์มอยู่ก่อนออกมา (ยังนับเป็นแมปฟาร์มของเรา แม้เพิ่งเอาออกจากตั้งค่า) · ถึงแคมป์/เริ่มฟาร์มแมปใหม่ = ลืม</summary>
    public string? LeftFarmMap { get; set; }
    public ProgressSnapshot? Baseline { get; set; }
    public DateTimeOffset? LastProgressUtc { get; set; }

    public bool Disconnected { get; set; }
    public DateTimeOffset? CampAutoSinceUtc { get; set; }
    public DateTimeOffset? IdleSinceUtc { get; set; }
    public DateTimeOffset? LastProgressLogUtc { get; set; }
    public DateTimeOffset? LastShopUtc { get; set; }
    /// <summary>เห็นหน้าเลือกตัวแบบต่อเซิร์ฟเวอร์ไม่ได้ตั้งแต่เมื่อไหร่ (ใช้รีโหลดหน้าเกมเป็นระยะ)</summary>
    public DateTimeOffset? ServerDownSinceUtc { get; set; }
    /// <summary>รีโหลดหน้าเกมไปกี่ครั้งแล้วระหว่างต่อเซิร์ฟเวอร์ไม่ได้รอบนี้ (ครบ 3 ครั้ง = เว้นทีละ 30 นาที)</summary>
    public int ServerDownReloads { get; set; }
    /// <summary>เห็นหน้าเลือกตัวแบบปุ่มเข้าเล่นล็อก (เกมกำลังเข้าเกม/ต่อกลับเอง) ตั้งแต่เมื่อไหร่ · ค้างนานเกิน = รีโหลดหน้าเกม</summary>
    public DateTimeOffset? EnteringSinceUtc { get; set; }
    /// <summary>รีโหลดหน้าเกมไปกี่ครั้งแล้วเพราะปุ่มเข้าเล่นล็อกค้าง (นับใหม่เมื่อเข้าเกมได้)</summary>
    public int EnteringReloads { get; set; }
    /// <summary>ยาแดงตอนออกไปร้านรอบล่าสุด (ถ้าเพิ่มขึ้นแปลว่าซื้อได้ ไม่ต้องรอเวลาลองใหม่)</summary>
    public int? RedAtShop { get; set; }
    /// <summary>เพิ่งกลับจากร้าน: รอบถัดไปเช็กว่าเหตุที่ไปร้านหายแล้วไหม (หายแล้ว = ไม่ต้องรอเวลาลองใหม่)</summary>
    public bool ShopAfterCheck { get; set; }
    /// <summary>เริ่มเจอคนอื่นในแมปฟาร์มเมื่อไหร่ / เห็นครั้งล่าสุด (ระบบย้าย CH)</summary>
    public DateTimeOffset? CrowdSinceUtc { get; set; }
    public DateTimeOffset? CrowdLastUtc { get; set; }
    /// <summary>ย้าย CH (หรือไปดูแล้วไม่มี CH ว่าง) ครั้งล่าสุด</summary>
    public DateTimeOffset? LastHopUtc { get; set; }
    public DateTimeOffset? OffTargetSinceUtc { get; set; }
    public bool DeadNoted { get; set; }
    public int? RestLastHp { get; set; }
    public DateTimeOffset? RestLastRiseUtc { get; set; }
    public List<DateTimeOffset> Deaths { get; set; } = new();
    /// <summary>ตายเพราะระบบ (AUTO ไม่ทำงาน: เปิดไม่ติด/ของหนักจน AUTO หยุด) ไม่นับเป็นความผิดของแมป</summary>
    public List<DateTimeOffset> SystemDeaths { get; set; } = new();
    /// <summary>กำลังเดินไปแมปที่ยังไม่เคยไป (วาร์ปตรงไม่ได้)</summary>
    public string? WalkTo { get; set; }
    public string? WalkToId { get; set; }
    public DateTimeOffset? WalkSinceUtc { get; set; }
    /// <summary>ตารางบอสล่าสุดที่อ่านจากเกม (โชว์ในแอปตอนหยุดอยู่ได้)</summary>
    public List<BossInfo>? BossList { get; set; }
    public DateTimeOffset? BossListUtc { get; set; }
    /// <summary>เซ็ตในเกมที่อ่านล่าสุด (โชว์ในแท็บล่าบอส) · เปลี่ยนทั้งก้อน ไม่แก้ของเดิม</summary>
    public List<WeaponSet>? WeaponSets { get; set; }
    /// <summary>แอปสลับเซ็ตไปตีบอสแล้วยังไม่ได้กลับมาใส่เซ็ตหลักที่แมปฟาร์ม</summary>
    public bool BossSetAway { get; set; }
    /// <summary>บอสที่ตัวละครนี้ล้มแล้วกี่ครั้ง (ตาม BossId) อ่านล่าสุดจากเกม · null = ยังไม่เคยอ่านได้ · เปลี่ยนทั้งก้อน ไม่แก้ของเดิม (หน้าจออ่านอยู่อีกเธรด)</summary>
    public Dictionary<string, BossKill>? BossKills { get; set; }
    /// <summary>ค่าพลังบอสจากวิกิของเกม (ตาม BossId) · WikiAt = วันที่วิกิอัปเดตข้อมูล · BossWikiUtc = ตอนที่แอปอ่าน</summary>
    public Dictionary<string, BossWiki>? BossWiki { get; set; }
    public DateTimeOffset? WikiAt { get; set; }
    public DateTimeOffset? BossWikiUtc { get; set; }
    /// <summary>ข้อมูลทุกแมปจากเกม (EXP% ตามเลเวลตอนอ่าน แพ้ธาตุ เงื่อนไขเข้า) · เลเวลตอนอ่าน</summary>
    public List<MapInfo>? MapBook { get; set; }
    /// <summary>เลเวลอาชีพเสริมที่อ่านล่าสุด (wood / mine / fish / farm / cook)</summary>
    public Dictionary<string, int> LifeLv { get; set; } = [];
    /// <summary>ข้อ Season ติดเลเวลอาชีพ: ฝึกอาชีพนี้ให้ถึงก่อน (อ่านเมื่อ LifeNeedUtc)</summary>
    public LifeNeed? LifeNeed { get; set; }
    public DateTimeOffset? LifeNeedUtc { get; set; }
    public DateTimeOffset? MapBookUtc { get; set; }
    public int? MapBookLv { get; set; }
    /// <summary>รูปแบบรายชื่อแมปที่อ่านไว้ (ไม่ตรง Engine.MapBookVersion = อ่านจากหน้าเกมใหม่ครั้งเดียว)</summary>
    public int MapBookVer { get; set; }
    /// <summary>บอสที่กำลังล่า (key) และรอบเกิดของมัน</summary>
    public string? BossKey { get; set; }
    public DateTimeOffset? BossRound { get; set; }
    public DateTimeOffset? BossArriveUtc { get; set; }
    public DateTimeOffset? BossSeenUtc { get; set; }
    public bool BossEverSeen { get; set; }
    /// <summary>ลูกตี้ทำตามแผนของส่วนเสริมอยู่ (ไว้แสดงผล)</summary>
    public bool FollowsPlan { get; set; }
    /// <summary>เลือดบอส (%) ตอนเห็นครั้งล่าสุดในการล่ารอบนี้ (null = อ่านไม่ได้)</summary>
    public int? BossLastHp { get; set; }
    /// <summary>ถึงจุดเกิด (หรือแมปของบอสที่เดินไปมา) แล้วยังไม่เห็นบอสตั้งแต่เมื่อไหร่</summary>
    public DateTimeOffset? BossLookSinceUtc { get; set; }
    /// <summary>ถึงจุดเกิดบอสครั้งแรกแล้วไม่เห็นบอสเมื่อไหร่ (ไม่ล้างตอน AUTO พาออกห่างแล้วเดินกลับ ไม่งั้นเดินวนหาไม่จบ)</summary>
    public DateTimeOffset? BossSpotUtc { get; set; }
    /// <summary>บอส "ย่าน": กำลังดูแมปที่เท่าไหร่ในย่าน (ตามลำดับโอกาสเกิด)</summary>
    public int BossAreaIndex { get; set; }
    /// <summary>บอสที่ข้าม (ตายบ่อย/ไม่เจอ/ล้มแล้ว) → ข้ามถึงเวลานี้ (จบรอบเกิดนั้น)</summary>
    public Dictionary<string, DateTimeOffset> BossSkip { get; set; } = [];
    /// <summary>ตายไวติดกัน / ตายรวม กับบอสแต่ละตัวในรอบเกิดนี้</summary>
    public Dictionary<string, int> BossQuickDeaths { get; set; } = [];
    public Dictionary<string, int> BossDeaths { get; set; } = [];

    // ---------- สมุดวิชามอน ----------
    /// <summary>สมุดวิชามอนที่อ่านล่าสุด (โชว์ในแอปตอนหยุดอยู่ได้)</summary>
    public ArtBook? Arts { get; set; }
    public DateTimeOffset? ArtsUtc { get; set; }
    /// <summary>การ์ดที่กดแล้วแต้มไม่ขึ้น พักไว้จนขึ้นวันใหม่ · เปลี่ยนทั้งก้อน ไม่แก้ในที่เดิม</summary>
    public List<string> ArtStalled { get; set; } = [];

    // ---------- ดันเจี้ยน ----------
    /// <summary>รอบและตั๋วดันเจี้ยนที่อ่านล่าสุดจากเกม</summary>
    public DungeonInfo? Dungeon { get; set; }
    public DateTimeOffset? DungeonUtc { get; set; }
    /// <summary>รอบที่กำลังลงอยู่ · null = ไม่ได้อยู่ในดัน</summary>
    public DungeonRun? DungeonRun { get; set; }
    /// <summary>วันของเกม (เวลาไทย) ที่ DungeonToday นับอยู่ · ผลตามระดับ easy/normal/hard/nightmare</summary>
    public string? DungeonDay { get; set; }
    public Dictionary<string, DungeonTally> DungeonToday { get; set; } = [];

    // ---------- Auto Season ----------
    /// <summary>Season Pass ที่อ่านล่าสุด (โชว์ในแอปแม้ไม่ได้ฟาร์มอยู่)</summary>
    public SeasonInfo? Season { get; set; }
    public DateTimeOffset? SeasonUtc { get; set; }
    /// <summary>บอสที่ Auto Season เลือกให้ล่าตอนนี้ (ไว้นับครั้งที่ตีไม่ลง)</summary>
    public string? SeasonBossKey { get; set; }
    /// <summary>ข้อและความคืบหน้าตอนเริ่มไล่บอสตัวนี้ (ไม่ขยับ = ยังล้มไม่ได้)</summary>
    public SeasonMark? SeasonBossHave { get; set; }
    /// <summary>ตีบอสตัวนี้ไม่ลงมาแล้วกี่ครั้ง (ตาย/หมดรอบเกิดทั้งที่บอสยังอยู่)</summary>
    public Dictionary<string, int> SeasonBossTries { get; set; } = [];
    /// <summary>เลือดบอส (%) ที่เห็นล่าสุดตอนตี</summary>
    public Dictionary<string, int> SeasonBossHp { get; set; } = [];
    /// <summary>บอสที่ตีไม่ไหว → เลเวลเราตอนนั้น (เลเวลขึ้นแล้วลองใหม่)</summary>
    public Dictionary<string, int> SeasonBossGaveUp { get; set; } = [];
    /// <summary>ข้อที่บอกให้ทำเองไปแล้ว (บอกครั้งเดียวต่อข้อ)</summary>
    public int? SeasonHandToldNo { get; set; }
    /// <summary>จุดฟาร์มอาชีพเสริมทุกแมปที่อ่านจากเกม</summary>
    public List<LifeSpot>? LifeSpots { get; set; }
    public DateTimeOffset? LifeSpotsUtc { get; set; }
    /// <summary>แมปที่กำลังทำอาชีพเสริมอยู่ (เช่น homefarm หรือแมปขุดแร่)</summary>
    public string? LifeMapId { get; set; }
    /// <summary>ติดคูลดาวน์ย้าย CH หลังจุดฟาร์มหมด: กลับไปฟาร์มแมปหลักจนถึงเวลานี้</summary>
    public DateTimeOffset? LifeHopCooldownUntilUtc { get; set; }
    /// <summary>Auto Season: อาชีพเสริมที่ตัวทำงานในเกมทำอยู่ (wood/mine/fish/farm) · null = ไม่ได้ทำ</summary>
    public string? LifeJob { get; set; }
    public DateTimeOffset? LifeSinceUtc { get; set; }
    /// <summary>สถานะล่าสุดจากตัวทำงานในเกม (โชว์บนแดชบอร์ด)</summary>
    public string? LifeNote { get; set; }
    /// <summary>เปิด AUTO ไม่ติดครั้งล่าสุด</summary>
    public DateTimeOffset? AutoFailUtc { get; set; }
    /// <summary>พักที่แคมป์หลังตายซ้ำ ถึงเวลานี้แล้วกลับไปฟาร์มเอง (แทนการหยุดถาวร)</summary>
    public DateTimeOffset? RestUntilUtc { get; set; }
    /// <summary>รอบล่าบอสต่อเนื่อง: เริ่มเมื่อไหร่ และล่าล่าสุดเมื่อไหร่ (ว่างนานเท่าเวลาพัก = เริ่มนับใหม่)</summary>
    public DateTimeOffset? BossStreakStartUtc { get; set; }
    public DateTimeOffset? BossStreakLastUtc { get; set; }
    /// <summary>พักล่าบอสถึงเวลานี้ (ยังฟาร์มตามปกติ)</summary>
    public DateTimeOffset? BossRestUntilUtc { get; set; }
    /// <summary>รอบเกิดที่ตัวนับการตายของบอสแต่ละตัวนับอยู่: พักไปแล้วกลับมาตีรอบเดิม นับต่อจากเดิม</summary>
    public Dictionary<string, DateTimeOffset?> BossDeathRound { get; set; } = [];
    public string? RestReason { get; set; }
    /// <summary>พักจบแล้วเริ่มใหม่ที่แมปหลัก</summary>
    public bool RestToMain { get; set; }
    public int RestCount { get; set; }
    public DateTimeOffset? LastRestUtc { get; set; }
    public DateTimeOffset? LastPotionUtc { get; set; }
    public bool NoPotionWarned { get; set; }
    /// <summary>ห้ามกลับแมปหลักจนถึงเวลานี้ (ตายซ้ำระหว่างไปแมปหลัก)</summary>
    public DateTimeOffset? MainUnsafeUntilUtc { get; set; }
    /// <summary>หยุดกดทั้งหมดเพราะตายซ้ำในแมปสำรองด้วย</summary>
    public string? HaltReason { get; set; }

    /// <summary>แมปหลักที่แอปเลือกเองจาก EXP% ของเกม (null = ใช้แมปหลักในการตั้งค่า)</summary>
    public MapRef? AutoMain { get; set; }
    public int? AutoMainExp { get; set; }
    public DateTimeOffset? LastMapCheckUtc { get; set; }
    public int? LastMapCheckLevel { get; set; }
    /// <summary>แมปที่ตายซ้ำ ห้ามเลือกจนถึงเวลานี้</summary>
    public Dictionary<string, DateTimeOffset> RejectedMaps { get; set; } = [];
    /// <summary>ค่า "ดื่มยาแดงเมื่อ HP ต่ำกว่า" ที่ตั้งใน AUTO ของเกมไปแล้ว</summary>
    public double? AppliedAutoHp { get; set; }
    public double? AppliedAutoSp { get; set; }
    /// <summary>ค่า AUTO ของเกมที่ตั้งไปแล้ว (เทียบกับค่าในแอป) และแมปล่าสุดที่กด "มอนทั้งหมด"</summary>
    public string? AppliedGameAuto { get; set; }
    public string? AllMonstersMap { get; set; }
    public DateTimeOffset? LastGameAutoTryUtc { get; set; }
    /// <summary>แมปเปลืองยาเกิน: ให้เลือกแมปที่มอนเวลต่ำกว่านี้ (ล้างเมื่อเลเวลขึ้น)</summary>
    public int? EasierThanLv { get; set; }
    public int? EasierSetAtLevel { get; set; }
    public string? CostMap { get; set; }
    public DateTimeOffset? CostSinceUtc { get; set; }
    /// <summary>มอนเวลต่ำสุดของแมปที่แอปเลือก (จากแผนที่)</summary>
    public int? AutoMainLvMin { get; set; }
    /// <summary>ผลวัดจริงต่อแมป (EXP/ชม., ยา/นาที, เงิน/ชม.)</summary>
    public Dictionary<string, MapStat> MapStats { get; set; } = [];
    public DateTimeOffset? LastTrialCheckUtc { get; set; }
    /// <summary>ต้องสู้กลับระหว่างทางไปแมปนี้กี่ครั้งแล้ว (ทางไปอันตราย → เลิกไปแมปนี้ ไม่วาร์ปวน)</summary>
    public string? FightBackTarget { get; set; }
    public List<DateTimeOffset> FightBacks { get; set; } = [];

    // ---- ทดสอบ EXP / ทดสอบเงิน: พาไปฟาร์มทีละแมปสั้น ๆ แล้ววัดผลจริง ----
    public List<MapInfo>? TestQueue { get; set; }
    /// <summary>รอบที่กำลังทดสอบเป็นทดสอบแมปเงิน (จัดอันดับตามเงินสุทธิ ผลเก็บใน moneytest.json) · false = ทดสอบแมป EXP</summary>
    public bool TestMoney { get; set; }
    /// <summary>ทดสอบเงิน: ทรัพย์รวม (เหรียญ + ของดรอป + ยา) และมูลค่าของดรอป ตอนเริ่มจับเวลา / ช่วงที่วัดไปแล้ว / ล่าสุดที่เห็นในแมป</summary>
    public long? TestStartWorth { get; set; }
    public long? TestStartLoot { get; set; }
    public long TestBankWorth { get; set; }
    public long TestBankLoot { get; set; }
    public long? TestLastWorth { get; set; }
    public long? TestLastLoot { get; set; }
    public int TestIndex { get; set; }
    public DateTimeOffset? TestLegStartUtc { get; set; }
    public DateTimeOffset? TestMeasureSinceUtc { get; set; }
    /// <summary>ถึงแมปทดสอบ + AUTO เปิดเมื่อไหร่ (รอ 20 วิให้ AUTO เริ่มตี/กินยาเติมเลือดหลังวาร์ปก่อน แล้วค่อยเริ่มจับเวลา)</summary>
    public DateTimeOffset? TestArriveUtc { get; set; }
    public int TestStartLv { get; set; }
    public double TestStartExp { get; set; }
    public int? TestStartRed { get; set; }
    public long? TestStartGold { get; set; }
    /// <summary>ช่วงที่จับเวลาไปแล้วก่อนออกจากแมป (กลับไปร้าน ฯลฯ): ถึงแมปอีกรอบจับเวลาต่อจากนี้ ไม่เริ่มนับใหม่</summary>
    public double TestBankMin { get; set; }
    public double TestBankExp { get; set; }
    public int TestBankRed { get; set; }
    public long TestBankGold { get; set; }
    /// <summary>ค่าล่าสุดตอนยังอยู่ในแมปทดสอบ (ตอนรู้ว่าออกจากแมป ค่าในตัวเปลี่ยนไปแล้วจากการขาย/ซื้อยา)</summary>
    public DateTimeOffset? TestLastUtc { get; set; }
    public int TestLastLv { get; set; }
    public double TestLastExp { get; set; }
    public int? TestLastRed { get; set; }
    public long? TestLastGold { get; set; }
    /// <summary>ไม่เห็นตัวละครในแมปทดสอบนานกว่านี้ = ช่วงนั้นไม่นับ (ปกติแอปดูเกมทุก TickSeconds)</summary>
    public static TimeSpan TestGap(int tickSeconds) => TimeSpan.FromSeconds(Math.Max(60, tickSeconds * 3));
    /// <summary>เวลาที่วัดไปแล้วของแมปนี้ นับถึงครั้งล่าสุดที่เห็นว่าอยู่ในแมป (พัก/ย่อเกมอยู่ เวลาไม่เดิน)</summary>
    public double TestMeasuredMinutes(DateTimeOffset now) => TestBankMin
        + (TestMeasureSinceUtc is { } s ? ((TestLastUtc is { } la && now - la > TimeSpan.FromSeconds(20) ? la : now) - s).TotalMinutes : 0);
    public List<TestResult> TestResults { get; set; } = [];
    /// <summary>ทดสอบเองทุก X เลเวล: นับจากเลเวลนี้ (ทดสอบครั้งล่าสุด หรือตอนเปิดตัวเลือก) · null = ยังไม่เริ่มนับ</summary>
    public int? ExpTestAutoBaseLv { get; set; }
    /// <summary>กำลังให้บอทล่ามอนพาไปแมปใหม่ (AUTO ไม่ได้สู้ระหว่างทาง: แอปกินยาเอง ห้ามกดสู้กลับขัด)</summary>
    public bool BotTravel { get; set; }
    public DateTimeOffset? LastAutoPotionTryUtc { get; set; }
    /// <summary>มาถึงแมปใหม่แล้ว ต้องติ๊ก "มอนทั้งหมด" ใน AUTO (บอทล่ามอนเลือกไว้ตัวเดียว)</summary>
    public bool NeedAllMonsters { get; set; }
    public string? LastShopResult { get; set; }

    // ---------- โหมดคุมโควต้าวัสดุ + ตุนคลัง + ย้ายแมป ----------
    /// <summary>แมปฟาร์มที่ระบบเลือกให้อัตโนมัติ (เมื่อแมปหลักและแมปสำรองครบโควต้าแล้ว)</summary>
    public MapRef? QuotaMap { get; set; }
    /// <summary>ฟาร์มแมปสำรองอยู่เพราะแมปหลักครบโควต้า (ไม่กลับแมปหลักก่อนครบวันหรือปรับค่า)</summary>
    public bool QuotaBackup { get; set; }
    /// <summary>วันของตลาดล่าสุดที่เห็น (market.day) · เปลี่ยนวันเมื่อไหร่รีเซ็ตแมปกลับไปเช็กแมปหลัก</summary>
    public int? QuotaDay { get; set; }
    /// <summary>วันล่าสุดที่เบิกวัสดุจากคลังมาขายตอนขึ้นวันใหม่แล้ว (ไม่เบิกวนซ้ำในวันเดียวกัน)</summary>
    public int? QuotaSoldDay { get; set; }
    /// <summary>เวอร์ชันตรรกะ QuotaSoldDay (ใช้ล้าง QuotaSoldDay เก่าที่ล็อกไว้ก่อนขายคลังครบใน v2.5.1)</summary>
    public int QuotaSoldVer { get; set; }
    /// <summary>สรุปสถานะโควต้าของแมปปัจจุบัน (แสดงบนแอป)</summary>
    public string? QuotaNote { get; set; }
    /// <summary>รหัสธุรกรรมเงิน (mail_claim / vault_coin) ที่บันทึกเข้า log แล้ว เพื่อไม่ให้นับซ้ำข้ามการเปิด-ปิดแอป</summary>
    public HashSet<string> SeenMoneyKeys { get; set; } = [];

    [JsonIgnore] public string? LastSavedJson { get; set; }
}

/// <summary>มอนและของดรอปทุกแมป (ช่องค้นหาในหน้าแมป) · เก็บแยกไฟล์ ไม่ให้ state.json ที่เขียนทุกรอบใหญ่ขึ้น</summary>
public sealed class MonBook
{
    public DateTimeOffset At { get; set; }
    public List<MonEntry> Mons { get; set; } = [];
}

/// <summary>ค่าพลังบอสจากวิกิของเกม เก็บแยกจาก state.json (ขึ้นคืนใหม่ไม่หาย ไม่ต้องขอซ้ำ)</summary>
public sealed class BossWikiBook
{
    public DateTimeOffset At { get; set; }
    public DateTimeOffset? WikiAt { get; set; }
    public List<BossWiki> Bosses { get; set; } = [];
}

public static class BossWikiStore
{
    public static string PathNextTo(string statePath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(statePath) ?? ".", "bosswiki.json");

    public static BossWikiBook? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BossWikiBook>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return null; }
    }

    public static void Save(string path, BossWikiBook book)
    {
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(book)); } catch (IOException) { }
    }
}

public static class MonBookStore
{
    public static string PathNextTo(string statePath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(statePath) ?? ".", "monbook.json");

    public static MonBook? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<MonBook>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return null; }
    }

    public static void Save(string path, MonBook book)
    {
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(book)); } catch (IOException) { }
    }
}

public sealed class StateStore(string path)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Path { get; } = path;

    public RunState? Load()
    {
        if (!File.Exists(Path)) return null;
        try
        {
            var json = File.ReadAllText(Path);
            var s = JsonSerializer.Deserialize<RunState>(json, Json);
            if (s != null) s.LastSavedJson = json;
            return s;
        }
        catch (JsonException)
        {
            File.Move(Path, Path + ".bad-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
            return null;
        }
    }

    /// <summary>Returns true if something changed and was written.</summary>
    public bool SaveIfChanged(RunState s)
    {
        var json = JsonSerializer.Serialize(s, Json);
        if (json == s.LastSavedJson) return false;
        AtomicFile.WriteAllText(Path, json);
        s.LastSavedJson = json;
        return true;
    }

    public void Delete()
    {
        if (File.Exists(Path)) File.Delete(Path);
    }

    /// <summary>ไฟล์ของตัวละครที่ไม่ได้เล่นอยู่: data\chars\ชื่อ-รหัส\ (รหัสกันชื่อที่ใช้เป็นชื่อโฟลเดอร์ไม่ได้แล้วซ้ำกัน)</summary>
    public static string CharacterDir(string statePath, string name)
    {
        var safe = string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8];
        return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(statePath) ?? ".", "chars", safe + "-" + id);
    }

    /// <summary>ไฟล์ที่เปลี่ยนตามตัวละคร (ชื่อเดียวกันทั้งตอนใช้อยู่และตอนเก็บ)</summary>
    (string Live, string File)[] CharacterFiles => [(ExpTestStore.PathNextTo(Path), "exptest.json"), (ExpTestStore.MoneyPathNextTo(Path), "moneytest.json"), (DpsStore.PathNextTo(Path), "dps.json"), (DpsSets.PathNextTo(Path), "dps-sets.json"), (Path, "state.json")];

    public bool HasKept(string name) => CharacterFiles.Any(f => File.Exists(System.IO.Path.Combine(CharacterDir(Path, name), f.File)));

    /// <summary>เก็บไฟล์ของตัวที่เลิกเล่น · null = ไม่รู้ว่าของใคร (ไฟล์จากเวอร์ชันก่อน) เก็บแยกไว้ ไม่ลบ</summary>
    public void Keep(string? name)
    {
        var dir = name == null ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? ".", "chars", "ไม่รู้ว่าตัวไหน") : CharacterDir(Path, name);
        Directory.CreateDirectory(dir);
        foreach (var (live, file) in CharacterFiles)
            if (File.Exists(live)) File.Move(live, System.IO.Path.Combine(dir, file), true);
    }

    /// <summary>หยิบไฟล์ของตัวนี้กลับมาเป็นไฟล์ที่ใช้อยู่ · null = ตัวใหม่ ไม่เคยเก็บไว้</summary>
    public RunState? Take(string name)
    {
        foreach (var (live, file) in CharacterFiles)
            if (System.IO.Path.Combine(CharacterDir(Path, name), file) is var kept && File.Exists(kept)) File.Move(kept, live, true);
        return Load();
    }

    string KeepPath => Path + ".boss-skip";
    string KeepCharacterPath => Path + ".character";

    /// <summary>ตัวละครที่เล่นอยู่ตอนกดเริ่มคืนใหม่ · อ่านแล้วลบไฟล์</summary>
    public string? TakeKeptCharacter()
    {
        if (!File.Exists(KeepCharacterPath)) return null;
        var name = File.ReadAllText(KeepCharacterPath).Trim();
        File.Delete(KeepCharacterPath);
        return name.Length > 0 ? name : null;
    }

    /// <summary>
    /// เริ่มคืนใหม่ (ปุ่ม "เริ่มคืนใหม่"/--new-night): ล้างสถานะทั้งหมด แต่จำบอสที่ล้ม/ข้ามไปแล้วในรอบเกิดนี้ไว้
    /// (ไม่งั้นแอปกลับไปเดินหาบอสที่เพิ่งล้ม) · แอปเปิดรอบถัดไปหยิบไปใช้ด้วย TakeKeptBossSkip
    /// </summary>
    public void NewNight(DateTimeOffset now)
    {
        var last = Load();
        var keep = last?.BossSkip.Where(kv => kv.Value > now).ToDictionary(kv => kv.Key, kv => kv.Value);
        Delete();
        if (last?.Character is { } who) AtomicFile.WriteAllText(KeepCharacterPath, who);
        if (keep is { Count: > 0 }) AtomicFile.WriteAllText(KeepPath, JsonSerializer.Serialize(keep, Json));
    }

    /// <summary>บอสที่ข้ามไว้ตอนเริ่มคืนใหม่ (ที่ยังไม่หมดรอบ) · อ่านแล้วลบไฟล์</summary>
    public Dictionary<string, DateTimeOffset> TakeKeptBossSkip(DateTimeOffset now)
    {
        if (!File.Exists(KeepPath)) return [];
        try
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(KeepPath), Json) ?? [];
            return d.Where(kv => kv.Value > now).ToDictionary(kv => kv.Key, kv => kv.Value);
        }
        catch (JsonException) { return []; }
        finally { try { File.Delete(KeepPath); } catch (IOException) { } }
    }
}
