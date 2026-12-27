using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// กล่องจดหมาย: เปิดหน้าต่างในเกม อ่านรายการที่เกมโหลดมา แล้วกดปุ่มรับในหน้าต่างนั้น
public sealed partial class CdpGame
{
    const int EachMax = 40;
    const string MailWin = "#sq .win[data-sq=mail]";
    const string MailIdle = "!!(window.NC && NC.KMail && NC.KMail.state && !NC.KMail.state.loading && !NC.KMail.state.busy)";
    const string MailJs = """
        (() => { try { const S = NC.KMail.state, L = NC.S2Lang, w = t => t && typeof t === 'object' ? (t.th || t.en || '') : String(t || '');
          return JSON.stringify({ who: window.__nc.game.player.name || null, letters: S.letters.map(l => { const stub = l.to === 'other_hero', ps = stub ? [] : (l.attachments || []);
            return { id: String(l.letter_id), title: stub ? (l.to_hero ? 'จดหมายถึง ' + l.to_hero : 'จดหมายถึงฮีโร่อีกตัวของบัญชี') : w(l.title), text: stub ? '' : w(l.text), at: l.delivered_at || null, exp: l.noExpiry ? null : l.expires_at || null,
              state: String(l.state || ''), open: !!l.claimable, bound: !!l.bound, other: stub ? (l.to_hero || '?') : null, timed: ps.some(p => p.type === 'entitlement'),
              parts: ps.map(p => ({ k: p.type === 'gold' || p.type === 'gems' ? p.type : 'item', name: String(p.name || p.item_id || p.type || '?'), n: Math.round(+(p.type === 'gold' || p.type === 'gems' ? p.amount : p.qty) || 1) })) }; }) }); } catch (e) { return ''; } })()
        """;

