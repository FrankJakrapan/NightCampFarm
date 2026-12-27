namespace NightCamp.Core;

/// <summary>ผลวัดจริงของแมป: EXP (% ของเลเวล), ยาแดงที่ใช้, เงินสุทธิ ระหว่างฟาร์มด้วย AUTO</summary>
public sealed class MapStat
{
    public int Level { get; set; }
    public double Minutes { get; set; }
    public double Exp { get; set; }
    public int Red { get; set; }
    public long Gold { get; set; }

    public double ExpPerHour => Minutes > 0 ? Exp / Minutes * 60 : 0;
    public double RedPerMinute => Minutes > 0 ? Red / Minutes : 0;
    public double GoldPerHour => Minutes > 0 ? Gold / Minutes * 60 : 0;
}

/// <summary>ผลทดสอบฟาร์มสั้น ๆ ของแมปหนึ่ง (null = วัดไม่ได้ เช่น ไปไม่ถึง/ตาย)</summary>
public sealed record TestResult(string Name, string Region, int LvMin, int LvMax, double? ExpPerMin, double? RedPerMin, long? GoldPerMin, string? Note)
{
    /// <summary>รหัสแมปในเกม (ชั้นดันเจี้ยน: ใช้เดินทาง) · EXP ที่นี่ % ตามที่เกมบอก · จับเวลาจริงกี่นาที</summary>
    public string? Id { get; init; }
    public bool Dungeon { get; init; }
    public int? GameExpPct { get; init; }
    public double? Minutes { get; init; }
    /// <summary>ทดสอบแมปเงิน: ของดรอปที่ได้ต่อนาที (ราคาขายลุงโกโก้)</summary>
    public long? LootPerMin { get; init; }
    /// <summary>ทดสอบแมปเงิน: เงินสุทธิต่อนาที = เหรียญ + ของดรอป − ค่ายาที่ใช้ (ราคาซื้อ)</summary>
    public long? MoneyPerMin { get; init; }
    /// <summary>ค่ายาแดง/ฟ้าที่ใช้ต่อนาที (ราคาซื้อ) · ทดสอบแมปเงิน</summary>
    public long? PotionCostPerMin => MoneyPerMin is { } m ? (GoldPerMin ?? 0) + (LootPerMin ?? 0) - m : null;

    public MapRef ToMapRef() => new() { Region = Region, Name = Name, Id = Dungeon ? Id : null };
}

/// <summary>ผลทดสอบแมป EXP รอบล่าสุด (เมนูทดสอบแมป EXP · เก็บใน exptest.json ข้าง state.json)</summary>
public sealed class ExpTestReport
{
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int Level { get; set; }
    public double MinutesPerMap { get; set; }
    /// <summary>มีแมปที่ติ๊กไว้ทดสอบก่อน</summary>
    public bool FromList { get; set; }
    public string? LvRange { get; set; }
    public bool Cancelled { get; set; }
    public List<TestResult> Results { get; set; } = [];
    /// <summary>ตั้งแมปหลัก/สำรองจากผลนี้แล้ว (ชื่อแมป) · null = ยังไม่ได้ตั้ง</summary>
    public string? AppliedMain { get; set; }
    public List<string>? AppliedBackups { get; set; }
}

public static class ExpTestStore
{
    public static string PathNextTo(string statePath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(statePath) ?? ".", "exptest.json");
    /// <summary>ผลทดสอบแมปเงินรอบล่าสุด (ไฟล์แยกจากทดสอบ EXP · รูปแบบเดียวกัน)</summary>
    public static string MoneyPathNextTo(string statePath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(statePath) ?? ".", "moneytest.json");

    public static ExpTestReport? Load(string path)
    {
        try { return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<ExpTestReport>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or NotSupportedException) { return null; }
    }

    public static void Save(string path, ExpTestReport r)
    {
        try { AtomicFile.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(r)); } catch (IOException) { }
    }
}

