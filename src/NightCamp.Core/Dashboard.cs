using System.Globalization;
using System.Text.Json.Nodes;

namespace NightCamp.Core;

/// <summary>ผลหนึ่งชั่วโมงบนนาฬิกา · Exp = % ของเลเวลที่ได้ · Gold = เงินสุทธิ (ไม่นับฝาก/ถอนคลังร่วม)</summary>
public sealed record DashHour(DateTimeOffset Start, double Exp, long Gold);

/// <summary>เหตุการณ์สำคัญหนึ่งเรื่องจาก log</summary>
public sealed record DashEvent(DateTimeOffset At, string Text, bool Bad = false);

/// <summary>Plain = ยังไม่มีข้อมูล หรือแค่บอกให้รู้</summary>
public enum DashLevel { Plain, Good, Soon, Bad }

/// <summary>หนึ่งแถวใน "ต้องดู" และ "คิวถัดไป"</summary>
public sealed record DashRow(string Label, string Value, DashLevel Level = DashLevel.Plain);

/// <summary>ส่วนของแดชบอร์ดที่อ่านจาก log ของรอบล่าสุด (นับช่วงเดียวกับหน้าสรุป)</summary>
public sealed record DashboardRun(NightSummary Summary, IReadOnlyList<DashHour> Hours, IReadOnlyList<DashEvent> Events)
{
    public const int MaxHours = 8, MaxEvents = 4;

    public static DashboardRun? FromDirectory(string dir, TimeZoneInfo tz, DateTimeOffset? since = null)
    {
        var all = EventLog.ReadAll(dir).ToList();
        if (all.LastOrDefault()?["sid"]?.GetValue<string>() is not { } sid) return null;
        return Build(all.Where(e => e["sid"]?.GetValue<string>() == sid), sid, tz, since);
    }

    public static DashboardRun Build(IEnumerable<JsonObject> events, string sessionId, TimeZoneInfo tz, DateTimeOffset? since = null)
    {
        var list = events.Where(e => At(e) != default).OrderBy(At).ToList();
        return new(NightSummary.Build(list, sessionId, since), HoursOf(list, tz, since), EventsOf(list, since));
    }

