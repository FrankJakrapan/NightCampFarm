namespace NightCamp.Core;

/// <summary>เรื่องที่ต้องเรียกผู้ใช้มาดู (เด้งแจ้งเตือนของ Windows)</summary>
public sealed record Alert(string Key, string Title, string Text);

/// <summary>สิ่งที่ใช้ตัดสินว่ามีปัญหาไหม · LastTick = แอปตรวจเกมรอบล่าสุดจบเมื่อไหร่ · Fault = ข้อผิดพลาดที่ยังไม่หาย</summary>
public sealed record AlertInput(Observation? Seen, RunState State, bool AutoLogin, DateTimeOffset LastTick, string? Fault);

/// <summary>
/// ตัดสินว่าเมื่อไหร่ควรแจ้งเตือน: ปัญหาที่แอปมักแก้เองได้รอก่อนช่วงหนึ่ง · เรื่องเดียวกันเตือนครั้งเดียว ยังไม่หายค่อยเตือนซ้ำทุก 30 นาที
/// </summary>
public sealed class AlertWatch
{
    public static readonly TimeSpan Repeat = TimeSpan.FromMinutes(30);
    /// <summary>หายไปไม่ถึงเท่านี้แล้วกลับมาอีก = ยังเป็นเรื่องเดิม ไม่เตือนซ้ำ</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(2);

    sealed class Seen { public DateTimeOffset Since, Last; public DateTimeOffset? Told; }
    readonly Dictionary<string, Seen> _seen = [];

    public void Reset() => _seen.Clear();

    /// <summary>เรียกเป็นระยะ · คืนเรื่องที่ต้องเตือนตอนนี้ (null = ไม่มี)</summary>
    public Alert? Check(AlertInput i, DateTimeOffset now)
    {
        Alert? tell = null;
        foreach (var (alert, grace) in Problems(i, now))
        {
            if (!_seen.TryGetValue(alert.Key, out var s)) _seen[alert.Key] = s = new Seen { Since = now };
            s.Last = now;
            // ทีละเรื่อง เรื่องหนักสุดก่อน เรื่องถัดไปรอบหน้า
            if (tell != null || now - s.Since < grace || s.Told is { } t && now - t < Repeat) continue;
            s.Told = now;
            tell = alert;
        }
        foreach (var k in _seen.Where(kv => now - kv.Value.Last > (kv.Value.Told == null ? TimeSpan.Zero : Settle)).Select(kv => kv.Key).ToList()) _seen.Remove(k);
        return tell;
    }

    static IEnumerable<(Alert Alert, TimeSpan Grace)> Problems(AlertInput i, DateTimeOffset now)
    {
        var (o, s) = (i.Seen, i.State);
        static TimeSpan Sec(int n) => TimeSpan.FromSeconds(n);
        if (s.HaltReason is { } halt)
            yield return (new("halt", "แอปหยุดฟาร์มแล้ว", halt + " · กดหยุด แล้วเริ่มฟาร์มใหม่เมื่อพร้อม"), TimeSpan.Zero);
        if (s.RestUntilUtc is { } rest && rest > now)
            yield return (new("rest", "ตายซ้ำ กำลังพักที่แคมป์", $"{s.RestReason ?? "ตายหลายครั้ง"} · แอปกลับไปฟาร์มเองในอีก {Math.Max(1, Math.Ceiling((rest - now).TotalMinutes)):0} นาที"), TimeSpan.Zero);
        if (i.Fault is { } fault)
            yield return (new("fault", "แอปคุมเกมไม่ได้", fault), Sec(60));
        if (now - i.LastTick > TimeSpan.FromMinutes(10))
            yield return (new("silent", "แอปค้างอยู่ที่ขั้นเดิมนาน", "ไม่ได้ตรวจหน้าจอเกมมาเกิน 10 นาที"), TimeSpan.Zero);
        if (s.StuckStep is { } step && s.CooldownUntilUtc > now && o?.Screen != GameScreen.Login)
            yield return (new("stuck:" + step, "ฟาร์มติดอยู่", $"{s.StuckReason ?? step} · แอปจะลองใหม่เอง"), TimeSpan.Zero);
        if (o == null) yield break;
        if (o.Screen == GameScreen.Login)
            yield return (new("login", "หลุดจากเกม ยังไม่ได้ล็อกอิน", "ล็อกอินในหน้าต่างเกม แล้วแอปจะฟาร์มต่อเอง"), Sec(i.AutoLogin ? 90 : 15));
        else if (o.ServerDown)
            yield return (new("server", "ต่อเซิร์ฟเวอร์เกมไม่ได้", "เซิร์ฟเวอร์อาจปิดปรับปรุง แอปรอและลองเข้าใหม่ให้"), TimeSpan.FromMinutes(5));
        else if (o.Screen == GameScreen.Blocked)
            yield return (new("blocked", "แอปกดในเกมไม่ได้", (o.BlockReason ?? "หน้าต่างเกมไม่พร้อม") + " · เปิดหน้าต่างเกมกลับขึ้นมา"), Sec(30));
        else if (o.Screen == GameScreen.Unknown)
            yield return (new("unknown", "อ่านหน้าจอเกมไม่ได้", "เปิดหน้าต่างเกมดูว่าค้างหรือมีอะไรบังอยู่"), Sec(120));
        else if (o is { Screen: GameScreen.InGame, RedPotions: 0 })
            yield return (new("potion", "ยาแดงหมด", "แอปยังซื้อยามาเติมไม่ได้ ดูเงินและของในกระเป๋า"), TimeSpan.FromMinutes(5));
    }
}
