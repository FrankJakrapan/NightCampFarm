using System.Text;
using System.Text.Json.Nodes;

namespace NightCamp.Core;

/// <summary>Morning report built from the JSONL log of one session.</summary>
public sealed class NightSummary
{
    public string SessionId { get; init; } = "";
    public DateTimeOffset? Start { get; init; }
    public DateTimeOffset? End { get; init; }
    public Dictionary<string, TimeSpan> FarmByMap { get; init; } = [];
    public TimeSpan Disconnected { get; init; }
    public TimeSpan Unclear { get; init; }
    public int RecoverOk { get; init; }
    public int RecoverFail { get; init; }
    public string? LastStep { get; init; }
    public string? LastFailure { get; init; }
    public List<(DateTimeOffset ordered, DateTimeOffset? confirmed)> MainReturns { get; init; } = [];
    public List<DateTimeOffset> BackupStarts { get; init; } = [];

    public (int lv, double exp)? First { get; init; }
    public (int lv, double exp)? Last { get; init; }
    public int Deaths { get; init; }
    public int Potions { get; init; }
    public long? FirstGold { get; init; }
    public long? LastGold { get; init; }
    /// <summary>เงินที่ได้มาทั้งหมดในรอบนี้ (รวมดรอป ขายของ รางวัล)</summary>
    public long GoldEarned { get; init; }
    /// <summary>เงินที่ใช้ไปทั้งหมดในรอบนี้ (ซื้อยา ซ่อม วาร์ป เมล็ด ตลาด ฯลฯ)</summary>
    public long GoldSpent { get; init; }
    /// <summary>เงินที่ได้จากการขายของในรอบกลับร้านทั้งหมด (ก่อนหักค่ายา/ซ่อม)</summary>
    public long Sold { get; init; }
    /// <summary>เงินที่ได้จากการขายของที่ติ๊กไว้ (sell_picks)</summary>
    public long PickSold { get; init; }
    /// <summary>เงินที่ได้จากดรอปมอน / รางวัล / อื่น ๆ (นอกเหนือจากการขาย)</summary>
    public long DropOrOtherGold => Math.Max(0, GoldEarned - Sold - PickSold);
    /// <summary>ค่ายาและไอเทมที่ซื้อจากร้านลุงโกโก้</summary>
    public long ShopPotionsSpent { get; init; }
    /// <summary>ค่าซ่อมอุปกรณ์</summary>
    public long RepairSpent { get; init; }
    /// <summary>รายจ่ายอื่น ๆ (ค่าวาร์ป เมล็ด ตลาด ฯลฯ)</summary>
    public long OtherSpent => Math.Max(0, GoldSpent - ShopPotionsSpent - RepairSpent);
    public int ShopTrips { get; init; }
    public long? Kills { get; init; }
    public double? KillsPerHour => Kills is { } k && (FarmTotal.TotalHours > 0 ? FarmTotal.TotalHours : ((End ?? Start ?? default) - (Start ?? default)).TotalHours) is > 0 and var hrs ? k / hrs : null;
    public long? GoldGained => FirstGold is { } a && LastGold is { } b ? b - a : null;
    public TimeSpan FarmTotal => FarmByMap.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b);

    /// <summary>Latest session in the log directory (or a given one).</summary>
    public static NightSummary? FromDirectory(string dir, string? sessionId = null)
    {
        var all = EventLog.ReadAll(dir).ToList();
        sessionId ??= all.LastOrDefault()?["sid"]?.GetValue<string>();
        if (sessionId == null) return null;
        return Build(all.Where(e => e["sid"]?.GetValue<string>() == sessionId), sessionId);
    }

    public static NightSummary Build(IEnumerable<JsonObject> events, string sessionId)
    {
        var list = events.OrderBy(e => T(e)).ToList();
        var farm = new Dictionary<string, TimeSpan>();
        string? farmMap = null;
        DateTimeOffset farmSince = default;
        DateTimeOffset? discSince = null;
        TimeSpan disc = TimeSpan.Zero;
        int ok = 0, fail = 0;
        string? lastStep = null, lastFail = null;
        var returns = new List<(DateTimeOffset, DateTimeOffset?)>();
        var backups = new List<DateTimeOffset>();
        (int, double)? first = null, last = null;
        int deaths = 0, potions = 0, trips = 0;
        long? firstGold = null, lastGold = null, prevGold = null, prevKills = null;
        long earned = 0, spent = 0, sold = 0, pickSold = 0, shopPotions = 0, repairSpent = 0, killsTotal = 0;
        bool hasKills = false;

        void CloseFarm(DateTimeOffset at)
        {
            if (farmMap == null) return;
            farm[farmMap] = farm.GetValueOrDefault(farmMap) + (at - farmSince);
            farmMap = null;
        }

        foreach (var e in list)
        {
            var t = T(e);
            var type = S(e, "type");
            switch (type)
            {
                case "farm_confirmed":
                    CloseFarm(t);
                    farmMap = S(e, "map");
                    farmSince = t;
                    break;
                case "farm_end":
                    CloseFarm(t);
                    break;
                case "disconnected":
                    CloseFarm(t);
                    discSince ??= t;
                    break;
                case "reconnected":
                    if (discSince is { } d) { disc += t - d; discSince = null; }
                    break;
                case "result":
                    ok++;
                    lastStep = S(e, "step");
                    break;
                case "recover_fail":
                    fail++;
                    lastStep = S(e, "step");
                    lastFail = $"{S(e, "title")}: {S(e, "reason")}";
                    break;
                case "action":
                    lastStep = S(e, "step");
                    break;
                case "progress":
                    if (int.TryParse(S(e, "lv"), out var lv) && double.TryParse(S(e, "exp"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var xp))
                    {
                        first ??= (lv, xp);
                        last = (lv, xp);
                    }
                    if (long.TryParse(S(e, "gold"), out var gold))
                    {
                        firstGold ??= gold;
                        if (prevGold is { } pg)
                        {
                            var dg = gold - pg;
                            if (dg > 0) earned += dg;
                            else if (dg < 0) spent += -dg;
                        }
                        prevGold = gold;
                        lastGold = gold;
                    }
                    if (long.TryParse(S(e, "kills"), out var kl))
                    {
                        hasKills = true;
                        if (prevKills is { } pk && kl > pk) killsTotal += kl - pk;
                        prevKills = kl;
                    }
                    break;
                case "shop_trip":
                    trips++;
                    var det = S(e, "detail");
                    sold += SoldIn(det);
                    shopPotions += PaidIn(det);
                    repairSpent += RepairIn(det);
                    break;
                case "sell_picks":
                    pickSold += SoldIn(S(e, "detail"));
                    break;
                case "dead":
                    deaths++;
                    break;
                case "potion":
                    potions++;
                    break;
                case "backup_timer":
                    backups.Add(t);
                    break;
                case "main_return_ordered":
                    returns.Add((t, null));
                    break;
                case "main_confirmed":
                    if (returns.Count > 0 && returns[^1].Item2 == null) returns[^1] = (returns[^1].Item1, t);
                    break;
            }
        }

        var start = list.Count > 0 ? T(list[0]) : (DateTimeOffset?)null;
        var end = list.Count > 0 ? T(list[^1]) : (DateTimeOffset?)null;
        if (end is { } en)
        {
            CloseFarm(en);
            if (discSince is { } d) disc += en - d;
        }
        var total = start is { } s && end is { } e2 ? e2 - s : TimeSpan.Zero;
        var farmTotal = farm.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b);
        var unclear = total - farmTotal - disc;
        if (unclear < TimeSpan.Zero) unclear = TimeSpan.Zero;

        return new NightSummary
        {
            SessionId = sessionId,
            Start = start,
            End = end,
            FarmByMap = farm,
            Disconnected = disc,
            Unclear = unclear,
            RecoverOk = ok,
            RecoverFail = fail,
            LastStep = lastStep,
            LastFailure = lastFail,
            MainReturns = returns,
            BackupStarts = backups,
            First = first,
            Last = last,
            Deaths = deaths,
            Potions = potions,
            FirstGold = firstGold,
            LastGold = lastGold,
            GoldEarned = earned,
            GoldSpent = spent,
            Sold = sold,
            PickSold = pickSold,
            ShopPotionsSpent = shopPotions,
            RepairSpent = repairSpent,
            ShopTrips = trips,
            Kills = hasKills ? killsTotal : null,
        };
    }

    public string ToThaiText(TimeZoneInfo tz)
    {
        string L(DateTimeOffset? t) => t is { } v ? TimeZoneInfo.ConvertTime(v, tz).ToString("dd/MM HH:mm") : "-";
        static string D(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} ชม. {t.Minutes} นาที" : $"{(int)t.TotalMinutes} นาที";
        var sb = new StringBuilder();
        sb.AppendLine($"รอบ {SessionId}");
        sb.AppendLine($"เริ่ม {L(Start)}  ถึง {L(End)}  ({D((End ?? default) - (Start ?? default))})");
        if (First is { } f && Last is { } l)
        {
            // EXP is % of the current level: gained = whole levels + difference in %.
            var gained = (l.lv - f.lv) * 100 + (l.exp - f.exp);
            sb.AppendLine($"เลเวล {f.lv} ({f.exp:0.00}%) → {l.lv} ({l.exp:0.00}%) · เพิ่ม {l.lv - f.lv} เลเวล (รวมประมาณ {gained:0.0}% ของเลเวล)");
        }
        if (GoldGained is { } gg)
        {
            sb.AppendLine($"เงิน {FirstGold:N0} → {LastGold:N0} · ได้ +{GoldEarned:N0} · ใช้ -{GoldSpent:N0} · สุทธิ {(gg >= 0 ? "+" : "")}{gg:N0} · เหลือ {LastGold:N0}");
            if (GoldEarned > 0) sb.AppendLine($"  • รายรับ: ดรอป/อื่น ๆ +{DropOrOtherGold:N0} · ขายร้าน +{Sold:N0}" + (PickSold > 0 ? $" · ขายที่ติ๊ก +{PickSold:N0}" : ""));
            if (GoldSpent > 0) sb.AppendLine($"  • รายจ่าย: ค่ายา/ของ -{ShopPotionsSpent:N0}" + (RepairSpent > 0 ? $" · ซ่อม -{RepairSpent:N0}" : "") + (OtherSpent > 0 ? $" · วาร์ป/อื่น ๆ -{OtherSpent:N0}" : ""));
        }
        if (Kills is { } km)
            sb.AppendLine($"ฆ่ามอน {km:N0} ตัว" + (KillsPerHour is { } kph ? $" ({kph:N0} ตัว/ชม.)" : ""));
        sb.AppendLine($"ตาย {Deaths} ครั้ง · แอปกินยาแดงให้ {Potions} ครั้ง");
        sb.AppendLine($"ฟาร์มที่ยืนยันได้รวม {D(FarmTotal)}");
        foreach (var kv in FarmByMap.OrderByDescending(k => k.Value))
            sb.AppendLine($"  • {kv.Key}: {D(kv.Value)}");
        sb.AppendLine($"หลุดจากเกม {D(Disconnected)} · สถานะไม่ชัด/เดินทาง/รอ {D(Unclear)}");
        sb.AppendLine($"กู้สำเร็จ {RecoverOk} ครั้ง · ล้มเหลว {RecoverFail} ครั้ง");
        foreach (var b in BackupStarts) sb.AppendLine($"เริ่มนับรอบสำรอง {L(b)}");
        foreach (var (o, c) in MainReturns)
            sb.AppendLine($"สั่งกลับแมปหลัก {L(o)} · ยืนยันฟาร์มหลัก {(c is null ? "ยังไม่ยืนยัน" : L(c))}");
        sb.AppendLine($"ขั้นล่าสุด: {LastStep ?? "-"}");
        if (LastFailure != null) sb.AppendLine($"ล้มเหลวล่าสุด: {LastFailure}");
        return sb.ToString();
    }

    /// <summary>ยอดขายจากข้อความ shop_trip เช่น "ขายอุปกรณ์ 46 ชิ้น วัตถุดิบ 17 ชนิด ได้ 80,595"</summary>
    internal static long SoldIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ขาย[^·]*?ได้ ([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    internal static long PaidIn(string? detail)
    {
        if (detail == null) return 0;
        long sum = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(detail, @"จ่าย ([\d,]+)"))
            if (long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v)) sum += v;
        return sum;
    }

    internal static long RepairIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ซ่อม[^·]*?([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    static DateTimeOffset T(JsonObject e) => DateTimeOffset.Parse(e["t"]!.GetValue<string>());
    static string? S(JsonObject e, string k) => e[k]?.ToString();
}