    async Task<MailSnapshot?> ReadMail(CancellationToken ct)
    {
        var js = await EvalAsync<string>(MailJs, ct);
        if (string.IsNullOrEmpty(js)) return null;
        var e = JsonDocument.Parse(js).RootElement;
        static string S(JsonElement x, string k) => x.GetProperty(k).GetString() ?? "";
        static DateTimeOffset? T(JsonElement x, string k) => DateTimeOffset.TryParse(x.GetProperty(k).ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        return new(DateTimeOffset.UtcNow, e.GetProperty("who").GetString(),
        [
            .. e.GetProperty("letters").EnumerateArray().Select(l => new MailLetter(S(l, "id"), S(l, "title"), S(l, "text"), T(l, "at"), T(l, "exp"), S(l, "state"),
                l.GetProperty("open").GetBoolean(), l.GetProperty("timed").GetBoolean(), l.GetProperty("bound").GetBoolean(), l.GetProperty("other").GetString(),
                [.. l.GetProperty("parts").EnumerateArray().Select(p => new MailPart(S(p, "name"), p.GetProperty("n").GetInt64(), S(p, "k")))])),
        ]);
    }

    async Task<CommandResult> Mail(MailCmd c, CancellationToken ct)
    {
        bool mine = !await WindowShown("mail", ct); // ผู้เล่นเปิดค้างไว้อยู่แล้ว ไม่ไปปิดของเขา
        try
        {
            if (mine)
            {
                if (!await ClickSelector("#sq [data-a=\"mail\"]", ct) || !await WaitSeconds(() => WindowShown("mail", ct), 2, ct))
                    await EvalAsync<bool>("!!(window.NC && NC.MailWin && (NC.MailWin.open(), true))", ct);
                if (!await WaitSeconds(() => WindowShown("mail", ct), 4, ct)) return CommandResult.Fail("เปิดหน้าจดหมายในเกมไม่ขึ้น");
            }
            else await EvalAsync<bool>("(NC.KMail.load().then(() => NC.SQ.refresh('mail')), true)", ct);
            await Wait(400, ct);
            if (!await WaitSeconds(() => EvalAsync<bool>(MailIdle, ct), 12, ct) || await ReadMail(ct) is not { } box) return CommandResult.Fail("เกมโหลดจดหมายไม่ขึ้น");

            var before = box;
            string? note = null;
            int deleted = 0;
            if (c.FullAt <= 0 || box.Letters.Count >= c.FullAt)
            {
                var want = box.Open.Where(l => c.All || c.Claim?.Contains(l.Id) == true).ToList();
                if (want.Count > 0)
                {
                    // มีฉบับที่เริ่มนับเวลาทันทีที่รับ: ปุ่มรับทั้งหมดอาจรับไปด้วย จึงรับทีละฉบับแทน
                    if (c.All && !box.Letters.Any(l => l.Claimable && l.Timed))
                    {
                        if (!await ClickSelector(MailWin + " [data-ml=all]:not([disabled])", ct)) note = "กดปุ่มรับทั้งหมดไม่ได้";
                        await Wait(400, ct);
                        await WaitSeconds(() => EvalAsync<bool>(MailIdle, ct), 60, ct);
                        note ??= await MailNote(ct);
                    }
                    else if (c.All && want.Count > EachMax)
                    {
                        // ทีละฉบับใช้เวลา ~2 วิ: รับเป็นรอบ ฟาร์มจะได้ไม่ค้างนาน
                        note = await ClaimEach([.. want.Take(EachMax)], ct) ?? $"รับทีละฉบับ รอบละ {EachMax} ฉบับ ที่เหลือรับรอบหน้า";
                    }
                    else note = await ClaimEach(want, ct);
                    box = await ReadMail(ct) ?? box;
                }
                if (c.DeleteDone)
                {
                    // รับแล้ว หรืออ่านแล้วและไม่มีของแนบ และเกมยอมให้ลบ · แอปถามยืนยันแล้ว จึงไม่กดปุ่มของเกมที่ถามซ้ำ
                    int had = box.Letters.Count;
                    if (await EvalAsync<bool>("(() => { const K = NC.KMail, ids = K.state.letters.filter(l => (l.state === 'claimed' || (l.state === 'read' && !(l.attachments || []).length)) && K.deletable(l)).map(l => l.letter_id); if (!ids.length) return false; K.remove(ids).then(() => NC.SQ.refresh('mail')); return true; })()", ct))
                    {
                        await Wait(500, ct);
                        await WaitSeconds(() => EvalAsync<bool>(MailIdle, ct), 60, ct);
                        box = await ReadMail(ct) ?? box;
                        deleted = Math.Max(0, had - box.Letters.Count);
                    }
                }
            }
            // ลบไปแล้ว = ไม่อยู่ในกล่อง ฉบับที่มีของลบได้ต่อเมื่อรับแล้วเท่านั้น
            var now = box.Letters.ToDictionary(l => l.Id);
            var got = before.Open.Where(l => now.TryGetValue(l.Id, out var n) ? n.Claimed : deleted > 0).ToList();
            return CommandResult.Success(note) with { Mail = new(box, [.. got.Select(l => l.Id)], deleted, (before with { Letters = got }).Rewards, note) };
        }
        finally { if (mine && !ct.IsCancellationRequested && await WindowShown("mail", ct)) await ClickSelector(MailWin + " [data-sqb=close]", ct); }
    }

    async Task<string?> MailNote(CancellationToken ct) => await EvalAsync<string>("String(NC.KMail.state.note || '')", ct) is { Length: > 0 } s ? s : null;

    /// <summary>เปิดทีละฉบับแล้วกดรับของ · คืนเหตุผลที่เกมไม่ให้รับ (ถ้ามี)</summary>
    async Task<string?> ClaimEach(IReadOnlyList<MailLetter> letters, CancellationToken ct)
    {
        string? why = null;
        await ClickSelector(MailWin + " [data-tab=all]", ct);
        await Wait(300, ct);
        int stuck = 0;
        foreach (var l in letters)
        {
            string id = JsonSerializer.Serialize(l.Id), claimed = $"(() => {{ const x = NC.KMail.state.letters.find(x => String(x.letter_id) === {id}); return !!x && x.state === 'claimed'; }})()";
            Task<bool> IsPicked() => EvalAsync<bool>($"String(NC.KMail.state.openID) === {id}", ct);
            if (!await IsPicked() && (!await ClickScroll($"{MailWin} .mb[data-id={id}]", ct) || !await WaitSeconds(IsPicked, 2, ct))) { why ??= "หาฉบับในหน้าจดหมายไม่เจอ"; if (++stuck >= 3) break; continue; }
            await Wait(Random.Shared.Next(250, 500), ct);
            if (!await IsPicked() || !await ClickSelector(MailWin + " [data-ml=claim]:not([disabled])", ct)) { why ??= "กดรับของไม่ได้"; if (++stuck >= 3) break; continue; }
            if (await WaitSeconds(() => EvalAsync<bool>(claimed, ct), 6, ct)) { stuck = 0; await WaitSeconds(() => EvalAsync<bool>(MailIdle, ct), 6, ct); continue; }
            why = await MailNote(ct) ?? "กดรับแล้วเกมไม่ตอบ";
            if (++stuck >= 3) break; // กระเป๋าเต็มหรือของหนัก: ฉบับต่อไปก็มักรับไม่ได้เหมือนกัน
        }
        return why;
    }
}
