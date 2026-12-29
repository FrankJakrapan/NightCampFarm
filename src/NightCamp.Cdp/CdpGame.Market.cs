using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// ตลาดกลาง: ดูชั้นของและรายการที่ผู้เล่นวางขาย ผ่านคำสั่งค้นหาของเกมเอง (อ่านอย่างเดียว ไม่ซื้อ ไม่วางขาย ไม่ต้องเดินไปหาลุงโกโก้)
public sealed partial class CdpGame
{
    /// <summary>ชั้นของตลาดกลาง (ชื่อตามหน้าตลาดของเกม) · Id ตามที่หน้าตลาดของเกมใช้</summary>
    public static readonly (string Id, string Name)[] MarketShelves =
    [
        ("all", "ทั้งหมด"), ("s:weapon", "อาวุธ"), ("s:shield", "โล่"), ("s:hat", "หมวก"), ("s:top", "เสื้อ"), ("s:pants", "กางเกง รองเท้า"),
        ("s:robe", "ชุดยาว"), ("s:cape", "ผ้าคลุม"), ("s:glasses", "แว่น"), ("s:acc", "เครื่องประดับ"), ("tail", "หาง"),
        ("mat", "วัสดุ"), ("pot", "ยา"), ("rune", "รูน"), ("pet", "สัตว์เลี้ยง"), ("look", "แฟชั่น"),
    ];

    /// <summary>ส่งคำสั่งค้นหาของตลาดแล้วรอคำตอบที่ตรงเลขคำสั่งของเรา · คืนคำตอบที่แปลงแล้วด้วย map ('' = เกมไม่ตอบ, 'error' = เกมปฏิเสธ)</summary>
    const string MarketFindJs = """
        async (find, map) => { const W = NC.OnlineWorld; if (!W || !W.ready || !W.send || !W.commandSeq || !Array.isArray(W.eventHooks)) return '';
          const a = { action: 'cmarket', kind: 'find', find };
          const ev = await new Promise(done => { let end = false; const h = e => { if (!end && e && e.seq && (e.type === 'error' || (e.type === 'cmarket' && e.kind === 'find')) && W.commandSeq(a) === e.seq) fin(e); };
            const fin = v => { if (end) return; end = true; setTimeout(() => { const i = W.eventHooks.indexOf(h); if (i >= 0) W.eventHooks.splice(i, 1); }, 0); done(v); };
            W.eventHooks.push(h); W.send(a); setTimeout(() => fin(null), 8000); });
          if (!ev) return ''; if (ev.type === 'error') return 'error:' + String(ev.message || ev.code || '');
          return JSON.stringify(map(ev.listings || {})); }
        """;

    const string MarketShelfJs = "(async (sh, q, sort, page) => { if (!window.NC || !NC.CMarket) return '';" + """
          const C = NC.CMarket, f = { sort, page, group: true };
          if (sh === 'mat' || sh === 'pot' || sh === 'rune') f.k = sh;
          else if (sh === 'pet' || sh === 'look' || sh === 'tail') f.mg = sh;
          else if (sh.startsWith('s:')) { f.k = 'item'; f.slot = sh.slice(2); }
          let ids = C.idsFor ? C.idsFor(q, sh) : null;
          // แว่นวางขายเป็นของรหัส fc_<แว่น> (แบบเดียวกับชั้นแว่นของเกม)
          if (sh === 's:glasses') { const fc = Object.keys(NC.ITEMS || {}).filter(id => (NC.ITEMS[id] || {}).slot === 'glasses').map(id => 'fc_' + id);
            f.k = 'mat'; delete f.slot; ids = ids ? fc.filter(id => ids.includes(id) || ids.includes(id.slice(3))) : fc; }
          if (ids) f.ids = ids.length ? ids : ['-'];
          const iso = ms => ms ? new Date(ms).toISOString() : null;
          return await (
        """ + MarketFindJs + """
          )(f, L => ({ Total: L.total | 0, Page: L.page | 0, Per: L.per | 0, Cards: (L.cards || []).map(c => { const i = c.key.indexOf(':'), k = c.key.slice(0, i), id = c.key.slice(i + 1);
            return { Key: c.key, Name: String((C.nameOf ? C.nameOf(k, id) : id) || id), Kind: String((C.kindWord ? C.kindWord(k, id) : '') || ''), Currency: c.currency || 'coin',
              Cheapest: Math.round(c.cheapest) || 0, Count: c.n | 0, Listings: c.listings | 0, Sellers: c.sellers | 0, ScoreMax: c.scMax == null ? null : Math.round(c.scMax), LastAt: iso(c.at) }; }) })); })
        """;