/// <summary>
/// เมนูทดสอบแมป EXP: เลือกแมปที่จะลอง และเรียงผลหลังลองเสร็จ
/// ใช้ข้อมูลที่เกมโหลดไว้แล้วในหน้าเกม (สมุดแมป: เลเวลมอน, EXP ที่นี่ %, เข้าได้ไหม) กับผลฟาร์มจริงที่แอปเก็บไว้ ไม่ขอข้อมูลจากเซิร์ฟเวอร์เพิ่ม
/// </summary>
public static class ExpTestPlan
{
    /// <summary>ช่วงเลเวลมอนตัวสูงสุดที่ยอมให้ลอง (ตั้งเอง หรือ ตามเลเวลตัว: −MaxLevelBelow ถึง +4)</summary>
    public static (int Min, int Max) LvWindow(AppSettings s, int charLv) => Window(s, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax, charLv);

    internal static (int Min, int Max) Window(AppSettings s, bool on, int min, int max, int charLv) =>
        on ? (Math.Min(min, max), Math.Max(min, max)) : (charLv - s.EasierMapMaxLevelBelow, charLv + 4);

    /// <summary>ตั้งค่าของการทดสอบแต่ละแบบ: แมปที่ติ๊ก จำนวนแมป ช่วงเลเวลมอน และผลวัดจริงที่ใช้เรียงแมปที่ EXP ที่นี่เท่ากัน</summary>
    internal sealed record Spec(IReadOnlyList<string> List, int Maps, (int Min, int Max) Window, Func<MapStat, double> Measured);

    static Spec ExpSpec(AppSettings s, int charLv) => new(s.ExpTestList, s.ExpTestMaps, LvWindow(s, charLv), st => st.ExpPerHour);

    /// <summary>
    /// แมปที่จะลอง ExpTestMaps แมป: แมปที่ติ๊กไว้ก่อนตามลำดับที่ติ๊ก (ข้ามแมปที่ไม่มีในเกม/เข้าไม่ได้) แล้วแอปเลือกที่เหลือจนครบ
    /// (ไม่ติ๊กเลย = แอปเลือกเองทั้งหมด · ติ๊กครบ/เกินจำนวน = ทดสอบแค่ที่ติ๊ก) ·
    /// แอปเลือก: แมปที่เข้าได้และเลเวลมอนตัวสูงสุดอยู่ในช่วง เรียงจาก EXP ที่นี่ % ของเกม แล้วผลฟาร์มจริงที่เคยวัด
    /// แล้วเลเวลมอนใกล้ตัว · ช่วงเลเวลเดียวกันไม่เกิน 2 แมป (ได้ลองหลายระดับความยาก) ·
    /// แล้วเพิ่มแมปที่เกมแนะนำ (Recommended) ให้นอกเหนือจาก ExpTestMaps ต่อจากแมปที่ติ๊ก · ติ๊กครบจำนวนแล้ว = ไม่เพิ่ม
    /// </summary>
    public static List<MapInfo> Pick(IReadOnlyList<MapInfo> book, AppSettings s, int charLv, IReadOnlyDictionary<string, MapStat>? stats = null) =>
        WithRecommended(book, s, charLv, stats, []);

    /// <summary>เอาแมปที่เกมแนะนำมากี่อันดับแรก (เท่าที่แผนที่ในเกมโชว์)</summary>
    public const int RecommendedMax = 5;

    /// <summary>แมปแนะนำของเกม ("แมพที่เหมาะกับเรา") อันดับแรก ๆ ที่เข้าได้ · ตั้งช่วงเลเวลมอนเอง = เฉพาะที่อยู่ในช่วง</summary>
    public static List<MapInfo> Recommended(IReadOnlyList<MapInfo> book, AppSettings s)
    {
        var (lo, hi) = s.ExpTestLvOn ? LvWindow(s, 0) : (int.MinValue, int.MaxValue);
        return [.. book.Where(m => m.Rank != null && Open(m, s) && m.LvMax >= lo && m.LvMax <= hi).OrderBy(m => m.Rank).DistinctBy(m => m.Name).Take(RecommendedMax)];
    }

    static bool Open(MapInfo m, AppSettings s) => m.Blocked == null && m.LvMax > 0 && !s.CampNames.Contains(m.Name) && s.ExcludedMobElementOf(m) == null;

