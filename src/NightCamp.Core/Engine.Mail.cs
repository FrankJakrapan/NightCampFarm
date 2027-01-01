namespace NightCamp.Core;

public sealed partial class Engine
{
    DateTimeOffset? _mailAt;
    /// <summary>อ่านหรือรับจดหมายแล้ว (มาจากเธรดของ engine)</summary>
    public event Action<MailResult>? MailRead;

    /// <summary>
    /// รับจดหมายอัตโนมัติเมื่อใกล้เต็ม: เปิดกล่องดูทุก 30 นาทีเมื่อมีฉบับที่ยังไม่รับ (จำนวนที่ยังไม่รับถึงเกณฑ์แล้ว = ทุก 10 นาที · ไม่มีให้รับแต่ตั้งให้ลบ = ทุก 2 ชั่วโมง)
    /// ไม่ทำตอนสู้บอส (เจอตัวแล้วหรือกำลังตี) เลือดน้อย หรือมีขั้นอื่นค้างอยู่ · ระหว่างเดินทางไปหาบอสทำได้: ล่าบอสต่อเนื่องแทบไม่มีช่วงว่าง
    /// </summary>
    async Task<TickReport?> MaybeMailAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.MailAuto || o.MailOpen is not { } open || open == 0 && !_s.MailAutoDelete || State.Pending != null || State.TestQueue != null || State.BossKey != null && State.BossEverSeen || _fightBoss != null || o.HpPercent is < 50) return null;
        int at = Math.Clamp(_s.MailAutoAt, 1, MailSnapshot.Cap);
        if (_mailAt is { } last && now - last < TimeSpan.FromMinutes(open >= at ? 10 : open > 0 ? 30 : 120)) return null;
        _mailAt = now;
        var cmd = new MailCmd(All: true, FullAt: at, DeleteDone: _s.MailAutoDelete);
        var res = await _game.ExecuteAsync(cmd, ct);
        if (res.Mail is not { } m)
        {
            _log.Write("mail_box", new { ok = false, detail = res.Detail });
            return Report(o, $"เปิดกล่องจดหมายไม่ได้: {res.Detail} · ลองใหม่ทีหลัง", cmd);
        }
        NoteMail(_log, m, auto: true);
        MailRead?.Invoke(m);
        return Report(o, m.Claimed.Count > 0 ? $"จดหมายใกล้เต็ม · รับแล้ว {m.Claimed.Count} ฉบับ" + (m.Deleted > 0 ? $" ลบ {m.Deleted} ฉบับ" : "") : $"ตรวจกล่องจดหมาย {m.Box.Letters.Count}/{MailSnapshot.Cap} ฉบับ", cmd);
    }

    public static void NoteMail(EventLog log, MailResult m, bool auto) =>
        log.Write("mail_box", new { ok = true, auto, letters = m.Box.Letters.Count, open = m.Box.Open.Count, claimed = m.Claimed.Count, deleted = m.Deleted, got = m.Got.Take(30).Select(p => p.Text), note = m.Note });
}