    static readonly string MarketListingsJs = "(async (key, page) => { if (!window.NC || !NC.CMarket || !NC.GEAR) return '';" + SetLinesHelperJs + """
          const W = NC.GEAR, I = NC.ITEMS, R = NC.ItemRoll || {}, tryOr = (f, d) => { try { const v = f(); return v == null ? d : v; } catch (e) { return d; } };
          const th = (o, k) => o && o[k] && (typeof o[k] === 'string' ? o[k] : o[k].th || o[k].name);
          const sub = r => !r.sub ? null : r.k === 'stat' ? th(NC.STAT_INFO, r.sub) || r.sub : /race/i.test(r.k) ? th(NC.RACES, r.sub) || r.sub
            : /^(el|resEl|elDmg)$/.test(r.k) ? th(NC.ELEMENT_INFO, r.sub) || r.sub : th((NC.HS || {}).ST, r.sub) || th(NC.STATUS, r.sub) || th(NC.ELEMENT_INFO, r.sub) || th(NC.STAT_INFO, r.sub) || r.sub;
          const i = key.indexOf(':'), k = key.slice(0, i), id = key.slice(i + 1), iso = ms => new Date(ms || 0).toISOString();
          const gp = window.__nc && window.__nc.game && window.__nc.game.player;
          return await (
        """ + MarketFindJs + """
          )({ k, ids: [id], sort: 'price', page, group: false }, L => { const list = L.list || []; const c0 = list[0] && list[0].copy || null;
            return { Total: L.total | 0, SetInfo: setLinesOf(id, c0, gp), List: list.map(l => { const c = l.copy || null, it = c && I[c.id];
            const sc = l.sc != null ? l.sc : c && c.sc != null ? c.sc : null, b = sc != null ? tryOr(() => NC.ItemScore.band(sc), null) : null;
            return { Id: String(l.id), Seller: String(l.seller || ''), Currency: l.currency || 'coin', Price: Math.round(l.price) || 0, Count: l.n | 0, CountStart: (l.n0 || l.n) | 0,
              At: iso(l.at), Expires: iso(l.expires), Score: sc != null ? Math.round(sc) : null, Band: b && b.th || null, Stars: b ? b.stars | 0 : 0, Refine: c ? c.ref | 0 : 0,
              Options: ((c && c.rows) || []).map(r => { const O = W.OPT[r.k] || {}, T = W.TIER[r.tier] || {};
                return { Name: String(O.th || r.k), Sub: sub(r), Value: +tryOr(() => NC.optRowValue(r), r.v) || 0, Tier: r.tier | 0, TierName: T.th || null, Color: T.color || null,
                  Full: NC.rowText ? String(tryOr(() => NC.rowText(r), '') || '').replace(/^\s*◆\s*/, '') || null : null }; }),
              Stats: it ? tryOr(() => R.lines(it, c), []).map(x => ({ Label: String(x.label), Value: String(x.value).replace(/^\+/, ''), Range: x.range ? String(x.range) : null })) : [],
              Mine: !!l.mine, TaxPct: l.taxPct | 0 }; }) }; }); })
        """;

    /// <summary>ข้อความที่เกมปฏิเสธคำถามตลาดล่าสุด (เช่น "ในดันเจี้ยนรายวันทำรายการนี้ไม่ได้ ออกจากดันก่อน") · null = ไม่มี/เกมไม่ตอบ</summary>
    public string? MarketError { get; private set; }

