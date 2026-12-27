using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// ขั้นตอนที่กดในหน้าต่างเกมให้เห็น: ลากของออกจากคลัง กดลงดาวในสมุดสะสม และวางขายในตลาดกลาง
// หน้าต่างเปิดไม่ขึ้นหรือปุ่มไม่ตรงกับที่รู้จัก = คืน null แล้วผู้เรียกใช้คำสั่งของเกมแบบเดิมแทน
public sealed partial class CdpGame
{
    /// <summary>กดค้างที่จุดหนึ่งแล้วลากไปปล่อยอีกจุด (CSS px)</summary>
    async Task Drag(double x, double y, double tx, double ty, CancellationToken ct)
    {
        await EnsureInputAllowed(ct);
        await Mouse("mouseMoved", x, y, ct);
        await Mouse("mousePressed", x, y, ct);
        try
        {
            for (int i = 1; i <= 8; i++)
            {
                await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x = x + (tx - x) * i / 8, y = y + (ty - y) * i / 8, button = "left", buttons = 1 }, ct);
                await Task.Delay(25, ct);
            }
        }
        // ปล่อยปุ่มเสมอ ถูกหยุดกลางทางก็ไม่ค้างลากอยู่
        finally { await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x = tx, y = ty, button = "left", clickCount = 1 }, CancellationToken.None); }
    }

    /// <summary>เบิกอุปกรณ์โดยลากจากช่องคลังไปวางในกระเป๋า ที่ลากไม่ได้ใช้ปุ่มเบิกของเกมแทน · คืนชิ้นที่เข้ากระเป๋าแล้ว</summary>
    async Task<List<long>> WithdrawOnScreen(IReadOnlyList<long> us, CancellationToken ct)
    {
        const string Store = "#sq .win[data-sq=store]";
        var got = new List<long>();
        if ((await ShopOpen(ct) || await OpenShop(ct)) && await WaitSeconds(() => WindowShown("store", ct), 3, ct))
        {
            await ClickSelector(Store + " [data-tab=gear]", ct);
            await Wait(300, ct);
            await EvalAsync<bool>($"(() => {{ const i = document.querySelector('{Store} [data-f=sq]'); if (i && i.value) {{ i.value = ''; i.dispatchEvent(new Event('input', {{ bubbles: true }})); }} return true; }})()", ct);
            foreach (var u in us)
            {
                if (await EvalAsync<int>("(() => { const p = window.__nc.game.player, W = NC.GEAR; return W.bagCap(p) - W.used(p); })()", ct) <= 0) break;
                var js = $$"""
                    (() => { const c = document.querySelector('{{Store}} .sl[data-u="{{u}}"]'), b = document.querySelector('#sq .win[data-sq=shopbag] [data-f=grid]'); if (!c || !b) return null;
                      c.scrollIntoView({ block: 'center' }); const r = c.getBoundingClientRect(), t = b.getBoundingClientRect(), x = r.x + r.width / 2, y = r.y + r.height / 2;
                      const top = document.elementFromPoint(x, y); if (!top || top.closest('[data-u]') !== c) return null;
                      return [x, y, t.x + t.width / 2, t.y + t.height / 2]; })()
                    """;
                await EvalAsync<double[]>(js, ct);
                await Wait(150, ct);
                if (await EvalAsync<double[]>(js, ct) is not [var x, var y, var tx, var ty]) break;
                await Drag(x, y, tx, ty, ct);
                if (await WaitSeconds(async () => await BagUids(ct) is { } now && now.Contains(u), 6, ct)) got.Add(u); else break;
            }
        }
        var left = us.Except(got).ToList();
        if (left.Count > 0) got.AddRange(await Withdraw(left, ct));
        return got;
    }

    /// <summary>
    /// ใส่สมุดสะสมด้วยปุ่ม ลงดาว ในหน้าสมุด · เกมเลือกชิ้นที่จะใช้เอง จึงกดเฉพาะตอนที่ชิ้นที่เกมจะใช้อยู่ในรายการที่ผู้ใช้สั่ง (ok)
    /// คืนเลขชิ้นที่หายเข้าสมุดจริง · 0 = กดแล้วเกมไม่ตอบ · null = ใช้ปุ่มไม่ได้
    /// </summary>
    async Task<long?> BookOnScreen(SellPick p, IReadOnlyCollection<long> ok, CancellationToken ct)
    {
        string id = JsonSerializer.Serialize(p.Id), star = $"#sq .win[data-sq=journal] [data-star={id}]:not([disabled])";
        // ลำดับเดียวกับที่ปุ่มของเกมเลือก (online/extras.js spare)
        var pickJs = "(() => { try { const p = window.__nc.game.player, C = NC.GEAR, K = NC.Book;" + GuardJs + $$"""
              const n = K.book.items[{{id}}] | 0; if (n < 1 || n >= 10) return 0;
              const c = C.copies(p, {{id}}).filter(c => { for (const k in p.equip) if (p.equip[k] === c.id && C.wornIn(p, k) === c) return false; return !(C.kept && C.kept(c)); })
                .sort((a, b) => (a.ref || 0) - (b.ref || 0) || a.rows.length - b.rows.length)[0];
              if (!c || guard(c) || c.ref > 0 || c.sh || c.taint || (Array.isArray(c.gems) && c.gems.some(Boolean))) return 0;
              return c.u; } catch (e) { return 0; } })()
            """;
        if (await EvalAsync<long>(pickJs, ct) is var first && !ok.Contains(first)) return null;
        if (!await WindowShown("journal", ct))
        {
            await CloseWindows(ct);
            await Key("j", ct);
            if (!await WaitSeconds(() => WindowShown("journal", ct), 3, ct)) return null;
        }
        if (!await EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(star)})", ct))
        {
            await ClickSelector("#sq .win[data-sq=journal] [data-jp=book]", ct);
            await Wait(300, ct);
            // เปิดหน้าของชิ้นนี้ในสมุด (ทางเดียวกับที่กดชื่อของจากหน้าอื่นในเกม)
            await EvalAsync<bool>($"!!(window.NC && NC.P3JBook && NC.P3JBook.openBook && (NC.P3JBook.openBook({id}), true))", ct);
            if (!await WaitSeconds(() => EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(star)})", ct), 3, ct)) return null;
        }
        bool pressed = false;
        // ปุ่มไม่รับการกดระหว่างที่ชิ้นก่อนหน้ายังไม่เสร็จ (ไม่เกิน 4 วินาที) จึงกดซ้ำได้ · กดซ้ำชิ้นเดิมไม่หักเพิ่ม
        for (int i = 0; i < 4; i++)
        {
            await Wait(Random.Shared.Next(400, 800), ct);
            if (await BagUids(ct) is not { } before) return pressed ? 0 : null;
            var u = await EvalAsync<long>(pickJs, ct);
            if (pressed && !before.Contains(first)) return first;
            if (!ok.Contains(u) || (pressed && u != first)) return pressed ? 0 : null;
            first = u;
            if (!await ClickScroll(star, ct)) return pressed ? 0 : null;
            pressed = true;
            if (await WaitSeconds(async () => await BagUids(ct) is { } now && !now.Contains(u), 3, ct)) return u;
        }
        return 0;
    }

    /// <summary>
    /// วางขายหนึ่งรายการในหน้าตลาดกลางของเกม: เลือกของ ใส่ราคา กดวางขาย แล้วกดยืนยัน
    /// คืนผลแบบเดียวกับ MarketPostJs · null = ยังไม่ได้กดยืนยันและทำต่อในหน้าจอไม่ได้ (ใช้คำสั่งแบบเดิมต่อได้โดยไม่ซ้ำ)
    /// </summary>
    async Task<string?> PostOnScreen(MarketOrder o, CancellationToken ct)
    {
        const string Win = "#sq .win[data-sq=cmarket]", List = Win + " [data-cgo=list]:not([disabled])";
        Task<bool> Yes(string js) => EvalAsync<bool>($"(() => {{ try {{ const S = NC.CMarket.state(), M = NC.OnlineWorld.market, s = S.sell; return !!({js}); }} catch (e) {{ return false; }} }})()", ct);
        async Task<bool> Until(string js, double sec) => await WaitSeconds(() => Yes(js), sec, ct);
        if (!await Yes($"M.state.mode === 'v1' && !M.state.pending && window.__nc.game.player.name === {JsonSerializer.Serialize(o.Character)}")) return null;
        if (!await WindowShown("cmarket", ct) || !await Yes("S.sheet && S.sheet.kind === 'sell'"))
        {
            await EvalAsync<bool>("(NC.CMarket.open('sell'), true)", ct);
            if (!await WaitSeconds(() => WindowShown("cmarket", ct), 4, ct)) return null;
            await Wait(500, ct);
        }
        bool single = o.K is "item" or "rune";
        string id = JsonSerializer.Serialize(o.Id), mine = $"t.id === {id} && t.k === {JsonSerializer.Serialize(o.K)}" + (single ? $" && String(t.u) === '{o.U}'" : "");
        // แท็บไหนของหน้าวางขายมีของชิ้นนี้ และอยู่ช่องที่เท่าไหร่
        var at = await EvalAsync<string>($"(() => {{ const p = window.__nc.game.player; for (const [tab] of NC.CMarket.SELLTABS) {{ const i = NC.CMarket.heldOf(p, tab).findIndex(t => {mine}); if (i >= 0) return tab + ' ' + i; }} return ''; }})()", ct);
        if (at?.Split(' ') is not [var tab, var cell]) return null;
        if (!await ClickSelector($"{Win} [data-cst={tab}]", ct)) return null;
        await Wait(350, ct);
        if (!await ClickScroll($"{Win} [data-cs=\"{cell}\"]", ct)) return null;
        string picked = $"(t => t && {mine})(s.pick)";
        if (!await Until($"{picked} && s.terms && !M.state.pending", 8)) return null;
        long n = 1;
        if (!single)
        {
            // จำนวน: เกมเริ่มที่ทั้งหมดที่มี ตั้งเลขข้าง ๆ แล้วกด − หรือ + ให้เกมคิดราคาใหม่เอง
            long have = await EvalAsync<long>("NC.CMarket.state().sell.n", ct);
            n = Math.Min(o.Count, have);
            if (n < 1) return null;
            if (n != have)
            {
                await EvalAsync<bool>($"(NC.CMarket.state().sell.n = {n + 1}, true)", ct);
                if (!await ClickSelector(Win + " [data-cn=\"-\"]", ct) || !await Until($"s.n === {n} && s.terms", 8)) return null;
            }
        }
        if (!await Yes("s.currency === 'coin'"))
        {
            if (!await ClickSelector(Win + " [data-cunit=coin]", ct) || !await Until("s.currency === 'coin'", 3)) return null;
        }
        if (!await ClickScroll(Win + " [data-cpr]", ct)) return null;
        if (!await EvalAsync<bool>($"(() => {{ const i = document.querySelector('{Win} [data-cpr]'); if (!i) return false; i.focus(); i.select(); return document.activeElement === i; }})()", ct)) return null;
        await _cdp.SendAsync("Input.insertText", new { text = o.Price.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct);
        // ของ จำนวน ราคา และสกุลเงินบนหน้าจอต้องตรงกับที่สั่ง ทั้งก่อนกดวางขายและก่อนยืนยัน
        string right = $"S.sheet.kind === 'sell' && {picked} && s.n === {n} && s.price === {o.Price} && s.currency === 'coin' && s.quote && s.quote === M.state.quote && (s.quote.depositUnit || 'coin') === 'coin' && !M.state.pending";
        if (!await Until(right, 10)) return null;
        await SellPause(ct);
        if (!await Yes(right) || !await ClickScroll(List, ct) || !await Until("M.state.armed && S.confirming === 'list'", 3)) return null;
        await Wait(600, ct);
        if (await EvalAsync<long[]>("(() => { const M = NC.OnlineWorld.market; window.__ncReceipt = M.state.receipt; return [M.state.quote.depositCoins]; })()", ct) is not [var deposit]) return null;
        if (!await Yes(right + " && M.state.armed && S.confirming === 'list'") || !await ClickScroll(List, ct)) return null;

        // กดยืนยันไปแล้ว: จากนี้ห้ามส่งซ้ำทางอื่น
        static string Waiting(string why) => JsonSerializer.Serialize(new { why, wait = true });
        for (int i = 0; i < 80; i++)
        {
            await Wait(250, ct);
            var said = await EvalAsync<string>("""
                (() => { const S = NC.CMarket.state(), M = NC.OnlineWorld.market.state, r = M.receipt; if (M.pending || S.submitting) return '';
                  if (r && r !== window.__ncReceipt) return r.state === 'committed' ? 'ok' : 'no:' + (S.note || r.message || r.code || 'วางขายไม่สำเร็จ');
                  return S.retry ? 'wait:' + (S.note || 'ยืนยันวางขายไม่ได้') : ''; })()
                """, ct);
            if (said == "ok") return JsonSerializer.Serialize(new { ok = true, n, deposit });
            if (said?.StartsWith("no:", StringComparison.Ordinal) == true) return JsonSerializer.Serialize(new { why = said[3..] });
            if (said?.StartsWith("wait:", StringComparison.Ordinal) == true) return Waiting(said[5..]);
        }
        return Waiting("ยังไม่ได้ผลจากเซิร์ฟเวอร์ (เกมตรวจต่อเอง)");
    }
}