    /// <summary>แมปที่ติ๊ก → แมปแนะนำของเกม → แมปที่แอปเลือก (เลือกเหมือนไม่มีแมปแนะนำ) · ไม่รวม kept (ทดสอบไปแล้ว/กำลังทดสอบ)</summary>
    static List<MapInfo> WithRecommended(IReadOnlyList<MapInfo> book, AppSettings s, int charLv, IReadOnlyDictionary<string, MapStat>? stats, List<MapInfo> kept)
    {
        bool Ticked(MapInfo m) => s.ExpTestList.Contains(m.Name);
        bool full = book.Where(m => Ticked(m) && Open(m, s)).DistinctBy(m => m.Name).Count() >= Math.Clamp(s.ExpTestMaps, 1, 30);
        var rec = full ? [] : Recommended(book, s).Where(m => !Ticked(m)).ToList();
        // แมปแนะนำที่ทดสอบไปแล้วไม่กินจำนวนของแมปที่แอปเลือก
        var own = Pick(book, s, ExpSpec(s, charLv), charLv, stats, [.. kept.Where(k => !rec.Any(r => r.Name == k.Name))]);
        return [.. own.Where(Ticked).Concat(rec).Concat(own).DistinctBy(m => m.Name).Where(m => !kept.Any(k => k.Name == m.Name))];
    }

    /// <summary>
    /// แก้รายการแมประหว่างทดสอบ: แมปที่ทดสอบแล้วกับแมปที่กำลังทดสอบ (ถึงลำดับ index) คงเดิม ที่เหลือเลือกใหม่ตามตั้งค่าตอนนี้
    /// แมปที่ติ๊กไว้มาต่อจากแมปที่กำลังทดสอบและได้ทดสอบทุกแมป แม้รวมแล้วเกินจำนวนที่ตั้ง · แอปเลือกเพิ่มเฉพาะที่ยังไม่ครบจำนวน
    /// </summary>
    public static List<MapInfo> Replan(IReadOnlyList<MapInfo> queue, int index, IReadOnlyList<MapInfo> book, AppSettings s, int charLv, IReadOnlyDictionary<string, MapStat>? stats = null)
    {
        var kept = queue.Take(index + 1).ToList();
        return [.. kept, .. WithRecommended(book, s, charLv, stats, kept)];
    }

    internal static List<MapInfo> Pick(IReadOnlyList<MapInfo> all, AppSettings s, Spec spec, int charLv, IReadOnlyDictionary<string, MapStat>? stats, List<MapInfo> kept)
    {
        var book = all.Where(m => !kept.Any(k => k.Name == m.Name)).ToList();
        var listed = spec.List.Select(n => book.FirstOrDefault(m => m.Name == n)).OfType<MapInfo>().Where(m => Open(m, s)).DistinctBy(m => m.Name).ToList();
        int want = Math.Max(0, Math.Clamp(spec.Maps, 1, 30) - kept.Count);
        if (listed.Count >= want) return listed;
        var (lo, hi) = spec.Window;
        double Measured(MapInfo m) => stats != null && stats.TryGetValue(m.Name, out var st) && st.Minutes >= 3 ? spec.Measured(st) : -1;
        var auto = book.Where(m => Open(m, s) && m.LvMax >= lo && m.LvMax <= hi && !listed.Any(l => l.Name == m.Name))
            .OrderByDescending(m => m.ExpPct ?? -1).ThenByDescending(Measured).ThenBy(m => Math.Abs(m.LvMax - charLv))
            .GroupBy(m => (m.LvMin, m.LvMax)).SelectMany(g => g.Take(2 - kept.Count(k => (k.LvMin, k.LvMax) == g.Key)))
            .OrderByDescending(m => m.ExpPct ?? -1).ThenByDescending(Measured).ThenBy(m => Math.Abs(m.LvMax - charLv))
            .Take(want - listed.Count);
        return [.. listed, .. auto];
    }

