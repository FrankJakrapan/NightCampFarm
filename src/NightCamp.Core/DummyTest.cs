using System.Text.Json;

namespace NightCamp.Core;

/// <summary>หุ่นไล่กาที่ลานฝึกในแคมป์ · Type = รหัสของเซิร์ฟเวอร์เกม</summary>
public sealed record DummyKind(string Type, string Name, string Info)
{
    /// <summary>เรียงตามที่ยืนในเกม (NC.DUMMY_KINDS)</summary>
    public static readonly IReadOnlyList<DummyKind> All =
    [
        new("dummy_plain", "หุ่นฟางธรรมดา", "Lv 50 · ไม่มีธาตุ ไม่มีเกราะ · ดูพลังดิบ"),
        new("dummy_armored", "หุ่นฟางหุ้มเกราะ", "Lv 80 · DEF 40 · MDEF 30 · หลบแบบบอส"),
        new("dummy_undead", "หุ่นฟางอมตะ", "Lv 60 · ธาตุอมตะ · DEF 20 · MDEF 20"),
    ];
}

/// <summary>ผลตีหุ่นหนึ่งตัว · Planned = เวลาที่ตั้งไว้ (วินาที) · Full = ตีครบเวลา · เวลาที่ตีจริงอยู่ใน Stats.ActiveSeconds</summary>
public sealed record DummyRun(string Type, string Character, DateTimeOffset At, int Planned, bool Full, DpsStats Stats);

/// <summary>ผลตีหุ่นครั้งล่าสุดของแต่ละตัวละคร (dummy-dps.json) · ไม่ปนกับ DPS ตอนฟาร์ม</summary>
public static class DummyStore
{
    public static readonly int[] Seconds = [15, 30, 60, 120];

    public static string PathNextTo(string statePath) => Path.Combine(Path.GetDirectoryName(statePath) ?? ".", "dummy-dps.json");

    public static List<DummyRun> Load(string path)
    {
        try
        {
            var got = File.Exists(path) ? JsonSerializer.Deserialize<List<DummyRun?>>(File.ReadAllText(path)) : null;
            return [.. (got ?? []).OfType<DummyRun>().Where(r => r.Stats != null && r.Character != null && DummyKind.All.Any(k => k.Type == r.Type))];
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return []; }
    }

    /// <summary>ทับผลเดิมของตัวละครนี้กับหุ่นตัวนี้ · false = เขียนไฟล์ไม่ได้</summary>
    public static bool Put(string path, DummyRun run)
    {
        var all = Load(path).Where(r => r.Type != run.Type || r.Character != run.Character).Append(run with { Stats = run.Stats with { Now = 0 } });
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(all)); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>ผลของตัวละครที่ทดสอบล่าสุด</summary>
    public static List<DummyRun> Latest(IReadOnlyList<DummyRun> all) =>
        all.MaxBy(r => r.At) is { } last ? [.. all.Where(r => r.Character == last.Character)] : [];

    /// <summary>ทุกค่าที่โชว์ในการ์ดของหุ่นหนึ่งตัว (ชื่อ, ค่า, รายละเอียด)</summary>
    public static IReadOnlyList<(string Name, string Value, string? Note)> Rows(DpsStats d)
    {
        static string N(double x) => x.ToString("N0");
        static string Pct(double part, double all) => all > 0 ? $"{100 * part / all:0.#}%" : "0%";
        int plain = d.Hits - d.Crits, swings = d.Hits + d.Misses;
        return
        [
            ("DPS สูงสุด", N(d.Best10), "เฉลี่ย 10 วิที่ดีที่สุด"),
            ("สูงสุดใน 1 วินาที", N(d.BestSecond), null),
            ("ดาเมจรวม", N(d.Damage), $"ตี {d.ActiveSeconds:0} วิ"),
            ("ตีโดน", $"{N(d.Hits)} ครั้ง", d.ActiveSeconds > 0 ? $"{d.Hits / d.ActiveSeconds:0.0} ครั้งต่อวินาที" : null),
            ("พลาด", $"{N(d.Misses)} ครั้ง", Pct(d.Misses, swings)),
            ("อัตราคริ", Pct(d.Crits, d.Hits), $"{N(d.Crits)} ครั้ง"),
            ("คริแรงสุด", d.MaxCrit is { } c ? N(c.Damage) : "–", d.MaxCrit?.What),
            ("คริเฉลี่ย", d.Crits > 0 ? N((double)d.CritDamage / d.Crits) : "–", null),
            ("ไม่คริแรงสุด", d.MaxHit is { } h ? N(h.Damage) : "–", d.MaxHit?.What),
            ("ไม่คริเฉลี่ย", plain > 0 ? N((double)(d.Damage - d.DotDamage - d.CritDamage) / plain) : "–", null),
            ("ดาเมจต่อเนื่อง", N(d.DotDamage), Pct(d.DotDamage, d.Damage) + " ของทั้งหมด"),
            ("ดาเมจพิษ", N(d.PoisonDamage), Pct(d.PoisonDamage, d.Damage) + " ของทั้งหมด"),
        ];
    }
}
