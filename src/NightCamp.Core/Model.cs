namespace NightCamp.Core;

/// <summary>What the monitor believes is on the game screen.</summary>
public enum GameScreen
{
    Unknown,
    Blocked,
    ServerSelect,
    Login,
    CharacterSelect,
    Loading,
    InGame,
    Summary,
    /// <summary>"หมดแรง" window: character fell.</summary>
    Dead,
}

public sealed record Observation
{
    public GameScreen Screen { get; init; }
    /// <summary>Why input must not be sent (minimized, hidden tab, wrong size, page missing).</summary>
    public string? BlockReason { get; init; }
    /// <summary>หน้าเกมไม่ตอบ (ค้าง/แครช/ช่องเชื่อมหลุด) ไม่ใช่แค่ถูกย่อหรือซ่อน: นานเกินกำหนด แอปปิด-เปิดเบราว์เซอร์ใหม่</summary>
    public bool Unreadable { get; init; }
    public string? MapName { get; init; }
    /// <summary>รหัสแมปในเกม (window.__nc.game.mapId) · null = อ่านไม่ได้</summary>
    public string? MapId { get; init; }
    public string? CharName { get; init; }
    public string? SelectedCharacter { get; init; }
    /// <summary>หน้าเลือกตัว: เกมกำลังเข้าเกม/ต่อกลับเอง (ปุ่มเข้าเล่นถูกล็อก) และข้อความของเกม</summary>
    public bool EnteringGame { get; init; }
    public string? EnteringNote { get; init; }
    /// <summary>หน้าเลือกตัวบอกว่าต่อเซิร์ฟเวอร์ไม่ได้ (เซิร์ฟเวอร์รีสตาร์ท/ล่ม)</summary>
    public bool ServerDown { get; init; }
    /// <summary>ชื่อตัวละครบนหน้าเลือกตัว เรียงซ้ายไปขวา</summary>
    public IReadOnlyList<string>? CharacterNames { get; init; }
    /// <summary>เซิร์ฟเวอร์ที่หน้าเลือกตัว / หน้าเข้าสู่ระบบแสดงอยู่ (null = ไม่เห็น)</summary>
    public string? ServerName { get; init; }
    public int? Level { get; init; }
    public int? Hp { get; init; }
    public int? HpMax { get; init; }
    public long? Gold { get; init; }
    /// <summary>เหรียญล่าสุดในคลังร่วมไอดี (vault) · null = ยังไม่ได้เปิดดูคลังในรอบหน้าเว็บนี้</summary>
    public long? VaultCoins { get; init; }
    /// <summary>รายการฝาก/ถอนเหรียญกับคลังร่วมไอดีที่เพิ่งเกิดขึ้น</summary>
    public IReadOnlyList<VaultCoinMove>? VaultMoves { get; init; }
    /// <summary>รายการรับเงินจากจดหมายที่เพิ่งเกิดขึ้น</summary>
    public IReadOnlyList<MailCoinClaim>? MailClaims { get; init; }
    public int? Weight { get; init; }
    public int? WeightMax { get; init; }
    /// <summary>ความทนต่ำสุดของอุปกรณ์ที่ใส่อยู่ (%) · null = อ่านไม่ได้</summary>
    public int? MinDurability { get; init; }
    /// <summary>จำนวนครั้งที่แอปแก้อาการหันซ้ายขวาอยู่กับที่ (สลับเก็บของ/ไล่มอน) ตั้งแต่โหลดหน้าเกม</summary>
    public int? LootFlipFixes { get; init; }
    public double? ExpPercent { get; init; }
    /// <summary>เลเวลสูงสุดแล้ว: เกมขึ้น "EXP MAX" แทน % (ExpPercent = 100 ไว้ให้ตัวนับเงิน/ความคืบหน้าทำงานต่อ)</summary>
    public bool ExpMax { get; init; }
    /// <summary>เลเวลอาชีพ และ EXP อาชีพเป็น % ของเลเวลนั้น (null = อ่านไม่ได้) · JobMax = อาชีพนี้เต็มแล้ว</summary>
    public int? JobLevel { get; init; }
    public double? JobPercent { get; init; }
    public bool JobMax { get; init; }
    /// <summary>หน้าต่างเกมถูกย่อ: เกมยังเล่นต่อ อ่านจอได้ · ต้องกดเมื่อไหร่ แอปเปิดหน้าต่างกลับขึ้นมาเองก่อนกด</summary>
    public bool Minimized { get; init; }
    public bool AutoOn { get; init; }
    /// <summary>ชนิดมอนในแมปนี้ที่ AUTO ของเกมตั้งไว้ไม่ตี (null = อ่านไม่ได้)</summary>
    public int? AutoSkipsHere { get; init; }
    /// <summary>บัฟที่เรียนแล้ว ไม่ได้อยู่ในแถบสกิล และยังไม่ได้ติ๊ก "บัฟค้างไว้" ในหน้าต่าง AUTO มีกี่ตัว (null = อ่านไม่ได้)</summary>
    public int? AutoBuffsOff { get; init; }
    /// <summary>จำนวนยาแดงรวมในช่องยา 1 (null = อ่านไม่ได้)</summary>
    public int? RedPotions { get; init; }
    /// <summary>ยาแดงแยกขนาด: red / red_m / red_l</summary>
    public IReadOnlyDictionary<string, int>? RedBySize { get; init; }
    /// <summary>ยาฟ้าแยกขนาด: blue / blue_m / blue_l</summary>
    public IReadOnlyDictionary<string, int>? BlueBySize { get; init; }
    /// <summary>
    /// ของดรอปในกระเป๋า ถ้าขายลุงโกโก้หมดได้กี่เหรียญ (อุปกรณ์ที่ไม่ได้ใส่ + วัสดุ · ไม่นับยาและของใช้)
    /// ทดสอบแมปเงินใช้ดูว่าฟาร์มได้ของมูลค่าเท่าไร · null = อ่านไม่ได้
    /// </summary>
    public long? LootValue { get; init; }
    /// <summary>ผู้เล่นคนอื่นในแมปนี้ แชนแนลเดียวกัน (ไม่รวมคนในปาร์ตี้) · null = อ่านไม่ได้</summary>
    public int? OthersOnMap { get; init; }
    /// <summary>จำนวนสมาชิกในปาร์ตี้ (ไม่รวมตัวเอง) ที่อยู่แมปเดียวกันตอนนี้</summary>
    public int PartyOnMap { get; init; }
    /// <summary>หน้าเกมเปิด (โหลด) มากี่วินาทีแล้ว (null = อ่านไม่ได้)</summary>
    public long? PageUpSeconds { get; init; }
    /// <summary>บอสที่ยังไม่ตายซึ่งเห็นอยู่ใกล้ตัว (BossId) · ประกาศตำแหน่งบอสย่านในแชนแนลนี้</summary>
    public IReadOnlyList<string>? BossesNear { get; init; }
    public IReadOnlyList<BossSpotNews>? BossNews { get; init; }
    /// <summary>บอสที่ตัวละครกำลังตีอยู่ตอนนี้ (เป้าที่ล็อกไว้ ยังไม่ตาย) รหัส/ชื่อ · null = ไม่ได้ตีบอส</summary>
    public string? FightingBoss { get; init; }
    public string? FightingBossName { get; init; }
    /// <summary>มีซานต้าต้องสาปที่ยังไม่ตายในแมปที่ยืนอยู่ (ช่วงกิจกรรม และกล่องของวันนี้ยังไม่ครบ)</summary>
    public bool SantaSeen { get; init; }
    /// <summary>จดหมายที่ยังไม่รับของ (ตัวเลขที่ปุ่มจดหมายของเกม) · null = อ่านไม่ได้</summary>
    public int? MailOpen { get; init; }
    /// <summary>AUTO กำลังตี/เดินไปตีซานต้าต้องสาป</summary>
    public bool SantaFight { get; init; }
    /// <summary>ตัวที่ตีเราตาย (อ่านเฉพาะตอนตายอยู่) · null = ไม่ได้ตาย หรือเกมไม่ได้บอก</summary>
    public KillerInfo? KilledBy { get; init; }
    public bool InParty { get; init; }
    /// <summary>แชนแนลที่อยู่ (CH)</summary>
    public string? Channel { get; init; }
    /// <summary>ใบคูณ exp/job/drop: มีกี่ใบ · ใบที่ใช้อยู่เหลือกี่วินาที (null = ร้านเพชรปิด/อ่านไม่ได้)</summary>
    public IReadOnlyDictionary<string, BoostInfo>? Boosts { get; init; }
    /// <summary>VIT รวม (ยาฟื้น +1% ต่อ VIT)</summary>
    public int? Vit { get; init; }
    public int? Int { get; init; }
    public int? SpMax { get; init; }
    /// <summary>ยาฟ้ารวมทุกขนาด</summary>
    public int? BluePotions { get; init; }
    /// <summary>จำนวนมอนที่ฆ่าสะสมของตัวละคร (อ่านจากสมุดมอน/สถานะเกม)</summary>
    public long? Kills { get; init; }
    /// <summary>บอสที่ตัวละครนี้ล้มแล้ว (ตาม BossId) นับโดยเซิร์ฟเวอร์เกม · null = ยังอ่านไม่ได้</summary>
    public IReadOnlyDictionary<string, BossKill>? BossKills { get; init; }
    /// <summary>อยู่ในห้องดันเจี้ยน (รายวัน/แดนฝันร้าย) · null = ไม่ได้อยู่</summary>
    public DungeonRoom? Room { get; init; }
    /// <summary>A game window (map, auto panel...) is open over the HUD.</summary>
    public bool WindowOpen { get; init; }

