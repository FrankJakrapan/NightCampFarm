using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// กระเป๋าและคลัง: อ่านของทุกชิ้น ราคาตลาดกลาง และขายชิ้นที่ผู้ใช้เลือกให้ลุงโกโก้
public sealed partial class CdpGame
{
    /// <summary>
    /// ชิ้นนี้ห้ามขายเพราะอะไร ('' = ขายได้) · ใช้ทั้งตอนอ่านมาโชว์และตรวจซ้ำก่อนขายจริง
    /// ของที่ใส่อยู่ก็นับรวมอยู่ในกระเป๋าของเกม (p.bag) · ชุดอาวุธที่สองไม่ได้ใส่อยู่แต่ใช้สลับ จึงต้องกันไว้ด้วย
    /// </summary>
    const string GuardJs = """
        const guard = (() => { const p = window.__nc.game.player, W = NC.GEAR, worn = W.wornUids ? W.wornUids(p) : new Set();
          const wornIds = new Set(W.bag(p).filter(c => worn.has(c.u)).map(c => c.id)), su = new Set(), si = new Set();
          for (const s of Array.isArray(p.wsets) ? p.wsets : []) { if (!s) continue;
            if (s.copy) su.add(s.copy); else if (s.weapon) si.add(s.weapon);
            if (s.shield) si.add(s.shield); for (const k in s.gear || {}) if (s.gear[k]) si.add(s.gear[k]); }
          return c => worn.has(c.u) ? 'worn' : su.has(c.u) || (si.has(c.id) && !wornIds.has(c.id)) ? 'set' : W.noSale(c) ? 'nosale' : W.kept(c) ? 'kept' : ''; })();
        """;

    const string ReadBagJs = "(() => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!p || !window.NC || !NC.GEAR || !NC.GEAR.store || !Array.isArray(p.bag)) return '';" + GuardJs + """
          const W = NC.GEAR, I = NC.ITEMS, R = NC.ItemRoll || {}, tryOr = (f, d) => { try { const v = f(); return v == null ? d : v; } catch (e) { return d; } };
          const mine = new Set(NC.jobWeaponTypes(p.job)), ranks = Object.keys(NC.RARITY || {}), th = (o, k) => o && o[k] && (typeof o[k] === 'string' ? o[k] : o[k].th || o[k].name);
          const sub = r => !r.sub ? null : r.k === 'stat' ? th(NC.STAT_INFO, r.sub) || r.sub : /race/i.test(r.k) ? th(NC.RACES, r.sub) || r.sub
            : /^(el|resEl|elDmg)$/.test(r.k) ? th(NC.ELEMENT_INFO, r.sub) || r.sub : th((NC.HS || {}).ST, r.sub) || th(NC.STATUS, r.sub) || th(NC.ELEMENT_INFO, r.sub) || th(NC.STAT_INFO, r.sub) || r.sub;
          const one = (c, store) => { const it = I[c.id]; if (!it) return null;
            const wp = it.slot === 'weapon', rar = (NC.RARITY || {})[it.rarity] || {}, b = c.sc == null ? null : tryOr(() => NC.ItemScore.band(c.sc), null), why = guard(c);
            return { U: c.u, Id: c.id, Name: String(it.name || c.id), InStore: store, Slot: it.slot || '', SlotName: String((NC.SLOT_NAME || {})[it.slot] || it.slot || ''),
              WType: wp ? it.wtype : null, WTypeName: wp ? String(th(NC.WTYPES, it.wtype) || it.wtype) : null,
              Element: wp ? it.element || 'neutral' : null, ElementName: wp ? String(th(NC.ELEMENT_INFO, it.element || 'neutral')) : null,
              RarityName: rar.name || null, RarityRank: ranks.indexOf(it.rarity), RarityColor: rar.color || null, Level: it.lvReq | 0, Refine: c.ref | 0,
              Score: c.sc == null ? null : Math.round(c.sc), Band: b && b.th || null, Stars: b && b.stars | 0, Luck: tryOr(() => R.luck(it, c).word, null),
              Stats: tryOr(() => R.lines(it, c), []).map(l => ({ Label: String(l.label), Value: String(l.value).replace(/^\+/, ''), Range: l.range ? String(l.range) : null })),
              Options: (c.rows || []).map(r => { const O = W.OPT[r.k] || {}, T = W.TIER[r.tier] || {};
                return { Name: String(O.th || r.k), Sub: sub(r), Value: +tryOr(() => NC.optRowValue(r), r.v) || 0, Tier: r.tier | 0, TierName: T.th || null, Color: T.color || null }; }),
              Price: Math.round(tryOr(() => W.sellPrice(c), 0)), Usable: !wp || mine.has(it.wtype),
              Worn: why === 'worn', InSet: why === 'set', NoSale: why === 'nosale', Kept: why === 'kept' }; };
          const M = NC.MATERIALS || {}, mats = (o, store) => Object.entries(o || {}).filter(x => x[1] > 0).map(([id, n]) => ({ Id: id, Name: String((M[id] || {}).name || id),
            Kind: (M[id] || {}).kindTh || null, Count: n, InStore: store, Price: (M[id] || {}).noNpc ? 0 : Math.round((M[id] || {}).price || 0) }));
          const bag = W.bag(p), store = W.store(p);
          return JSON.stringify({ Character: String(p.name || ''), BagUsed: bag.length, BagCap: tryOr(() => W.bagCap(p), 0), StoreUsed: store.length, StoreCap: tryOr(() => W.storeCap(p), 0),
            MarketTax: +tryOr(() => NC.FreeTrade.taxPct(), 0) || 0, Items: [...bag.map(c => one(c, false)), ...store.map(c => one(c, true))].filter(Boolean),
            Materials: [...mats(p.mats, false), ...mats(p.matStore, true)] }); })()
        """;