    /// <summary>
    /// ตั้งแมปหลัก = อันดับ 1 · แมปสำรอง = อันดับถัดไป ExpTestBackups แมป (เฉพาะแมปที่วัดได้และไม่เปลืองยาเกิน) · จดไว้ในผลทดสอบว่าตั้งแล้ว
    /// คืนข้อความบอกผล · null = ไม่มีแมปที่ใช้ได้ (ไม่แก้อะไร)
    /// </summary>
    public static string? Apply(AppSettings s, ExpTestReport rep) =>
        ApplyRanked(s, rep, Rank(rep.Results, s.MaxPotionsPerMinute), s.ExpTestBackups, r => r.ExpPerMin is > 0);

    /// <summary>ตั้งแมปหลัก/สำรองจากผลที่เรียงแล้ว (ใช้ทั้งทดสอบ EXP และทดสอบเงิน) · got = แมปที่วัดได้ผล (ใช้เติมแมปสำรองตอนแมปไม่เปลืองยาไม่พอ)</summary>
    internal static string? ApplyRanked(AppSettings s, ExpTestReport rep, List<(TestResult R, bool Ok, string? Why)> ranked, int backups, Func<TestResult, bool> got)
    {
        var ok = ranked.Where(x => x.Ok).Select(x => x.R).ToList();
        if (ok.Count == 0) return null;
        var main = ok[0];
        int want = Math.Clamp(backups, 0, 10);
        // แมปสำรองที่ไม่เปลืองยาไม่พอ: เติมด้วยแมปที่ได้ EXP แต่ใช้ยาเกิน (ใช้ยาน้อยก่อน) · แมปสำรองว่าง = ตายซ้ำแล้วยืนพักที่แคมป์
        // (ไอดี 2, 16 ธ.ค. 2026: อีกสองแมปใช้ยา 11.7 / 16.3 ขวด/นาที ถูกตัดหมด เหลือแค่แมปหลัก ตายครบ 3 ครั้งแล้วยืนพัก 15–30 นาที)
        var backs = ok.Skip(1).Take(want).ToList();
        if (backs.Count < want)
            backs.AddRange(ranked.Where(x => !x.Ok && got(x.R)).Select(x => x.R)
                .OrderBy(r => r.RedPerMin ?? double.MaxValue).Take(want - backs.Count));
        s.MainMap = main.ToMapRef();
        s.BackupMaps = [.. backs.Select(b => b.ToMapRef())];
        rep.AppliedMain = main.Name;
        rep.AppliedBackups = [.. backs.Select(b => b.Name)];
        return $"ตั้งแมปหลักเป็น {main.Name}" + (backs.Count > 0 ? $" · แมปสำรอง {string.Join(", ", rep.AppliedBackups)}" : "");
    }

    /// <summary>
    /// เรียงผล: แมปที่วัดได้และใช้ยาไม่เกินเกณฑ์ (MaxPotionsPerMinute) เรียงจาก EXP/นาทีมากสุด → แมปที่เปลืองยาเกิน → แมปที่วัดไม่ได้
    /// Ok = เอาไปตั้งเป็นแมปหลัก/สำรองได้
    /// </summary>
    public static List<(TestResult R, bool Ok, string? Why)> Rank(IEnumerable<TestResult> results, double maxPotionsPerMin)
    {
        var list = results.ToList();
        bool Cheap(TestResult r) => maxPotionsPerMin <= 0 || (r.RedPerMin ?? 0) <= maxPotionsPerMin;
        var outList = new List<(TestResult R, bool Ok, string? Why)>();
        foreach (var r in list.Where(r => r.ExpPerMin is > 0 && Cheap(r)).OrderByDescending(r => r.ExpPerMin)) outList.Add((r, true, null));
        foreach (var r in list.Where(r => r.ExpPerMin is > 0 && !Cheap(r)).OrderByDescending(r => r.ExpPerMin)) outList.Add((r, false, $"เปลืองยาเกิน {maxPotionsPerMin:0.#} ขวด/นาที"));
        foreach (var r in list.Where(r => r.ExpPerMin is not > 0)) outList.Add((r, false, r.Note ?? "ไม่ได้ EXP"));
        return outList;
    }
}

