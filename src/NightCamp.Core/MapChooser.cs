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
public sealed record TestResult(string Name, string Region, int LvMin, int LvMax, double? ExpPerMin, double? RedPerMin, long? GoldPerMin, string? Note);

/// <summary>ข้อมูลประกอบการเลือก: เลเวลตัวละคร, เพดานมอนเวล (หลังเจอแมปเปลืองยา), ผลวัดจริง, รายชื่อแมปทั้งหมด</summary>
public sealed record ChooseContext(
    int CharLv,
    int? HardLvCap,
    int MaxLevelBelow,
    IReadOnlyDictionary<string, MapStat> Stats,
    IReadOnlyList<MapInfo>? Catalog,
    double MinMeasuredMinutes = 15,
    int ExploreTop = 3);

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
        int? cur = a.TargetExpPercent ?? a.Candidates.FirstOrDefault(c => c.Name == currentName)?.ExpPercent;
        bool capMode = x?.HardLvCap is not null;

        // แมปที่เลือกได้
        var pool = new List<Opt>();
        if (capMode)
        {
            int cap = x!.HardLvCap!.Value, floor = x.CharLv - x.MaxLevelBelow;
            var exp = a.Candidates.ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
            foreach (var m in x.Catalog ?? [])
                if (m.LvMin < cap && m.LvMax >= floor && !bad.Contains(m.Name)
                    && (!exp.TryGetValue(m.Name, out var ac) || ac.Usable))
                    pool.Add(new Opt(m.Name, m.Region, m.LvMin, m.LvMax, exp.GetValueOrDefault(m.Name)?.ExpPercent));
            foreach (var c in a.Candidates) // แมปในรายการแนะนำที่ไม่มีใน catalog
                if (c.Usable && !bad.Contains(c.Name) && c.LvMin is { } mn && mn < cap && (c.LvMax ?? mn) >= floor && pool.All(p => p.Name != c.Name))
                    pool.Add(new Opt(c.Name, c.Region, c.LvMin, c.LvMax, c.ExpPercent));
        }
        else
        {
            foreach (var c in a.Candidates.Where(c => c.Usable && !bad.Contains(c.Name)))
                pool.Add(new Opt(c.Name, c.Region, c.LvMin, c.LvMax, c.ExpPercent));
            if (x?.Catalog != null) // แมปที่เคยวัดแล้ว แม้ไม่อยู่ในรายการแนะนำ ก็เอามาเทียบได้
                foreach (var m in x.Catalog)
                    if (!bad.Contains(m.Name) && Rate(x, m.Name) != null && pool.All(p => p.Name != m.Name))
                        pool.Add(new Opt(m.Name, m.Region, m.LvMin, m.LvMax, null));
        }

        var curOpt = pool.FirstOrDefault(p => p.Name == currentName);
        bool forced = bad.Contains(currentName) || (capMode && curOpt == null && x!.Catalog?.Any(m => m.Name == currentName) == true);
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
