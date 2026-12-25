using System.Globalization;

namespace NightCamp.Core;

/// <summary>ดันเจี้ยนที่แอปลงให้ได้: ดันเจี้ยนรายวัน (โพรงเนื้อหนาม) และแดนฝันร้าย</summary>
public static class Dungeons
{
    public const string Daily = "daily";
    public const string Nightmare = "nightmare";
    public const int NightmareMinLv = 90;
    public const int NightmareTiers = 10;
    /// <summary>ฉากของแดนฝันร้าย: สลับไปเรื่อย ๆ ทีละรอบ</summary>
    public const string RotateScene = "rotate";

    /// <summary>ระดับของดันเจี้ยนรายวัน (รหัสตามเกม)</summary>
    public static readonly IReadOnlyList<(string Key, string Name, int MinLv)> Tiers = [("easy", "ง่าย", 40), ("normal", "ปกติ", 60), ("hard", "ยาก", 80)];
    public static readonly IReadOnlyList<(string Key, string Name)> Scenes =
        [("carnival", "งานวัดฝันร้าย"), ("sea", "ฝันใต้สมุทร"), ("wax", "สุสานเทียนไข"), ("mirror", "สวนกระจกแตก")];

    public static string TierName(string? key) => Tiers.FirstOrDefault(t => t.Key == key).Name ?? key ?? "?";

    public static string Name(string kind, string? tier) => kind == Nightmare ? $"แดนฝันร้าย ขั้น {tier ?? "?"}" : $"โพรงเนื้อหนาม ระดับ{TierName(tier)}";

