using System.Text.Json;

namespace NightCamp.Core;

/// <summary>ดาเมจครั้งที่แรงที่สุด · What = สกิลหรือ "ตีปกติ" · Target = ชื่อมอน (null = ไม่รู้)</summary>
public sealed record DpsPeak(long Damage, string What, string? Target = null, DateTimeOffset? At = null);

/// <summary>ดาเมจรวมของธาตุหนึ่งหรือสกิลหนึ่ง · Hits/Max นับทุกครั้งที่เลขดาเมจขึ้น (รวมดาเมจต่อเนื่อง)</summary>
public sealed record DpsSlice(string Name, long Damage, int Hits, long Max);

/// <summary>
/// ดาเมจที่ตัวเราทำใส่มอน (รวมหุ่นซ้อม ไม่รวม PvP) นับจากเลขดาเมจที่เซิร์ฟเวอร์เกมส่งมาทุกครั้ง
/// แก้ค่าในตัวไม่ได้ รวมก้อนใหม่ด้วย Merge แล้วได้ตัวใหม่ หน้าจอจึงอ่านระหว่างที่แอปนับอยู่ได้
/// </summary>
public sealed record DpsStats
{
    /// <summary>เริ่มนับเมื่อไหร่ · ดาเมจล่าสุดเข้ามาเมื่อไหร่</summary>
    public DateTimeOffset? Since { get; init; }
    public DateTimeOffset? Last { get; init; }
    public long Damage { get; init; }
    /// <summary>ส่วนที่เป็นดาเมจต่อเนื่อง (พิษ ไฟเผา เลือดไหล) · รวมอยู่ใน Damage แล้ว</summary>
    public long DotDamage { get; init; }
    /// <summary>ส่วนที่มาจากคริ · ผลที่เซฟไว้ก่อนมีช่องนี้เป็น 0</summary>
    public long CritDamage { get; init; }
    /// <summary>ตีโดนกี่ครั้ง ติดคริกี่ครั้ง พลาดกี่ครั้ง (ไม่นับดาเมจต่อเนื่อง)</summary>
    public int Hits { get; init; }
    public int Crits { get; init; }
    public int Misses { get; init; }
    /// <summary>เวลาที่กำลังตีจริง: เว้นไม่เกิน 3 วิ = ยังตีอยู่ · เดิน เก็บของ ไปร้านไม่นับ</summary>
    public double ActiveSeconds { get; init; }
    /// <summary>DPS เฉลี่ย 10 วิล่าสุด · 0 = ไม่ได้ตี</summary>
    public double Now { get; init; }
    /// <summary>DPS เฉลี่ย 10 วิที่สูงที่สุด</summary>
    public double Best10 { get; init; }
    /// <summary>ดาเมจรวมใน 1 วินาทีที่สูงที่สุด</summary>
    public long BestSecond { get; init; }
    /// <summary>แรงสุดต่อครั้ง: แบบไม่ติดคริ และแบบคริ</summary>
    public DpsPeak? MaxHit { get; init; }
    public DpsPeak? MaxCrit { get; init; }
    public IReadOnlyList<DpsSlice> Elements { get; init; } = [];
    public IReadOnlyList<DpsSlice> Skills { get; init; } = [];

    public double Average => ActiveSeconds > 0 ? Damage / ActiveSeconds : 0;
    public double CritPercent => Hits > 0 ? 100.0 * Crits / Hits : 0;
    /// <summary>ดาเมจพิษทั้งหมด: ตีด้วยธาตุพิษ + พิษต่อเนื่อง</summary>
    public long PoisonDamage => Elements.Where(e => e.Name.Contains("พิษ")).Sum(e => e.Damage);

