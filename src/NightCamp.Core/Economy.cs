namespace NightCamp.Core;

/// <summary>
/// ตัวเลขจริงจากเกมระหว่างฟาร์ม: เงินสุทธิ/ชม., EXP/ชม., ยาที่ใช้/ชม. (ใช้คำนวณจำนวนยาที่ควรซื้อ)
/// ยาที่ "ใช้" = ยอดที่ลดลงระหว่างจุดเก็บตัวอย่าง (ซื้อเพิ่มไม่นับ)
/// </summary>
public sealed class Economy
{
    sealed record Sample(DateTimeOffset T, long Gold, int Level, double Exp, int? Red, int? Blue,
        long? Kills = null, int? Weight = null, double? Job = null);

    readonly List<Sample> _s = [];
    static readonly TimeSpan Keep = TimeSpan.FromHours(3);
    static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    public void Add(DateTimeOffset now, Observation o)
    {
        if (o.Screen != GameScreen.InGame || o.Gold is not { } g || o.Level is not { } lv || o.ExpPercent is not { } xp) return;
        if (_s.Count > 0 && now - _s[^1].T < Every) return;
        _s.Add(new Sample(now, g, lv, xp, o.RedPotions, o.BluePotions, o.Kills, o.Weight,
            o.JobLevel is { } jl && !o.JobMax && o.JobPercent is { } jp ? jl * 100 + jp : null));
        _s.RemoveAll(x => now - x.T > Keep);
    }

    /// <summary>ชั่วโมงที่มีข้อมูล (ย้อนหลังไม่เกิน window)</summary>
    double Hours(TimeSpan window, out Sample? first, out Sample? last)
    {
        first = last = null;
        if (_s.Count < 2) return 0;
        last = _s[^1];
        var from = last.T - window;
        first = _s.FirstOrDefault(x => x.T >= from) ?? _s[0];
        return (last.T - first.T).TotalHours;
    }

    public double? GoldPerHour(TimeSpan window)
    {
        var h = Hours(window, out var a, out var b);
        return h >= 1.0 / 6 ? (b!.Gold - a!.Gold) / h : null;
    }

    /// <summary>EXP เป็น % ของเลเวล ต่อชั่วโมง (นับข้ามเลเวลได้)</summary>
    public double? ExpPerHour(TimeSpan window)
    {
        var h = Hours(window, out var a, out var b);
        return h >= 1.0 / 6 ? ((b!.Level - a!.Level) * 100 + b.Exp - a.Exp) / h : null;
    }

    /// <summary>ผลรวมส่วนที่เพิ่มขึ้นระหว่างจุดเก็บตัวอย่าง ต่อชั่วโมง · ส่วนที่ลดไม่นับ</summary>
    double? GainPerHour(TimeSpan window, Func<Sample, double?> value)
    {
        var h = Hours(window, out var a, out _);
        if (h < 1.0 / 6) return null;
        double sum = 0;
        double? prev = null;
        bool any = false;
        foreach (var x in _s.Where(x => x.T >= a!.T))
        {
            if (value(x) is not { } v) continue;
            if (prev is { } p) { any = true; if (v > p) sum += v - p; }
            prev = v;
        }
        return any ? sum / h : null;
    }

    public double? KillsPerHour(TimeSpan window) => GainPerHour(window, x => x.Kills);

    /// <summary>EXP อาชีพ เป็น % ของเลเวลอาชีพ ต่อชั่วโมง</summary>
    public double? JobPerHour(TimeSpan window) => GainPerHour(window, x => x.Job);

    /// <summary>น้ำหนักที่เพิ่มจากของดรอป (หักน้ำหนักยาที่กินไป) · ตอนขาย/ฝากของน้ำหนักลดฮวบ ไม่นับ</summary>
    public double? WeightPerHour(TimeSpan window)
    {
        var h = Hours(window, out var a, out _);
        if (h < 1.0 / 6) return null;
        var w = _s.Where(x => x.T >= a!.T && x.Weight != null).Select(x => (double)x.Weight!.Value).ToList();
        if (w.Count < 2) return null;
        double sum = 0;
        for (int i = 1; i < w.Count; i++)
            if (w[i] - w[i - 1] is var d && d > -Math.Max(20, w[i - 1] * 0.1)) sum += d;
        return sum / h;
    }

    public double? UsedPerHour(TimeSpan window, bool blue)
    {
        var h = Hours(window, out var a, out _);
        if (h < 1.0 / 3) return null; // อย่างน้อย 20 นาทีถึงพอเชื่อได้
        double used = 0;
        Sample? prev = null;
        foreach (var x in _s.Where(x => x.T >= a!.T))
        {
            int? v = blue ? x.Blue : x.Red, pv = blue ? prev?.Blue : prev?.Red;
            if (v is { } cur && pv is { } p && cur < p) used += p - cur;
            prev = x;
        }
        return used / h;
    }

    /// <summary>ยาที่ใช้ต่อนาทีตั้งแต่ from (ต้องมีข้อมูลอย่างน้อย minMinutes)</summary>
    public double? UsedPerMinuteSince(DateTimeOffset from, bool blue, double minMinutes)
    {
        var xs = _s.Where(x => x.T >= from).ToList();
        if (xs.Count < 2 || (xs[^1].T - xs[0].T).TotalMinutes < minMinutes) return null;
        double used = 0;
        for (int i = 1; i < xs.Count; i++)
        {
            int? v = blue ? xs[i].Blue : xs[i].Red, p = blue ? xs[i - 1].Blue : xs[i - 1].Red;
            if (v is { } cur && p is { } prev && cur < prev) used += prev - cur;
        }
        return used / (xs[^1].T - xs[0].T).TotalMinutes;
    }

    public string Describe()
    {
        var w = TimeSpan.FromHours(1);
        var g = GoldPerHour(w); var e = ExpPerHour(w); var r = UsedPerHour(w, false); var b = UsedPerHour(w, true);
        if (g == null) return "กำลังเก็บข้อมูล (ต้องฟาร์มอย่างน้อย 10 นาที)";
        return $"เงินสุทธิ {g:+#,0;-#,0;0} /ชม. · EXP {e:0.0}% /ชม." +
               (r != null ? $" · ใช้ยาแดง {r:0} ขวด/ชม." : "") + (b != null ? $" · ยาฟ้า {b:0} ขวด/ชม." : "");
    }
}