    public bool IsDead => Screen == GameScreen.Dead || (Screen == GameScreen.InGame && Hp == 0);
    public double? HpPercent => Hp is { } h && HpMax is > 0 ? 100.0 * h / HpMax.Value : null;

    public string Describe() => Screen switch
    {
        GameScreen.InGame =>
            $"ในเกม · {CharName ?? "?"} Lv {Level?.ToString() ?? "?"} · แมป {MapName ?? "?"} · AUTO {(AutoOn ? "ON" : "OFF")} · HP {Hp}/{HpMax} · EXP {(ExpMax ? "MAX" : (ExpPercent?.ToString("0.00") ?? "?") + "%")} · น้ำหนัก {Weight}/{WeightMax}" +
            (WindowOpen ? " · มีหน้าต่างเปิดอยู่" : "") + (Minimized ? " · หน้าต่างเกมย่ออยู่" : ""),
        GameScreen.CharacterSelect => $"หน้าเลือกตัวละคร · แผงขวา: {SelectedCharacter ?? "?"}",
        GameScreen.Summary => "หน้าสรุปคืนที่ผ่านมา",
        GameScreen.Dead => $"หมดแรง (ตาย) ที่ {MapName ?? "?"}",
        GameScreen.Login => "หน้าเข้าสู่ระบบ",
        GameScreen.ServerSelect => "หน้าเลือกเซิร์ฟเวอร์",
        GameScreen.Loading => "กำลังโหลด",
        GameScreen.Blocked => $"ส่งอินพุตไม่ได้: {BlockReason}",
        _ => "หน้าจอไม่รู้จัก",
    };
}

public sealed class MapRef
{
    public string Region { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>รหัสแมปในเกม: ตั้งไว้ = เดินทางด้วยระบบเส้นทางของเกมตามรหัส (แมปบอส/ชั้นดันเจี้ยน) ไม่ต้องหาหมุดบนแผนที่</summary>
    public string? Id { get; set; }
    public override string ToString() => $"{Name} ({Region})";
}

/// <summary>แมปหนึ่งในย่านที่บอส "ย่าน" สุ่มไปเกิด · Weight มาก = มีโอกาสมาก</summary>
/// <summary>เกมประกาศว่าบอสย่านอยู่แมปไหน (แชนแนลที่เราอยู่)</summary>
public sealed record BossSpotNews(string BossId, string MapId, string MapName);

/// <summary>รายการฝาก/ถอนเหรียญกับคลังร่วมไอดี (event vault จากเกม)</summary>
public sealed record VaultCoinMove(string Key, string Op, long Coins, long VaultCoins, string? Hero, long AtMs);

/// <summary>การรับเงินจากจดหมาย (nc_mail_claim / nc_mail_claim_all)</summary>
public sealed record MailCoinClaim(string Key, long Gold, long MarketGold, long OtherGold, int Letters, long AtMs = 0);

public sealed record BossSpot(string Id, string Name, int Weight);

/// <summary>
/// ค่าพลังบอสจากวิกิของเกม (play.nightcamp.app/wiki) · แปลชื่อธาตุ/สถานะ/เผ่าเป็นไทยด้วยตารางของเกม
/// AtkElement ธาตุที่บอสใช้ตี · Status สถานะที่บอสทำให้ติด · SetName/SetText โบนัสเซ็ตของบอส (ถ้าเกมมีภาษาไทย)
/// </summary>
public sealed record BossWiki(string BossId, long Hp, int AtkMin, int AtkMax, int Def, int Mdef, int Hit, int Flee, int Exp, int Jexp,
    string? AtkElement, string? Status, string? Race, string? SetName, string? SetText);

/// <summary>บอสที่ตัวละครล้มแล้ว: ชื่อ และกี่ครั้ง (ทุกครั้งที่มีส่วนร่วมตี)</summary>
public sealed record BossKill(string Name, int Count);

/// <summary>ของที่บอสดรอป (จากตารางดรอปของเกม) · Pct = โอกาส % · Count เช่น "×1–2"</summary>
public sealed record BossDrop(string Name, string Kind, double Pct, string? Count);

/// <summary>มอนหนึ่งชนิดจากข้อมูลแมปของเกม: อยู่แมปไหน (Id) เลเวล และของที่ดรอป · ใช้ค้นหาแมปจากชื่อมอน/ไอเทม</summary>
public sealed record MonEntry(string Id, string Name, int Lo, int Hi, bool Boss, IReadOnlyList<string> Maps, IReadOnlyList<BossDrop> Drops);

/// <summary>
/// บอสหนึ่งตัวจากเมนู "แข่งล่าบอส" ของเกม · เวลาเป็น UTC · Roaming = บอส "ย่าน"
/// Area: แมปในย่านที่บอสสุ่มไปเกิด เรียงจากโอกาสมากก่อน (บอสจุดเกิดแน่นอน = null)
/// Element/WeakTo: ธาตุของบอส และธาตุที่ตีบอสแรงขึ้น (ภาษาไทยตามเกม) · Drops: ของที่ดรอป
/// </summary>
public sealed record BossInfo(string Key, string BossId, string Name, int Lv, string MapId, string MapName, bool Roaming,
    DateTimeOffset? Start, DateTimeOffset? End, DateTimeOffset? Next, IReadOnlyList<BossSpot>? Area = null,
    string? Element = null, IReadOnlyList<string>? WeakTo = null, IReadOnlyList<BossDrop>? Drops = null)
{
    /// <summary>เกิดอยู่ตอนนี้ (อยู่ในรอบแข่ง 30 นาที)</summary>
    public bool LiveAt(DateTimeOffset now) => Start is { } s && End is { } e && now >= s && now < e;
    /// <summary>เกมแจ้งว่าแชนแนลที่อยู่ล้มบอสตัวนี้แล้ว (หรือหมดเวลารอบแข่งในแชนแนลนี้) ในรอบเกิดนี้ · ตารางบอสยังขึ้นว่าเกิดอยู่ เพราะแชนแนลอื่นยังแข่งต่อ</summary>
    public bool DownHere { get; init; }
    /// <summary>ธาตุ (ภาษาไทยตามเกม) → ตีบอสตัวนี้ได้กี่เท่า ตามตารางธาตุของเกม (1.3 = แรงขึ้น 30%)</summary>
    public IReadOnlyDictionary<string, double>? Hits { get; init; }
}

/// <summary>บอสที่ผู้ใช้เลือกให้ล่า (เรียงตามลำดับที่จะไล่)</summary>
public sealed class BossPick
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public int Lv { get; set; }
    public string MapName { get; set; } = "";
}