    /// <summary>รวมก้อนที่ใหม่กว่าเข้าไป</summary>
    public DpsStats Merge(DpsStats next) => new()
    {
        Since = Since ?? next.Since,
        Last = next.Last ?? Last,
        Damage = Damage + next.Damage,
        DotDamage = DotDamage + next.DotDamage,
        CritDamage = CritDamage + next.CritDamage,
        Hits = Hits + next.Hits,
        Crits = Crits + next.Crits,
        Misses = Misses + next.Misses,
        ActiveSeconds = ActiveSeconds + next.ActiveSeconds,
        Now = next.Now,
        Best10 = Math.Max(Best10, next.Best10),
        BestSecond = Math.Max(BestSecond, next.BestSecond),
        MaxHit = Top(MaxHit, next.MaxHit),
        MaxCrit = Top(MaxCrit, next.MaxCrit),
        Elements = Sum(Elements, next.Elements),
        Skills = Sum(Skills, next.Skills),
    };

    static DpsPeak? Top(DpsPeak? a, DpsPeak? b) => a == null ? b : b == null || a.Damage >= b.Damage ? a : b;

    static IReadOnlyList<DpsSlice> Sum(IReadOnlyList<DpsSlice> a, IReadOnlyList<DpsSlice> b) => b.Count == 0 ? a : a.Concat(b)
        .GroupBy(x => x.Name).Select(g => new DpsSlice(g.Key, g.Sum(x => x.Damage), g.Sum(x => x.Hits), g.Max(x => x.Max)))
        .OrderByDescending(x => x.Damage).ToList();
}

/// <summary>ผล DPS ที่เซฟไว้ในช่องหนึ่ง (1–10) เอาไว้เทียบชุดของ</summary>
public sealed record DpsSet(int Slot, DateTimeOffset At, DpsStats Stats);

/// <summary>ช่องเซฟผล DPS 1–10 ในไฟล์ dps-sets.json แยกตามตัวละคร · กดเริ่มนับใหม่ไม่ล้าง</summary>
public static class DpsSets
{
    public const int Max = 10;

    public static string PathNextTo(string statePath) => Path.Combine(Path.GetDirectoryName(statePath) ?? ".", "dps-sets.json");

    public static List<DpsSet> Load(string path)
    {
        try
        {
            var got = File.Exists(path) ? JsonSerializer.Deserialize<List<DpsSet?>>(File.ReadAllText(path)) : null;
            return [.. (got ?? []).OfType<DpsSet>().Where(x => x.Slot is >= 1 and <= Max && x.Stats != null).DistinctBy(x => x.Slot).OrderBy(x => x.Slot)];
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return []; }
    }

    /// <summary>เซฟลงช่อง (ทับของเดิมในช่องนั้น) · stats null = ลบช่อง · false = เขียนไฟล์ไม่ได้</summary>
    public static bool Put(string path, int slot, DpsStats? stats, DateTimeOffset now)
    {
        if (slot is < 1 or > Max) return false;
        var all = Load(path).Where(x => x.Slot != slot).ToList();
        if (stats != null) all.Add(new(slot, now, stats with { Now = 0 }));
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(all.OrderBy(x => x.Slot))); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>ไฟล์ dps.json แยกตามตัวละคร (ย้ายตามตัวเหมือนผลทดสอบแมป) · เริ่มคืนใหม่ไม่ล้าง กดเริ่มนับใหม่ในหน้า DPS เท่านั้น</summary>
public static class DpsStore
{
    public static string PathNextTo(string statePath) => Path.Combine(Path.GetDirectoryName(statePath) ?? ".", "dps.json");

    public static DpsStats? Load(string path)
    {
        try { return File.Exists(path) && JsonSerializer.Deserialize<DpsStats>(File.ReadAllText(path)) is { } d ? d with { Now = 0 } : null; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return null; }
    }

    /// <summary>null = ลบไฟล์ (เริ่มนับใหม่)</summary>
    public static void Save(string path, DpsStats? d)
    {
        try
        {
            if (d == null) File.Delete(path);
            else AtomicFile.WriteAllText(path, JsonSerializer.Serialize(d));
        }
        catch (IOException) { }
    }
}