    static DateTimeOffset At(JsonObject e) =>
        DateTimeOffset.TryParse(e["t"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : default;
    static string? S(JsonObject e, string key) => e[key]?.ToString() is { Length: > 0 } s ? s : null;
    static double? N(JsonObject e, string key) => double.TryParse(S(e, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    static List<DashHour> HoursOf(List<JsonObject> list, TimeZoneInfo tz, DateTimeOffset? since)
    {
        DateTimeOffset HourOf(DateTimeOffset t)
        {
            var l = TimeZoneInfo.ConvertTime(t, tz);
            return new DateTimeOffset(l.Year, l.Month, l.Day, l.Hour, 0, 0, l.Offset);
        }
        var sum = new SortedDictionary<DateTimeOffset, (double exp, double gold)>();
        (DateTimeOffset at, double exp, double? gold)? prev = null;
        double vault = 0; // ฝาก (+) ถอน (-) ที่ยอดเงินในตัวยังไม่ขยับตาม
        var seen = new HashSet<string>();
        foreach (var e in list)
        {
            var t = At(e);
            if (S(e, "type") == "vault_coin")
            {
                if (S(e, "key") is { } k && !seen.Add(k)) continue;
                vault += S(e, "op") switch { "in" => N(e, "coins") ?? 0, "out" => -(N(e, "coins") ?? 0), _ => 0 };
                continue;
            }
            if (S(e, "type") != "progress" || N(e, "lv") is not { } lv || N(e, "exp") is not { } xp) continue;
            double exp = lv * 100 + xp;
            // 0 ชั่วคราวตอนเกมโหลด: ใช้ยอดก่อนหน้าต่อ (ฝากเงินหมดตัวจริงมีรายการฝากมาก่อน)
            double? gold = N(e, "gold");
            if (gold == 0 && prev?.gold > 0 && vault <= 0) gold = null;
            if (prev is { } p && t > p.at)
            {
                double dExp = exp - p.exp, dGold = gold is { } g && p.gold is { } pg ? g - pg + vault : 0;
                // ช่วงที่คาบเกี่ยวสองชั่วโมง แบ่งตามเวลา · ส่วนก่อนกดรีเซ็ตไม่นับ
                for (var from = p.at; from < t;)
                {
                    var hour = HourOf(from);
                    var to = hour.AddHours(1) < t ? hour.AddHours(1) : t;
                    var start = since is { } s && s > from ? s : from;
                    if (start < to)
                    {
                        double part = (to - start) / (t - p.at);
                        var old = sum.GetValueOrDefault(hour);
                        sum[hour] = (old.exp + dExp * part, old.gold + dGold * part);
                    }
                    from = to;
                }
            }
            if (gold != null) vault = 0;
            prev = (t, exp, gold ?? prev?.gold);
        }
        return sum.TakeLast(MaxHours).Select(kv => new DashHour(kv.Key, Math.Round(kv.Value.exp, 2), (long)Math.Round(kv.Value.gold))).ToList();
    }

    static List<DashEvent> EventsOf(List<JsonObject> list, DateTimeOffset? since)
    {
        var got = new List<DashEvent>();
        double? level = null;
        string? farm = null;
        foreach (var e in list)
        {
            string? text = null;
            bool bad = false;
            switch (S(e, "type"))
            {
                case "progress":
                    if (N(e, "lv") is { } lv)
                    {
                        if (level is { } old && lv > old) text = $"อัปเป็น Lv {lv:0}";
                        level = lv;
                    }
                    break;
                case "dead":
                    text = "ตาย" + (S(e, "by") is { } by ? $"เพราะ {by}" : "") + (S(e, "map") is { } dm ? $" ที่ {dm}" : "");
                    bad = true;
                    break;
                case "boss_kill":
                    text = $"ฆ่าบอส {S(e, "name") ?? S(e, "boss") ?? "?"}" + (N(e, "n") is > 1 and var n ? $" {n:0} ครั้ง" : "");
                    break;
                case "shop_trip":
                    text = "กลับร้าน" + (N(e, "sold") is > 0 and var sold ? $" ขายได้ {sold:N0}" : "");
                    break;
                case "farm_confirmed":
                    // กลับมาฟาร์มแมปเดิมหลังไปร้าน/ตีบอส ไม่ใช่ข่าวใหม่
                    if (S(e, "map") is { } map && map != farm) { text = $"เริ่มฟาร์มที่ {map}"; farm = map; }
                    break;
                case "disconnected": text = "หลุดจากเกม"; bad = true; break;
                case "reconnected": text = "กลับเข้าเกมแล้ว"; break;
                case "dungeon" when S(e, "action") == "end":
                    bad = S(e, "ok") != "true";
                    text = (bad ? "ไม่ผ่าน" : "ผ่าน") + Dungeons.Name(S(e, "kind") ?? Dungeons.Daily, S(e, "tier"));
                    break;
                case "boss_hunt" when S(e, "action") == "start": text = $"ไปล่าบอส {S(e, "name") ?? "?"}"; break;
                case "boss_rest" when S(e, "action") == "start": text = $"พักตีบอส {S(e, "minutes")} นาที"; break;
                case "death_guard" when S(e, "action") == "rest": text = $"ตายซ้ำ พักที่แคมป์ {S(e, "minutes")} นาที"; bad = true; break;
            }
            if (text != null && !(At(e) < since)) got.Add(new(At(e), text, bad));
        }
        got.Reverse();
        return got.Take(MaxEvents).ToList();
    }
}

/// <summary>ตัวเลขคาดการณ์บนแดชบอร์ด: คิดจากอัตราของชั่วโมงล่าสุด จึงขึ้น "~" เสมอ</summary>
public static class Dashboard
{
    static readonly TimeSpan Window = TimeSpan.FromHours(1);

    public static string About(double hours)
    {
        int m = (int)Math.Round(Math.Max(0, hours) * 60);
        return hours > 48 ? "~เกิน 2 วัน" : m >= 60 ? $"~{m / 60} ชม." + (m % 60 > 0 ? $" {m % 60} นาที" : "") : $"~{Math.Max(1, m)} นาที";
    }

    /// <summary>อีกกี่ชั่วโมงถึงเลเวลหน้า (null = ข้อมูลยังไม่พอ หรือ EXP ไม่ขึ้น)</summary>
    public static double? HoursToLevel(Observation o, Economy eco) =>
        !o.ExpMax && o.ExpPercent is { } xp && eco.ExpPerHour(Window) is > 0 and var rate ? (100 - xp) / rate : null;

    static double? Until(int? have, int floor, double? perHour) =>
        have is { } h && perHour is > 0 and var r ? Math.Max(0, h - floor) / r : null;

    static double? RedHours(Observation o, AppSettings s, Economy eco) => Until(o.RedPotions, s.MinRedPotions, eco.UsedPerHour(Window, false));
    static double? BlueHours(Observation o, AppSettings s, Economy eco) => Until(o.BluePotions, s.MinBluePotions, eco.UsedPerHour(Window, true));
    static double? BagHours(Observation o, AppSettings s, Economy eco) =>
        s.ShopWeightPercent > 0 && o.Weight is { } w && o.WeightMax is > 0 and var max && eco.WeightPerHour(Window) is > 0 and var r
            ? Math.Max(0, max * s.ShopWeightPercent / 100.0 - w) / r : null;

    /// <summary>ของที่ต้องคอยดู: ยา ความทน กระเป๋า</summary>
    public static IReadOnlyList<DashRow> Watch(Observation? o, AppSettings s, Economy? eco)
    {
        eco ??= new();
        DashRow Potion(string label, int? have, int floor, bool blue, double? hours)
        {
            if (have is not { } n) return new(label, "–");
            label += $" {n:N0} ขวด";
            if (n < floor) return new(label, $"ต่ำกว่าขั้นต่ำ {floor}", DashLevel.Bad);
            if (hours is { } h) return new(label, $"พออีก {About(h)}", h < 1 ? DashLevel.Soon : DashLevel.Good);
            return eco.UsedPerHour(Window, blue) != null ? new(label, "แทบไม่ได้ใช้", DashLevel.Good) : new(label, "รอข้อมูล");
        }
        var rows = new List<DashRow>
        {
            Potion("ยาแดง", o?.RedPotions, s.MinRedPotions, false, o == null ? null : RedHours(o, s, eco)),
            Potion("ยาฟ้า", o?.BluePotions, s.MinBluePotions, true, o == null ? null : BlueHours(o, s, eco)),
        };
        int repair = s.RepairBelowPercent;
        rows.Add(o?.MinDurability is not { } dur ? new("ความทน", "–")
            : dur < Math.Max(repair, 20) ? new($"ความทน {dur}%", "ต้องซ่อม", DashLevel.Bad)
            : dur < repair + 10 ? new($"ความทน {dur}%", "ใกล้ต้องซ่อม", DashLevel.Soon)
            : new($"ความทน {dur}%", "ยังไม่ต้องซ่อม", DashLevel.Good));
        if (o?.Weight is { } w && o.WeightMax is > 0 and var max)
        {
            double pct = 100.0 * w / max;
            int limit = s.ShopWeightPercent > 0 ? s.ShopWeightPercent : 90; // ปิดไปขาย: ดูจุดที่ AUTO ของเกมหยุดแทน
            var h = BagHours(o, s, eco);
            rows.Add(pct >= limit ? new($"กระเป๋า {pct:0}%", s.ShopWeightPercent > 0 ? "ถึงจุดไปขายแล้ว" : "หนักเกินไป", DashLevel.Bad)
                : new($"กระเป๋า {pct:0}%", h is { } x ? $"ถึง {limit}% ใน {About(x)}" : $"ไปขายที่ {limit}%",
                    h < 0.5 || pct >= limit - 5 ? DashLevel.Soon : h == null ? DashLevel.Plain : DashLevel.Good));
        }
        else rows.Add(new("กระเป๋า", "–"));
        return rows;
    }

    /// <summary>ไปร้านรอบหน้าเพราะอะไร และอีกกี่ชั่วโมง (อย่างที่ถึงก่อน)</summary>
    public static (double Hours, string Why)? NextShop(Observation o, AppSettings s, Economy eco)
    {
        var all = new List<(double Hours, string Why)>();
        if (s.BuyPotions && s.MinRedPotions > 0 && RedHours(o, s, eco) is { } r) all.Add((r, "ยาแดงใกล้หมด"));
        if (s.BuyPotions && s.MinBluePotions > 0 && s.BuyBlueTo > 0 && BlueHours(o, s, eco) is { } b) all.Add((b, "ยาฟ้าใกล้หมด"));
        if (!s.UsePremiumShop && BagHours(o, s, eco) is { } w) all.Add((w, "กระเป๋าหนัก"));
        return all.Count == 0 ? null : all.MinBy(x => x.Hours);
    }

    /// <summary>บอสในลิสต์ที่จะได้ตีถัดไป · At &lt;= now = เกิดอยู่ตอนนี้</summary>
    public static (BossInfo Boss, DateTimeOffset At)? NextBoss(IEnumerable<BossInfo>? list, AppSettings s,
        IReadOnlyDictionary<string, DateTimeOffset>? skip, DateTimeOffset now, string? current = null)
    {
        var picks = s.BossPicks.Select(p => p.Key).ToHashSet();
        var all = new List<(BossInfo Boss, DateTimeOffset At)>();
        foreach (var b in list ?? [])
        {
            if (!picks.Contains(b.Key) || b.Key == current) continue;
            var skipTo = skip?.GetValueOrDefault(b.Key) ?? default;
            if (b.LiveAt(now) && !b.DownHere && skipTo <= now) all.Add((b, b.Start!.Value));
            else if (b.Start is { } st && st > now && st >= skipTo) all.Add((b, st));
            else if (b.Next is { } nx && nx > now) all.Add((b, nx));
        }
        return all.Count == 0 ? null : all.MinBy(x => x.At);
    }

    /// <summary>คิวถัดไป: บอส ร้าน ดันเจี้ยน ใบคูณที่เปิดใช้ · current = บอสที่กำลังตีอยู่ (ไม่ใช่คิวถัดไป)</summary>
    public static IReadOnlyList<DashRow> Queue(Observation? o, AppSettings s, Economy? eco, IEnumerable<BossInfo>? bosses,
        RunState? st, string? current, DateTimeOffset now, TimeZoneInfo tz)
    {
        string Hm(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm", CultureInfo.InvariantCulture);
        var rows = new List<DashRow>();
        if (s is { PartyBossHunt: true, PartySync: PartySyncMode.Follower }) rows.Add(new("บอส", "ล่าบอสปาร์ตี้ · รอหัวตี้เรียก"));
        else if (!s.BossHuntOn) rows.Add(new("บอส", "ปิดล่าบอสอยู่"));
        else if (s.BossPicks.Count == 0) rows.Add(new("บอส", "ยังไม่ได้เลือกบอส"));
        else if (s.BossRestOn && st?.BossRestUntilUtc is { } rest && rest > now) rows.Add(new("พักตีบอส", $"ถึง {Hm(rest)}"));
        else if (NextBoss(bosses, s, st?.BossSkip, now, current) is { } nb)
            rows.Add(new($"บอส{nb.Boss.Name}", nb.At <= now ? "เกิดอยู่" + (nb.Boss.End is { } end ? $" · ถึง {Hm(end)}" : "") : $"{Hm(nb.At)} · อีก {About((nb.At - now).TotalHours)[1..]}"));
        else rows.Add(new("บอส", "รอตารางจากเกม"));

        rows.Add(new("กลับร้านลุงโกโก้", o == null ? "–" : eco == null || NextShop(o, s, eco) is not { } shop ? "รอข้อมูล"
            : (shop.Hours <= 0 ? "เร็ว ๆ นี้" : $"อีก {About(shop.Hours)}") + $" · {shop.Why}"));
        rows.Add(new("ดันเจี้ยนวันนี้", DungeonRounds(st, s, now)));
        foreach (var (kind, name, on) in new[] { ("exp", "EXP", s.UseExpBoost), ("job", "Job", s.UseJobBoost), ("drop", "Drop", s.UseDropBoost) })
            if (on && o?.Boosts?.GetValueOrDefault(kind) is { } bo)
                rows.Add(new($"ใบคูณ {name}", (bo.LeftSeconds > 0 ? $"เหลือ {(bo.LeftSeconds + 59) / 60} นาที" : "ยังไม่ได้ใช้") + $" · มี {bo.Have:N0} ใบ"));
        return rows;
    }

    static string DungeonRounds(RunState? st, AppSettings s, DateTimeOffset now)
    {
        if (!s.DungeonOn && !s.NightmareOn) return "ปิดอยู่";
        if (st?.DungeonRun is { EnteredUtc: not null }) return "กำลังลงอยู่";
        var day = Dungeons.DayOf(now);
        if (st?.Dungeon is not { } d || st.DungeonUtc is not { } at || Dungeons.DayOf(at) != day) return "รออ่านจากเกม";
        int done = 0, all = 0;
        if (s.DungeonOn)
            foreach (var t in d.Daily.Where(t => !t.Low && s.DungeonTiers.Contains(t.Key))) { done += Math.Max(0, t.Runs - t.Left); all += t.Runs; }
        if (s.NightmareOn && !d.NightmareLow)
        {
            done += st.DungeonDay == day ? st.DungeonToday.GetValueOrDefault(Dungeons.Nightmare)?.Runs ?? 0 : 0;
            all += s.NightmareRuns;
        }
        return all == 0 ? "ยังลงไม่ได้" : $"ลงแล้ว {done}/{all} รอบ";
    }

    /// <summary>ตอนล่าบอส: ใส่เซ็ตไหนอยู่ และธาตุของเซ็ตตีบอสตัวนี้แรงขึ้นหรือเบาลง · null = ยังอ่านเซ็ตไม่ได้</summary>
    public static DashRow? SetInUse(IReadOnlyList<WeaponSet>? sets, BossInfo boss)
    {
        if (sets?.FirstOrDefault(x => x.On) is not { } on) return null;
        double power = BossSet.Power(boss, on.Element);
        return new($"ใช้เซ็ต {on.No} · {on.ElementText}",
            boss.Hits == null ? BossSet.IsWeak(boss, on.Element) ? "บอสแพ้ธาตุนี้" : ""
                : power > 1.001 ? $"ตีแรงขึ้น {power:0.##} เท่า" : power < 0.999 ? $"ตีเบาลง เหลือ {power:0.##} เท่า" : "ตีแรงปกติ",
            power > 1.001 || BossSet.IsWeak(boss, on.Element) ? DashLevel.Good : power < 0.999 ? DashLevel.Bad : DashLevel.Plain);
    }
}