/// <summary>อยู่แมปบอสแล้ว: เห็นบอส = เปิด AUTO แล้วเลือกบอสเป็นเป้า · ไม่เห็น = เดินไปจุดเกิดของบอส (ระหว่างทาง AUTO ปิด)</summary>
/// <summary>Settled: ถึงจุดเกิดแล้วรอบนี้ (AUTO ตีมอนรอบ ๆ ได้ ไม่เดินกลับจุดเกิดจนกว่าจะห่างมาก)
/// StopWhenLow: เลือดน้อยแล้วหยุดเดินเปิด AUTO สู้ก่อน (ตั้งค่า "หยุดสู้ระหว่างเดินทาง") · ปิด = เดินไปหาบอสต่อ กินยาไประหว่างทาง</summary>
/// <summary>RoundStart = เวลาเริ่มรอบเกิดนี้: ข่าว "แชนแนลนี้ล้มบอสแล้ว" ก่อนเวลานี้เป็นของรอบก่อน ไม่นับ</summary>
public sealed record HuntBossCmd(string BossId, string Name, bool Settled = false, bool StopWhenLow = false, bool Area = false, DateTimeOffset? RoundStart = null) : GameCommand($"ตามตีบอส {Name}");

public abstract record GameCommand(string Title);

/// <summary>ข้อหนึ่งใน Season Pass (เกมบังคับทำตามลำดับ: ข้อถัดไปเปิดเมื่อข้อก่อนเสร็จ) · Reward = รางวัลฟรี · Claimable = มีรางวัลรอกดรับ</summary>
public sealed record SeasonStep(int No, string Kind, string Words, int Have, int Need, bool Open, bool Done, bool Claimable, string Reward);

/// <summary>ข้อที่เท่าไร มีความคืบหน้าเท่าไร (ไว้ดูว่าขยับไหม)</summary>
public sealed record SeasonMark(int No, int Have);

public sealed record SeasonInfo(string Title, DateTimeOffset? EndsAt, bool Premium, IReadOnlyList<SeasonStep> Steps)
{
    /// <summary>ข้อที่ต้องทำตอนนี้ (ข้อแรกที่ยังไม่เสร็จ) · null = ครบทุกข้อแล้ว</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SeasonStep? Current => Steps.FirstOrDefault(s => !s.Done);
}

/// <summary>ชนิดเควส Season Pass: แอปทำเองได้ไหม · ทำเองต้องทำยังไง</summary>
public static class SeasonKinds
{
    /// <summary>แอปทำให้: ล่ามอน (ฟาร์มปกติ) · เข้าเกมหลายวัน (นับเองเมื่อออนไลน์) · ล้มบอส (เลือกบอสให้) · อาชีพเสริม 4 อย่าง + ทำอาหาร (ทำเองที่ฟาร์มหิ่งห้อย)</summary>
    public static bool AppDoes(string kind) => kind is "kill" or "login" or "boss" || IsLife(kind);

    /// <summary>อาชีพเสริมที่แอปทำเองได้ที่ฟาร์มหิ่งห้อย (ทำอาหาร: หาปลา/ปลูกสมุนไพรที่นั่น แล้วทำได้เลยไม่ต้องไปเตา)</summary>
    public static bool IsLife(string kind) => kind is "wood" or "mine" or "fish" or "farm" or "cook";

    public static string SkillName(string kind) => kind switch
    {
        "wood" => "ตัดไม้", "mine" => "ขุดแร่", "fish" => "ตกปลา", "farm" => "ปลูกผัก", "cook" => "ทำอาหาร", _ => kind,
    };

    /// <summary>อาชีพที่ระบบฝึกอาชีพเสริมฝึกให้ได้ (ตามลำดับที่ฝึก)</summary>
    public static readonly string[] Trainable = ["farm", "mine", "wood", "fish"];