    /// <summary>วันของเกม: รอบรายวันขึ้นใหม่เที่ยงคืนเวลาไทย (ไม่ว่าเครื่องตั้งเขตเวลาอะไร)</summary>
    public static string DayOf(DateTimeOffset now) => now.ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>หนึ่งแถวในตาราง "วันนี้" ของหน้าดันเจี้ยน · Picked = ตั้งให้แอปลง · Now = กำลังลงอยู่</summary>
public sealed record DungeonRow(string Name, string Left, string Result, bool Picked, bool Now, bool Done);

public static class DungeonToday
{
    /// <summary>รอบที่เหลือและผลของวันนี้ (ค่าที่อ่านไว้ตั้งแต่เมื่อวาน = ถือว่ายังไม่ได้อ่าน)</summary>
    public static (string Head, IReadOnlyList<DungeonRow> Rows) Of(RunState? st, AppSettings s, DateTimeOffset now)
    {
        var day = Dungeons.DayOf(now);
        var d = st?.DungeonUtc is { } at && Dungeons.DayOf(at) == day ? st.Dungeon : null;
        var tally = st?.DungeonDay == day ? st.DungeonToday : [];
        var run = st?.DungeonRun is { EnteredUtc: not null } r ? r : null;
        string Result(string key) => tally.TryGetValue(key, out var t) && t.Runs > 0
            ? $"ผ่าน {t.Cleared}" + (t.Failed > 0 ? $" · ไม่ผ่าน {t.Failed}" : "") + (t.Last is { } last ? $" · ล่าสุด {last}" : "") : "";
        var rows = Dungeons.Tiers.Select(x =>
        {
            var t = d?.Daily.FirstOrDefault(i => i.Key == x.Key);
            bool now1 = run is { Kind: Dungeons.Daily } && run.Tier == x.Key;
            var left = t == null ? "ยังไม่ได้อ่าน" : t.Low ? $"ต้อง Lv {t.MinLv}" : $"เหลือ {t.Left}/{t.Runs} รอบ" + (t.TicketsUsed > 0 ? $" · ใช้ตั๋ว {t.TicketsUsed}" : "");
            return new DungeonRow($"โพรงเนื้อหนาม ระดับ{x.Name}", now1 ? "กำลังลงอยู่" : left, Result(x.Key),
                s.DungeonOn && s.DungeonTiers.Contains(x.Key) && t?.Low != true, now1, t is { Low: false, Left: 0 });
        }).ToList();
        bool nm = run is { Kind: Dungeons.Nightmare };
        rows.Add(new("แดนฝันร้าย", nm ? "กำลังลงอยู่" : d == null ? "ยังไม่ได้อ่าน" : d.NightmareLow ? $"ต้อง Lv {Dungeons.NightmareMinLv}"
                : $"ตั๋ว {d.NightmareTickets} ใบ" + (d.NightmareBox > 0 ? $" · กล่องรางวัล {d.NightmareBox}/{d.NightmareBoxLimit}" : ""),
            Result(Dungeons.Nightmare), s.NightmareOn && d?.NightmareLow != true, nm, false));
        return ("รอบวันนี้" + (d == null ? "" : $" · ตั๋วรีดัน {d.DailyTickets} ใบ"), rows);
    }
}

/// <summary>ดันเจี้ยนรายวันหนึ่งระดับวันนี้ · Left = รอบที่ยังเข้าได้ · Runs = รอบฟรีต่อวัน · CanTicket = รอบหมดแล้วแต่ใช้ตั๋วเพิ่มได้</summary>
public sealed record DungeonTierInfo(string Key, int MinLv, int Left, int Runs, int TicketsUsed, int TicketMax, bool Low, bool CanEnter, bool CanTicket);

/// <summary>ดันเจี้ยนของตัวละครนี้ตามที่หน้าต่างดันเจี้ยนของเกมบอก (อ่านอย่างเดียว)</summary>
public sealed record DungeonInfo(bool DailyOpen, int DailyTickets, IReadOnlyList<DungeonTierInfo> Daily,
    bool NightmareOpen, bool NightmareLow, int NightmareTickets, int NightmareBox, int NightmareBoxLimit);

/// <summary>
/// ห้องดันเจี้ยนที่ยืนอยู่ตอนนี้ · Kills/Need = มอนในโซนนี้ (รายวัน) หรือทั้งห้อง (แดนฝันร้าย)
/// ChestWaits: รายวัน = หีบรอให้เปิด · แดนฝันร้าย = เกมกำลังบันทึกหีบ (ออกตอนนี้อาจไม่ได้หีบ)
/// </summary>
public sealed record DungeonRoom(string Kind, string? Tier, bool Prep = false, bool Cleared = false, bool ChestWaits = false,
    int? LeftSeconds = null, int Zone = 0, int Zones = 0, int Kills = 0, int Need = 0, bool Boss = false, int Falls = 0, int MaxFalls = 0);

/// <summary>รอบดันเจี้ยนที่กำลังลงอยู่ (จำไว้ข้ามการปิดเปิดแอป)</summary>
public sealed class DungeonRun
{
    public string Kind { get; set; } = Dungeons.Daily;
    public string? Tier { get; set; }
    public string? Scene { get; set; }
    public bool Ticket { get; set; }
    public DateTimeOffset StartUtc { get; set; }
    /// <summary>เห็นว่าอยู่ในห้องแล้ว (null = กดเข้าแล้วยังไม่ถึง)</summary>
    public DateTimeOffset? EnteredUtc { get; set; }
    /// <summary>ไม่เห็นว่าอยู่ในห้องตั้งแต่เมื่อไหร่ (โหลดแมปชั่วครู่ก็เป็น)</summary>
    public DateTimeOffset? OutSinceUtc { get; set; }
    public DateTimeOffset? ClearedUtc { get; set; }
    public bool ChestOpened { get; set; }
    public string? Loot { get; set; }
    public int Deaths { get; set; }
}

/// <summary>ผลของระดับหนึ่งในวันนี้</summary>
public sealed class DungeonTally
{
    public int Runs { get; set; }
    public int Cleared { get; set; }
    public int Failed { get; set; }
    /// <summary>ผลรอบล่าสุด (โชว์ในหน้าดันเจี้ยน)</summary>
    public string? Last { get; set; }
}

/// <summary>เข้าดันเจี้ยนผ่านหน้าต่างของเกม · UseTicket = ใช้ตั๋วรีดันเพิ่มรอบก่อนเข้า</summary>
public sealed record EnterDungeonCmd(string Kind, string Tier, string? Scene = null, bool UseTicket = false) : GameCommand($"เข้า{Dungeons.Name(Kind, Tier)}");
public sealed record OpenDungeonChestCmd() : GameCommand("เปิดหีบท้ายดันเจี้ยน");
public sealed record LeaveDungeonCmd() : GameCommand("ออกจากดันเจี้ยน");
/// <summary>รับของทั้งหมดในกล่องรางวัลแดนฝันร้าย (ใส่กระเป๋าได้เท่าไหร่รับเท่านั้น ที่เหลืออยู่ในกล่องเดิม)</summary>
public sealed record ClaimNightmareBoxCmd() : GameCommand("รับของในกล่องรางวัลแดนฝันร้าย");
