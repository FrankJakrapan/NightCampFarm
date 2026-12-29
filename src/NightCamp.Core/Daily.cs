namespace NightCamp.Core;

/// <summary>หนึ่งแถวในหน้าต่างกิจกรรมของเกม · State: claim = รับได้ · done = รับแล้ว · go = ยังไม่ครบ · read = ดูอย่างเดียว</summary>
/// <param name="Tab">checkin = เช็คอิน · daily = รายวัน · อื่น ๆ = กิจกรรมช่วงเวลา</param>
public sealed record DailyRow(string Tab, string TabName, string Key, string Name, string Sub, double Have, double Need, string Rewards, string State)
{
    public const string CheckIn = "checkin", Quests = "daily";
    /// <summary>กดรับแล้วเกมหักของจากกระเป๋าหรือคลัง (งานส่งของ ใบสั่งงาน)</summary>
    public bool Uses => Key.StartsWith("wo-", StringComparison.Ordinal) || Sub.Contains("ส่งจากกระเป๋า");
    public bool Ready => State == "claim";
}

public sealed record DailySnapshot(DateTimeOffset AtUtc, string? Character, IReadOnlyList<DailyRow> Rows)
{
    /// <summary>แถวที่จะกดรับตามที่สั่ง · กิจกรรมช่วงเวลารับเฉพาะแถวที่ผู้ใช้กดเอง</summary>
    public IReadOnlyList<DailyRow> Wanted(DailyCmd c) => [.. Rows.Where(r => r.Ready && (c.Keys?.Contains(r.Key) == true
        || (r.Tab == DailyRow.CheckIn && c.CheckIn || r.Tab == DailyRow.Quests && c.Quests) && (c.Uses || !r.Uses)))];
}

/// <summary>อ่านหน้ากิจกรรม และกดรับ: เช็คอิน งานรายวัน หรือเฉพาะแถวใน Keys · Uses = รวมงานที่ต้องส่งของ</summary>
public sealed record DailyCmd(bool CheckIn = false, bool Quests = false, bool Uses = false, IReadOnlyList<string>? Keys = null)
    : GameCommand(CheckIn || Quests || Keys != null ? "รับเช็คอินและงานรายวัน" : "อ่านกิจกรรมรายวัน");

public sealed record DailyResult(DailySnapshot Box, IReadOnlyList<DailyRow> Claimed, string? Note);

public sealed partial class Engine
{
    DateTimeOffset? _dailyAt;
    int _dailyMiss;
    /// <summary>อ่านหรือรับกิจกรรมรายวันแล้ว (มาจากเธรดของ engine)</summary>
    public event Action<DailyResult>? DailyRead;

    /// <summary>งานที่กดในหน้าต่างเกมระหว่างฟาร์ม: ไม่ทำตอนล่าหรือสู้บอส ทดสอบแมป เลือดน้อย หรือมีขั้นอื่นค้าง</summary>
    bool CalmForWindows(Observation o) => State.Pending == null && State.TestQueue == null && State.BossKey == null && _fightBoss == null && _bossLoot == null && o.HpPercent is not < 50;

    /// <summary>ทุก 10 นาทีดูว่ามีอะไรรับได้ (อ่านจากหน้าเกม ไม่เปิดหน้าต่าง) มีค่อยเปิดไปกดรับ · รับไม่ผ่านติดกัน = เว้นนานขึ้น ไม่เกิน 2 ชั่วโมง</summary>
    async Task<TickReport?> MaybeDailyAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.DailyCheckIn && !_s.DailyQuests || !CalmForWindows(o)) return null;
        if (_dailyAt is { } last && now - last < TimeSpan.FromMinutes(Math.Min(120, 10 << Math.Min(_dailyMiss, 4)))) return null;
        _dailyAt = now;
        var cmd = new DailyCmd(_s.DailyCheckIn, _s.DailyQuests, _s.DailyUseItems);
        var res = await _game.ExecuteAsync(cmd, ct);
        bool missed = res.Daily is not { } d || d.Claimed.Count == 0 && d.Box.Wanted(cmd).Count > 0;
        _dailyMiss = missed ? _dailyMiss + 1 : 0;
        if (res.Daily is not { } got) { _log.Write("daily", new { ok = false, detail = res.Detail }); return null; }
        DailyRead?.Invoke(got);
        if (got.Claimed.Count == 0 && !missed) return null;
        NoteDaily(_log, got, auto: true);
        return Report(o, got.Claimed.Count > 0 ? "รับแล้ว: " + string.Join(" · ", got.Claimed.Select(r => r.Name)) : $"รับงานรายวันไม่ได้: {got.Note} · ลองใหม่ทีหลัง", cmd);
    }

    public static void NoteDaily(EventLog log, DailyResult d, bool auto) =>
        log.Write("daily", new { ok = true, auto, claimed = d.Claimed.Select(r => r.Rewards.Length > 0 ? $"{r.Name} ({r.Rewards})" : r.Name), note = d.Note });

    void ForgetDailyAndBuild() { _dailyAt = null; _dailyMiss = 0; _buildAt = null; _buildSeen = default; _buildMiss = 0; }
}