    public static string Hint(string kind) => kind switch
    {
        "kill" => "ฟาร์มตามปกติ เกมนับเอง",
        "login" => "เข้าเกมวันละครั้ง เกมนับเอง (รอวันถัดไป)",
        "boss" => "แอปเลือกบอสเลเวลต่ำที่เกิดอยู่ไปล้มให้",
        "fish" => "แอปไปตกปลาที่บ่อบัวฟาร์มหิ่งห้อยให้ (เหวี่ยง ตวัด ดึงตามจังหวะ)",
        "farm" => "แอปซื้อเมล็ดแครอทที่ยายกระต่าย แล้วพรวน ปลูก รดน้ำ เก็บเกี่ยวที่แปลงฟาร์มหิ่งห้อยให้",
        "mine" => "แอปไปขุดแร่ที่ลานหินฟาร์มหิ่งห้อยให้ (สายแร่หมดก็รอเกิดใหม่)",
        "wood" => "แอปไปตัดต้นไม้ในฟาร์มหิ่งห้อยให้",
        "cook" => "แอปทำจานที่วัตถุดิบครบให้เลย · ยังไม่ครบก็ตกปลาซิว/เพิร์ชที่บ่อบัว ปลูกผักที่ปลูกได้ ที่เหลือซื้อตลาดกลาง · ติดเลเวล (สมุนไพรฮีลต้องปลูกผัก Lv 10) = ฝึกปลูกผักให้ถึงก่อน",
        "daily" => "รับและส่งเควสรายวันให้ครบตามจำนวน",
        "refine" => "ตีบวกอุปกรณ์ให้สำเร็จ (เลือกชิ้นที่เสียได้)",
        "wboss" => "ไปตีบอสโลก (12:00 · 19:30 · 22:00) หรือบาโฟเมท (16:00 · 21:00) ให้โดนสักครั้ง",
        "rootboss" => "ล้มบอสในโหมด Dark Roots",
        "guild" => "เข้ากิลด์แล้วบริจาคเข้าคลังกิลด์",
        "market" => "วางขายของในตลาดผู้เล่น 1 ชิ้น",
        "chest" => "เปิดหีบประจำสัปดาห์",
        _ => "ทำเองในเกม",
    };
}

/// <summary>
/// ทำอาชีพเสริม (ฟาร์มหิ่งห้อย หรือแมปจุดฟาร์มที่เลือก) แบบผู้เล่นกดเอง ไม่ใช้ AUTO อาชีพเสริมของเกม (ต้องใช้ Premium):
/// เดินไปต้นไม้/สายแร่/ริมบ่อ/แปลงผัก กด B แล้วกดตามจังหวะ · สั่งซ้ำทุกรอบตรวจได้ (ตัวทำงานในเกมเดินต่อเอง)
/// Skill: wood / mine / fish / farm
/// </summary>
public sealed record LifeWorkCmd(string Skill, string? MapId = null) : GameCommand($"ทำอาชีพเสริม: {SeasonKinds.SkillName(Skill)}");
/// <summary>หยุดงานอาชีพเสริม (ปล่อยปุ่ม เลิกตก/เลิกตัด หยุดเดิน)</summary>
public sealed record LifeStopCmd() : GameCommand("หยุดทำอาชีพเสริม");

/// <summary>กดรับรางวัล Season Pass ข้อนี้ (รางวัลฟรี · Premium ด้วยถ้ามี) = ปุ่ม "รับ" ในหน้า Season Pass</summary>
public sealed record ClaimSeasonCmd(int No, string Words) : GameCommand($"รับรางวัล Season Pass ข้อ {No} ({Words})");
public sealed record SelectServerCmd(string Server) : GameCommand($"เลือกเซิร์ฟเวอร์ {Server} แล้วกดเข้าเล่น");
public sealed record SubmitLoginCmd() : GameCommand("กดแท็บเข้าสู่ระบบแล้วกดตกลง");
public sealed record OpenServerListCmd() : GameCommand("เปิดหน้าเลือกเซิร์ฟเวอร์");
/// <summary>เลือกตัวละคร: กดป้ายชื่อ <paramref name="Want"/> บนหน้าเลือกตัวตรง ๆ · ไม่เห็นป้าย (หรือไม่ระบุ) กด → ไปตัวถัดไป</summary>
public sealed record NextCharacterCmd(string? Want = null) : GameCommand(Want is null ? "กด → เลือกตัวละครถัดไป" : "เลือกตัวละคร " + Want);
/// <summary>เซิร์ฟเวอร์รีสตาร์ท/ต่อไม่ได้นาน: รีโหลดหน้าเกม (ตัวละครออฟไลน์อยู่แล้ว)</summary>
public sealed record ReloadPageCmd() : GameCommand("รีโหลดหน้าเกม");
/// <summary>ปิดเบราว์เซอร์เกมแล้วเปิดใหม่ (เปิดนานจนหน่วยความจำบวม) · สั่งเฉพาะตอนตัวละครยืนในแคมป์</summary>
public sealed record RestartBrowserCmd() : GameCommand("ปิด-เปิดเบราว์เซอร์เกมใหม่");
public sealed record EnterGameCmd(string Character) : GameCommand($"กดเข้าเล่นด้วย {Character}");
public sealed record DismissSummaryCmd() : GameCommand("กด \"เยี่ยม! ไปต่อ\" ปิดหน้าสรุป");
public sealed record CloseWindowsCmd() : GameCommand("ปิดหน้าต่างที่ค้างบนจอ");
public sealed record ReturnToCampCmd() : GameCommand("กด \"กลับค่าย\" หลังหมดแรง");
public sealed record BuySuppliesCmd() : GameCommand("ให้ Premium ไปร้านขายของ+ซื้อยาเดี๋ยวนี้");
public sealed record DrinkPotionCmd() : GameCommand("กินยาแดง");
public sealed record RestCmd() : GameCommand("กดพักฟื้นให้ HP ขึ้นก่อนออกฟาร์ม");

/// <summary>ไปแคมป์ เดินหาลุงโกโก้ ขายตามตัวกรอง ซื้อยา ฝากของ (แทน Premium)</summary>
public sealed record ShopTripCmd(ShopPlan Plan) : GameCommand("กลับแคมป์ ขายของ ซื้อยา ที่ลุงโกโก้");

/// <summary>ตั้ง "ดื่มยาแดงเมื่อ HP ต่ำกว่า" ในหน้าต่าง AUTO ของเกม (0.3 / 0.5 / 0.7)</summary>
public sealed record SetAutoSpPotionCmd(double SpFraction) : GameCommand($"ตั้ง AUTO ให้ดื่มยาฟ้าเมื่อ SP ต่ำกว่า {SpFraction * 100:0}%");
public sealed record SelectAllMonstersCmd() : GameCommand("ตั้ง AUTO ให้ตีมอนทุกชนิดในแมป");

/// <summary>ค่าหน้าต่าง AUTO ของเกมที่แอปตั้งให้ (ชื่อตรงกับค่าในเกม NC.Auto.set)</summary>
public sealed record GameAutoConfig(
    bool AllMonsters, string Skills, IReadOnlyList<string> SkillOff, string Range, int Radius,
    bool Share, bool Group, bool Flee, bool Retaliate, bool Quest, bool Rise, bool WarpOut, bool Stand, bool Rest, string Loot, bool Boss = false,
    bool BossOnly = false, bool KeepBuffs = true, bool Santa = true, bool SantaChase = false);

/// <summary>ตัวที่ตีเราตาย · Kind: "boss" = บอส · "elite" = มอนพิเศษ · null = มอนธรรมดา</summary>
public sealed record KillerInfo(string Name, int? Lv = null, string? Kind = null);

