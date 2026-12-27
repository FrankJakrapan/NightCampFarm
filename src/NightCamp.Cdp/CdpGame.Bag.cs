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

    /// <summary>ตัวเดียวกับ GuardJs แต่เป็นนิพจน์ (ไม่มี const guard =) ไว้แทนค่าในสคริปต์อื่น</summary>
    static readonly string GuardFnJs = GuardJs.Trim().Replace("const guard = ", "").TrimEnd(';');

    /// <summary>อ่านข้อมูลเซ็ตของไอเทมทุกประเภท (ชุดเกราะ 2/3 ชิ้น, เซ็ตบอส, ประดับห้วงกระจกราตรี, ผ้าคลุม Elite, เซ็ตแฟชั่น)</summary>
    const string SetLinesHelperJs = """
        const setLinesOf = (id, c, p) => {
          const out = [], I = NC.ITEMS || {}, M = NC.MATERIALS || {}, it = I[id] || M[id];
          if (!id || !it) return out;
          const e = (p && p.equip) || {};
          const isWorn = iid => !!(iid && I[iid] && (I[iid].slot === 'acc' ? e.acc1 === iid || e.acc2 === iid : e[I[iid].slot] === iid));
          const passiveOf = setId => { const pv = NC.SET_PASSIVES && NC.SET_PASSIVES[setId]; return Array.isArray(pv) && pv[0] ? String(pv[0]) : ''; };
          try {
            const ci = it.of && NC.OUTFITS && NC.OUTFITS.cardInfo ? NC.OUTFITS.cardInfo(p, it) : null;
            if (ci && ci.S) {
              out.push('เซ็ต: ' + ci.S.name + (ci.line ? ' (' + ci.line + ')' : ''));
              if (Array.isArray(ci.pieces) && ci.pieces.length)
                out.push('ชิ้นในเซ็ต: ' + ci.pieces.map(x => x.name + (x.on ? ' ✓' : '')).join(' · '));
              const pas = passiveOf(ci.S.id);
              for (const t of ci.tiers || []) {
                const extra = t.n >= 3 && pas ? ' · พาสซีฟ: ' + pas : '';
                out.push('ครบ ' + t.n + ' ชิ้น' + (t.what ? ' (' + t.what + ')' : '') + ': ' + t.text + extra + (t.on ? ' [กำลังทำงาน]' : ''));
              }
            }
          } catch (ex) {}
          try {
            for (const bKey in NC.BOSS_SETS || {}) {
              const B = NC.BOSS_SETS[bKey];
              if (!B) continue;
              const weps = B.weapons instanceof Set ? [...B.weapons] : Array.isArray(B.weapons) ? B.weapons : Object.keys(B.weapons || {});
              if (it.bossSet !== bKey && B.hat !== id && B.acc !== id && !weps.includes(id)) continue;
              const pcs = [B.hat, B.acc].filter(Boolean);
              const names = pcs.map(pid => ((I[pid] && I[pid].name) || pid) + (isWorn(pid) ? ' ✓' : ''));
              const wepOn = weps.some(isWorn);
              if (weps.length === 1) names.push(((I[weps[0]] && I[weps[0]].name) || weps[0]) + (wepOn ? ' ✓' : ''));
              else if (weps.length > 1) names.push((weps.includes(id) ? it.name : 'อาวุธบอสในเซ็ต 1 ชิ้น (จาก ' + weps.length + ' อาชีพ)') + (wepOn ? ' ✓' : ''));
              const need = pcs.length + (weps.length ? 1 : 0);
              const allOn = pcs.every(isWorn) && (!weps.length || wepOn);
              out.push('เซ็ตบอส: ' + B.name);
              if (names.length) out.push('ชิ้นในเซ็ต: ' + names.join(' · '));
              if (B.text) out.push('ครบ ' + need + ' ชิ้น: ' + B.text + (allOn ? ' [กำลังทำงาน]' : ''));
            }
          } catch (ex) {}
          try {
            const N = NC.NGJ, np = N && N.rules && N.rules.pieces && N.rules.pieces[id];
            if (np) {
              const st = c && c.ng && N.setText ? N.setText(c, p) : '';
              if (st) out.push('เซ็ตห้วงกระจก: ' + st);
              else if (N.rules.sets && N.rules.sets[np.set]) {
                const S = N.rules.sets[np.set];
                const pairIds = Object.entries(N.rules.pieces).filter(([, v]) => v && v.set === np.set).map(([pid]) => (I[pid] && I[pid].name) || pid);
                const thk = { atk: 'ATK', matk: 'MATK', hpPct: 'HP', pen: 'เจาะเกราะ', mpen: 'เจาะเวท', cast: 'ร่ายไว', crit: 'คริ', critDmg: 'แรงคริ', rmelee: 'ต้านประชิด', rrange: 'ต้านไกล' };
                const pairTxt = Object.entries(S.pair || {}).map(([k, v]) => (thk[k] || k) + ' +' + v + (k === 'atk' || k === 'matk' || k === 'hpPct' || k === 'crit' || k === 'critDmg' || k === 'cast' || k === 'rmelee' || k === 'rrange' ? '%' : '')).join(' · ');
                out.push('เซ็ตห้วงกระจก: ' + S.name + (pairIds.length ? ' (' + pairIds.join(' + ') + ')' : ''));
                out.push('ครบ 2 ชิ้น: ' + pairTxt + (S.effect ? ' · ★5 ' + S.effect + (S.detail ? ' — ' + S.detail : '') : ''));
              }
            }
          } catch (ex) {}
          try {
            if (NC.ELITE_CAPES && NC.ELITE_CAPES[id] && it.desc)
              out.push('ความสามารถพิเศษผ้าคลุม: ' + it.desc);
          } catch (ex) {}
          try {
            const fid = /^fc_/.test(id) ? id.slice(3) : id;
            const SB = NC.SetBonus;
            if (SB) {
              const s = SB.setOfPiece ? SB.setOfPiece(fid) : null;
              if (s) {
                const hn = (I[s.hat] && I[s.hat].name) || s.hat, rn = (I[s.robe] && I[s.robe].name) || s.robe;
                out.push('เซ็ตแฟชั่น: ' + s.name + ' (' + hn + ' + ' + rn + ') · ใส่คู่พร้อมการ์ดเซ็ตในตู้เสื้อผ้า');
              }
              const fx = SB.FIXED && Array.isArray(SB.FIXED.sets) ? SB.FIXED.sets.find(x => x && (x.robe === fid || x.hat === fid)) : null;
              if (fx) {
                const hn = (I[fx.hat] && I[fx.hat].name) || fx.hat, rn = (I[fx.robe] && I[fx.robe].name) || fx.robe;
                const bonus = SB.fixedText ? SB.fixedText() : '';
                out.push('เซ็ตแฟชั่นคู่: ' + hn + ' + ' + rn + (bonus ? ' → ' + bonus : ''));
              }
            }
          } catch (ex) {}
          return out;
        };
        """;

    const string ReadBagJs = "(() => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!p || !window.NC || !NC.GEAR || !NC.GEAR.store || !Array.isArray(p.bag)) return '';" + GuardJs + SetLinesHelperJs + """
          const W = NC.GEAR, I = NC.ITEMS, R = NC.ItemRoll || {}, tryOr = (f, d) => { try { const v = f(); return v == null ? d : v; } catch (e) { return d; } };
          const mine = new Set(NC.jobWeaponTypes(p.job)), ranks = Object.keys(NC.RARITY || {}), th = (o, k) => o && o[k] && (typeof o[k] === 'string' ? o[k] : o[k].th || o[k].name);
          const sub = r => !r.sub ? null : r.k === 'stat' ? th(NC.STAT_INFO, r.sub) || r.sub : /race/i.test(r.k) ? th(NC.RACES, r.sub) || r.sub
            : /^(el|resEl|elDmg)$/.test(r.k) ? th(NC.ELEMENT_INFO, r.sub) || r.sub : th((NC.HS || {}).ST, r.sub) || th(NC.STATUS, r.sub) || th(NC.ELEMENT_INFO, r.sub) || th(NC.STAT_INFO, r.sub) || r.sub;
          // เทียบกับชิ้นที่ใส่อยู่ด้วยตัวเทียบของเกม (NC.WCmp ชุดเดียวกับลูกศรขึ้น/ลงในกระเป๋า) · ชุดยาวแทนเสื้อกับกางเกง เทียบทีละช่องไม่ได้
          const n1 = v => Math.round(v * 10) / 10, eq = p.equip || {};
          const cmp = (c, it) => tryOr(() => { if (!NC.WCmp || !NC.WCmp.compare || it.rarity === 'fashion' || it.slot === 'hair') return null;
            if (it.slot === 'robe' ? !eq.robe : eq.robe && /^(top|pants|shoes)$/.test(it.slot)) return null;
            const why = String(tryOr(() => NC.Inv.whyNot(p, c.id), '') || '');
            if (it.slot === 'weapon' && !mine.has(it.wtype)) return null;
            const r = NC.WCmp.compare(p, c); if (!r || r.worn || !Number.isFinite(r.power)) return null;
            return { Key: r.key, Power: n1(r.power), Off: n1(r.off), Def: n1(r.def), Why: why || null,
              DropsShield: it.slot === 'weapon' && !!eq.shield && ((NC.WTYPES || {})[it.wtype] || {}).h === 2 }; }, null);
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
              OptMax: it.inst && !it.ngSet ? (W.MAX_ROWS | 0) : 0,
              Price: Math.round(tryOr(() => W.sellPrice(c), 0)), Usable: !wp || mine.has(it.wtype),
              Durability: tryOr(() => { const d = NC.DurUI.pct(c); return Number.isFinite(d) ? Math.round(d) : null; }, null), Compare: why === 'worn' ? null : cmp(c, it),
              Worn: why === 'worn', InSet: why === 'set', NoSale: why === 'nosale', Kept: why === 'kept',
              NoTrade: tryOr(() => !!(c.bd || c.lk || (NC.isBound && NC.isBound(c.id)) || (NC.isKitPiece && NC.isKitPiece(c.id)) || (NC.isHeroBound && NC.isHeroBound(c.id))), false),
              BookOk: !(c.ref > 0) && !c.sh && !c.taint && !(Array.isArray(c.gems) && c.gems.some(Boolean)),
              SetInfo: setLinesOf(c.id, c, p) }; };
          // สมุดสะสม: ชื่อที่เจอแล้วใส่เพิ่มได้จนครบ 10 ชิ้น (NC.Book ชุดเดียวกับปุ่ม ลงดาวทั้งหมด ของเกม)
          const room = tryOr(() => { const K = NC.Book, all = new Set(K.allIds()), out = {}; for (const c of [...W.bag(p), ...W.store(p)]) { const n = K.book.items[c.id] | 0; if (all.has(c.id) && n > 0 && n < 10) out[c.id] = 10 - n; } return out; }, {});
          // เซ็ต 1-3 ของหน้าสวมใส่ (p.wsets) · อาวุธกับโล่มีเลขประจำชิ้น ช่องอื่นมีแค่รหัสของ: รู้ชิ้นแน่เมื่อใส่อยู่หรือมีชิ้นเดียว
          const setSlots = s => { const out = [], add = (k, id, u) => { if (!id || !I[id]) return;
              const w = eq[k] === id ? tryOr(() => W.wornIn(p, k), null) : null, same = [...W.bag(p), ...W.store(p)].filter(c => c.id === id);
              out.push({ Key: k, SlotName: String((NC.SLOT_NAME || {})[I[id].slot] || k) + (k === 'acc1' ? ' 1' : k === 'acc2' ? ' 2' : ''), U: u || (w && w.u) || (same.length === 1 ? same[0].u : 0), Id: id, Name: String(I[id].name || id) }); };
            if (!s) return out; add('weapon', s.weapon, s.copy); add('shield', s.shield, s.scp);
            for (const [k, id] of Object.entries(s.gear || {})) if (k !== 'weapon' && k !== 'shield' && k !== 'hair') add(k, id, 0); return out; };
          const sets = tryOr(() => Array.isArray(p.wsets) ? ['ฟาร์ม', 'ตีบอส', 'สำรอง'].slice(0, Math.max(2, p.wsets.length)).map((n, i) => ({ No: i + 1, Name: n, On: (p.wset | 0) === i, Slots: setSlots(p.wsets[i]) })) : [], []);
          // หมวดใช้ตัวแบ่งแท็บกระเป๋าของเกมเอง · เกมเปลี่ยนจนเรียกไม่ได้ = แยกขยะกับของมีค่าจากข้อมูลชิ้น ที่เหลือเป็นวัสดุ
          const M = NC.MATERIALS || {}, S = NC.SQ || {}, group = id => /^fc_/.test(id) ? 'fashion'
            : tryOr(() => S.bagKindOf ? S.bagKindOf(id) : /^mat_/.test(id) && !M[id].keep ? (M[id].vp || M[id].rare ? 'worth' : 'junk') : '', '') || (tryOr(() => S.bagUsable(id), false) ? 'use' : 'mat');
          // การ์ดวิชา: สกิลที่ได้ (ชื่อ ทำอะไร คูลดาวน์) พาสซีฟที่ติดมา (ทำงานเมื่อไร) และค่าติดตัว · ข้อมูลจากสมุดวิชามอนของเกม (BL.arts)
          const A = (NC.BL || {}).arts, cardLines = t => tryOr(() => { if (!A || !A.artOf) return [];
              const a = A.artOf(t) || {}, row = tryOr(() => A.apRow(t), []) || [], w = tryOr(() => A.apWords(t), []) || [], out = [];
              if (a.n) out.push('สกิล: ' + a.n + (a.cd ? ' (คูลดาวน์ ' + a.cd + ' วิ)' : '') + (a.d ? ' · ' + a.d : ''));
              row.forEach((r, i) => { const ws = (w[i] || []).filter(Boolean); if (!ws.length) return;
                out.push(r[0] === 'A' ? 'ติดตัว: ' + ws.join(' · ') : 'พาสซีฟ: ' + ws[0] + (ws.length > 1 ? ' → ' + ws.slice(1).join(' · ') : '')); });
              if (a.mon) out.push('ได้จาก ' + a.mon + (a.lv ? ' (Lv ' + a.lv + ')' : ''));
              return out; }, []);
          const mats = (o, store) => Object.entries(o || {}).filter(x => x[1] > 0).map(([id, n]) => ({ Id: id, Name: String((M[id] || {}).name || id),
            Detail: [...(/^bl_card_/.test(id) ? cardLines(id.slice(8)) : []), ...setLinesOf(id, null, p)],
            CanSell: tryOr(() => NC.QUIBag.canSellMat(id), false), Locked: !(M[id] || {}).noNpc && tryOr(() => NC.invLocked(id), false), Quote: Math.round(tryOr(() => NC.QUIBag.quoteMat(id, n, p), 0)),
            Kind: (M[id] || {}).kindTh || null, Group: group(id), Count: n, InStore: store, Price: (M[id] || {}).noNpc ? 0 : Math.round((M[id] || {}).price || 0) }));
          const PO = NC.PremiumOnline, C = NC.CMarket, RP = NC.RunePouch;
          const runes = (PO && PO.held ? tryOr(() => PO.held(p, 'rune'), []) : []).filter(t => t && t.id).map(t => {
            const r = t.rune || {}, roll = RP && RP.rollWords ? String(tryOr(() => RP.rollWords(r.kind, r.tier, r.qb, r.qd), '') || '') : '';
            const kw = C && C.kindWord ? String(tryOr(() => C.kindWord('rune', t.id), '') || '') : '';
            const nm = C && C.nameOf ? String(tryOr(() => C.nameOf('rune', t.id), '') || '') : '';
            return { U: +t.u || 0, Id: String(t.id), Name: nm || String(t.id), Kind: kw || null, Tier: r.tier | 0, RollText: roll }; });
          const bag = W.bag(p), store = W.store(p);
          const equip = Object.entries(eq).filter(([k, id]) => id && I[id] && k !== 'hair' && I[id].rarity !== 'fashion').map(([k, id]) => { const c = tryOr(() => W.wornIn(p, k), null);
            return { Key: k, SlotName: String((NC.SLOT_NAME || {})[I[id].slot] || k) + (k === 'acc1' ? ' 1' : k === 'acc2' ? ' 2' : ''), U: c && c.u || 0, Id: id, Name: String(I[id].name || id) }; });
          return JSON.stringify({ Character: String(p.name || ''), Equip: equip, Sets: sets, BookRoom: room, BagUsed: bag.filter(c => guard(c) !== 'worn').length, BagCap: tryOr(() => W.bagCap(p), 0), StoreUsed: store.length, StoreCap: tryOr(() => W.storeCap(p), 0),
            MarketTax: +tryOr(() => NC.FreeTrade.taxPct(), 0) || 0, Items: [...bag.map(c => one(c, false)), ...store.map(c => one(c, true))].filter(Boolean),
            Materials: [...mats(p.mats, false), ...mats(p.matStore, true)], Runes: runes }); })()
        """;

    async Task<BagSnapshot?> ReadBagDataAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>(ReadBagJs, ct);
        return string.IsNullOrEmpty(js) ? null : JsonSerializer.Deserialize<BagSnapshot>(js)! with { ReadUtc = DateTimeOffset.UtcNow };
    }

    /// <summary>
    /// กดเปิดกระเป๋าในเกม (ปุ่ม I) อ่านของทุกชิ้น แล้วปิดกระเป๋าคืน · null = ยังไม่ได้เข้าเกม
    /// Note = เปิดกระเป๋าไม่ได้ (เช่นย่อหน้าต่างเกมไว้) แต่อ่านของจากข้อมูลของเกมได้ตามปกติ
    /// </summary>
    public async Task<(BagSnapshot? Bag, string? Note)> ReadBagAsync(CancellationToken ct)
    {
        if (await ReadBagDataAsync(ct) is not { } first) return (null, null);
        bool opened = false;
        try
        {
            if (!await WindowShown("bag", ct))
            {
                await Key("i", ct);
                for (int i = 0; i < 10 && !opened; i++) { await Wait(250, ct); opened = await WindowShown("bag", ct); }
                if (!opened) return (first, "กดเปิดกระเป๋าในเกมแล้วไม่ขึ้น อ่านจากข้อมูลของเกมแทน");
            }
            await Wait(800, ct);
            var bag = await ReadBagDataAsync(ct) ?? first;
            if (opened) await Key("i", ct); // เปิดเองปิดเอง · ผู้เล่นเปิดค้างไว้อยู่แล้ว ไม่ไปปิดของเขา
            return (bag, null);
        }
        catch (InputBlockedException ex) { return (first, $"เปิดกระเป๋าในเกมไม่ได้ ({ex.Message}) อ่านจากข้อมูลของเกมแทน"); }
    }

    /// <summary>ไปยืนข้างลุงโกโก้ เปิดร้าน (กระเป๋ากับคลังเปิดขึ้นมาข้างกัน) ฝากของที่เลือก แล้วอ่านของ</summary>
    async Task<CommandResult> CheckStore(CheckStoreCmd c, CancellationToken ct)
    {
        if (await ReachCamp(c.Camp, ct) is { } fail) return fail;
        if (!await WalkTo("shop", 85, ct)) return CommandResult.Fail("เดินไปหาลุงโกโก้ไม่ถึง");
        if (!await OpenShop(ct)) return CommandResult.Fail("เปิดร้านลุงโกโก้ไม่ได้ (กด B)");
        await Wait(1200, ct);
        bool store = await WindowShown("store", ct);
        if (c.Put is { } put)
        {
            var note = await DepositPicks(put, ct);
            var after = await ReadBagDataAsync(ct);
            await CloseWindows(ct);
            if (after == null) return CommandResult.Fail("ฝากของแล้วแต่อ่านกระเป๋าไม่ได้");
            var done = DepositResult.Check(put, after, note);
            return CommandResult.Success(done.Text) with { Bag = after, Deposit = done };
        }
        var bag = store ? await ReadBagDataAsync(ct) : null;
        await CloseWindows(ct);
        return bag != null ? CommandResult.Success($"ของในคลัง {bag.StoreUsed} ชิ้น") with { Bag = bag }
            : CommandResult.Fail(store ? "อ่านของในคลังไม่ได้" : "ถึงลุงโกโก้แล้วแต่หน้าคลังไม่เปิด");
    }

    /// <summary>
    /// ราคาที่ผู้เล่นซื้อขายกันจริงในตลาดกลาง (อ่านอย่างเดียว) ถามแบบเดียวกับที่หน้าตลาดของเกมถาม ครั้งละไม่เกิน 80 อย่าง
    /// ไม่มีคนซื้อขายช่วงนี้ = ไม่มีในผลลัพธ์ · null = เกมไม่มีระบบนี้
    /// </summary>
    public async Task<Dictionary<string, MarketPrice>?> ReadMarketAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        if (!await EvalAsync<bool>("!!(window.NC && NC.MarketBoard && NC.MarketBoard.ask && NC.MarketBoard.price)", ct)) return null;
        var found = new Dictionary<string, MarketPrice>();
        bool first = true;
        foreach (var part in keys.Distinct().Chunk(80))
        {
            if (!first) await Wait(350, ct);
            first = false;
            var list = JsonSerializer.Serialize(part);
            var js = await EvalAsync<string>($$"""
                (async () => {
                  const list = {{list}}, MB = NC.MarketBoard;
                  if (MB.sync) MB.sync();
                  try { await Promise.race([MB.ask(list), new Promise(r => setTimeout(r, 12000))]); } catch (e) {}
                  return JSON.stringify(list.map(k => MB.price(k)).filter(v => v && v.median > 0).map(v => ({
                    k: v.key,
                    m: { Median: Math.round(v.median), Low: Math.round(v.low || 0), High: Math.round(v.high || 0), Last: Math.round(v.last || 0), Sales: v.sales | 0, Pieces: v.pieces | 0 }
                  })));
                })()
                """, ct, awaitPromise: true);
            if (string.IsNullOrEmpty(js)) continue;
            foreach (var e in JsonDocument.Parse(js).RootElement.EnumerateArray())
                found[e.GetProperty("k").GetString()!] = e.GetProperty("m").Deserialize<MarketPrice>()!;
        }
        return found;
    }

    /// <summary>
    /// ราคาถูกสุดที่วางขายอยู่ในตลาดกลางตอนนี้ (อ่านอย่างเดียว) ถามแบบเดียวกับที่ชั้นของในหน้าตลาดของเกมถาม: หน้าละ 24 ชนิด
    /// ชนิดที่ถามสำเร็จอยู่ในผลลัพธ์เสมอ (Cheapest 0 = ไม่มีใครวางขาย) · null = เกมไม่มีระบบนี้
    /// </summary>
    public async Task<Dictionary<string, MarketAsk>?> ReadAsksAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        if (!await EvalAsync<bool>("!!(window.NC && NC.OnlineWorld && NC.OnlineWorld.ready && NC.OnlineWorld.send && NC.OnlineWorld.commandSeq && Array.isArray(NC.OnlineWorld.eventHooks))", ct)) return null;
        var found = new Dictionary<string, MarketAsk>();
        foreach (var kind in keys.Distinct().GroupBy(k => k[..k.IndexOf(':')]))
            foreach (var part in kind.Chunk(24))
            {
                var ids = part.Select(k => k[(kind.Key.Length + 1)..]).ToArray();
                // คำตอบจับคู่ด้วยเลขคำสั่งของเราเอง หน้าตลาดของเกมที่เปิดอยู่ไม่รับไปใช้ · ถอดตัวฟังนอกรอบ จะได้ไม่ข้ามตัวฟังถัดไปของเกม
                var js = $$"""
                    (async () => { const W = NC.OnlineWorld, a = { action: 'cmarket', kind: 'find', find: { k: {{JsonSerializer.Serialize(kind.Key)}}, ids: {{JsonSerializer.Serialize(ids)}}, sort: 'price', page: 0, group: true } };
                      return await new Promise(done => { let end = false; const h = ev => { if (!end && ev && ev.seq && (ev.type === 'error' || (ev.type === 'cmarket' && ev.kind === 'find')) && W.commandSeq(a) === ev.seq) fin(ev.type === 'error' ? 'error' : JSON.stringify(((ev.listings || {}).cards || []).map(c => [c.key, Math.round(c.cheapest) || 0, c.listings | 0, c.n | 0]))); };
                        const fin = v => { if (end) return; end = true; setTimeout(() => { const i = W.eventHooks.indexOf(h); if (i >= 0) W.eventHooks.splice(i, 1); }, 0); done(v); };
                        W.eventHooks.push(h); W.send(a); setTimeout(() => fin(''), 6000); }); })()
                    """;
                string? got = null;
                for (int i = 0; i < 3 && got is null or "error" or ""; i++)
                {
                    if (i > 0) await Wait(2500, ct); // ถามถี่เกินไป เกมปฏิเสธ: เว้นแล้วถามใหม่
                    got = await EvalAsync<string>(js, ct, awaitPromise: true);
                }
                if (got is null or "error" or "") continue;
                foreach (var k in part) found[k] = new(0, 0, 0);
                foreach (var c in JsonDocument.Parse(got).RootElement.EnumerateArray())
                    if (found.ContainsKey(c[0].GetString()!)) found[c[0].GetString()!] = new(c[1].GetInt64(), c[2].GetInt32(), c[3].GetInt32());
                await Wait(900, ct);
            }
        return found;
    }

    /// <summary>รูปของ (PNG 64 px) จากไอคอนที่เกมวาดเอง ชุดเดียวกับในวิกิและในกระเป๋า · key แบบ item:รหัส mat:รหัส หรือ art:รหัส (การ์ดวิชามอน สูงไม่เกิน 160 px) · รูปที่เกมยังโหลดไม่เสร็จไม่อยู่ในผลลัพธ์</summary>
    public async Task<Dictionary<string, byte[]>> ReadIconsAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        var found = new Dictionary<string, byte[]>();
        foreach (var part in keys.Distinct().Chunk(30))
        {
            var js = await EvalAsync<string>("(async (keys) => { const out = {}, sleep = ms => new Promise(r => setTimeout(r, ms)); const drawImg = async (src, h0) => { if (typeof src !== 'string' || !src) return ''; const im = new Image(); im.src = src; await Promise.race([im.decode(), new Promise((_, no) => setTimeout(no, 8000))]); const cv = document.createElement('canvas'), q = h0 ? Math.min(1, h0 / im.naturalHeight) : Math.min(64 / im.naturalWidth, 64 / im.naturalHeight), w = im.naturalWidth * q, h = im.naturalHeight * q; cv.width = h0 ? Math.round(w) : 64; cv.height = h0 ? Math.round(h) : 64; const g = cv.getContext('2d'); g.imageSmoothingQuality = 'high'; g.drawImage(im, (cv.width - w) / 2, (cv.height - h) / 2, w, h); return cv.toDataURL('image/png'); }; await Promise.all(keys.map(async k => { try { const i = k.indexOf(':'), kind = k.slice(0, i), id = k.slice(i + 1);" + """
                  if (kind === 'item') {
                    if (!NC.ITEMS || !NC.ITEMS[id] || !NC.itemIcon) return;
                    let cv = NC.itemIcon(id, 64);
                    for (let t = 0; t < 12 && cv && cv.ncIcon && cv.ncIcon.pending; t++) { await sleep(250); cv = NC.itemIcon(id, 64); }
                    if (cv && cv.toDataURL && !(cv.ncIcon && cv.ncIcon.pending)) out[k] = cv.toDataURL('image/png');
                    return;
                  }
                  if (kind === 'art') { // รูปเต็มใบของการ์ดวิชามอน
                    const A = (NC.BL || {}).arts, pic = A && A.cardId && NC.matIcon ? NC.matIcon(A.cardId(id)) : '';
                    const url = typeof pic === 'string' ? await drawImg(pic, 160) : ''; if (url) out[k] = url; return;
                  }
                  const fn = kind === 'pot' && NC.potIcon ? NC.potIcon : kind === 'rune' && NC.runeIcon ? NC.runeIcon : NC.matIcon;
                  let src = fn ? fn(id) : '';
                  if (src && src.toDataURL) { if (!(src.ncIcon && src.ncIcon.pending)) out[k] = src.toDataURL('image/png'); return; }
                  if (typeof src !== 'string' || !src) { if (NC.CMarket && NC.CMarket.iconOf) src = NC.CMarket.iconOf(kind, id); }
                  if (typeof src === 'string' && src) { const url = await drawImg(src); if (url) out[k] = url; }
                } catch (e) { } })); return JSON.stringify(out); })
                """ + $"({JsonSerializer.Serialize(part)})", ct, awaitPromise: true);
            foreach (var (k, url) in JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrEmpty(js) ? "{}" : js)!)
                if (url.IndexOf("base64,", StringComparison.Ordinal) is > 0 and var at) found[k] = Convert.FromBase64String(url[(at + 7)..]);
        }
        return found;
    }

    /// <summary>รายชื่ออุปกรณ์ทุกชนิดในเกม (NC.ITEMS) ไว้ค้นชื่อในหน้า ของที่เก็บไว้ · อ่านอย่างเดียว · null = เกมยังโหลดไม่เสร็จ</summary>
    public async Task<List<GearInfo>?> ReadGearCatalogAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>("""
            (() => { if (!window.NC || !NC.ITEMS) return '';
              return JSON.stringify(Object.entries(NC.ITEMS).filter(([id, d]) => d && d.slot && d.name).map(([id, d]) => ({
                Id: id, Name: String(d.name), Slot: String(d.slot), Rarity: String(d.rarity || 'common'), Lv: d.lvReq | 0,
                Set: (d.of && typeof d.of.set === 'string') ? d.of.set : null }))); })()
            """, ct);
        if (string.IsNullOrEmpty(js)) return null;
        var list = JsonSerializer.Deserialize<List<GearInfo>>(js);
        return list is { Count: > 0 } ? list : null;
    }

    /// <summary>
    /// ล็อกหรือปลดล็อกอุปกรณ์ทุกชิ้นในกระเป๋าและคลัง ด้วยคำสั่งล็อกหลายชิ้นของเกมเอง · ไม่แตะของที่สวมอยู่และชุดที่ตั้งไว้สลับ
    /// คืน (เปลี่ยนสำเร็จกี่ชิ้น, ยังไม่เปลี่ยนกี่ชิ้น) · null = ยังไม่ได้อยู่ในเกม หรือเกมไม่มีคำสั่งนี้
    /// </summary>
    public async Task<(int Done, int Left)?> LockAllAsync(bool on, CancellationToken ct)
    {
        var js = await EvalAsync<string>("(() => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!p || !window.NC || !NC.GEAR || !NC.GearKeep || !NC.GearKeep.many) return '';" + GuardJs
            + $" const on = {(on ? "true" : "false")}; const us = [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].filter(c => !['worn', 'set'].includes(guard(c)) && NC.GearKeep.is(c) !== on).map(c => c.u);"
            + " return us.length && !NC.GearKeep.many(g, us, [], on) ? '' : JSON.stringify(us); })()", ct);
        if (string.IsNullOrEmpty(js)) return null;
        int all = JsonSerializer.Deserialize<List<long>>(js)!.Count, left = all;
        // นับจากที่เซิร์ฟเวอร์ตอบกลับ (kp) ไม่ใช่ที่เกมโชว์ไปก่อน
        for (int i = 0; i < 20 && left > 0; i++)
        {
            await Wait(500, ct);
            left = await EvalAsync<int>($"((us) => {{ const p = window.__nc.game.player, s = new Set(us); return [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].filter(c => s.has(c.u) && !!c.kp !== {(on ? "true" : "false")}).length; }})({js})", ct);
        }
        return (all - left, left);
    }

    /// <summary>
    /// ล็อกหรือปลดล็อกเฉพาะที่เลือก (อุปกรณ์รายชิ้น · วัสดุทั้งชนิด) ในคำสั่งเดียว ไม่แตะของที่สวมอยู่และชุดที่ตั้งไว้สลับ
    /// คืนที่เป็นไปตามสั่งแล้ว (รวมที่เป็นอยู่ก่อน) · null = ยังไม่ได้อยู่ในเกม หรือเกมไม่รับคำสั่ง
    /// </summary>
    public async Task<(List<long> Us, List<string> Mats)?> LockPicksAsync(IReadOnlyList<long> us, IReadOnlyList<string> mats, bool on, CancellationToken ct)
    {
        string onJs = on ? "true" : "false", args = $"{JsonSerializer.Serialize(us)}, {JsonSerializer.Serialize(mats)}, {onJs}";
        if (!await EvalAsync<bool>($"({LockPicksJs.Replace("GUARD", GuardFnJs)})({args})", ct)) return null;
        LockState state = new([], []);
        // นับจากที่เซิร์ฟเวอร์ตอบกลับ (kp) ไม่ใช่ที่เกมโชว์ไปก่อน
        for (int i = 0; i < 20 && state.Us.Count + state.Mats.Count < us.Count + mats.Count; i++)
        {
            await Wait(400, ct);
            state = JsonSerializer.Deserialize<LockState>(await EvalAsync<string>($"({LockStateJs})({args})", ct) is { Length: > 0 } js ? js : """{"Us":[],"Mats":[]}""")!;
        }
        return (state.Us, state.Mats);
    }

    sealed record LockState(List<long> Us, List<string> Mats);

    const string LockPicksJs = """
        (us, mats, on) => { const g = window.__nc && window.__nc.game, p = g && g.player;
          if (!p || !window.NC || !NC.GEAR || !NC.GearKeep || !NC.GearKeep.many || !NC.invLocked) return false;
          const guard = GUARD, s = new Set(us);
          const u = [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].filter(c => s.has(c.u) && !['worn', 'set'].includes(guard(c)) && NC.GearKeep.is(c) !== on).map(c => c.u);
          const m = mats.filter(id => !!NC.invLocked(id) !== on);
          return !(u.length + m.length) || !!NC.GearKeep.many(g, u, m, on); }
        """;
    const string LockStateJs = """
        (us, mats, on) => { const p = window.__nc && window.__nc.game && window.__nc.game.player; if (!p) return ''; const s = new Set(us);
          return JSON.stringify({ Us: [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].filter(c => s.has(c.u) && !!c.kp === on).map(c => c.u), Mats: mats.filter(id => !!NC.invLocked(id) === on) }); }
        """;

    /// <summary>
    /// ล็อกหรือปลดล็อกไอเทมรายชิ้นในเกม (ทั้งในกระเป๋าและคลัง): อุปกรณ์ใช้ uid (c.u), วัสดุใช้ matId
    /// คืน true = สำเร็จตามที่สั่ง · false = ไม่สำเร็จ/ไม่พบชิ้น · null = ยังไม่เข้าเกมหรือไม่มีคำสั่งนี้
    /// </summary>
    public async Task<bool?> LockItemAsync(long? uid, string? matId, bool on, CancellationToken ct)
    {
        string onJs = on ? "true" : "false";
        if (uid is { } u)
        {
            var r = await EvalAsync<string>("(() => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!p || !window.NC || !NC.GEAR || !NC.GearKeep || !NC.GearKeep.many) return '';" + GuardJs
                + $" const c = [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].find(x => x.u === {u}); if (!c) return 'gone'; if (['worn','set'].includes(guard(c))) return 'blocked';"
                + $" if (NC.GearKeep.is(c) === {onJs}) return 'ok'; return NC.GearKeep.many(g, [{u}], [], {onJs}) ? 'sent' : 'fail'; }})()", ct);
            if (string.IsNullOrEmpty(r)) return null;
            if (r == "ok") return true;
            if (r != "sent") return false;
            for (int i = 0; i < 16; i++)
            {
                await Wait(350, ct);
                if (await EvalAsync<bool>($"(() => {{ const p = window.__nc?.game?.player; if (!p) return false; const c = [...NC.GEAR.bag(p), ...NC.GEAR.store(p)].find(x => x.u === {u}); return !!c && !!c.kp === {onJs}; }})()", ct))
                    return true;
            }
            return false;
        }
        if (matId is { Length: > 0 } id)
        {
            var idJs = JsonSerializer.Serialize(id);
            var r = await EvalAsync<string>($$"""
                (() => { const g = window.__nc && window.__nc.game, p = g && g.player;
                  if (!p || !window.NC || !NC.GearKeep || !NC.GearKeep.many || !NC.invLocked) return '';
                  if (!!NC.invLocked({{idJs}}) === {{onJs}}) return 'ok';
                  return NC.GearKeep.many(g, [], [{{idJs}}], {{onJs}}) ? 'sent' : 'fail'; })()
                """, ct);
            if (string.IsNullOrEmpty(r)) return null;
            if (r == "ok") return true;
            if (r != "sent") return false;
            for (int i = 0; i < 16; i++)
            {
                await Wait(350, ct);
                if (await EvalAsync<bool>($"!!(window.NC && NC.invLocked && !!NC.invLocked({idJs}) === {onJs})", ct))
                    return true;
            }
            return false;
        }
        return false;
    }

    // ---------- ขายของในลิสต์ ----------

    /// <summary>บอกความคืบหน้าการขายของในลิสต์ (เรียกจากเธรดที่กำลังขาย)</summary>
    public Action<SellProgress>? SellProgress { get; set; }
    /// <summary>ก่อนขายแต่ละชิ้น: ผู้ใช้ยังสั่งขายอยู่ไหม (ติ๊กออกหรือกดหยุดกลางคัน = ข้าม) · null = ขายทุกชิ้นที่สั่งมา</summary>
    public Func<long, bool>? StillOrdered { get; set; }

    /// <summary>ไปขายเฉพาะของในลิสต์ ไม่ซื้อยา ไม่ขายอย่างอื่น</summary>
    async Task<CommandResult> SellPicksTrip(SellPicksCmd c, CancellationToken ct)
    {
        if (await ReachCamp(c.Camp, ct) is { } fail) return fail;
        if (!await WalkTo("shop", 85, ct)) return CommandResult.Fail("เดินไปหาลุงโกโก้ไม่ถึง");
        var (sale, err) = await SellPicks(c.Picks, ct);
        return (err == null ? CommandResult.Success(SaleText(sale!)) : CommandResult.Fail(err)) with { PickSale = sale };
    }

    static string SaleText(PickSale s) => $"ขายของในลิสต์ {s.Sold.Count} รายการ ได้ {s.Gold:N0}"
        + (s.Booked.Count > 0 ? $" · ใส่สมุดสะสม {s.Booked.Count} ชิ้น" : "")
        + (s.Gone.Count > 0 ? $" · ไม่อยู่แล้ว {s.Gone.Count} รายการ" : "")
        + (s.Failed.Count > 0 ? $" · ขายไม่ได้ {s.Failed.Count} รายการ ({string.Join(", ", s.Failed.Values.Distinct())})" : "");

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
            await Wait(500, ct);
            got = await EvalAsync<List<long>>($"((us) => NC.GEAR.bag(window.__nc.game.player).filter(c => us.includes(c.u)).map(c => c.u))({JsonSerializer.Serialize(sent)})", ct) ?? got;
        }
        return got;
    }

    /// <summary>เว้นก่อนกดขายแต่ละรายการ สุ่ม 1–3 วินาที</summary>
    static Task SellPause(CancellationToken ct) => Task.Delay(Random.Shared.Next(1000, 3001), ct);

    /// <summary>เปิดร้านที่แท็บขาย ไม่กรองอะไร (เกมจำตัวกรองที่กดค้างไว้) · false = เปิดร้านไม่ได้</summary>
    async Task<bool> OpenSellTab(CancellationToken ct)
    {
        if (!await ShopOpen(ct) && !await OpenShop(ct)) return false;
        await ClickSelector("#sq .win[data-sq=shop] [data-tab=sell]", ct);
        await Wait(600, ct);
        if (await ClickSelector("#sq .win[data-sq=shop] [data-filt=all]", ct)) await Wait(300, ct);
        if (await ClickSelector("#sq .win[data-sq=shop] [data-mcat='']", ct)) await Wait(300, ct);
        return true;
    }

    /// <summary>
    /// ขายวัตถุดิบหนึ่งชนิดไม่เกินจำนวนที่ผู้ใช้เลือก ด้วยปุ่มขายในร้าน (ร้านเปิดอยู่ที่แท็บขายแล้ว)
    /// อยู่ในคลัง = เบิกเท่าที่จะขายก่อน ขายไม่ออกฝากคืน · null = ขายครบ · "gone" = ไม่มีแล้ว · นอกนั้น = เหตุผล
    /// </summary>
    async Task<string?> SellMaterial(SellPick p, CancellationToken ct)
    {
        string key = JsonSerializer.Serialize(p.Id), row = JsonSerializer.Serialize("m:" + p.Id);
        async Task<long[]?> Counts() => await EvalAsync<long[]>($$"""
            (() => { const p = window.__nc && window.__nc.game && window.__nc.game.player; if (!p || p.name !== {{JsonSerializer.Serialize(p.Character)}}) return null;
              const Q = NC.QUIBag || {}, en = NC.invEntryAt && NC.invEntryAt({{row}}), ok = !!(Q.canSellMat && Q.canSellMat({{key}}));
              return [(p.mats && p.mats[{{key}}]) || 0, (p.matStore && p.matStore[{{key}}]) || 0, ok && en ? (Q.npcN ? Q.npcN(p, en) : en.n) : 0, ok ? 1 : 0]; })()
            """, ct);
        // รอจนจำนวนในกระเป๋าเปลี่ยน แล้วดูซ้ำอีกรอบ (เกมหักของทันที แต่เซิร์ฟเวอร์คืนให้ถ้าไม่รับ)
        async Task<long> Settle(long from)
        {
            long now = from;
            for (int i = 0; i < 10 && now == from; i++) { await Wait(400, ct); now = (await Counts())?[0] ?? now; }
            await Wait(1000, ct);
            return (await Counts())?[0] ?? now;
        }
        if (await Counts() is not [var bag, var stored, var free, var ok]) return "เป็นของตัวละครอื่น";
        if ((p.InStore ? stored : bag) <= 0) return "gone";
        if (ok == 0) return "เกมไม่ให้ขาย หรือล็อกอยู่";
        long taken = 0, want = Math.Min(p.Count, p.InStore ? stored : bag);
        if (p.InStore)
        {
            if (!await EvalAsync<bool>($"!!(NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('take', {key}, {want}))", ct)) return "เบิกจากคลังไม่ได้";
            taken = Math.Max(0, await Settle(bag) - bag);
            if (taken == 0) return "เบิกจากคลังไม่ได้";
            if (await Counts() is not [var b2, _, var f2, _]) return "อ่านกระเป๋าไม่ได้";
            (bag, free) = (b2, f2);
            await EvalAsync<bool>("(NC.SQ && NC.SQ.refresh && NC.SQ.refresh('shop'), true)", ct); // ให้ของที่เพิ่งเบิกขึ้นในรายการขาย
            await Wait(300, ct);
        }
        long n = Math.Min(p.InStore ? taken : want, free), left = bag;
        string? why = free <= 0 ? "ผูกตัวหรือมาจากร้านเพชร ลุงโกโก้ไม่รับ" : null;
        if (why == null)
        {
            var sell = $"#sq .win[data-sq=shop] [data-sellm={row}]";
            await SellPause(ct);
            if (StillOrdered?.Invoke(p.U) == false) why = "ยกเลิกก่อนขาย"; // ที่เบิกมาแล้วฝากคืนด้านล่าง
            else if (!await ClickScroll(sell, ct)) why = "ไม่มีในรายการขายของร้าน";
            else if (free > 1)
            {
                // มีหลายชิ้น: กดครั้งแรกเกมเปิดช่องจำนวน ใส่จำนวนที่เลือกไว้ ดูว่าเป็นช่องของแถวนี้และเลขตรง แล้วกดขายอีกครั้ง
                await Wait(450, ct);
                var asked = await EvalAsync<long?>($$"""
                    (() => { const i = document.querySelector('#sq .win[data-sq=shop] [data-inp=ask]'), r = i && i.closest('.rw'), m = r && r.previousElementSibling;
                      if (!m || m.dataset.mrow !== {{row}}) return -1;
                      if (+i.value !== {{n}}) { i.value = '{{n}}'; i.dispatchEvent(new Event('input', { bubbles: true })); }
                      return +i.value; })()
                    """, ct);
                await Wait(350, ct);
                if (asked != n) why = "ใส่จำนวนที่จะขายไม่ได้";
                else if (!await ClickScroll(sell, ct)) why = "กดขายแล้วไม่ออก";
            }
            if (why == null) left = await Settle(bag);
        }
        long done = Math.Max(0, bag - left);
        if (taken > done) { await EvalAsync<bool>($"!!NC.MatStore.send('put', {key}, {taken - done})", ct); await Wait(1000, ct); }
        return done >= want ? null : done > 0 ? $"ขายออก {done:N0} จาก {want:N0}" : why ?? "กดขายแล้วไม่ออก";
    }

    /// <summary>
    /// ใส่สมุดสะสมหนึ่งชิ้น (คำสั่งเดียวกับปุ่ม ลงดาว ของเกม · ชิ้นนั้นหายไปจากกระเป๋า)
    /// true = ใส่แล้ว · false = ใส่ไม่ได้ (เต็ม ไม่มีในสมุด หรือชิ้นนี้ไม่ควรใส่) · null = ส่งแล้วเกมไม่ตอบ
    /// </summary>
    async Task<bool?> ToBook(SellPick p, CancellationToken ct)
    {
        var sent = await EvalAsync<bool>("((u, id) => { try { const p = window.__nc.game.player, W = NC.OnlineWorld, K = NC.Book;" + GuardJs + """
              const c = NC.GEAR.bag(p).find(x => x.u === u && x.id === id); if (!c || guard(c) || !W || !W.ready || !W.send || !K) return false;
              if (c.ref > 0 || c.sh || c.taint || (Array.isArray(c.gems) && c.gems.some(Boolean))) return false;
              const n = K.book.items[id] | 0; if (n < 1 || n >= 10 || !K.allIds().includes(id)) return false;
              W.send({ action: 'book', itemId: id, copyId: u }); return true; } catch (e) { return false; } })
            """ + $"({p.U}, {JsonSerializer.Serialize(p.Id)})", ct);
        if (!sent) return false;
        for (int i = 0; i < 20; i++)
        {
            await Wait(300, ct);
            if (await BagUids(ct) is { } now && !now.Contains(p.U)) return true;
        }
        return null;
    }

    Task<List<long>?> BagUids(CancellationToken ct) => EvalAsync<List<long>>("NC.GEAR.bag(window.__nc.game.player).map(c => c.u)", ct);

    /// <summary>
    /// ขายชิ้นที่ผู้ใช้เลือก (ยืนใกล้ลุงโกโก้อยู่แล้ว): ตรวจซ้ำในเกมว่าขายได้จริง เบิกชิ้นที่อยู่ในคลัง แล้วกดขายทีละชิ้น
    /// หลังกดทุกครั้งดูว่าชิ้นที่หายไปคือชิ้นที่สั่ง ถ้าชิ้นอื่นหาย หยุดขายทันที · เบิกมาแล้วขายไม่ออก ฝากคืนคลัง
    /// </summary>
    async Task<(PickSale? sale, string? error)> SellPicks(IReadOnlyList<SellPick> picks, CancellationToken ct)
    {
        try { return await SellPicksNow(picks, ct); }
        finally { SellProgress?.Invoke(new(End: true)); } // หลุดหรือถูกหยุดกลางคันก็ต้องบอกว่าจบ
    }

    async Task<(PickSale? sale, string? error)> SellPicksNow(IReadOnlyList<SellPick> picks, CancellationToken ct)
    {
        const string NoShop = "เปิดร้านลุงโกโก้ไม่ได้ (กด B)";
        var sold = new List<long>();
        var gone = new List<long>();
        var failed = new Dictionary<long, string>();
        var taken = new List<long>();
        var booked = new List<long>();
        int bookFails = 0;
        var byU = picks.ToDictionary(p => p.U);
        bool Wanted(long u) => StillOrdered?.Invoke(u) != false;
        void Done(long u, bool ok) => SellProgress?.Invoke(new(Done: byU[u], Sold: ok));
        void Sold(long u) { sold.Add(u); Done(u, true); }
        void Gone(long u) { gone.Add(u); Done(u, false); }
        void Fail(long u, string why) { failed[u] = why; Done(u, false); }

        long gold0 = await SettledGold(ct);
        await CloseWindows(ct);
        if (await PickState(picks.Where(p => !p.Material), ct) is not { } state) return (null, "อ่านกระเป๋าไม่ได้");
        SellProgress?.Invoke(new(Picks: picks));
        foreach (var (u, s) in state) if (s == "gone") Gone(u); else if (s is not ("bag" or "store")) Fail(u, s);
        var inBag = state.Where(s => s.Value == "bag").Select(s => s.Key).ToList();
        var inStore = state.Where(s => s.Value == "store").Select(s => s.Key).ToList();
        string? stop = null;
        try
        {
            while (stop == null && (inBag.Count > 0 || inStore.Count > 0))
            {
                if (inBag.Count == 0)
                {
                    // ขายของในกระเป๋าก่อน กระเป๋าจะได้มีที่ให้เบิก
                    inStore.RemoveAll(u => !Wanted(u));
                    if (inStore.Count == 0) break;
                    var got = await Withdraw(inStore, ct);
                    if (got.Count == 0) { foreach (var u in inStore) Fail(u, "เบิกจากคลังไม่ได้"); break; }
                    taken.AddRange(got);
                    inStore.RemoveAll(got.Contains);
                    inBag = got;
                    await Wait(400, ct);
                }
                // ชิ้นที่เลือกให้ใส่สมุดสะสมก่อน: ใส่ได้ก็ไม่ขาย · ใส่ไม่ได้ (เต็มแล้ว) ขายต่อตามปกติ
                foreach (var u in inBag.Where(u => byU[u].Book).ToList())
                {
                    if (!Wanted(u)) continue;
                    // เกมไม่ตอบ: ชิ้นนั้นอาจเข้าสมุดทีหลัง จึงไม่ขายต่อรอบนี้ ค้างในลิสต์ไว้ · เงียบสองครั้งติดกันก็ไม่ลองที่เหลือ
                    bool? r = null;
                    if (bookFails < 2) { SellProgress?.Invoke(new(Now: byU[u])); r = await ToBook(byU[u], ct); }
                    if (r is not { } ok) { bookFails++; Fail(u, "ใส่สมุดสะสมแล้วเกมไม่ตอบ"); inBag.Remove(u); continue; }
                    if (!ok) continue;
                    bookFails = 0;
                    booked.Add(u);
                    inBag.Remove(u);
                    SellProgress?.Invoke(new(Done: byU[u], Booked: true));
                }
                if (!inBag.Any(Wanted)) { inBag = []; continue; }
                if (!await OpenSellTab(ct)) { stop = NoShop; break; }
                // ขายทีละชุด (สูงสุด 12 ชิ้น) ผ่าน NC.QUIBag.sellGoods เร็วกว่าคลิกทีละแถว ~10–15 เท่าและไม่เสี่ยงกดผิดแถว
                foreach (var chunk in inBag.Chunk(12))
                {
                    var todo = chunk.Where(Wanted).ToList();
                    if (todo.Count == 0) continue;
                    foreach (var u in todo) SellProgress?.Invoke(new(Now: byU[u]));
                    if (await BagUids(ct) is not { } before) { stop = "อ่านกระเป๋าไม่ได้"; break; }
                    const string BatchJs = """
                        ((us) => {
                          const Q = window.NC && NC.QUIBag, p = window.__nc && window.__nc.game && window.__nc.game.player;
                          if (!Q || !Q.sellGoods || !NC.invEntryAt || !p || !(NC.Shop && NC.Shop.canTrade && NC.Shop.canTrade(NC.game))) return '';
                          const guard = GUARD;
                          const ens = [], sent = [], blocked = [];
                          for (const u of us) {
                            const c = NC.GEAR && NC.GEAR.bag(p).find(x => x.u === u);
                            if (!c || guard(c)) { blocked.push(u); continue; }
                            const en = NC.invEntryAt('g:' + u) || NC.invEntryAt(String(u));
                            if (!en || en.locked || (NC.GearKeep && NC.GearKeep.is && NC.GearKeep.is(en))) { blocked.push(u); continue; }
                            en.sell = 1; ens.push(en); sent.push(u);
                          }
                          if (ens.length) Q.sellGoods(ens);
                          return JSON.stringify({ sent, blocked });
                        })
                        """;
                    var sentJson = await EvalAsync<string>($"{BatchJs.Replace("GUARD", GuardFnJs)}({JsonSerializer.Serialize(todo)})", ct);
                    if (string.IsNullOrEmpty(sentJson))
                    {
                        // หน้าเกมรุ่นเก่า/จำลองไม่มี sellGoods: ตกกลับมาใช้วิธีคลิกทีละชิ้นเดิม
                        foreach (var u in todo)
                        {
                            if (!Wanted(u)) continue;
                            SellProgress?.Invoke(new(Now: byU[u]));
                            await SellPause(ct);
                            if (!Wanted(u)) continue;
                            if (await BagUids(ct) is not { } bf) { stop = "อ่านกระเป๋าไม่ได้"; break; }
                            if (!await ClickScroll($"#sq .win[data-sq=shop] [data-sellg=\"{u}\"]", ct)) { Fail(u, "ไม่มีในรายการขายของร้าน"); continue; }
                            var af = bf;
                            for (int i = 0; i < 8 && af.Contains(u); i++) { await Wait(300, ct); af = await BagUids(ct) ?? af; }
                            if (bf.Except(af).Any(x => x != u)) { stop = "ชิ้นอื่นหายจากกระเป๋าระหว่างขาย หยุดขายไว้ก่อน"; if (af.Contains(u)) break; }
                            if (af.Contains(u)) Fail(u, "กดขายแล้วไม่ออก"); else Sold(u);
                            if (stop != null) break;
                        }
                        if (stop != null) break;
                        continue;
                    }
                    using var doc = JsonDocument.Parse(sentJson);
                    var sent = doc.RootElement.GetProperty("sent").EnumerateArray().Select(e => e.GetInt64()).ToList();
                    var blocked = doc.RootElement.GetProperty("blocked").EnumerateArray().Select(e => e.GetInt64()).ToList();
                    foreach (var u in blocked) Fail(u, "เกมไม่ให้ขาย หรือล็อกอยู่");
                    if (sent.Count == 0) continue;
                    var after = before;
                    var sentSet = sent.ToHashSet();
                    for (int i = 0; i < 12; i++)
                    {
                        await Wait(250, ct);
                        after = await BagUids(ct) ?? after;
                        if (sent.All(u => !after.Contains(u))) break;
                    }
                    if (before.Except(after).Any(x => !sentSet.Contains(x)))
                    {
                        stop = "ชิ้นอื่นหายจากกระเป๋าระหว่างขาย หยุดขายไว้ก่อน";
                        foreach (var u in sent) if (!after.Contains(u)) Sold(u);
                        break;
                    }
                    foreach (var u in sent) if (after.Contains(u)) Fail(u, "กดขายแล้วไม่ออก"); else Sold(u);
                }
                inBag = [];
                await CloseWindows(ct);
            }
            var mats = picks.Where(p => p.Material && Wanted(p.U)).ToList();
            if (stop == null && mats.Count > 0 && !await OpenSellTab(ct)) stop = NoShop;
            foreach (var p in mats)
            {
                if (stop != null) break;
                if (!Wanted(p.U)) continue;
                SellProgress?.Invoke(new(Now: p));
                var why = await SellMaterial(p, ct);
                if (why == null) Sold(p.U); else if (why == "gone") Gone(p.U); else Fail(p.U, why);
            }
        }
        // เช่นผู้เล่นย่อหน้าต่างเกม: ที่ขายไปแล้วต้องนับและบันทึก ไม่ใช่ทิ้งผลทั้งรอบ
        catch (InputBlockedException ex) { stop = "หยุดกด: " + ex.Message; }
        // ยอดเงินเข้าช้ากว่าตอนกด · หยุดกลางคัน: ชิ้นที่ยังไม่ได้ขายค้างในลิสต์พร้อมเหตุผล
        long gold = Math.Max(0, await SettledGold(ct) - gold0);
        if (stop != null) foreach (var p in picks) if (!sold.Contains(p.U) && !booked.Contains(p.U) && !gone.Contains(p.U) && !failed.ContainsKey(p.U) && Wanted(p.U)) Fail(p.U, stop);
        try
        {
            await CloseWindows(ct);
            var back = taken.Except(sold).Except(booked).ToList();
            if (back.Count > 0) { await Wait(1500, ct); await DepositGear(ct, back); }
        }
        catch (InputBlockedException) when (stop != null) { } // เบิกมาแล้วยังไม่ได้ขาย: ค้างในกระเป๋า สั่งขายต่อได้
        return (new PickSale(sold, gone, failed, gold) { Booked = booked }, null);
    }
}
