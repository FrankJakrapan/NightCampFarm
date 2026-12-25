namespace NightCamp.Core;

/// <summary>กำลังหลบบอส: จากแมปไหน ไปฟาร์มแมปไหนแทน ถึงประมาณกี่โมง</summary>
public sealed class BossDetour
{
    public string From { get; set; } = "";
    public MapRef To { get; set; } = new();
    public string Boss { get; set; } = "";
    public int Lv { get; set; }
    public DateTimeOffset UntilUtc { get; set; }
}

/// <summary>บอสที่ทำให้แมปหนึ่งอันตราย · Until = อันตรายถึงเมื่อไหร่ (โดยประมาณ)</summary>
public sealed record BossThreat(BossInfo Boss, DateTimeOffset Until, bool Seen);

/// <summary>บอสที่เกี่ยวกับแมปหนึ่ง (ใช้ทั้งตอนตัดสินใจหนี และตอนบอกในหน้าตั้งค่า)</summary>
public static class BossWatch
{
    public static readonly TimeSpan Round = TimeSpan.FromMinutes(30);

    static bool Same(MapRef m, string? id, string? name) => m.Id is { Length: > 0 } a && id is { Length: > 0 } b ? a == b : name is { Length: > 0 } && m.Name == name;

    /// <summary>บอสที่เกิดในแมปนี้แน่นอน (ไม่ใช่บอสย่านที่สุ่มแมป)</summary>
    public static bool Fixed(BossInfo b, MapRef m) => !b.Roaming && b.Area is not { Count: > 0 } && Same(m, b.MapId, b.MapName);
    /// <summary>บอสย่านที่อาจสุ่มมาเกิดแมปนี้</summary>
    public static bool MayRoam(BossInfo b, MapRef m) => b.Area is { Count: > 0 } a ? a.Any(x => Same(m, x.Id, x.Name)) : b.Roaming && Same(m, b.MapId, b.MapName);

    /// <summary>
    /// บอสแมปเดียว: อันตรายตั้งแต่ lead ก่อนเกิด จนหมดรอบ 30 นาที หรือจนเกมแจ้งว่าแชนแนลนี้ล้มแล้ว
    /// (Next ใช้ตอนตารางที่อ่านไว้ยังเป็นของรอบก่อน)
    /// </summary>
    public static DateTimeOffset? FixedUntil(BossInfo b, DateTimeOffset now, TimeSpan lead)
    {
        if (b is { Start: { } s, End: { } e, DownHere: false } && now >= s - lead && now < e) return e;
        if (b.Next is { } n && now >= n - lead && now < n + Round) return n + Round;
        return null;
    }

    public static bool IsHere(BossSpotNews n, MapRef m) => Same(m, n.MapId, n.MapName);
}

/// <summary>
/// หนีบอส (สวิตช์ AvoidBoss): แมปที่จะฟาร์มมีบอสเกิดหรือใกล้เกิด → ไปฟาร์มแมปสำรองที่ไม่มีบอสก่อน แล้วกลับเมื่อหมดรอบ
/// ไม่แตะ Goal (รอบหลัก/รอบสำรองและเวลายังเดินตามเดิม) แค่เปลี่ยนแมปปลายทางชั่วคราว
/// </summary>
public sealed partial class Engine
{
    /// <summary>ออกก่อนบอสเกิด · ระหว่างหลบอยู่ เผื่อนานกว่า (บอสอีกตัวจะเกิดต่อเร็ว ๆ นี้ ยังไม่ต้องกลับ)</summary>
    static readonly TimeSpan AvoidLead = TimeSpan.FromMinutes(1), AvoidLeadAway = TimeSpan.FromMinutes(5);

    readonly Dictionary<string, (string BossId, DateTimeOffset Until)> _bossSightings = []; // ชื่อแมป → บอสที่เห็นกับตา
    readonly Dictionary<string, DateTimeOffset> _avoidBad = []; // แมปสำรองที่ไปไม่ได้/ตายซ้ำตอนหลบ → พักถึง
    IReadOnlyList<BossSpotNews> _bossNews = [];
    string? _avoidNone;

    /// <summary>แมปมีบอสแต่ไม่มีแมปสำรองให้หลบ: ข้อความบอกในหน้าแอป (null = ไม่มีปัญหา)</summary>
    public string? AvoidNote => _avoidNone;