/// <summary>ตั้งหน้าต่าง AUTO ของเกม ผ่านฟังก์ชันเดียวกับปุ่มในเกม (ไม่เปิดหน้าต่าง ไม่ปิด AUTO)</summary>
public sealed record ApplyGameAutoCmd(GameAutoConfig Config) : GameCommand("ตั้งค่า AUTO ในเกมตามแอป");
public sealed record BoostInfo(int Have, int LeftSeconds);
/// <summary>ใบคูณของร้านเพชร: ใบละ 30 นาที (นับเฉพาะตอนออนไลน์)</summary>
public static class BoostCards
{
    public const int Minutes = 30;
    public static readonly (string Kind, string ItemId, string Name, string Effect)[] All =
    [
        ("exp", "gx_expx", "ใบคูณ EXP", "EXP +50%"),
        ("job", "gx_jobx", "ใบคูณ Job", "Job EXP +50%"),
        ("drop", "gx_drop", "ใบคูณ Drop", "ดรอป +25%"),
    ];
    public static string NameOf(string kind) => All.FirstOrDefault(b => b.Kind == kind).Name ?? kind;
}
public sealed record UseBoostCmd(string Kind, string ItemId) : GameCommand($"ใช้{BoostCards.NameOf(Kind)} 1 ใบ (ใบเดิมหมดเวลาแล้ว)");
/// <summary>มีคนอื่นในแมปฟาร์ม: วาร์ปกลับฐาน รอให้พ้นการต่อสู้ แล้วย้ายไป CH ที่แมปฟาร์มไม่มีใคร (หรือคนน้อยสุดถ้าไม่ว่าง / ย้ายไป CH หัวตี้)</summary>
public sealed record ChangeChannelCmd(MapRef FarmMap, MapRef Camp, int WaitSeconds, bool ForDepleted = false, int PartyHere = 0, string? TargetChannel = null, int MinOthers = 1)
    : GameCommand(TargetChannel is { Length: > 0 } ch
        ? $"ย้าย CH: กลับฐาน รอ {WaitSeconds} วิ แล้วย้ายไป CH {ch} ตามหัวตี้"
        : $"ย้าย CH: กลับฐาน รอ {WaitSeconds} วิ แล้วย้ายไป CH ที่ {FarmMap.Name} ไม่มีคน (หรือไม่ว่าง → คนน้อยสุด)");
/// <summary>ลูกตี้กด P → เพื่อน → วาร์ป เพื่อตามไปหาหัวตี้</summary>
public sealed record WarpToFriendCmd(string FriendName, string? TargetChannel, MapRef? TargetMap)
    : GameCommand($"วาร์ปตามหัวตี้ {FriendName} (หน้า เพื่อน)");

public sealed record WarpToCampCmd(MapRef Camp) : GameCommand("วาร์ปกลับแคมป์ (ระหว่างนี้ AUTO ยังสู้อยู่)");
/// <summary>วาร์ปกลับแคมป์ไม่ได้ (เงินไม่พอ/กดแล้วไม่ไป): เดินกลับด้วยระบบนำทางของเกม</summary>
public sealed record WalkToCampCmd(MapRef Camp) : GameCommand("เดินกลับแคมป์ (วาร์ปไม่ได้)");
public sealed record WearSetCmd(int No, bool Pay = false) : GameCommand($"ใส่เซ็ต {No}");
/// <summary>ใส่การ์ดวิชามอนในปุ่ม 7 / 8 · null = ไม่ยุ่งกับปุ่มนั้น</summary>
public sealed record SetArtsCmd(IReadOnlyList<string?> Slots) : GameCommand("สลับการ์ดวิชามอน");
/// <summary>กดใช้การ์ดวิชามอนที่กำลังเก็บแต้ม (ตามรหัสการ์ด) ใส่เป้าของ AUTO</summary>
public sealed record PressArtsCmd(IReadOnlyList<string> Ids) : GameCommand("กดใช้การ์ดวิชามอน");
public sealed record SetAutoPotionCmd(double HpFraction) : GameCommand($"ตั้ง AUTO ให้ดื่มยาแดงเมื่อ HP ต่ำกว่า {HpFraction * 100:0}%");

/// <summary>ไปขายเฉพาะของที่ผู้ใช้เลือกไว้ในลิสต์ (หน้ากระเป๋าและคลัง) ไม่ซื้อยา ไม่ขายอย่างอื่น</summary>
public sealed record SellPicksCmd(MapRef Camp, IReadOnlyList<SellPick> Picks) : GameCommand($"ขายของในลิสต์ {Picks.Count} รายการให้ลุงโกโก้" + (Picks.Count(p => p.Book) is > 0 and var n ? $" (ใส่สมุดสะสมก่อน {n})" : ""))
{
    /// <summary>คิววางขายในตลาดกลาง: ขายของให้ลุงโกโก้เสร็จแล้ววางต่อในเที่ยวเดียวกัน</summary>
    public IReadOnlyList<MarketOrder> MarketOrders { get; init; } = [];
}

/// <summary>ไปยืนข้างลุงโกโก้ เปิดหน้าคลัง ฝากของที่ผู้ใช้เลือก (Put · null = ไม่ฝาก) แล้วอ่านของในคลังและกระเป๋า (ไม่ซื้อ ไม่ขาย)</summary>
public sealed record CheckStoreCmd(MapRef Camp, IReadOnlyList<DepositPick>? Put = null)
    : GameCommand(Put == null ? "ไปหาลุงโกโก้เพื่อตรวจของในคลัง" : $"ไปหาลุงโกโก้เพื่อฝากของ {Put.Count} รายการ");

/// <summary>ไปยืนที่ร้านลุงโกโก้ แล้ววางขายของในคิวตลาดกลาง (ไม่ซื้อ ไม่ขายให้ร้าน)</summary>
public sealed record MarketPostCmd(MapRef Camp, IReadOnlyList<MarketOrder> Orders) : GameCommand($"วางขายในตลาดกลาง {Orders.Count} รายการ");