/// <summary>
/// เมนูทดสอบแมปเงิน: พาไปฟาร์มจริงทีละแมปแบบเดียวกับทดสอบ EXP แต่จัดอันดับตามเงินสุทธิต่อชั่วโมง
/// เงินสุทธิ = เหรียญที่เพิ่ม + มูลค่าของดรอปที่เข้ากระเป๋า (ราคาขายลุงโกโก้) − ค่ายาที่ดื่มไป (ราคาซื้อ)
/// </summary>
public static class MoneyTestPlan
{
    public static (int Min, int Max) LvWindow(AppSettings s, int charLv) => ExpTestPlan.Window(s, s.MoneyTestLvOn, s.MoneyTestLvMin, s.MoneyTestLvMax, charLv);

    static ExpTestPlan.Spec Spec(AppSettings s, int charLv) => new(s.MoneyTestList, s.MoneyTestMaps, LvWindow(s, charLv), st => st.GoldPerHour);

    /// <summary>แมปที่ติ๊กไว้ก่อนตามลำดับ แล้วแอปเลือกเพิ่มจนครบ MoneyTestMaps (เกณฑ์เดียวกับทดสอบ EXP: แมปที่ฆ่าได้เร็วได้ของเยอะ)</summary>
    public static List<MapInfo> Pick(IReadOnlyList<MapInfo> book, AppSettings s, int charLv, IReadOnlyDictionary<string, MapStat>? stats = null) =>
        ExpTestPlan.Pick(book, s, Spec(s, charLv), charLv, stats, []);

    public static List<MapInfo> Replan(IReadOnlyList<MapInfo> queue, int index, IReadOnlyList<MapInfo> book, AppSettings s, int charLv, IReadOnlyDictionary<string, MapStat>? stats = null)
    {
        var kept = queue.Take(index + 1).ToList();
        return [.. kept, .. ExpTestPlan.Pick(book, s, Spec(s, charLv), charLv, stats, kept)];
    }

    /// <summary>เรียงผล: ได้เงินและใช้ยาไม่เกินเกณฑ์ เรียงจากเงินสุทธิมากสุด → เปลืองยาเกิน → ไม่ได้เงิน/วัดไม่ได้</summary>
    public static List<(TestResult R, bool Ok, string? Why)> Rank(IEnumerable<TestResult> results, double maxPotionsPerMin)
    {
        var list = results.ToList();
        bool Cheap(TestResult r) => maxPotionsPerMin <= 0 || (r.RedPerMin ?? 0) <= maxPotionsPerMin;
        var outList = new List<(TestResult R, bool Ok, string? Why)>();
        foreach (var r in list.Where(r => r.MoneyPerMin is > 0 && Cheap(r)).OrderByDescending(r => r.MoneyPerMin)) outList.Add((r, true, null));
        foreach (var r in list.Where(r => r.MoneyPerMin is > 0 && !Cheap(r)).OrderByDescending(r => r.MoneyPerMin)) outList.Add((r, false, $"เปลืองยาเกิน {maxPotionsPerMin:0.#} ขวด/นาที"));
        foreach (var r in list.Where(r => r.MoneyPerMin is not > 0)) outList.Add((r, false, r.Note ?? (r.MoneyPerMin != null ? "ขาดทุน (ค่ายามากกว่าที่ได้)" : "วัดเงินไม่ได้")));
        return outList;
    }

    public static string? Apply(AppSettings s, ExpTestReport rep) =>
        ExpTestPlan.ApplyRanked(s, rep, Rank(rep.Results, s.MaxPotionsPerMinute), s.MoneyTestBackups, r => r.MoneyPerMin is > 0);

    /// <summary>
    /// ทรัพย์ที่ถือไว้ตอนนี้ (เหรียญ + ของดรอปราคาขาย + ยาราคาซื้อ) · ส่วนต่างระหว่างฟาร์ม = เงินสุทธิที่ได้
    /// (ยาที่ดื่มไปทำให้ค่านี้ลดตามราคาซื้อ) · null = อ่านเหรียญหรือของในกระเป๋าไม่ได้
    /// </summary>
    public static long? Worth(Observation o)
    {
        if (o.Gold is not { } g || o.LootValue is not { } loot) return null;
        static long Pots(IReadOnlyDictionary<string, int>? bySize, int? total, PotionSize[] sizes, int fallback) =>
            bySize is { Count: > 0 } d ? d.Sum(kv => (long)kv.Value * (sizes.FirstOrDefault(z => z.Id == kv.Key)?.Price ?? fallback)) : (total ?? 0) * (long)fallback;
        return g + loot + Pots(o.RedBySize, o.RedPotions, PotionPlanner.Red, 16) + Pots(o.BlueBySize, o.BluePotions, PotionPlanner.Blue, 9);
    }
}