    bool AvoidOn => _s.AvoidBoss && _s.BackupEnabled && _s.BackupMaps.Count > 0;

    /// <summary>บอสที่ต้องหนีในแมปนี้ตอนนี้ · null = ปลอดภัย</summary>
    BossThreat? ThreatAt(MapRef m, DateTimeOffset now, TimeSpan lead)
    {
        foreach (var b in State.BossList ?? [])
        {
            if (CharLv is > 0 and var lv && b.Lv < lv - _s.AvoidBossLvBelow) continue; // บอสอ่อนกว่าเรามาก ไม่ต้องหนี
            if (_s.BossHuntOn && !BossResting(now) && _s.BossPicks.Any(p => p.Key == b.Key)) continue;       // ตั้งใจไปล่าตัวนี้อยู่แล้ว
            bool seen = _bossSightings.TryGetValue(m.Name, out var s) && s.BossId == b.BossId && now < s.Until;
            if (BossWatch.Fixed(b, m))
            {
                if (BossWatch.FixedUntil(b, now, lead) is { } until) return new(b, until, seen);
                if (seen && !b.DownHere) return new(b, s.Until, true); // หมดรอบตามตารางแล้วแต่ยังยืนอยู่
                continue;
            }
            if (b.DownHere || !BossWatch.MayRoam(b, m)) continue;
            // บอสย่านสุ่มแมป: หนีเฉพาะเมื่อเกมประกาศว่าอยู่แมปนี้ หรือเห็นตัวแล้ว
            var news = _bossNews.FirstOrDefault(n => n.BossId == b.BossId);
            if (news != null)
            {
                // ตารางเพิ่งอ่านแล้วบอกว่าไม่ได้เกิดอยู่ = ประกาศเก่า
                bool over = !b.LiveAt(now) && State.BossListUtc is { } at && now - at < TimeSpan.FromMinutes(2);
                if (!over && BossWatch.IsHere(news, m)) return new(b, b.LiveAt(now) ? b.End!.Value : now + TimeSpan.FromMinutes(5), seen);
                continue; // ประกาศว่าอยู่แมปอื่น
            }
            if (seen) return new(b, s.Until, true);
        }
        return null;
    }

    void NoteBosses(Observation o, DateTimeOffset now)
    {
        if (o.Screen != GameScreen.InGame) return;
        _bossNews = o.BossNews ?? [];
        if (o.MapName is not { } map || IsCamp(map)) return;
        foreach (var id in o.BossesNear ?? [])
        {
            var b = State.BossList?.FirstOrDefault(x => x.BossId == id);
            _bossSightings[map] = (id, b != null && b.LiveAt(now) ? b.End!.Value : now + TimeSpan.FromMinutes(10));
        }
    }

    /// <summary>มอนในแมปเลเวลสูงเกินช่วงที่ตั้งไว้ (จำกัดช่วงเลเวลมอน)</summary>
    bool TooHigh(MapRef m) => _s.LevelRangeOn && _obsLevel is { } lv && State.MapBook is { } book
        && (m.Id != null ? book.FirstOrDefault(b => b.Id == m.Id) : book.FirstOrDefault(b => b.Name == m.Name)) is { } info && info.LvMax > lv + _s.LevelAbove;

    IEnumerable<MapRef> AvoidOptions(MapRef normal, DateTimeOffset now)
    {
        int n = _s.BackupMaps.Count;
        for (int i = 0; i < n; i++) yield return _s.BackupMaps[(State.BackupIndex + i) % n];
        // อยู่รอบสำรองแล้วแมปสำรองมีบอส: แมปหลักก็ใช้ได้ ถ้าไม่ได้ถูกพักเพราะตายซ้ำ
        if (State.Goal == FarmGoal.Backup && !(State.MainUnsafeUntilUtc is { } u && now < u)) yield return MainTarget;
    }