public sealed class ShopPlan
{
    /// <summary>ของที่ผู้ใช้เลือกไว้ขาย: ขายให้ก่อน ไม่ขึ้นกับตัวกรองการขาย</summary>
    public IReadOnlyList<SellPick> Picks { get; init; } = [];
    /// <summary>คิววางขายในตลาดกลาง: ถึงร้านลุงโกโก้แล้ววางก่อนขายของให้ร้าน</summary>
    public IReadOnlyList<MarketOrder> MarketOrders { get; init; } = [];
    /// <summary>อุปกรณ์รายชิ้น (เลขประจำชิ้น) ที่ห้ามขายให้ร้าน เพราะรอวางขายในตลาดกลาง</summary>
    public List<long> KeepUids { get; init; } = [];
    public MapRef Camp { get; init; } = new();
    /// <summary>รหัสยาในร้าน (red, red_m, red_l, blue_l...) → ซื้อให้ครบกี่ขวด</summary>
    public Dictionary<string, int> Buy { get; init; } = [];
    /// <summary>ยาขนาดนี้ให้มีอย่างน้อยกี่ขวด (นับเฉพาะขนาดนี้ เช่นยาแดงใหญ่สำรองไว้ตอนเลือดต่ำ) · ต้ม/ซื้อก่อนส่วน Buy</summary>
    public Dictionary<string, int> Reserve { get; init; } = [];
    /// <summary>ต้มยาขนาดเดียวกันให้ครบก่อน (ก่อนขายวัสดุ) แล้วค่อยซื้อส่วนที่ยังขาด</summary>
    public bool BrewFirst { get; init; }
    /// <summary>ต้มยาว่องไวให้มีในตัวครบกี่ขวด · ต้มหลังยาแดงยาฟ้า ก่อนขายวัสดุ · 0 = ไม่ต้ม</summary>
    public int BrewSwiftTo { get; init; }
    public int GoldReserve { get; init; }
    public bool SellMaterials { get; init; }
    public List<string> KeepMaterialIds { get; init; } = [];
    public bool SellOffClassWeapons { get; init; }
    public bool SellWrongElementWeapons { get; init; }
    public string KeepWeaponElement { get; init; } = "fire";
    public int KeepArmorMinRows { get; init; }
    public bool KeepLuckTop { get; init; }
    /// <summary>"ชนิด|ระดับ" ของอุปกรณ์ที่ไม่ขายเลย (เช่น "hat|legend")</summary>
    public List<string> KeepGearKinds { get; init; } = [];
    /// <summary>อาวุธชื่อเดียวกันเก็บชิ้นที่ดีที่สุดไว้ N ชิ้น ที่เหลือขาย (อาวุธบอสไม่ขายเลย)</summary>
    public bool KeepBestWeaponOnly { get; init; }
    public int KeepBestWeaponCount { get; init; } = 1;
    /// <summary>อาวุธในคลังที่เข้ากฎขายด้วย: เบิกออกมาขาย</summary>
    public bool SellWeaponsFromStore { get; init; }
    /// <summary>ชนิดอาวุธ (wtype) ที่ไม่ขายเลย เช่น "katana"</summary>
    public List<string> KeepWeaponTypes { get; init; } = [];
    /// <summary>รหัสอุปกรณ์ (NC.ITEMS) ที่เลือกเก็บไว้ทีละชนิด ไม่ขายเลย</summary>
    public List<string> KeepItemIds { get; init; } = [];
    public int RepairBelowPercent { get; init; } = 50;
    /// <summary>ซ่อมทุกรอบที่ไปร้าน ไม่สน RepairBelowPercent (เต็มแล้วข้าม)</summary>
    public bool RepairEveryTrip { get; init; }
    public bool DepositKeptGear { get; init; }
    public bool DepositCards { get; init; }
    public bool KeepBossItems { get; init; } = true;
    public bool KeepCraftMats { get; init; } = true;
    /// <summary>ใบชุบให้มีในตัวเท่านี้: เกินขายที่ร้าน (ล็อกไว้ในกระเป๋า = ฝากคลังแทน) ขาดเบิกจากคลังมาเติม · 0 = ไม่ยุ่ง</summary>
    public int KeepReviveLeaves { get; init; }
    /// <summary>ขนนกไออุ่นให้มีในตัวเท่านี้: ขาดซื้อเพิ่มที่ร้าน · 0 = ไม่ซื้อ</summary>
    public int KeepFeathers { get; init; }
    /// <summary>โควต้า % ขั้นต่ำสำหรับขายวัสดุแต่ละชนิด (0 = ปิด, ขายทั้งหมดตามเดิม · 40–100 = จำกัดจำนวนขายต่อวัน)</summary>
    public int MatQuotaMinPercent { get; init; }
    /// <summary>ขึ้นวันใหม่ (soldToday == 0 และราคา >= base) ให้เบิกวัสดุจากคลังมาขายตามโควต้าด้วย</summary>
    public bool MatQuotaSellFromStore { get; init; }
}

/// <summary>วัสดุดรอปในแมป (สำหรับคำนวณความคุ้มค่าและตรวจความอิ่มตัวของแมป)</summary>
public sealed record MapMatDrop(string Id, string Name, int BasePrice, double RatePerKill, bool Core);

/// <summary>สถานะราคาตลาดขายวัสดุของวันปัจจุบัน (เทียบ market.day กับ econ.day และ market.prices กับ base)</summary>
public sealed record MatEconomySnapshot(
    int MarketDay,
    int EconDay,
    IReadOnlyDictionary<string, int> SoldToday,
    IReadOnlyDictionary<string, int> MarketPrices,
    IReadOnlyDictionary<string, int> MatBases,
    IReadOnlyDictionary<string, int> BagCounts,
    IReadOnlyDictionary<string, int> StoreCounts,
    IReadOnlySet<string>? BossMatIds = null,
    IReadOnlySet<string>? CraftMatIds = null)
{
    public int SoldCount(string id) => EconDay == MarketDay && SoldToday.TryGetValue(id, out var n) ? n : 0;

    /// <summary>ยืนยันว่าเซิร์ฟเวอร์รีเซ็ตวันใหม่แล้วจริงสำหรับวัสดุชนิดนี้: ยอดขายวันนี้เป็น 0 และราคารับซื้อกลับมา >= 100% ของราคาเต็ม</summary>
    public bool IsDayReset(string id) =>
        SoldCount(id) == 0 && MarketPrices.TryGetValue(id, out var mp) && MatBases.TryGetValue(id, out var mb) && mb > 0 && mp >= mb;

    /// <summary>วัสดุชนิดนี้ยังขายจากคลังต่อได้วันนี้ (ยังไม่ครบ dailyQuota และราคายัง >= minPercent% · ถ้าเพิ่งขึ้นวันใหม่แล้ว econDay ยังไม่อัปเดต รอราคา >= 100% ก่อน)</summary>
    public bool CanSellFromStore(string id, int minPercent, int dailyQuota)
    {
        int sold = SoldCount(id);
        if (sold >= dailyQuota) return false;
        if (!MarketPrices.TryGetValue(id, out var mp) || !MatBases.TryGetValue(id, out var mb) || mb <= 0) return false;
        if (sold == 0 && EconDay < MarketDay) return mp >= mb;
        int pct = Math.Clamp(minPercent, 40, 100);
        return mp >= (int)Math.Floor(mb * pct / 100.0);
    }
}

public sealed record MapCandidate(string Name, string Region, int? LvMin, int? LvMax, int ExpPercent, bool Usable, string? Note);

/// <summary>อ่านจากแผนที่ของเกม: EXP% ของแมปเป้าหมาย + รายการ "แมพที่เหมาะกับเรา"</summary>
public sealed record MapAdvice(int? TargetExpPercent, IReadOnlyList<MapCandidate> Candidates, IReadOnlyList<MapInfo>? Catalog = null);