/// <summary>ข้อมูลประกอบการเลือก: เลเวลตัวละคร, เพดานมอนเวล (หลังเจอแมปเปลืองยา), ผลวัดจริง, รายชื่อแมปทั้งหมด</summary>
public sealed record ChooseContext(
    int CharLv,
    int? HardLvCap,
    int MaxLevelBelow,
    IReadOnlyDictionary<string, MapStat> Stats,
    IReadOnlyList<MapInfo>? Catalog,
    double MinMeasuredMinutes = 15,
    int ExploreTop = 3,
    IReadOnlyList<string>? ExcludeElements = null);

public static class MapChooser
{
    /// <summary>EXP %/ชม. ที่วัดได้จริง (ต้องวัดพอและไม่เก่าเกิน 3 เลเวล) ไม่งั้น null</summary>
    public static double? Rate(ChooseContext? x, string name) =>
        x != null && x.Stats.TryGetValue(name, out var s) && s.Minutes >= x.MinMeasuredMinutes && s.Level >= x.CharLv - 3
            ? s.ExpPerHour : null;

    sealed record Opt(string Name, string Region, int? LvMin, int? LvMax, int? ExpPercent);

    /// <summary>
    /// เลือกแมปจาก EXP ที่ได้จริงต่อชั่วโมงก่อน (ไม่ใช่แค่ EXP% ต่อตัว เพราะ % สูงแต่ฆ่าช้าอาจได้น้อยกว่า)
    /// - แมปปัจจุบันวัดแล้ว: ถ้ามีแมปน่าลองที่ยังไม่ได้วัด → ไปลอง · ถ้ามีแมปที่วัดแล้วได้มากกว่า ≥10% → ย้าย · ไม่งั้นอยู่ต่อ
    /// - มีเพดานมอนเวล (เคยเปลืองยาเกิน): เลือกจากแมปมอนเวลต่ำกว่าเพดาน แต่ไม่ต่ำกว่าเวลตัวละครเกิน MaxLevelBelow
    /// - ยังไม่มีผลวัด: ใช้ EXP% จากแผนที่แบบเดิม (ต่ำกว่า minExp ถึงย้าย ไปแมปที่ ≥ targetExp)
    /// </summary>
    public static MapCandidate? Choose(MapAdvice a, string currentName, int minExp, int targetExp, IEnumerable<string> rejected,
        ChooseContext? x = null)
    {
        var bad = rejected.ToHashSet();
        bool ElementBlocked(string mapName)
        {
            if (x?.ExcludeElements is not { Count: > 0 } excl || x.Catalog == null) return false;
            var info = x.Catalog.FirstOrDefault(m => m.Name == mapName);
            if (info?.Elements is not { Count: > 0 } els) return false;
            return els.Any(el => excl.Any(ex => string.Equals(ex.Trim() == "ไร้ธาตุ" ? "ไม่มีธาตุ" : ex.Trim(), el.Trim() == "ไร้ธาตุ" ? "ไม่มีธาตุ" : el.Trim(), StringComparison.OrdinalIgnoreCase)));
        }
        int? cur = a.TargetExpPercent ?? a.Candidates.FirstOrDefault(c => c.Name == currentName)?.ExpPercent;
        bool capMode = x?.HardLvCap is not null;

        // แมปที่เลือกได้
        var pool = new List<Opt>();
        if (capMode)
        {
            int cap = x!.HardLvCap!.Value, floor = x.CharLv - x.MaxLevelBelow;
            var exp = a.Candidates.ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
            foreach (var m in x.Catalog ?? [])
                if (m.LvMin < cap && m.LvMax >= floor && !bad.Contains(m.Name) && !ElementBlocked(m.Name)
                    && (!exp.TryGetValue(m.Name, out var ac) || ac.Usable))
                    pool.Add(new Opt(m.Name, m.Region, m.LvMin, m.LvMax, exp.GetValueOrDefault(m.Name)?.ExpPercent));
            foreach (var c in a.Candidates) // แมปในรายการแนะนำที่ไม่มีใน catalog
                if (c.Usable && !bad.Contains(c.Name) && !ElementBlocked(c.Name) && c.LvMin is { } mn && mn < cap && (c.LvMax ?? mn) >= floor && pool.All(p => p.Name != c.Name))
                    pool.Add(new Opt(c.Name, c.Region, c.LvMin, c.LvMax, c.ExpPercent));
        }
        else
        {
            foreach (var c in a.Candidates.Where(c => c.Usable && !bad.Contains(c.Name) && !ElementBlocked(c.Name)))
                pool.Add(new Opt(c.Name, c.Region, c.LvMin, c.LvMax, c.ExpPercent));
            if (x?.Catalog != null) // แมปที่เคยวัดแล้ว แม้ไม่อยู่ในรายการแนะนำ ก็เอามาเทียบได้
                foreach (var m in x.Catalog)
                    if (!bad.Contains(m.Name) && !ElementBlocked(m.Name) && Rate(x, m.Name) != null && pool.All(p => p.Name != m.Name))
                        pool.Add(new Opt(m.Name, m.Region, m.LvMin, m.LvMax, null));
        }

        var curOpt = pool.FirstOrDefault(p => p.Name == currentName);
        bool forced = bad.Contains(currentName) || ElementBlocked(currentName) || (capMode && curOpt == null && x!.Catalog?.Any(m => m.Name == currentName) == true);
        double? curRate = Rate(x, currentName);
        var others = pool.Where(p => p.Name != currentName).ToList();
        var measured = others.Where(p => Rate(x, p.Name) != null).OrderByDescending(p => Rate(x, p.Name)).ToList();
        var untried = (capMode
                ? others.OrderByDescending(p => p.LvMax).ThenByDescending(p => p.LvMin).Take(x!.ExploreTop)
                : others.Where(p => p.ExpPercent >= targetExp).OrderByDescending(p => p.ExpPercent))
            .Where(p => Rate(x, p.Name) == null).ToList();

        if (curRate is { } cr && !forced)
        {
            if (untried.FirstOrDefault() is { } t) return Make(t, "ลองวัดแมปใหม่");
            if (measured.FirstOrDefault() is { } m && Rate(x, m.Name) >= cr * 1.1) return Make(m, "ได้ EXP จริงมากกว่า");
            return null;
        }
        if (!forced)
        {
            if (capMode) return null;                               // กำลังจะไปวัดแมปนี้
            if (cur is { } c0 && c0 >= minExp) return null;
        }
        // ต้องย้าย / แมปนี้ EXP% ต่ำ
        var bestMeasured = measured.FirstOrDefault();
        if (capMode)
        {
            var pick = bestMeasured ?? untried.FirstOrDefault() ?? others.OrderByDescending(p => p.LvMax).ThenByDescending(p => p.LvMin).FirstOrDefault();
            return pick == null ? null : Make(pick, "แมปง่ายลง");
        }
        var byExp = others.Where(p => p.ExpPercent != null).OrderByDescending(p => p.ExpPercent).ToList();
        if (bestMeasured != null && (byExp.FirstOrDefault(p => p.ExpPercent >= targetExp) is not { } goal || Rate(x, goal.Name) != null))
            return Make(bestMeasured, "ได้ EXP จริงมากที่สุด");
        var best = byExp.FirstOrDefault(c => c.ExpPercent >= targetExp);
        if (best != null) return Make(best, null);
        var better = byExp.FirstOrDefault();
        return better != null && (cur is not { } c1 || better.ExpPercent >= c1 + 10) ? Make(better, null) : null;
    }

    static MapCandidate Make(Opt o, string? why) => new(o.Name, o.Region, o.LvMin, o.LvMax, o.ExpPercent ?? 0, true, why);
}