    /// <summary>เรียกทุกรอบ: ตัดสินว่าต้องหลบบอสไหม และหลบไปแมปไหน</summary>
    void UpdateAvoid(Observation o, DateTimeOffset now)
    {
        NoteBosses(o, now);
        if (!AvoidOn || State.TestQueue != null || _boss != null)
        {
            _avoidNone = null;
            EndAvoid(_boss != null ? "ไปล่าบอส" : State.TestQueue != null ? (State.TestMoney ? "ทดสอบแมปเงิน" : "ทดสอบแมป EXP") : "ปิดหนีบอส");
            return;
        }
        var normal = NormalTarget;
        var cur = State.Avoid;
        if (cur != null && cur.From != normal.Name) { EndAvoid("เปลี่ยนแมปเป้าหมาย"); cur = null; }
        if (ThreatAt(normal, now, cur != null ? AvoidLeadAway : AvoidLead) is not { } t)
        {
            _avoidNone = null;
            EndAvoid("ไม่มีบอสแล้ว");
            return;
        }
        // เหตุที่หลบไปแมปนี้ไม่ได้ (null = ไปได้) · easy = ยอมแมปที่มอนง่ายกว่าช่วงเลเวลที่ตั้ง (ได้ EXP น้อยลงครึ่งชั่วโมง ดีกว่าตายเพราะบอส)
        string? Why(MapRef m, TimeSpan lead, bool easy) =>
            ElementBlock(m) is { } eb ? eb
            : TooHigh(m) ? "มอนเลเวลสูงเกินช่วงที่ตั้ง"
            : !easy && LevelBlock(m) != null ? "มอนเลเวลต่ำกว่าช่วงที่ตั้ง"
            : _avoidBad.TryGetValue(m.Name, out var bad) && now < bad ? "เพิ่งไปไม่ได้หรือตายซ้ำ"
            : ThreatAt(m, now, lead) is { } mt ? $"มีบอส {mt.Boss.Name}" : null;
        var options = AvoidOptions(normal, now).Where(m => m.Name != normal.Name).DistinctBy(m => m.Name).ToList();
        if (cur != null && options.Any(m => m.Name == cur.To.Name) && Why(cur.To, AvoidLead, easy: true) == null)
        {
            (cur.Boss, cur.Lv, cur.UntilUtc) = (t.Boss.Name, t.Boss.Lv, t.Until);
            return;
        }
        if ((options.FirstOrDefault(m => Why(m, AvoidLeadAway, easy: false) == null) ?? options.FirstOrDefault(m => Why(m, AvoidLeadAway, easy: true) == null)) is not { } to)
        {
            EndAvoid("ไม่มีแมปสำรองให้หลบ");
            var none = $"บอส {t.Boss.Name} Lv {t.Boss.Lv} อยู่ {normal.Name} แต่ไม่มีแมปสำรองที่ปลอดบอส ({string.Join(" · ", options.Select(m => $"{m.Name}: {Why(m, AvoidLeadAway, easy: true)}"))}) · ฟาร์มต่อที่เดิม";
            if (_avoidNone == null) _log.Problem("boss-avoid-none", none);
            _avoidNone = none;
            return;
        }
        _avoidNone = null;
        State.Avoid = new BossDetour { From = normal.Name, To = to, Boss = t.Boss.Name, Lv = t.Boss.Lv, UntilUtc = t.Until };
        AvoidChanged();
        _log.Write("boss_avoid", new { action = cur == null ? "start" : "next_map", boss = t.Boss.Name, lv = t.Boss.Lv, from = normal.Name, to = to.Name, until = t.Until, seen = t.Seen });
    }

    void EndAvoid(string reason)
    {
        if (State.Avoid is not { } a) return;
        State.Avoid = null;
        AvoidChanged();
        _log.Write("boss_avoid", new { action = "end", boss = a.Boss, from = a.From, to = a.To.Name, reason });
    }

    /// <summary>แมปปลายทางเปลี่ยน: เลิกรอการเดินทางที่สั่งไว้กับแมปเดิม</summary>
    void AvoidChanged()
    {
        if (State.Pending?.Key == "travel") State.Pending = null;
        State.Attempts.Remove("travel");
        State.OffTargetSinceUtc = null;
    }

    /// <summary>แมปที่หลบไปใช้ไม่ได้ (ไปไม่ถึง/ตายซ้ำ): พักไว้ รอบถัดไปเลือกแมปอื่น</summary>
    void RejectAvoidMap(string why, DateTimeOffset now)
    {
        if (State.Avoid is not { } a) return;
        _avoidBad[a.To.Name] = now + TimeSpan.FromMinutes(_s.BackupMinutes);
        _log.Problem("boss-avoid-rejected", $"หลบบอสไป {a.To.Name} ไม่ได้: {why} · ลองแมปสำรองอื่น");
        EndAvoid($"{a.To.Name}: {why}");
    }
}