/// <summary>แมปฟาร์มหนึ่งแมปในแผนที่ของเกม (ไม่รวมดันเจี้ยน)</summary>
/// <summary>
/// แมปหนึ่งแมป · ข้อมูลเพิ่ม (อ่านจากข้อมูลของเกมเอง ไม่ใช่หมุดบนแผนที่): Id รหัสแมป · Dungeon ชั้นดันเจี้ยน/หอคอย
/// ExpPct "EXP ที่นี่" ตามเลเวลตอนอ่าน · Elements ธาตุมอน · WeakTo ธาตุที่ตีแรง (แพ้ธาตุ) · Resist ธาตุที่ตีเบา
/// MineLv เลเวลขุดแร่ที่บันไดลงถามระหว่างทาง · Blocked เข้าไม่ได้เพราะอะไร (null = เข้าได้)
/// </summary>
public sealed record MapInfo(string Region, string Name, int LvMin, int LvMax)
{
    public string? Id { get; init; }
    public bool Dungeon { get; init; }
    public string? Parent { get; init; }
    public int? ExpPct { get; init; }
    public IReadOnlyList<string>? Elements { get; init; }
    public IReadOnlyList<string>? WeakTo { get; init; }
    public IReadOnlyList<string>? Resist { get; init; }
    public int? MineLv { get; init; }
    public string? Blocked { get; init; }
    /// <summary>อันดับในรายการ "แมพที่เหมาะกับเรา" ของแผนที่ในเกม (1 = บนสุด) · null = เกมไม่แนะนำ</summary>
    public int? Rank { get; init; }
    /// <summary>เกมบอกว่าแมปนี้เข้ากับอาชีพเราแค่ไหน: เหมาะ / พอได้ / ลำบาก</summary>
    public string? Fit { get; init; }
    /// <summary>จำนวนมอนที่เกิดในแมป (ผลรวม spawns จาก NC.MAPS)</summary>
    public double Spawns { get; init; }
    /// <summary>วัตถุดิบที่ขายให้ลุงโกโก้ได้ในแมปนี้ (จาก NC.MAT_DROPS × สัดส่วนมอนในแมป)</summary>
    public IReadOnlyList<MapMatDrop>? MatDrops { get; init; }
}

/// <summary>Turn AUTO on/off. WarpBack: null = leave the Premium "warp to saved spot" switch alone.</summary>
public sealed record SetAutoCmd(bool On, bool? WarpBack = null) : GameCommand(On ? "เปิด AUTO" : "ปิด AUTO");

/// <summary>Open the world map, pick the map and warp (or walk). Refuses maps outside the level window.</summary>
/// <param name="RequireWarp">ต้องวาร์ปได้เท่านั้น (แมปสำรอง): ยังไม่เคยไป = ไม่เดินไป ให้ข้ามไปแมปอื่น</param>
/// <param name="FromField">วาร์ปจากแมปฟาร์ม (AUTO เปิดอยู่) ไปแมปอื่นตรง ๆ: ไม่มีปุ่มวาร์ป = ไม่เดิน ตอบ FailCodes.NoWarp</param>
public sealed record TravelCmd(MapRef Map, bool AllowWarp, int? MinLevel, int? MaxLevel, bool RequireWarp = false)
    : GameCommand($"เดินทางไป {Map.Name}")
{
    public bool FromField { get; init; }
}

/// <summary>ติดเลเวลอาชีพเสริม: ต้องฝึก Skill ให้ถึง Lv ก่อน (Why = เอาไปทำอะไร)</summary>
public sealed record LifeNeed(string Skill, int Lv, string Why);

/// <summary>จุดฟาร์มอาชีพเสริมในแมป (อ่านจากเกม · เรียงตาม EXP ที่ได้)</summary>
public sealed record LifeSpot(string MapId, string MapName, string Region, string Skill, int MaxLv, int Exp, int Nodes, bool HasMonsters);

public sealed record CommandResult(bool Ok, string? Detail = null)
{
    /// <summary>วาร์ปแล้วเกมพาไปลงโซนนี้ (ไม่ตรงชื่อแมปที่เลือก เช่นขอบแมป): ถือว่าถึงแมปนั้นแล้ว</summary>
    public string? LandedMap { get; init; }
    /// <summary>แมปที่ยังไม่เคยไป: วาร์ปไปจุดใกล้สุดแล้วกำลังเดินต่อด้วยระบบนำทางของเกม (ใช้เวลาหลายนาที)</summary>
    public bool Walking { get; init; }
    /// <summary>ผลการขายของในลิสต์ที่ผู้ใช้เลือก</summary>
    public PickSale? PickSale { get; init; }
    /// <summary>ผลการวางขายในตลาดกลาง</summary>
    public MarketPostResult? MarketPost { get; init; }
    /// <summary>ผลการเปิดกล่องจดหมาย</summary>
    public MailResult? Mail { get; init; }
    /// <summary>ของที่อ่านได้ตอนยืนตรวจคลัง</summary>
    public BagSnapshot? Bag { get; init; }
    /// <summary>ผลการฝากของที่ผู้ใช้เลือก</summary>
    public DepositResult? Deposit { get; init; }
    /// <summary>ไปร้านไม่สำเร็จเพราะกลับไม่ถึงแคมป์ (ยังยืนอยู่ในแมปมอน)</summary>
    public bool CampUnreachable { get; init; }
    /// <summary>ตามตีบอส: เห็นบอสในแมปนี้</summary>
    public bool BossSeen { get; init; }
    /// <summary>ตามตีบอส: เลือดบอสที่เห็น (%)</summary>
    public int? BossHpPercent { get; init; }
    /// <summary>ตามตีบอส: เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว / หมดเวลารอบแข่งในแชนแนลนี้</summary>
    public bool BossDown { get; init; }
    /// <summary>เก็บของหลังล้มบอส</summary>
    public LootResult? Loot { get; init; }
    public DailyResult? Daily { get; init; }
    public BuildResult? Build { get; init; }
    /// <summary>ตามตีบอสย่าน: เกมประกาศ "มีข่าวว่า/มีคนเห็น บอส แถว..." ว่าบอสอยู่แมปนี้ (id แมป)</summary>
    public string? BossHintMap { get; init; }
    /// <summary>ตามตีบอส: ยืนถึงจุดเกิดบอส (หรือจุดดูกลางแมป) แล้ว แต่ไม่เห็นบอส</summary>
    public bool BossAtSpot { get; init; }
    /// <summary>งานอาชีพเสริม: สถานะตัวทำงานในเกม (walk / work / fish / wait / buy / need-camp / error / dead)</summary>
    public string? LifeState { get; init; }
    /// <summary>งานอาชีพเสริม: เลเวลอาชีพตอนนี้ (wood / mine / fish / farm / cook)</summary>
    public IReadOnlyDictionary<string, int>? LifeLevels { get; init; }
    /// <summary>งานอาชีพเสริม: ทำต่อไม่ได้เพราะเลเวลอาชีพไม่ถึง (เช่น ทำอาหารต้องปลูกสมุนไพรฮีล = ปลูกผัก Lv 10)</summary>
    public LifeNeed? LifeNeed { get; init; }
    /// <summary>งานอาชีพเสริม: จุดฟาร์มในแมปนี้หมดแล้ว (กำลังรอเกิดใหม่)</summary>
    public bool LifeDepleted { get; init; }
    /// <summary>ย้าย CH ไม่ได้เพราะติดคูลดาวน์ (เหลืออีกกี่วินาที)</summary>
    public int? ChannelWaitSeconds { get; init; }
    /// <summary>ทุก CH อื่นมีคนอย่างน้อยเท่าคนนอกตี้ที่นี่ · ไม่ต้องย้ายและไม่นับคูลดาวน์</summary>
    public bool ChannelNoBetter { get; init; }
    /// <summary>ค่าวาร์ปที่ใช้จริงตอนสั่ง Travel/WarpToCamp (เหรียญ)</summary>
    public long? WarpCost { get; init; }
    /// <summary>สรุปยอดเงินของรอบกลับร้านลุงโกโก้แยกหมวด (เหรียญ)</summary>
    public long? ShopSold { get; init; }
    /// <summary>ชื่อและจำนวนของที่ขายให้ลุงโกโก้ในรอบนี้ เช่น "หางหนูคลอง ×120"</summary>
    public IReadOnlyList<string>? ShopSoldItems { get; init; }
    public long? ShopBrewPaid { get; init; }
    public long? ShopBuyPaid { get; init; }
    public long? ShopFeathersPaid { get; init; }
    public long? ShopRepairPaid { get; init; }
    public static CommandResult Success(string? detail = null) => new(true, detail);
    public static CommandResult Fail(string detail) => new(false, detail);
}