    /// <summary>ของทุกชิ้นในกระเป๋าและคลัง (อ่านอย่างเดียว ไม่เปิดหน้าต่างในเกม) · null = ยังไม่ได้เข้าเกม</summary>
    public async Task<BagSnapshot?> ReadBagAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>(ReadBagJs, ct);
        return string.IsNullOrEmpty(js) ? null : JsonSerializer.Deserialize<BagSnapshot>(js)! with { ReadUtc = DateTimeOffset.UtcNow };
    }

    /// <summary>
    /// ราคาที่ผู้เล่นซื้อขายกันจริงในตลาดกลาง (อ่านอย่างเดียว) ถามแบบเดียวกับที่หน้าตลาดของเกมถาม ครั้งละไม่เกิน 80 อย่าง
    /// ไม่มีคนซื้อขายช่วงนี้ = ไม่มีในผลลัพธ์ · null = เกมไม่มีระบบนี้
    /// </summary>
    public async Task<Dictionary<string, MarketPrice>?> ReadMarketAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        if (!await EvalAsync<bool>("!!(window.NC && NC.MarketBoard && NC.MarketBoard.ask && NC.MarketBoard.prices)", ct)) return null;
        var found = new Dictionary<string, MarketPrice>();
        foreach (var part in keys.Distinct().Chunk(80))
        {
            var list = JsonSerializer.Serialize(part);
            async Task Idle() { for (int i = 0; i < 32 && await EvalAsync<bool>("!!NC.MarketBoard.busy.prices", ct); i++) await Task.Delay(250, ct); }
            await Idle(); // หน้าตลาดของเกมกำลังถามอยู่ = เกมไม่รับคำถามซ้อน
            await EvalAsync<bool>($"(NC.MarketBoard.ask({list}), true)", ct);
            await Idle();
            var js = await EvalAsync<string>($"JSON.stringify({list}.map(k => NC.MarketBoard.price(k)).filter(v => v && v.median > 0).map(v => ({{ k: v.key, m: {{ Median: Math.round(v.median), Low: Math.round(v.low || 0), High: Math.round(v.high || 0), Last: Math.round(v.last || 0), Sales: v.sales | 0 }} }})))", ct);
            if (string.IsNullOrEmpty(js)) continue;
            foreach (var e in JsonDocument.Parse(js).RootElement.EnumerateArray())
                found[e.GetProperty("k").GetString()!] = e.GetProperty("m").Deserialize<MarketPrice>()!;
        }
        return found;
    }

    // ---------- ขายของในลิสต์ ----------

    /// <summary>ไปขายเฉพาะของในลิสต์ ไม่ซื้อยา ไม่ขายอย่างอื่น</summary>
    async Task<CommandResult> SellPicksTrip(SellPicksCmd c, CancellationToken ct)
    {
        if (await ReachCamp(c.Camp, ct) is { } fail) return fail;
        if (!await WalkTo("shop", 85, ct)) return CommandResult.Fail("เดินไปหาลุงโกโก้ไม่ถึง");
        var (sale, err) = await SellPicks(c.Picks, ct);
        return (err == null ? CommandResult.Success(SaleText(sale!)) : CommandResult.Fail(err)) with { PickSale = sale };
    }

    static string SaleText(PickSale s) => $"ขายของในลิสต์ {s.Sold.Count} ชิ้น ได้ {s.Gold:N0}"
        + (s.Gone.Count > 0 ? $" · ไม่อยู่แล้ว {s.Gone.Count} ชิ้น" : "")
        + (s.Failed.Count > 0 ? $" · ขายไม่ได้ {s.Failed.Count} ชิ้น ({string.Join(", ", s.Failed.Values.Distinct())})" : "");

    /// <summary>ชิ้นในลิสต์ตอนนี้อยู่ไหน: bag / store / gone / เหตุผลที่ห้ามขาย · ต้องเป็นตัวละครและชนิดเดิมเท่านั้น</summary>
    async Task<Dictionary<long, string>?> PickState(IEnumerable<SellPick> picks, CancellationToken ct)
    {
        var js = await EvalAsync<string>("((list) => { const p = window.__nc && window.__nc.game && window.__nc.game.player; if (!p || !window.NC || !NC.GEAR) return '';" + GuardJs + """
              const words = { worn: 'ใส่อยู่', set: 'อยู่ในชุดที่ตั้งไว้', nosale: 'เกมไม่ให้ขาย', kept: 'ล็อกอยู่ในเกม' };
              return JSON.stringify(list.map(([u, id, who]) => { if (who !== p.name) return 'เป็นของตัวละครอื่น';
                const b = NC.GEAR.bag(p).find(c => c.u === u), c = b || NC.GEAR.store(p).find(c => c.u === u);
                return !c || c.id !== id ? 'gone' : words[guard(c)] || (b ? 'bag' : 'store'); })); })
            """ + $"({JsonSerializer.Serialize(picks.Select(p => new object[] { p.U, p.Id, p.Character }))})", ct);
        return string.IsNullOrEmpty(js) ? null : picks.Zip(JsonSerializer.Deserialize<List<string>>(js)!).ToDictionary(x => x.First.U, x => x.Second);
    }

    /// <summary>เบิกจากคลังใส่กระเป๋า (ยืนใกล้ลุงโกโก้ ปิดหน้าต่างร้านแล้ว) เท่าที่กระเป๋ามีที่ว่าง · คืนชิ้นที่เข้ากระเป๋าแล้ว</summary>
    async Task<List<long>> Withdraw(IReadOnlyList<long> us, CancellationToken ct)
    {
        var sent = JsonSerializer.Deserialize<List<long>>(await EvalAsync<string>("((us) => { const g = window.__nc.game, p = g.player, W = NC.GEAR; if (!(NC.Shop.canStock || NC.Shop.canTrade)(g)) return '[]';"
            + "us = us.slice(0, Math.max(0, W.bagCap(p) - W.used(p))); for (const u of us) NC.invAct(g, 'gb:take:' + u); return JSON.stringify(us); })(" + JsonSerializer.Serialize(us) + ")", ct) ?? "[]")!;
        var got = new List<long>();
        for (int i = 0; i < 16 && got.Count < sent.Count; i++)
        {
            await Task.Delay(500, ct);
            got = await EvalAsync<List<long>>($"((us) => NC.GEAR.bag(window.__nc.game.player).filter(c => us.includes(c.u)).map(c => c.u))({JsonSerializer.Serialize(sent)})", ct) ?? got;
        }
        return got;
    }

    Task<List<long>?> BagUids(CancellationToken ct) => EvalAsync<List<long>>("NC.GEAR.bag(window.__nc.game.player).map(c => c.u)", ct);

    /// <summary>
    /// ขายชิ้นที่ผู้ใช้เลือก (ยืนใกล้ลุงโกโก้อยู่แล้ว): ตรวจซ้ำในเกมว่าขายได้จริง เบิกชิ้นที่อยู่ในคลัง แล้วกดขายทีละชิ้น
    /// หลังกดทุกครั้งดูว่าชิ้นที่หายไปคือชิ้นที่สั่ง ถ้าชิ้นอื่นหาย หยุดขายทันที · เบิกมาแล้วขายไม่ออก ฝากคืนคลัง
    /// </summary>
    async Task<(PickSale? sale, string? error)> SellPicks(IReadOnlyList<SellPick> picks, CancellationToken ct)
    {
        var sold = new List<long>();
        var failed = new Dictionary<long, string>();
        var taken = new List<long>();
        long gold0 = await SettledGold(ct);
        await CloseWindows(ct);
        if (await PickState(picks, ct) is not { } state) return (null, "อ่านกระเป๋าไม่ได้");
        var gone = state.Where(s => s.Value == "gone").Select(s => s.Key).ToList();
        foreach (var s in state.Where(s => s.Value is not ("gone" or "bag" or "store"))) failed[s.Key] = s.Value;
        var inBag = state.Where(s => s.Value == "bag").Select(s => s.Key).ToList();
        var inStore = state.Where(s => s.Value == "store").Select(s => s.Key).ToList();
        string? stop = null;
        while (stop == null && (inBag.Count > 0 || inStore.Count > 0))
        {
            if (inBag.Count == 0)
            {
                // ขายของในกระเป๋าก่อน กระเป๋าจะได้มีที่ให้เบิก
                var got = await Withdraw(inStore, ct);
                if (got.Count == 0) { foreach (var u in inStore) failed[u] = "เบิกจากคลังไม่ได้"; break; }
                taken.AddRange(got);
                inStore.RemoveAll(got.Contains);
                inBag = got;
                await Task.Delay(1500, ct);
            }
            if (!await OpenShop(ct)) { stop = "เปิดร้านลุงโกโก้ไม่ได้ (กด B)"; break; }
            await ClickSelector("#sq .win[data-sq=shop] [data-tab=sell]", ct);
            await Task.Delay(600, ct);
            if (await ClickSelector("#sq .win[data-sq=shop] [data-filt=all]", ct)) await Task.Delay(300, ct);
            foreach (var u in inBag)
            {
                if (await BagUids(ct) is not { } before) { stop = "อ่านกระเป๋าไม่ได้"; break; }
                if (!await ClickScroll($"#sq .win[data-sq=shop] [data-sellg=\"{u}\"]", ct)) { failed[u] = "ไม่มีในรายการขายของร้าน"; continue; }
                var after = before;
                for (int i = 0; i < 8 && after.Contains(u); i++) { await Task.Delay(300, ct); after = await BagUids(ct) ?? after; }
                if (before.Except(after).Any(x => x != u)) { stop = "ชิ้นอื่นหายจากกระเป๋าระหว่างขาย หยุดขายไว้ก่อน"; if (after.Contains(u)) break; }
                if (after.Contains(u)) failed[u] = "กดขายแล้วไม่ออก"; else sold.Add(u);
                if (stop != null) break;
            }
            inBag = [];
            await CloseWindows(ct);
        }
        // ยอดเงินเข้าช้ากว่าตอนกด · หยุดกลางคัน: ชิ้นที่ยังไม่ได้ขายค้างในลิสต์พร้อมเหตุผล
        long gold = Math.Max(0, await SettledGold(ct) - gold0);
        if (stop != null) foreach (var p in picks) if (!sold.Contains(p.U) && !gone.Contains(p.U)) failed.TryAdd(p.U, stop);
        await CloseWindows(ct);
        var back = taken.Except(sold).ToList();
        if (back.Count > 0) { await Task.Delay(1500, ct); await DepositGear(ct, back); }
        return (new PickSale(sold, gone, failed, gold), null);
    }
}
