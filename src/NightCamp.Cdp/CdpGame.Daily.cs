using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// กิจกรรมรายวัน: อ่านแถวจากหน้าต่างกิจกรรมของเกม แล้วกดปุ่ม "รับรางวัล" ทีละแถว (ไม่กดปุ่มรับทั้งหมดของเกม: มันส่งของในใบสั่งงานไปด้วย)
public sealed partial class CdpGame
{
    const string EventsWin = "#sq .win[data-sq=events]";
    // พาส ประกาศ ข่าวสาร: ไม่ใช่ของรับรายวัน · แท็บที่เป็นหน้าของตัวเอง (win) ไม่มีปุ่มรับเป็นแถว
    internal const string DailyJs = """
        (() => { try { const g = window.__nc.game, p = g.player, H = NC.EventsHub; if (!p || !H || !H.PROV) return '';
          const num = v => Number.isFinite(+v) ? +v : 0, rows = [];
          for (const t of H.PROV) { if (['pass', 'events', 'news'].includes(t.id) || t.win) continue;
            try { if (t.on && !t.on()) continue;
              for (const r of t.rows(p) || []) { if (r.state === 'read' && !r.need) continue;
                rows.push({ Tab: t.id, TabName: String(t.label || t.id), Key: String(r.key), Name: String(r.goal || ''), Sub: String(r.sub || ''), Have: num(r.have), Need: num(r.need), State: String(r.state || ''),
                  Rewards: (r.rewards || []).map(x => String(x.name || '') + (num(x.n) > 1 ? ' ×' + num(x.n).toLocaleString('en-US') : '')).filter(Boolean).join(' · ') }); } } catch (e) { } }
          return JSON.stringify({ who: p.name || null, rows }); } catch (e) { return ''; } })()
        """;

    async Task<DailySnapshot?> ReadDaily(CancellationToken ct)
    {
        var js = await EvalAsync<string>(DailyJs, ct);
        if (string.IsNullOrEmpty(js)) return null;
        using var d = JsonDocument.Parse(js);
        return new(DateTimeOffset.UtcNow, d.RootElement.GetProperty("who").GetString(), d.RootElement.GetProperty("rows").Deserialize<List<DailyRow>>() ?? []);
    }

    async Task<CommandResult> Daily(DailyCmd c, CancellationToken ct)
    {
        if (await ReadDaily(ct) is not { } box) return CommandResult.Fail("เกมยังโหลดหน้ากิจกรรมไม่ขึ้น");
        var want = box.Wanted(c);
        if (want.Count == 0) return CommandResult.Success() with { Daily = new(box, [], null) };
        // เช็คอินเด้งบังจอ: ปิดก่อน แล้วไปกดในหน้ากิจกรรม
        await ClickSelector("#checkin-popup:not([hidden]) [data-ck=close]", ct);
        bool mine = !await WindowShown("events", ct);
        string? note = null;
        var got = new List<DailyRow>();
        try
        {
            if (mine)
            {
                if (!await ClickSelector("#sq [data-a=\"events\"]", ct) || !await WaitSeconds(() => WindowShown("events", ct), 2, ct))
                    await EvalAsync<bool>("(NC.EventsHub.open(), true)", ct);
                if (!await WaitSeconds(() => WindowShown("events", ct), 4, ct)) return CommandResult.Fail("เปิดหน้ากิจกรรมในเกมไม่ขึ้น");
            }
            foreach (var tab in want.GroupBy(r => r.Tab))
            {
                await ClickSelector($"{EventsWin} [data-tab={JsonSerializer.Serialize(tab.Key)}]", ct);
                await Wait(Random.Shared.Next(350, 600), ct);
                int stuck = 0;
                foreach (var r in tab)
                {
                    var btn = $"{EventsWin} button[data-ev=claim][data-k={JsonSerializer.Serialize(r.Key)}]:not([disabled])";
                    if (!await WaitSeconds(() => EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(btn)})", ct), 5, ct) || !await ClickScroll(btn, ct)) { note ??= $"หาปุ่มรับของ {r.Name} ไม่เจอ"; if (++stuck >= 2) break; continue; }
                    // รับแล้ว = ไม่ขึ้นว่ารับได้อีก (บางกิจกรรมแถวหายไปหรือเปลี่ยนเป็นข้อถัดไป)
                    if (await WaitSeconds(async () => await ReadDaily(ct) is { } now && !now.Rows.Any(x => x.Tab == r.Tab && x.Key == r.Key && x.Name == r.Name && x.Ready), 8, ct)) { got.Add(r); stuck = 0; await Wait(Random.Shared.Next(300, 600), ct); continue; }
                    note ??= $"กดรับ {r.Name} แล้วเกมยังไม่ให้";
                    if (++stuck >= 2) break;
                }
            }
            return CommandResult.Success(note) with { Daily = new(await ReadDaily(ct) ?? box, got, note) };
        }
        finally { if (mine && !ct.IsCancellationRequested && await WindowShown("events", ct)) await ClickSelector(EventsWin + " [data-sqb=close]", ct); }
    }
}