/// <summary>Error the engine must treat as "map not acceptable" (try next backup map).</summary>
public static class FailCodes
{
    public const string LevelOutOfRange = "level-out-of-range";
    public const string MapNotFound = "map-not-found";
    /// <summary>แมปยังไม่เคยไป ไม่มีปุ่มวาร์ป</summary>
    public const string NoWarp = "no-warp";
    /// <summary>เงินไม่พอค่าวาร์ป</summary>
    public const string NoGold = "no-gold";
}

public interface IGame
{
    Task<Observation> ObserveAsync(CancellationToken ct);
    Task<CommandResult> ExecuteAsync(GameCommand command, CancellationToken ct);
    /// <summary>เปิดแผนที่ อ่าน EXP% ของ target และแมปที่เกมแนะนำ แล้วปิด · null = อ่านไม่ได้</summary>
    Task<MapAdvice?> ReadMapAdviceAsync(MapRef target, CancellationToken ct);
    /// <summary>ตารางบอสจากเมนู "แข่งล่าบอส" ของเกม · null = อ่านไม่ได้</summary>
    Task<IReadOnlyList<BossInfo>?> ReadBossesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BossInfo>?>(null);
    /// <summary>เซ็ตที่มีอาวุธในเกม (อ่านอย่างเดียว) · null = อ่านไม่ได้</summary>
    Task<IReadOnlyList<WeaponSet>?> ReadWeaponSetsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<WeaponSet>?>(null);
    /// <summary>สมุดวิชามอนของตัวละคร (อ่านอย่างเดียว) · null = อ่านไม่ได้</summary>
    Task<ArtBook?> ReadArtBookAsync(CancellationToken ct) => Task.FromResult<ArtBook?>(null);
    /// <summary>ค่าพลังบอสจากวิกิของเกม · At = วันที่วิกิอัปเดตข้อมูล · อ่านอย่างเดียว</summary>
    Task<(DateTimeOffset? At, IReadOnlyList<BossWiki> Bosses)?> ReadBossWikiAsync(CancellationToken ct) => Task.FromResult<(DateTimeOffset?, IReadOnlyList<BossWiki>)?>(null);
    /// <summary>ทุกแมปที่มีมอน (รวมดันเจี้ยน/หอคอย) พร้อม EXP% แพ้ธาตุ และเงื่อนไขเข้า · อ่านอย่างเดียว</summary>
    Task<IReadOnlyList<MapInfo>?> ReadMapBookAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<MapInfo>?>(null);
    /// <summary>มอนทุกชนิดในทุกแมป พร้อมของดรอป (อ่านอย่างเดียว)</summary>
    Task<IReadOnlyList<MonEntry>?> ReadMonBookAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<MonEntry>?>(null);
    /// <summary>Season Pass ของเกม: ทุกข้อพร้อมความคืบหน้า (อ่านอย่างเดียว) · null = อ่านไม่ได้/ไม่มีซีซัน</summary>
    Task<SeasonInfo?> ReadSeasonAsync(CancellationToken ct) => Task.FromResult<SeasonInfo?>(null);
    /// <summary>รอบดันเจี้ยนวันนี้ ตั๋ว และกล่องรางวัล (อ่านอย่างเดียว) · null = อ่านไม่ได้</summary>
    Task<DungeonInfo?> ReadDungeonsAsync(CancellationToken ct) => Task.FromResult<DungeonInfo?>(null);
    /// <summary>จุดฟาร์มอาชีพเสริมทุกแมปที่เข้าได้ (อ่านจากข้อมูลแมปในเกม) · null = อ่านไม่ได้</summary>
    Task<IReadOnlyList<LifeSpot>?> ReadLifeSpotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<LifeSpot>?>(null);
    /// <summary>สถานะราคาตลาดขายวัสดุและจำนวนในคลังของวันปัจจุบัน · null = อ่านไม่ได้</summary>
    Task<MatEconomySnapshot?> ReadMatEconomyAsync(CancellationToken ct) => Task.FromResult<MatEconomySnapshot?>(null);
    /// <summary>อ่านสถานะปาร์ตี้ กติกา สมาชิก เพื่อน และคำเชิญที่ค้างอยู่</summary>
    Task<PartySnapshot?> ReadPartyAsync(CancellationToken ct) => Task.FromResult<PartySnapshot?>(null);
    /// <summary>หัวตี้ปรับกติกาปาร์ตี้</summary>
    Task<CommandResult> SetPartyRulesAsync(string? loot, string? exp, string? group, int? waitSeconds, CancellationToken ct) => Task.FromResult(CommandResult.Fail("ไม่รองรับ"));
    /// <summary>ชวน / รับคำเชิญ / จัดการสมาชิกปาร์ตี้</summary>
    Task<CommandResult> PartyActionAsync(string kind, string? targetId, string? targetName, CancellationToken ct) => Task.FromResult(CommandResult.Fail("ไม่รองรับ"));
    /// <summary>ดาเมจที่ทำได้ตั้งแต่เรียกครั้งก่อน (มากับ ObserveAsync) · เรียกแล้วเริ่มก้อนใหม่ · null = ไม่ได้ตีเลย</summary>
    DpsStats? TakeDps() => null;
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    Task Delay(TimeSpan delay, CancellationToken ct);
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public Task Delay(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, ct);
}

/// <summary>Virtual clock for simulations: Delay advances time instantly.</summary>
public sealed class ManualClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;
    public void Advance(TimeSpan t) => UtcNow += t;

    public Task Delay(TimeSpan delay, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        UtcNow += delay;
        return Task.CompletedTask;
    }
}