    /// <summary>เกมไม่รับคำถามถี่ ๆ: ถามซ้ำได้ 3 ครั้ง เว้นช่วงให้เกมพร้อม · เกมปฏิเสธด้วยเหตุอื่น (อยู่ในดัน ฯลฯ) = เลิกถาม จำข้อความไว้ใน MarketError</summary>
    async Task<JsonElement?> MarketAskAsync(string js, CancellationToken ct)
    {
        MarketError = null;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) await Wait(2500, ct);
            var got = await EvalAsync<string>(js, ct, awaitPromise: true);
            if (string.IsNullOrEmpty(got)) return null;
            if (!got.StartsWith("error")) return JsonDocument.Parse(got).RootElement.Clone();
            var why = got.Length > 6 ? got[6..].Trim() : "";
            MarketError = why.Length > 0 ? why : null;
            if (why.Length > 0 && !why.Contains("ถี่")) return null;
        }
        return null;
    }

    static readonly JsonSerializerOptions MarketJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// หนึ่งหน้าของชั้นตลาดกลาง · shelf ตาม MarketShelves · query = ค้นชื่อ (ว่าง = ทุกชื่อ) · sort: new | price | -price
    /// null = เกมยังไม่พร้อม หรือไม่ตอบ
    /// </summary>
    public async Task<MarketShelf?> ReadMarketShelfAsync(string shelf, string query, string sort, int page, CancellationToken ct)
    {
        var js = $"{MarketShelfJs}({JsonSerializer.Serialize(shelf)}, {JsonSerializer.Serialize(query)}, {JsonSerializer.Serialize(sort)}, {page})";
        if (await MarketAskAsync(js, ct) is not { } e) return null;
        return new MarketShelf(e.GetProperty("Cards").Deserialize<List<MarketCard>>(MarketJson) ?? [],
            e.GetProperty("Total").GetInt32(), e.GetProperty("Page").GetInt32(), e.GetProperty("Per").GetInt32());
    }

    /// <summary>
    /// ทุกรายการที่วางขายของชื่อนี้ (key แบบ item:รหัส) เรียงจากถูกไปแพง · อ่านทีละหน้า (หน้าละ 20) ไม่เกิน maxPages หน้า
    /// null = เกมยังไม่พร้อม หรือไม่ตอบ
    /// </summary>
    public async Task<MarketListings?> ReadMarketListingsAsync(string key, int maxPages, CancellationToken ct)
    {
        var all = new List<MarketListing>();
        List<string>? setInfo = null;
        int total = 0;
        for (int page = 0; page < maxPages; page++)
        {
            if (page > 0) await Wait(900, ct); // ถามติดกันเร็วไป เกมปฏิเสธ
            if (await MarketAskAsync($"{MarketListingsJs}({JsonSerializer.Serialize(key)}, {page})", ct) is not { } e)
                return page == 0 ? null : new MarketListings(key, all, total, setInfo);
            total = e.GetProperty("Total").GetInt32();
            if (setInfo == null && e.TryGetProperty("SetInfo", out var si))
                setInfo = si.Deserialize<List<string>>(MarketJson);
            var got = e.GetProperty("List").Deserialize<List<MarketListing>>(MarketJson) ?? [];
            all.AddRange(got);
            if (got.Count == 0 || all.Count >= total) break;
        }
        return new MarketListings(key, [.. all.DistinctBy(l => l.Id).OrderBy(l => l.Price)], total, setInfo);
    }

    // ---------- วางขาย (คิววางขาย: ต้องยืนที่ร้านลุงโกโก้ เกมและเซิร์ฟเวอร์ตรวจเอง) ----------

    /// <summary>ของในกระเป๋าที่หน้าวางขายของเกมให้เลือก (NC.PremiumOnline.held ชุดเดียวกับเกม) · ไม่รวมของที่ใส่อยู่ ล็อก ผูกตัว และของในคลัง</summary>
    const string MarketHeldJs = "(() => { const p = window.__nc && window.__nc.game && window.__nc.game.player, PO = window.NC && NC.PremiumOnline, C = window.NC && NC.CMarket; if (!p || !PO || !PO.held || !C || !NC.GEAR) return '';" + """
          const W = NC.GEAR, I = NC.ITEMS || {}, M = NC.MATERIALS || {}, tryOr = (f, d) => { try { const v = f(); return v == null ? d : v; } catch (e) { return d; } }, seen = new Set(), out = [];
          const kept = c => !!(W.kept && W.kept(c)), matLock = id => !!(NC.invLocked && NC.invLocked(id));
          // ชิ้นที่เซิร์ฟเวอร์ไม่ให้ย้าย (ผูกบัญชี/ผูกตัว/ของเริ่มเกม/ใส่อยู่/ชุดสลับ) ขายไม่ได้จริง · ชิ้นที่ผู้เล่นล็อกเอง (kept) แอปปลดล็อกให้ก่อนวาง
          const okGear = c => !c.bd && !c.lk && !(NC.isBound && NC.isBound(c.id)) && !(NC.isKitPiece && NC.isKitPiece(c.id)) && !(NC.isHeroBound && NC.isHeroBound(c.id));
          const worn = W.wornUids ? W.wornUids(p) : new Set(), sets = new Set();
          for (const s of Array.isArray(p.wsets) ? p.wsets : []) if (s) { if (s.copy) sets.add(s.copy); }
          const lockedBag = W.bag(p).filter(c => kept(c) && okGear(c) && !worn.has(c.u) && !sets.has(c.u)).map(c => ({ k: 'item', id: c.id, u: c.u, n: 1, copy: c }));
          const storeGear = (W.store ? W.store(p) : []).filter(okGear).map(c => ({ k: 'item', id: c.id, u: c.u, n: 1, copy: c, store: true }));
          const src = [];
          for (const tab of ['item', 'mat', 'pot', 'rune']) for (const t of tryOr(() => PO.held(p, tab), [])) src.push(t);
          for (const t of [...lockedBag, ...storeGear]) src.push(t);
          // วัสดุ (รวมการ์ดและแว่น/แฟชั่น): นับรวมของในกระเป๋ากับในคลัง · ชนิดที่ล็อกไว้ก็นับ แอปปลดล็อกให้ก่อนวาง
          const mats = {}, matIn = (o, store) => { for (const id in o || {}) if (o[id] > 0 && !(M[id] || {}).bound && !(M[id] || {}).noTrade) { const m = mats[id] || (mats[id] = { bag: 0, store: 0 }); m[store ? 'store' : 'bag'] += o[id] | 0; } };
          matIn(p.mats, false); matIn(p.matStore, true);
          const push = (t, extra) => { const single = t.k === 'item' || t.k === 'rune', ref = single ? t.k + ':' + t.id + ':' + t.u : t.k + ':' + t.id; if (seen.has(ref) || !(t.n > 0)) return; seen.add(ref);
            const c = t.copy || null, it = c && I[c.id], sc = c && c.sc != null ? c.sc : null, b = sc != null ? tryOr(() => NC.ItemScore.band(sc), null) : null, rar = it ? (NC.RARITY || {})[it.rarity] || {} : {};
            out.push(Object.assign({ K: t.k, Id: t.id, U: single ? +t.u || 0 : 0, Name: String(tryOr(() => C.nameOf(t.k, t.id), t.id) || t.id), Kind: [tryOr(() => C.kindWord(t.k, t.id), ''), t.rune && NC.RunePouch && NC.RunePouch.rollWords ? tryOr(() => NC.RunePouch.rollWords(t.rune.kind, t.rune.tier, t.rune.qb, t.rune.qd), '') : ''].filter(Boolean).join(' · '),
              Count: single ? 1 : t.n | 0, Score: sc != null ? Math.round(sc) : null, Band: b && b.th || null, Stars: b ? b.stars | 0 : 0, Refine: c ? c.ref | 0 : 0, Color: rar.color || null,
              InStore: !!t.store, Locked: t.k === 'item' ? !!(c && kept(c)) : t.k === 'mat' ? matLock(t.id) : false,
              Options: ((c && c.rows) || []).map(r => { const O = W.OPT[r.k] || {}, T = W.TIER[r.tier] || {};
                return { Name: String(O.th || r.k), Sub: null, Value: +tryOr(() => NC.optRowValue(r), r.v) || 0, Tier: r.tier | 0, TierName: T.th || null, Color: T.color || null,
                  Full: NC.rowText ? String(tryOr(() => NC.rowText(r), '') || '').replace(/^\s*◆\s*/, '') || null : null }; }) }, extra || {})); };
          for (const t of src) { if (t.k === 'mat') continue; push(t); }
          for (const id of Object.keys(mats).sort()) { const m = mats[id]; push({ k: 'mat', id, n: m.bag + m.store }, { StoreCount: m.store }); }
          return JSON.stringify({ Character: String(p.name || ''), Items: out }); })()
        """;

    /// <summary>ส่งคำขออ่าน (ขอราคา / รายการของฉัน) ผ่านตัวคุมตลาดของเกม แล้วรอคำตอบ · เกมปฏิเสธ = { error: ข้อความของเกม }</summary>
    const string MarketCtlJs = """
          const NC = window.NC, W = NC.OnlineWorld, M = W && W.market, p = window.__nc && window.__nc.game && window.__nc.game.player, PO = NC.PremiumOnline;
          const sleep = ms => new Promise(r => setTimeout(r, ms));
          const ask = d => new Promise(res => { let end = false; const fin = v => { if (end) return; end = true; const i = W.eventHooks.indexOf(h); if (i >= 0) W.eventHooks.splice(i, 1); res(v); };
            const h = e => { if (e && e.type === 'error' && (e.kind === d.kind || !e.kind)) fin({ error: String(e.message || e.code || 'rejected'), code: e.code || '' }); };
            W.eventHooks.push(h); const c = M.read(d, ev => fin({ ev })); if (!c) fin({ error: 'ส่งคำขอไม่ได้' }); setTimeout(() => fin({ error: 'เกมไม่ตอบ', code: 'timeout' }), 15000); });
          const ready = async who => { if (!p || !M || !PO || !PO.held || !W.eventHooks) return 'เกมไม่มีตลาดกลาง'; if (p.name !== who) return 'other';
            await M.start(); if (M.state.mode !== 'v1') return 'ตลาดกลางยังไม่พร้อม'; if (M.state.pending) { M.recover(); return 'เกมกำลังตรวจผลรายการก่อนหน้า'; } return ''; };
        """;

    /// <summary>ชั้นวางของเราว่างอีกกี่รายการ (สายฟรี 3 · Premium 20 ตามกติกาของเกม)</summary>
    const string MarketSlotsJs = "(async (who) => {" + MarketCtlJs + """
          const why = await ready(who); if (why) return JSON.stringify({ why });
          const R = (NC.Premium && NC.Premium.RULES && NC.Premium.RULES.market) || { listings: 20, listingsFree: 3 }, limit = PO.has && PO.has() ? R.listings : R.listingsFree;
          let r = await ask({ kind: 'mine', currency: 'all' });
          for (let i = 0; i < 2 && r.error && /ถี่/.test(r.error); i++) { await sleep(2500); r = await ask({ kind: 'mine', currency: 'all' }); }
          if (r.error) return JSON.stringify({ why: r.error });
          const L = r.ev.listings, rows = Array.isArray(L) ? L : (L && (L.list || L.cards)) || [];
          return JSON.stringify({ limit, open: rows.filter(l => l.state === 'open').length }); })
        """;

    /// <summary>รายการที่เราวางขายไว้ทั้งหมด (หน้า ของฉัน ของเกม) · ถามได้ทุกที่ ยกเว้นในดันเจี้ยนรายวัน</summary>
    const string MarketMineJs = "(async () => {" + MarketCtlJs + """
          let why = await ready(p && p.name);
          // เปิดตลาดครั้งแรกของหน้าเกม: เกมต่อตลาดช้ากว่าคำสั่ง start รอสักครู่แล้วถามใหม่
          for (let i = 0; i < 3 && why === 'ตลาดกลางยังไม่พร้อม'; i++) { await sleep(1500); why = await ready(p && p.name); }
          if (why) return JSON.stringify({ why });
          let r = await ask({ kind: 'mine', currency: 'all' });
          for (let i = 0; i < 2 && r.error && /ถี่/.test(r.error); i++) { await sleep(2500); r = await ask({ kind: 'mine', currency: 'all' }); }
          if (r.error) return JSON.stringify({ why: r.error });
          const C = NC.CMarket || {}, G = NC.GEAR, I = NC.ITEMS || {}, tryOr = (f, d) => { try { const v = f(); return v == null ? d : v; } catch (e) { return d; } };
          const iso = ms => new Date(ms || 0).toISOString(), L = r.ev.listings, rows = Array.isArray(L) ? L : (L && (L.list || L.cards)) || [];
          const Items = rows.map(l => { const c = l.copy || null, it = c && I[c.id], sc = l.sc != null ? l.sc : c && c.sc != null ? c.sc : null;
            const b = sc != null ? tryOr(() => NC.ItemScore.band(sc), null) : null, rar = it ? (NC.RARITY || {})[it.rarity] || {} : {}, t = l.rune;
            return { Id: String(l.id), K: String(l.k || ''), ItemId: String(l.itemId || ''), Name: String(tryOr(() => C.nameOf(l.k, l.itemId), l.itemId) || l.itemId),
              Kind: [tryOr(() => C.kindWord(l.k, l.itemId), ''), t && NC.RunePouch && NC.RunePouch.rollWords ? tryOr(() => NC.RunePouch.rollWords(t.kind, t.tier, t.qb, t.qd), '') : ''].filter(Boolean).join(' · '),
              Price: Math.round(l.price) || 0, Count: l.n | 0, CountStart: (l.n0 || l.n) | 0, Sales: l.sales | 0, State: String(l.state || ''), At: iso(l.at), Expires: iso(l.expires),
              TaxPct: +l.taxPct || 0, Deposit: Math.round(l.deposit) || 0, Score: sc != null ? Math.round(sc) : null, Band: b && b.th || null, Stars: b ? b.stars | 0 : 0, Refine: c ? c.ref | 0 : 0, Color: rar.color || null,
              Options: ((c && c.rows) || []).map(r => { const O = (G && G.OPT[r.k]) || {}, T = (G && G.TIER[r.tier]) || {};
                return { Name: String(O.th || r.k), Sub: null, Value: +tryOr(() => NC.optRowValue(r), r.v) || 0, Tier: r.tier | 0, TierName: T.th || null, Color: T.color || null,
                  Full: NC.rowText ? String(tryOr(() => NC.rowText(r), '') || '').replace(/^\s*◆\s*/, '') || null : null }; }) }; });
          return JSON.stringify({ Character: String(p.name || ''), Items }); })()
        """;

    /// <summary>อ่านรายการที่เราวางขายไว้ · why = เหตุที่อ่านไม่ได้ (เช่นอยู่ในดันเจี้ยนรายวัน) · ทั้งคู่ null = ยังไม่ได้อยู่ในเกม</summary>
    public async Task<(MyListingsSnapshot? snap, string? why)> ReadMyListingsAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>(MarketMineJs, ct, awaitPromise: true);
        if (string.IsNullOrEmpty(js)) return (null, null);
        var e = JsonDocument.Parse(js).RootElement;
        if (e.TryGetProperty("why", out var w)) return (null, w.GetString() ?? "ตลาดกลางไม่ตอบ");
        return (new MyListingsSnapshot(e.GetProperty("Character").GetString() ?? "", e.GetProperty("Items").Deserialize<List<MyListing>>(MarketJson) ?? [], DateTimeOffset.UtcNow), null);
    }

    /// <summary>
    /// วางขายหนึ่งรายการด้วยขั้นตอนเดียวกับที่หน้าวางขายของเกมกด: ขอราคา (เซิร์ฟเวอร์คิดภาษีและมัดจำ) → กดวางขาย → กดยืนยัน แล้วรอใบรับ
    /// จำนวนไม่เกินของที่มีจริงตอนวาง · คืน { ok } / { gone } / { why, wait }
    /// </summary>
    const string MarketPostJs = "(async (o) => {" + MarketCtlJs + """
          const why0 = await ready(o.who); if (why0) return JSON.stringify(why0 === 'other' ? { why: 'เป็นของตัวละครอื่น', wait: true } : { why: why0, wait: true });
          const single = o.k === 'item' || o.k === 'rune', pk = (PO.held(p, o.k) || []).find(t => t.k === o.k && t.id === o.id && (!single || String(t.u) === o.u));
          if (!pk) return JSON.stringify({ gone: true });
          const n = single ? 1 : Math.min(o.n, pk.n | 0); if (n < 1) return JSON.stringify({ gone: true });
          const thing = PO.thingOf({ ...pk, n }); if (!thing) return JSON.stringify({ why: 'ของชิ้นนี้วางขายไม่ได้' });
          let qr = await ask({ kind: 'quote', thing, currency: 'coin', price: o.price });
          for (let i = 0; i < 2 && qr.error && /ถี่/.test(qr.error); i++) { await sleep(2500); qr = await ask({ kind: 'quote', thing, currency: 'coin', price: o.price }); }
          if (qr.error) return JSON.stringify({ why: qr.error, wait: qr.code === 'timeout' || /ลุงโกโก้|ถี่/.test(qr.error) });
          const q = M.state.quote; if (!q || q !== qr.ev.quote) return JSON.stringify({ why: 'เงื่อนไขของตลาดเปลี่ยน', wait: true });
          if (!(q.allowed || []).includes('coin')) return JSON.stringify({ why: 'ของชิ้นนี้ขายเป็นเหรียญไม่ได้' });
          const coins = NC.Bound && NC.Bound.free ? NC.Bound.free(p, 'gold') : p.coins | 0;
          if ((q.depositUnit || 'coin') === 'coin' && coins < q.depositCoins) return JSON.stringify({ why: 'เหรียญปกติไม่พอจ่ายมัดจำ ' + q.depositCoins.toLocaleString(), wait: true });
          const d = { kind: 'list', price: o.price, currency: 'coin', thing };
          if (!M.arm(d, q)) return JSON.stringify({ why: M.state.error || 'กดวางขายไม่ได้', wait: true });
          let said = ''; const h = e => { if (e && (e.type === 'error' || e.type === 'cmarket') && e.message) said = String(e.message); }; W.eventHooks.push(h);
          try {
            const cmd = await M.confirm(d, q); if (!cmd) return JSON.stringify({ why: M.state.error || 'ยืนยันวางขายไม่ได้', wait: true });
            for (let i = 0; i < 80 && M.state.pending; i++) await sleep(250);
            if (M.state.pending) return JSON.stringify({ why: 'ยังไม่ได้ผลจากเซิร์ฟเวอร์ (เกมตรวจต่อเอง)', wait: true });
            const r = M.state.receipt;
            if (r && r.state === 'committed') return JSON.stringify({ ok: true, n, gross: q.gross, net: q.net, deposit: q.depositCoins, tax: q.taxPct });
            return JSON.stringify({ why: said || (r && (r.message || r.code)) || M.state.error || 'วางขายไม่สำเร็จ' });
          } finally { const i = W.eventHooks.indexOf(h); if (i >= 0) W.eventHooks.splice(i, 1); } })
        """;

    /// <summary>ของที่วางขายได้ในกระเป๋าตอนนี้ (อ่านได้ทุกที่) · null = ยังไม่ได้อยู่ในเกม</summary>
    public async Task<MarketHeldSnapshot?> ReadMarketHeldAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>(MarketHeldJs, ct);
        if (string.IsNullOrEmpty(js)) return null;
        var e = JsonDocument.Parse(js).RootElement;
        return new MarketHeldSnapshot(e.GetProperty("Character").GetString() ?? "", e.GetProperty("Items").Deserialize<List<MarketHeld>>(MarketJson) ?? [], DateTimeOffset.UtcNow);
    }

    /// <summary>ไปยืนที่ร้านลุงโกโก้แล้ววางขายของในคิว</summary>
    async Task<CommandResult> MarketPostTrip(MarketPostCmd c, CancellationToken ct)
    {
        if (await ReachCamp(c.Camp, ct) is { } fail) return fail;
        if (!await WalkTo("shop", 85, ct)) return CommandResult.Fail("เดินไปหาลุงโกโก้ไม่ถึง");
        var r = await PostMarket(c.Orders, ct);
        return CommandResult.Success(r.Text) with { MarketPost = r };
    }

    /// <summary>
    /// วางขายของในคิวทีละรายการ (ยืนอยู่ที่ร้านลุงโกโก้แล้ว) · ดูช่องว่างก่อน แล้วเบิกจากคลังเท่าที่วางได้
    /// ชั้นวางของเราเต็ม = ที่เหลือรอรอบหน้า อยู่ในคลังต่อ · ไม่ซื้อ ไม่ถอน ไม่แตะรายการที่วางอยู่แล้ว
    /// </summary>
    async Task<MarketPostResult> PostMarket(IReadOnlyList<MarketOrder> orders, CancellationToken ct)
    {
        var listed = new Dictionary<string, string>();
        var gone = new List<string>();
        var failed = new Dictionary<string, string>();
        var waiting = new Dictionary<string, string>();
        long depositTotal = 0;
        if (orders.Count == 0) return new(listed, gone, failed, waiting);
        var who = orders[0].Character;
        await CloseWindows(ct);

        var slots = await EvalAsync<string>($"{MarketSlotsJs}({JsonSerializer.Serialize(who)})", ct, awaitPromise: true);
        var s = string.IsNullOrEmpty(slots) ? default(JsonElement?) : JsonDocument.Parse(slots).RootElement;
        if (s is not { } free0 || free0.TryGetProperty("why", out _))
        {
            var why = s is { } e0 && e0.TryGetProperty("why", out var w) ? w.GetString() : null;
            foreach (var o in orders) waiting[o.Ref] = why ?? "ตลาดกลางไม่ตอบ";
            return new(listed, gone, failed, waiting, depositTotal);
        }
        int free = Math.Max(0, free0.GetProperty("limit").GetInt32() - free0.GetProperty("open").GetInt32());
        // เบิกจากคลังเท่าที่มีช่องว่างให้วางเท่านั้น ที่เหลืออยู่ในคลังต่อ (ไม่เอามากองในตัว)
        for (int next = 0; next < orders.Count;)
        {
            var batch = orders.Skip(next).Take(free).ToList();
            next += batch.Count;
            if (batch.Count > 0) await PullForMarket(batch, ct);
            var inStore = batch.Count > 0 ? await OnlyInStore(batch, ct) : [];
            foreach (var o in batch)
            {
                if (inStore.Contains(o.Ref)) { waiting[o.Ref] = "เบิกจากคลังไม่ได้ (กระเป๋าอาจเต็ม)"; continue; }
                if (await PostOnScreen(o, ct) is not { } js)
                {
                    // กดในหน้าตลาดไม่ได้ และยังไม่ได้ยืนยันอะไรไป: วางด้วยคำสั่งของเกม ซึ่งบอกเหตุผลที่วางไม่ได้ด้วย
                    await CloseWindows(ct);
                    await SellPause(ct);
                    js = await PostDirect(o, ct);
                }
                if (string.IsNullOrEmpty(js)) { waiting[o.Ref] = "เกมไม่ตอบ"; continue; }
                var e = JsonDocument.Parse(js).RootElement;
                if (e.TryGetProperty("ok", out _))
                {
                    long n = e.GetProperty("n").GetInt64(), dep = e.GetProperty("deposit").GetInt64();
                    depositTotal += Math.Max(0, dep);
                    listed[o.Ref] = $"{n:N0} ชิ้น ชิ้นละ {o.Price:N0}" + (n < o.Count ? $" (มีจริง {n:N0} จาก {o.Count:N0})" : "") + $" · มัดจำ {dep:N0}";
                    free--;
                }
                else if (e.TryGetProperty("gone", out _)) gone.Add(o.Ref);
                else
                {
                    var why = e.TryGetProperty("why", out var w) ? w.GetString() ?? "วางขายไม่สำเร็จ" : "วางขายไม่สำเร็จ";
                    if (e.TryGetProperty("wait", out var wt) && wt.GetBoolean()) waiting[o.Ref] = why; else failed[o.Ref] = why;
                }
            }
            // ช่องเต็ม หรือมีชิ้นที่ยังวางไม่ได้ตอนนี้: ไม่เบิกเพิ่ม ที่เหลือรอรอบหน้า
            if (free > 0 && !batch.Any(o => waiting.ContainsKey(o.Ref))) continue;
            foreach (var o in orders.Skip(next)) waiting[o.Ref] = free <= 0 ? "ชั้นวางของเราเต็มแล้ว" : "รอวางรอบหน้า";
            break;
        }
        await CloseWindows(ct);
        return new(listed, gone, failed, waiting, depositTotal);
    }

    /// <summary>เตรียมของที่จะวางให้อยู่ในกระเป๋า: ปลดล็อก แล้วเบิกจากคลัง (วางขายได้เฉพาะของในกระเป๋า)</summary>
    async Task PullForMarket(IReadOnlyList<MarketOrder> orders, CancellationToken ct)
    {
        // อุปกรณ์ที่ถูกฝากคลังไประหว่างรอ: เบิกกลับมาก่อน (วางขายได้เฉพาะของในกระเป๋า)
        var stored = await EvalAsync<List<long>>($"((us) => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return p && NC.GEAR ? NC.GEAR.store(p).filter(c => us.includes(c.u)).map(c => c.u) : []; }})({JsonSerializer.Serialize(orders.Where(o => o.K == "item").Select(o => o.U))})", ct) ?? [];
        // ชิ้นที่ล็อกไว้ในเกม (ผู้ใช้เลือกขายเอง): ปลดล็อกก่อน ทั้งอุปกรณ์และวัสดุ ด้วยคำสั่งปลดล็อกของเกม
        var unlocked = await EvalAsync<int>($$"""
            ((us, ms) => { const g = window.__nc && window.__nc.game, p = g && g.player, W = NC.GEAR, K = NC.GearKeep; if (!p || !W || !K || !K.many) return 0;
              const all = [...W.bag(p), ...(W.store ? W.store(p) : [])], u2 = all.filter(c => us.includes(c.u) && W.kept(c)).map(c => c.u);
              const m2 = ms.filter(id => NC.invLocked && NC.invLocked(id)); if (!u2.length && !m2.length) return 0;
              return K.many(g, u2, m2, false) === false ? 0 : u2.length + m2.length; })({{JsonSerializer.Serialize(orders.Where(o => o.K == "item").Select(o => o.U))}}, {{JsonSerializer.Serialize(orders.Where(o => o.K == "mat").Select(o => o.Id))}})
            """, ct);
        if (unlocked > 0) await Wait(1500, ct);
        if (stored.Count > 0) { await CloseWindows(ct); await WithdrawOnScreen(stored, ct); await Wait(800, ct); await CloseWindows(ct); }
        // วัสดุ: ในกระเป๋ามีไม่ครบที่ตั้งไว้ เบิกส่วนที่ขาดจากคลัง (เท่าที่มี)
        foreach (var o in orders.Where(o => o.K == "mat"))
        {
            var key = JsonSerializer.Serialize(o.Id);
            var need = await EvalAsync<long>($"(() => {{ const p = window.__nc.game.player; return Math.min(Math.max(0, {o.Count} - ((p.mats || {{}})[{key}] || 0)), (p.matStore || {{}})[{key}] || 0); }})()", ct);
            if (need > 0 && await EvalAsync<bool>($"!!(NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('take', {key}, {need}))", ct)) await Wait(1500, ct);
        }
    }

    /// <summary>รายการที่เบิกไม่สำเร็จ ของยังอยู่ในคลังทั้งหมด (ห้ามนับว่าไม่มีของแล้ว)</summary>
    async Task<HashSet<string>> OnlyInStore(IReadOnlyList<MarketOrder> orders, CancellationToken ct) =>
        [.. await EvalAsync<List<string>>("((list) => { const p = window.__nc && window.__nc.game && window.__nc.game.player, W = NC.GEAR; if (!p || !W || !W.store) return [];"
            + " return list.filter(([ref, k, id, u]) => k === 'item' ? !W.bag(p).some(c => String(c.u) === u) && W.store(p).some(c => String(c.u) === u) : k === 'mat' ? !((p.mats || {})[id] > 0) && (p.matStore || {})[id] > 0 : false).map(x => x[0]); })"
            + $"({JsonSerializer.Serialize(orders.Select(o => new[] { o.Ref, o.K, o.Id, o.U.ToString() }))})", ct) ?? []];

    Task<string?> PostDirect(MarketOrder o, CancellationToken ct) =>
        EvalAsync<string>($"{MarketPostJs}({JsonSerializer.Serialize(new { who = o.Character, k = o.K, id = o.Id, u = o.U.ToString(), n = o.Count, price = o.Price })})", ct, awaitPromise: true);
}
