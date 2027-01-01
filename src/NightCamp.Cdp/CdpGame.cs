using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using NightCamp.Core;

namespace NightCamp.Cdp;

public sealed class InputBlockedException(string reason) : Exception(reason);

/// <summary>
/// Reads Night Camp's HTML UI and clicks through CDP mouse events.
/// The game draws a click-catching layer (#sq) over its UI, so clicks always go to the
/// on-screen centre of the element found in #sq, never through DOM .click().
/// Chat text is never read.
/// </summary>
public sealed partial class CdpGame(ICdp cdp, AppSettings settings) : IGame
{
    readonly ICdp _cdp = cdp;
    readonly AppSettings _s = settings;

    /// <summary>Delay between UI steps (lets the game animate). null = สุ่มในช่วงที่ตั้ง (ClickDelayMinSec–MaxSec) ทุกครั้ง · เทสต์ใส่ค่าตายตัว</summary>
    public TimeSpan? StepDelay { get; set; }
    /// <summary>เว้นระหว่างกดในหน้าต่างแผนที่ (กด M → แท็บภูมิภาค → หมุดแมป → ปุ่มวาร์ป) · null = สุ่มในช่วง MapDelayMinSec–MaxSec · ช้ากว่าปุ่มอื่น: กดไวไปเกมยังเปิดหน้าต่าง/เลื่อนแผนที่ไม่เสร็จ</summary>
    public TimeSpan? MapStepDelay { get; set; }

    // ---------- observe ----------

    /// <summary>ตัวแยกดาเมจหนึ่งครั้ง (ev) ลงถัง D ใช้ทั้งนับตอนฟาร์มและตอนตีหุ่น · N = window.NC ต้องประกาศไว้ก่อน</summary>
    const string DpsFeedJs = """

          const fresh = () => ({ Damage: 0, DotDamage: 0, CritDamage: 0, Hits: 0, Crits: 0, Misses: 0, ActiveSeconds: 0, Best10: 0, BestSecond: 0, MaxHit: null, MaxCrit: null, el: {}, sk: {} });
          const HERO = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
          const add = (m, k, n) => { const x = m[k] || (m[k] = { Name: k, Damage: 0, Hits: 0, Max: 0 }); x.Damage += n; x.Hits++; if (n > x.Max) x.Max = n; };
          const sum = (D, ms, now) => { let s = 0; for (let i = D.win.length - 1; i >= 0 && now - D.win[i][0] < ms; i--) s += D.win[i][1]; return s; };
          const feed = (D, ev) => { if (!ev || ev.type !== 'combat' || ev.pvp) return;
            const g = window.__nc?.game, p = g && g.player, sn = N.OnlineWorld.snap, me = sn && sn.self && sn.self.id;
            if (!me || (ev.sourceId !== me && ev.actorId !== me) || ev.targetId === me || HERO.test(ev.targetId)) return;
            const b = D.b;
            if (ev.miss || ev.evade || ev.refused) { if (!ev.dot) b.Misses++; return; }
            const n = Math.round(+ev.damage || 0); if (!(n > 0)) return;
            const id = ev.skillId ? String(ev.skillId) : '', S = id && N.SKILLS ? N.SKILLS[id] : null;
            const th = (el) => (N.ELEMENT_INFO && N.ELEMENT_INFO[el] && N.ELEMENT_INFO[el].th) || String(el);
            let el, what;
            if (ev.dot) { const o = S && S.element && S.element !== 'neutral' ? S.element : 'poison';
              what = id === 'burn' ? 'ไฟเผา' : /bleed/.test(id) ? 'เลือดไหล' : S && S.name ? String(S.name) : th(o); el = (id === 'burn' ? 'ไฟเผา' : /bleed/.test(id) ? 'เลือดไหล' : th(o)) + ' (ต่อเนื่อง)'; }
            else { const o = (S && S.element) || (p && p.d && p.d.atkElement) || 'neutral';
              what = S && S.name ? String(S.name) : id || 'ตีปกติ'; el = o === 'neutral' ? 'ไม่มีธาตุ' : 'ธาตุ' + th(o); }
            const now = performance.now(), gap = now - D.last; D.last = now;
            b.ActiveSeconds += gap <= 3000 ? gap / 1000 : 1;
            D.win.push([now, n]); while (D.win.length && now - D.win[0][0] >= 10000) D.win.shift();
            b.BestSecond = Math.max(b.BestSecond, sum(D, 1000, now)); b.Best10 = Math.max(b.Best10, sum(D, 10000, now) / 10);
            b.Damage += n; add(b.el, el, n); add(b.sk, ev.dot ? what + ' (ต่อเนื่อง)' : what, n);
            if (ev.dot) { b.DotDamage += n; return; }
            b.Hits++; if (ev.crit) { b.Crits++; b.CritDamage += n; }
            const k = ev.crit ? 'MaxCrit' : 'MaxHit';
            if (!b[k] || n > b[k].Damage) { const e = g && (g.enemies || []).find((q) => q && q.sid === ev.targetId); b[k] = { Damage: n, What: what, Target: e && e.name ? String(e.name) : null }; }
          };
          // ฟังตรงจากตัวเชื่อมเซิร์ฟเวอร์ของเกม: 'nightcamp:online-event' ของ window เกมส่งต่อแค่ครั้งที่มอนตายกับบางสกิล · เรียกซ้ำได้ ไม่ฟังซ้อน
          const tap = (fn) => { const O = N.Online; if (!O || typeof O.on !== 'function') return false;
            if (!(O.handlers && O.handlers.event || []).includes(fn)) O.on('event', fn); return true; };
          const untap = (fn) => { const L = N.Online && N.Online.handlers && N.Online.handlers.event, i = L ? L.indexOf(fn) : -1; if (i >= 0) L.splice(i, 1); };

        """;

    const string ObserveJs = """
    (() => {
      // แอปอ่านจอจากข้อความภาษาไทย: เบราว์เซอร์ใหม่ (ภาษาอังกฤษ) สลับการแสดงผลของเกมเป็นไทย เป็นแค่ภาษาที่แสดง ไม่ใช่การกดเล่นเกม
      if (document.documentElement.lang && document.documentElement.lang !== 'th')
        (document.querySelector('button[data-lang=th]') || document.querySelector('[data-a=lang][data-l=th]'))?.click();
      const vis = e => { if (!e || e.closest('[hidden]')) return false; const r = e.getBoundingClientRect(); if (r.width < 1 || r.height < 1) return false;
        const cs = getComputedStyle(e); return cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.05; };
      const q = s => document.querySelector(s);
      const t = s => { const e = q(s); return e && vis(e) ? e.textContent.trim() : null; };
      const wins = [...document.querySelectorAll('#sq .win')].filter(vis);
      const titles = wins.map(w => (w.querySelector('.tb')?.textContent || '').trim());
      const btns = [...document.querySelectorAll('#sq button')].filter(vis).map(b => b.textContent.trim());
      const o = { url: location.href, vis: document.visibilityState, w: innerWidth, h: innerHeight, dpr: devicePixelRatio, titles, up: Math.round(performance.now() / 1000) };
      o.summary = titles.some(x => x.includes('สรุปคืนที่ผ่านมา')) || btns.some(b => b.startsWith('เยี่ยม'));
      // หน้าเลือกเซิร์ฟเวอร์มี 2 แบบ: หน้าแรกเต็มจอ (.ss-root) และหน้าต่างลอยบนหน้าเลือกตัว (#sq .win[data-p=server])
      // เกม Season 2 (16 ธ.ค. 2026): หน้าเต็มจอเป็นการ์ดโปสเตอร์ (.ss-root .ss-cards .ss-card) ไม่มี .ss-panel แล้ว
      const ssp = q('.ss-root .ss-panel') || q('.ss-root .ss-cards');
      o.server = vis(ssp) || vis(q('#sq .win[data-p=server]'));
      // รายชื่อเซิร์ฟเวอร์ (ไว้ดูว่าเซิร์ฟเวอร์ของเรา "ปิดปรับปรุง" ไหม)
      if (o.server) { const sp = vis(q('#sq .win[data-p=server]')) ? q('#sq .win[data-p=server]') : ssp; o.ssText = sp ? (sp.innerText || '').replace(/\s+/g, ' ') : null; }
      o.login = titles.some(x => x.startsWith('เข้าสู่ระบบ') || x.startsWith('สมัครสมาชิก')) || t('.cs-acct-name b') === 'ยังไม่ได้เข้าสู่ระบบ';
      // game v0.3.15x: name plates fade (opacity 0) over the canvas; the root and the Play button are what matter
      o.charSel = vis(q('.cs-root .cs-plates')) || (vis(q('.cs-root')) && !!q('.cs-root .cs-plate') && [...document.querySelectorAll('.cs-play')].some(vis));
      // เกม Season 2: ชื่อตัวที่เลือกอยู่ในแถบล่าง (.cs-bar .cs-name) · .cs-card-name เป็นการ์ดลอยที่ซ่อนอยู่
      o.selected = t('.cs-root .cs-bar .cs-name') || t('.cs-card-name');
      // เกมกำลังเข้า/ต่อกลับเอง ("การเชื่อมต่อหลุด · จะกลับเข้าเกมด้วยตัวเดิมให้เอง"): ปุ่มเข้าเล่นถูกล็อก กดไปก็ไม่มีผล
      { const pl = q('.cs-root .cs-play'), m = q('.cs-root .cs-msg-t'); o.csBusy = !!(o.charSel && pl && pl.disabled);
        o.csMsg = o.charSel && vis(m) ? (m.textContent || '').trim() : null;
        // "เชื่อมต่อเซิร์ฟเวอร์ไม่ได้" / "การเชื่อมต่อหลุด" (เซิร์ฟเวอร์รีสตาร์ท) · ข้อความนี้อยู่ในแผงหน้าเลือกตัว
        // ต่อไม่ได้ รายชื่อตัวละครไม่ขึ้น (ไม่มีแผ่นชื่อ) จึงดูจากแผงหน้าเลือกตัวทั้งแผง
        { const cr = q('.cs-root'); o.srvDown = vis(cr) && /เชื่อมต่อเซิร์ฟเวอร์ไม่ได้|การเชื่อมต่อหลุด|ปิดรับเข้าเกม|maintenance/i.test(cr.innerText || ''); }
        if (o.srvDown && !o.csMsg) { const m2 = q('.cs-root .cs-msg-t'); o.csMsg = m2 ? (m2.textContent || '').trim() : null; } }
      // เกม Season 2: ป้ายเซิร์ฟเวอร์มีชื่อ (.dr-srvn) ติดกับสถานะ (.dr-srvl "ลื่นไหล") อ่านทั้งป้ายได้ "Stardustลื่นไหล" ไม่ตรงชื่อ วนเปิดหน้าเลือกเซิร์ฟเวอร์ไม่จบ
      { const sv = t('.cs-root .cs-srv .dr-srvn') || t('.cs-root .cs-srv'); o.srv = sv ? sv.replace(/^.*[:：]\s*/, '').trim() : null; }
      o.chars = [...document.querySelectorAll('.cs-root [data-a=plate] .th')].map(e => e.textContent.trim());
      if (!o.chars.length) o.chars = [...document.querySelectorAll('.cs-root .cs-plate')].sort((a, b) => (+a.dataset.slot) - (+b.dataset.slot))
        .map(e => (e.querySelector('.cs-plate-n, b')?.textContent || '').trim()).filter(Boolean);
      o.zone = t('#sq [data-f=zone]'); o.name = t('#sq [data-f=name]');
      // เกม 16 ธ.ค. 2026 (game-20261216-1352) รวมเลเวลไว้ช่องเดียว "Lv 24 | Job Lv 30" (data-f=lvs) · จอมือถือเก็บไว้ที่ data-lv ของกรอบหน้า
      // อ่านเฉพาะเลขหลัง "Lv" ตัวแรก: ส่งทั้งข้อความไป C# จะได้ 2430 (รวมเลขเลเวลอาชีพ)
      // ช่อง data-f=lv เดิมใช้ได้เฉพาะเกมเวอร์ชันเก่า: เกมใหม่ไม่มีแล้ว ตัวแรกที่เจอใน #sq คือเลเวลมอน/บอสที่เล็งอยู่ (Lv 99 อ่านได้ 90)
      { const ls = t('#sq [data-f=lvs]'), lm = ls && ls.match(/Lv\s*(\d+)/i), fc = q('#sq [data-f=face]');
        o.lv = lm ? lm[1] : (fc && fc.parentNode && fc.parentNode.dataset.lv) || (q('#sq [data-f=lvs]') ? null : t('#sq [data-f=lv]')); }
      // โซนย่อยของแมปเดียวกัน (เช่น บ่อน้ำแห้ง/ขอบโอเอซิส ใน โอเอซิสแห้งขอด) = ยังอยู่แมปนั้น: รายงานชื่อแมปหลัก
      try { const g0 = window.__nc?.game, m0 = g0 && window.NC && NC.MAPS && NC.MAPS[g0.mapId];
        if (m0 && m0.name && o.zone && o.zone !== m0.name && (m0.zones || []).some(z => z && z.name === o.zone)) o.mapTitle = m0.name;
        if (g0 && g0.mapId) o.mapId = String(g0.mapId); } catch (e) {}
      // รูนผนึกโลหิต: HP ฟื้นได้ไม่เกินเพดาน (เช่น 33%) เกมคิดจุดกินยา/วาร์ปของ AUTO จากเพดานนี้ แอปก็คิดจากเพดานเหมือนกัน
      try { const p0 = window.__nc?.game?.player; if (p0 && window.NC && NC.hpTop) o.hpTop = String(Math.round(NC.hpTop(p0))); } catch (e) {}
      o.hp = t('#sq [data-f=hpt]'); o.coins = t('#sq [data-f=coins]'); o.wt = t('#sq [data-f=wt]'); o.xp = t('#sq [data-f=xp]');
      // บอสที่ตัวนี้ล้มแล้วกี่ครั้ง (self.feats.bk ที่เซิร์ฟเวอร์นับ = เลข "ล้มแล้ว" ในสมุดมอน) · ยังไม่มี feats = ไม่ส่ง (ไม่รู้ ไม่ใช่ศูนย์)
      try { const W = window.NC && NC.OnlineWorld, sf = W && W.snap && W.snap.self, ft = sf && sf.feats;
        if (ft) o.bossKills = Object.entries(ft.bk || {}).filter(([, n]) => Number.isFinite(n) && n > 0).map(([id, n]) => [id, Math.round(n), String(((NC.MONSTERS || {})[id] || {}).name || id)]); } catch (e) {}
      // EXP อาชีพ: เกมไม่มี % เป็นข้อความบนจอหลัก คิดจากสูตรเดียวกับเกม (NC.jobNext) · เต็มแล้วเกมเก็บ jobXp = 0
      try { const pj = window.__nc?.game?.player;
        if (pj && Number.isFinite(pj.jobLv)) { o.jobLv = String(pj.jobLv);
          if (window.NC && NC.jobMax && pj.jobLv >= NC.jobMax(pj)) o.jobMax = true;
          else { const jn = window.NC && NC.jobNext ? NC.jobNext(pj.jobLv, pj) : 0;
            if (jn > 0 && Number.isFinite(pj.jobXp)) o.jobPct = Math.min(100, Math.max(0, 100 * pj.jobXp / jn)); } } } catch (e) {}
      // จำนวนมอนที่ฆ่าสะสม (NC.Book.book.kills จากสมุดมอนของเกม)
      try {
        const bk = window.NC && NC.Book && NC.Book.book && NC.Book.book.kills;
        if (bk && typeof bk === 'object') {
          let sum = 0, any = false;
          for (const v of Object.values(bk)) { if (typeof v === 'number' && Number.isFinite(v)) { sum += v; any = true; } }
          if (any) o.kills = String(Math.round(sum));
        }
        if (o.kills == null) {
          const pl = window.__nc?.game?.player;
          if (pl) {
            if (typeof pl.kills === 'number') o.kills = String(Math.round(pl.kills));
            else if (typeof pl.killCount === 'number') o.kills = String(Math.round(pl.killCount));
            else if (typeof pl.monKills === 'number') o.kills = String(Math.round(pl.monKills));
          }
        }
      } catch (e) {}
      const on = q('#sq [data-a=autoT] [data-f=afon]'); o.auto = !!on && !on.hidden;
      const pot = q('#sq [data-a=pot1]');
      // เกมย้าย tooltip จาก title ไป data-nat-title หลังเอาเมาส์ชี้ ต้องอ่านได้ทั้งสองที่
      if (pot) { const tt = pot.getAttribute('title') || pot.dataset.natTitle || ''; const ns = [...tt.matchAll(/ยาแดง\S*\s+(\d+)/g)].map(m => +m[1]); o.red = ns.length ? String(ns.reduce((a, b) => a + b, 0)) : null;
        const sz = { 'ยาแดงเล็ก': 'red', 'ยาแดงกลาง': 'red_m', 'ยาแดงใหญ่': 'red_l' }; o.reds = {};
        for (const m of tt.matchAll(/(ยาแดง(?:เล็ก|กลาง|ใหญ่))\s+(\d+)/g)) o.reds[sz[m[1]]] = +m[2]; }
      try { const pl = window.__nc?.game?.player, d = pl?.d; if (d && typeof d.vit === 'number') o.vit = String(Math.round(d.vit));
        if (d && typeof d.int === 'number') o.int = String(Math.round(d.int)); if (pl && pl.maxSp > 0) o.spmax = String(Math.round(pl.maxSp));
        if (pl) o.blue = String((pl.spPotions || 0) + (pl.spPotionsM || 0) + (pl.spPotionsL || 0));
        // อ่านยาแดงจาก tooltip ไม่ได้: ใช้จำนวนในตัวผู้เล่นตรง ๆ
        if (pl && o.red == null && typeof pl.potionsM === 'number') {
          o.red = String((pl.potions || 0) + (pl.potionsM || 0) + (pl.potionsL || 0));
          o.reds = { red: pl.potions || 0, red_m: pl.potionsM || 0, red_l: pl.potionsL || 0 }; }
        if (pl && typeof pl.spPotions === 'number') o.blues = { blue: pl.spPotions || 0, blue_m: pl.spPotionsM || 0, blue_l: pl.spPotionsL || 0 }; } catch (e) { }
      // มูลค่าของดรอปในกระเป๋าถ้าขายลุงโกโก้ (ทดสอบแมปเงิน): อุปกรณ์ที่ไม่ได้ใส่/ไม่ใช่ชุดสลับ + วัสดุ · ไม่นับยาและของใช้ (ยาคิดแยกตามราคาซื้อ)
      try { const p = window.__nc?.game?.player, W = window.NC && NC.GEAR, M = NC.MATERIALS || {}, S = NC.SQ || {};
        const sp = W && (W.sellPrice || W.priceOf); // ราคาขายของวันนี้ ไม่มีก็ใช้ราคาเต็ม (เหมือนหน้าขายของเกม)
        if (p && W && W.bag && sp && Array.isArray(p.bag)) {
          const worn = W.wornUids ? W.wornUids(p) : new Set(), set = new Set();
          for (const s of Array.isArray(p.wsets) ? p.wsets : []) if (s && s.copy) set.add(s.copy);
          let v = 0;
          for (const c of W.bag(p)) { if (worn.has(c.u) || set.has(c.u) || c.lk || c.bd || (W.noSale && W.noSale(c))) continue; v += +sp.call(W, c) || 0; }
          for (const [id, n] of Object.entries(p.mats || {})) { const m = M[id]; if (!(n > 0) || !m || m.noNpc) continue;
            let use = false; try { use = !!(S.bagUsable && S.bagUsable(id)); } catch (e) {} if (!use) v += (+m.price || 0) * n; }
          o.loot = String(Math.round(v)); } } catch (e) { }
      // ความทนของอุปกรณ์ที่ใส่อยู่ (ต่ำสุด %) → ถึงเกณฑ์ซ่อมให้กลับไปหาป๋าหมูหริ่ง
      try { const dv = Object.values(JSON.parse(NC.DurUI.sig().split('|')[0])); if (dv.length) o.dur = String(Math.round(Math.min(...dv))); } catch (e) { }
      o.dead = vis(q('#sq .win[data-sq=fallen]'));
      // ตายเพราะตัวอะไร: ตัวสุดท้ายที่ตีเราก่อนตาย (มอนตีศพไม่ได้ ค่านี้จึงไม่เปลี่ยนหลังตาย) ไม่มีก็ใช้บันทึกการตายของเกม
      // ไม่อ่านชื่อจากหน้าตายของเกม: ถ้าเกมไม่รู้ว่าใครตี หน้านั้นโชว์มอนตัวแรกในแมปแทน
      try { const g = window.__nc?.game, p = g && g.player, N = window.NC;
        if (N && p && (o.dead || p.dead > 0 || p.hp <= 0)) {
          const h = N.OnlineWorld && N.OnlineWorld.lastHit ? N.OnlineWorld.lastHit() : null, e = h && h.by && g.time - h.at <= 60 ? h.by : null;
          const k = e && N.AutoNonstop && N.AutoNonstop.killerOf ? N.AutoNonstop.killerOf(e) : null;
          const L = !e && N.AutoPremium && N.AutoPremium.fallLog ? N.AutoPremium.fallLog() : [], last = L[L.length - 1], f = last && Date.now() - last.at < 30000 ? last : null;
          const name = e ? (k && k.name) || e.name || e.type : f && f.name;
          if (name) o.killer = { name: String(name), lv: e && e.lv > 0 ? String(e.lv) : null, kind: (e ? k && k.kind : f.kind) || null }; } } catch (e) { }
      o.otherWin = wins.some(w => w.dataset.sq !== 'fallen');
      o.loading = !o.zone && !o.charSel && !o.server && !o.login && /\d+%/.test(document.body.innerText.slice(0, 400));
      // ผู้เล่นคนอื่นในแมปเดียวกัน (แชนแนลเดียวกัน · แยกคนในปาร์ตี้ออก) · อยู่ปาร์ตี้ไหม · แชนแนลที่อยู่ (ระบบย้าย CH)
      try { const R = window.NC && NC.Net && NC.Net.remotes, g = window.__nc?.game, W = window.NC && NC.OnlineWorld, s = W && W.snap && W.snap.self;
        const pid = s && s.party && s.party.id, pMems = new Set(), pNames = new Set();
        const addMem = m => { if (!m) return;
          if (typeof m === 'string') pMems.add(m);
          else { for (const k of ['id', 'uid', 'heroId', 'cid', 'playerId']) if (m[k] != null) pMems.add(String(m[k])); if (m.name) pNames.add(String(m.name)); } };
        const pObj = (s && s.party) || (NC.Party && NC.Party.state) || null;
        for (const m of (pObj && (pObj.members || pObj.list || pObj.roster)) || []) addMem(m);
        const isAlly = r => !!(pid && (
          (r.partyId != null && r.partyId === pid)
          || (r.party && r.party.id === pid)
          || (r.id != null && pMems.has(String(r.id)))
          || (r.uid != null && pMems.has(String(r.uid)))
          || (r.heroId != null && pMems.has(String(r.heroId)))
          || (r.name && pNames.has(String(r.name)))));
        if (R && g) { let n = 0, np = 0;
          for (const r of R.values()) if (r && r.map === g.mapId && !r.gwHide && !r.dd && !(r.dead > 0)) { if (isAlly(r)) np++; else n++; }
          o.others = String(n); o.partyHere = String(np); }
        o.inParty = !!pid; o.ch = window.NC && NC.OnlineChannels ? NC.OnlineChannels.current() : null; } catch (e) {}
      // เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว / หมดเวลารอบแข่ง (event bossRace "down" / "gone"): จำไว้ แอปจะได้ไม่ไปหาหรือยืนรอบอสที่ไม่อยู่แล้ว
      try { const O = window.NC && NC.Online; if (O && O.on && !window.__ncBossDownHook) { window.__ncBossDownHook = 1; window.__ncBossDown = window.__ncBossDown || {};
        O.on('event', ev => { try { if (ev && ev.type === 'bossRace' && (ev.phase === 'down' || ev.phase === 'gone') && ev.key)
          window.__ncBossDown[ev.key] = { boss: ev.boss, phase: ev.phase, t: Date.now(), ch: NC.OnlineChannels ? NC.OnlineChannels.current() : null }; } catch (e) {} }); } } catch (e) {}
      // บอสย่าน (ผู้ถูกรากสิง): เกมประกาศ "มีคนเห็น/มีข่าวว่า บอส แถว..." พร้อมแมปที่อยู่ (event rootBoss): จำไว้ แอปจะได้ไปแมปนั้นตรง ๆ ไม่ไล่ดูทีละแมป
      try { const W = NC.OnlineWorld; if (W && W.eventHooks && !window.__ncRootHook) { window.__ncRootHook = 1; window.__ncRootBoss = window.__ncRootBoss || {};
        W.eventHooks.push(ev => { try { if (ev && ev.type === 'rootBoss' && ev.boss)
          window.__ncRootBoss[ev.boss] = { out: !!ev.out, map: ev.mapId || '', zone: ev.zone || '', t: Date.now(), ch: NC.OnlineChannels ? NC.OnlineChannels.current() : null }; } catch (e) {} }); } } catch (e) {}
      // คลังร่วมไอดี (vault): ดัก event จากเซิร์ฟเวอร์ (เปิดคลัง / ฝากเหรียญ / ถอนเหรียญ) เพื่อแยกการโอนย้ายเงินออกจากรายจ่ายจริง
      try { const W = NC.OnlineWorld, pl = window.__nc?.game?.player;
        if (W && W.eventHooks && !window.__ncVaultHook) {
          window.__ncVaultHook = 1;
          const V = window.__ncVaultTrack = window.__ncVaultTrack || { hookAt: Date.now(), coins: null, seen: {}, moves: [] };
          W.eventHooks.push(ev => { try {
            if (!ev || ev.type !== 'vault' || ev.kind === 'close' || !ev.vault) return;
            const v = ev.vault;
            if (typeof v.coins === 'number' && Number.isFinite(v.coins)) V.coins = Math.round(v.coins);
            const curName = (window.__nc?.game?.player?.name || '').trim();
            const logs = Array.isArray(v.log) ? v.log : [];
            for (const l of logs) {
              if (!l || (l.op !== 'coinsIn' && l.op !== 'coinsOut')) continue;
              const coins = Math.round(+l.coins || 0), at = Math.round(+l.at || 0);
              if (coins <= 0 || at < V.hookAt - 2000) continue;
              if (l.hero && curName && String(l.hero).trim() !== curName) continue;
              const key = at + '|' + (l.hero || '') + '|' + l.op + '|' + coins;
              if (V.seen[key]) continue;
              V.seen[key] = 1;
              V.moves.push({ key, op: l.op, coins, vaultCoins: V.coins != null ? V.coins : 0, hero: l.hero ? String(l.hero) : null, at });
              if (V.moves.length > 50) V.moves.shift();
            }
          } catch (e) {} });
        }
        const VT = window.__ncVaultTrack;
        if (VT) {
          if (VT.coins != null) o.vaultCoins = VT.coins;
          if (VT.moves.length) o.vaultMoves = VT.moves.slice();
        }
      } catch (e) {}
      // จดหมาย (nc_mail_list / nc_mail_claim / nc_mail_claim_all): ดักผลตอบกลับแบบไม่ยิงคำสั่งเพิ่ม เพื่อแยกรายรับจากจดหมายออกจากดรอปมอน
      try { const O = window.NC && NC.Online;
        if (O && typeof O.rpc === 'function' && !O.rpc.__ncMail) {
          const M = window.__ncMailTrack = window.__ncMailTrack || { byId: {}, claims: [] };
          const origRpc = O.rpc;
          const wrapped = async function (method, params) {
            const res = await origRpc.apply(this, arguments);
            try {
              if (method === 'nc_mail_list' && res && Array.isArray(res.letters)) {
                for (const l of res.letters) {
                  if (!l || !l.letter_id) continue;
                  let g = 0;
                  for (const a of (Array.isArray(l.attachments) ? l.attachments : []))
                    if (a && a.type === 'gold') g += Math.round(+a.amount || 0);
                  M.byId[l.letter_id] = { g, m: String(l.letter_id).startsWith('market:'), c: !!l.claimable };
                }
              } else if (method === 'nc_mail_claim' && res && res.ok) {
                const id = params && params.letter_id ? String(params.letter_id) : '';
                const info = id ? M.byId[id] : null;
                if (info && info.c && info.g > 0) {
                  info.c = false;
                  M.claims.push({ key: 'mail:' + id, gold: info.g, marketGold: info.m ? info.g : 0, otherGold: info.m ? 0 : info.g, letters: 1, at: Date.now() });
                  if (M.claims.length > 50) M.claims.shift();
                }
              } else if (method === 'nc_mail_claim_all' && res && res.ok) {
                const list = Array.isArray(res.claimed) ? res.claimed : [];
                let g = 0, mg = 0, og = 0, n = 0, ids = [];
                for (const item of list) {
                  const id = typeof item === 'string' ? item : (item && (item.letter_id || item.id) ? String(item.letter_id || item.id) : '');
                  if (!id) continue;
                  const info = M.byId[id];
                  if (info && info.c && info.g > 0) {
                    info.c = false;
                    g += info.g; if (info.m) mg += info.g; else og += info.g; n++; ids.push(id);
                  }
                }
                if (g > 0) {
                  ids.sort();
                  M.claims.push({ key: 'mailall:' + Date.now() + ':' + ids.length + ':' + g, gold: g, marketGold: mg, otherGold: og, letters: n, at: Date.now() });
                  if (M.claims.length > 50) M.claims.shift();
                }
              }
            } catch (e) {}
            return res;
          };
          wrapped.__ncMail = 1;
          O.rpc = wrapped;
        }
        const MT = window.__ncMailTrack;
        if (MT && MT.claims.length) o.mailClaims = MT.claims.slice();
      } catch (e) {}
      // หนีบอส: บอสที่เห็นอยู่ใกล้ตัว (รหัสบอสจากตารางที่อ่านล่าสุด) · ประกาศว่าบอสย่านอยู่แมปไหน (30 นาทีล่าสุด แชนแนลนี้)
      try { const g = window.__nc?.game, ids = window.__ncBossIds, ch = window.NC && NC.OnlineChannels ? NC.OnlineChannels.current() : null;
        if (ids && g) o.bossNear = [...new Set((g.enemies || []).filter(e => e && !e.dead && !(e.hp <= 0)).map(e => ids.includes(e.type) ? e.type : ids.includes(e.stype) ? e.stype : null).filter(Boolean))];
        o.bossNews = Object.entries(window.__ncRootBoss || {}).filter(([, n]) => n && n.out && n.map && Date.now() - n.t < 30 * 60000 && String(n.ch) === String(ch))
          .map(([id, n]) => [id, String(n.map), (NC.MAPS && NC.MAPS[n.map] && NC.MAPS[n.map].name) || String(n.map)]); } catch (e) {}
      // บอสที่กำลังตีอยู่ (บอสทุกตัว ไม่ใช่แค่ในลิสต์ล่า/แมปฟาร์ม): เป้าที่ล็อกไว้ภายใน 8 วิ หรือบอสที่ยังไม่ตายอยู่ใกล้ตัว
      // (AUTO ของเกมตีบอสโดยไม่ได้ล็อกเป้าให้เสมอ: เดิมดูแค่เป้าที่ล็อก = ตีตาลูเมนอยู่แล้วแอปวาร์ปออก)
      // บอส = ป้ายบอสของเกม หรือรหัสอยู่ในตารางบอส (บอสแมป บอสดันเจี้ยน บอสเนื้อเรื่อง บอสย่าน ตารางบอสที่อ่านล่าสุด)
      try { const g = window.__nc?.game, p = g && g.player, N = window.NC, ids = window.__ncBossIds || [], es = (g && g.enemies) || [];
        const tabs = N ? [N.BOSSES, N.DUNGEON_BOSSES, N.STORY_BOSSES, N.RootBoss && N.RootBoss.B].filter(Boolean) : [];
        const isBoss = (e) => !e.dummy && !!(e.boss || e.s2Kind === 'boss' || ids.includes(e.type) || ids.includes(e.stype) || tabs.some(t => t[e.type] || t[e.stype]));
        const alive = (e) => e && es.includes(e) && !e.dead && e.hp > 0;
        const far = (e) => p ? Math.hypot(e.x - p.x, e.y - p.y) : 1e9;
        let t = g && g.target;
        if (!(alive(t) && isBoss(t) && g.time - (g.targetT || 0) < 8)) t = es.filter(e => alive(e) && isBoss(e) && far(e) < 900).sort((a, b) => far(a) - far(b))[0];
        if (t) { o.fightBoss = String(t.stype || t.type || 'boss'); o.fightBossName = String(t.name || (N && N.MONSTERS[t.type] || {}).name || o.fightBoss); } } catch (e) {}
      try { const M = window.NC && NC.MailWin; if (M && M.unclaimed) o.mailOpen = Math.max(0, +M.unclaimed() || 0); } catch (e) {}
      // ซานต้าต้องสาป (กิจกรรมล่าซานต้า): ยังไม่ตายอยู่ในแมปนี้ไหม · AUTO เล็งอยู่หรืออยู่ใกล้ตัวไหม · กล่องของวันนี้ครบแล้ว = ไม่นับ (เกมเลิกให้ไปตีก่อน)
      try { const g = window.__nc?.game, p = g && g.player, H = window.NC && NC.SantaHunt;
        if (g && p && H && H.on() && !H.full()) { const all = (g.enemies || []).filter(e => e && e.type === 'santa_hunt' && !e.dead && e.hp > 0), t = NC.Auto && NC.Auto.target;
          o.santaSeen = all.length > 0; o.santaFight = all.some(e => e === t || Math.hypot(e.x - p.x, e.y - p.y) < 900); } } catch (e) {}
      // ชนิดมอนในแมปนี้ที่ AUTO ของเกมตั้งไว้ไม่ตี (หน้าต่าง AUTO "เฉพาะชนิดที่เลือก") → แอปสั่งตีทุกชนิดอีกรอบ
      try { const A = window.NC && NC.Auto, g = window.__nc?.game, off = A && A.set && A.set.off;
        if (Array.isArray(off) && g && g.enemies) { const t = new Set(); for (const e of g.enemies) if (e && e.type && !e.dummy && off.includes(e.type)) t.add(e.type); o.skipMons = String(t.size); } } catch (e) {}
      // "บัฟค้างไว้" ในหน้าต่าง AUTO: บัฟที่เรียนแล้ว นอกแถบสกิล ที่ยังไม่ได้ติ๊ก (เรียนบัฟใหม่/ย้ายออกจากแถบ = เพิ่มขึ้นมา) → แอปติ๊กให้
      try { const A = window.NC && NC.Auto, p = window.__nc?.game?.player, k = A && A.set && A.set.keepBuffs;
        if (Array.isArray(k) && p && A.buffChoices && A.onBar) o.buffsOff = String(A.buffChoices(p).filter(id => !A.onBar(p, id) && !k.includes(id)).length); } catch (e) {}
      // ตัวละครหันซ้ายขวาอยู่กับที่ (AUTO ของเกม + สัตว์เลี้ยง): ของดรอปอายุไม่ถึง 20 วิ ที่อยู่ในระยะสัตว์เลี้ยง (600×0.9 = 540 วัดจากตำแหน่งของบนเซิร์ฟเวอร์)
      // AUTO ปล่อยให้สัตว์เลี้ยงเก็บ · เดินเข้าไปถึงขอบระยะ ของนั้นหลุดจากรายการ AUTO หันไปหาอย่างอื่น (มอนอีกฝั่ง หรือของอีกชิ้นที่ขอบระยะอีกด้าน)
      // พอเดินออกนอกระยะ ของชิ้นแรกกลับมาให้เก็บอีก = เดินกลับไปกลับมาอยู่กับที่ (ตัวยิงไกลฆ่ามอนห่าง ~500 ของเลยตกแถวขอบระยะพอดี)
      // แก้ที่ต้นเหตุ: มีสัตว์เลี้ยงที่ไปเก็บของได้ = ของอายุไม่ถึง 20 วิ เป็นของสัตว์เลี้ยงทุกระยะ (ไม่มีขอบให้เดินข้ามไปมา) ครบ 20 วิ AUTO ค่อยเดินไปเก็บที่เหลือ
      // ทำผ่านตัวกรอง NC.LootFilter.leaves ที่ AUTO ใช้ข้ามของอยู่แล้ว · เฉพาะตอน AUTO เลือกของ: ระหว่าง NC.updateLoot (ของเข้าตัวเมื่อเดินทับ/สัตว์เลี้ยงส่งมา) ไม่ยุ่ง
      // ตั้ง Premium ให้ตัวละครช่วยเก็บ/ให้สัตว์เลี้ยงเก็บอย่างเดียว = ไม่ยุ่ง
      // สำรอง: ยังเจออาการ (2.5 วิ: หันกลับไปมา/สลับเก็บของ-ไล่ 4 ครั้ง · เดินได้ไม่ถึง 80 · มีเก็บของ · ไม่ได้ตี) = ของรอบตัว 750 ไม่เดินไปเก็บ 20 วิ
      try { const O = window.__ncUnstick; if (O && (O.v || 0) < 4) { clearInterval(O.h); window.__ncUnstick = null; }
        if (!window.__ncUnstick && window.NC && NC.Auto && NC.Auto.set) { const U = window.__ncUnstick = { v: 4, n: 0, pet: 0, petOn: false, wait: 20000, petRare: false, buf: [], skip: new WeakMap(), born: new WeakMap(), last: 0 };
        const wrap = () => { const F = NC.LootFilter;
          if (typeof NC.updateLoot === 'function' && NC.updateLoot.__ncv !== 4) { const ou = NC.updateLoot; const wu = function () { NC.__ncInLoot = (NC.__ncInLoot || 0) + 1; try { return ou.apply(this, arguments); } finally { NC.__ncInLoot--; } }; wu.__ncv = 4; NC.updateLoot = wu; }
          if (!F || typeof F.leaves !== 'function' || F.leaves.__ncv === 4) return; const orig = F.leaves; // (บนตัวครอบรุ่นเก่าที่หน้าเว็บยังมีอยู่ก็ได้: ของมันหมดอายุเอง)
          const w = function (l) { try { if (l && !NC.__ncInLoot && NC.Auto.on) { const now = Date.now();
              if (U.skip.get(l) > now) return true;
              if (U.petOn && !(U.petRare && !l.mat)) { let b = U.born.get(l); if (!b) { b = now; U.born.set(l, b); U.pet++; } if (now - b < U.wait) return true; } } } catch (e) { }
            return orig.apply(this, arguments); }; w.__nc = 1; w.__ncv = 4; F.leaves = w; };
        U.h = setInterval(() => { try { const A = NC.Auto, S = A.set, g = window.__nc && window.__nc.game, p = g && g.player; if (!A || !S || !p) return; const now = Date.now(); wrap();
          const K = NC.PetInk, P = NC.AutoPremium; let care = null; try { care = P && P.has && P.has() && P.peek ? P.peek().care : null; } catch (e) { }
          U.petOn = !!(K && K.reach && K.reach() > 0) && !(care && (care.petLoot === 'help' || care.petLoot === 'only')); U.wait = ((care && care.petWait) || 20) * 1000; U.petRare = !!(care && care.petRare);
          if (!A.on || !S.loot) { U.buf.length = 0; return; }
          U.buf.push([now, p.x, p.y, p.face, A.state]); while (U.buf.length && now - U.buf[0][0] > 2500) U.buf.shift();
          let sw = 0, fl = 0, ln = 0, hit = false;
          for (let i = 0; i < U.buf.length; i++) { const b = U.buf[i]; if (b[4] === 'เก็บของ') ln++; if (b[4] === 'ตี') hit = true;
            if (i) { const a = U.buf[i - 1]; if (b[3] !== a[3]) fl++; if ((a[4] === 'เก็บของ') !== (b[4] === 'เก็บของ')) sw++; } }
          const a = U.buf[0], b = U.buf[U.buf.length - 1];
          if (U.buf.length >= 20 && !hit && ln >= 5 && (sw >= 4 || fl >= 4) && Math.hypot(b[1] - a[1], b[2] - a[2]) < 80 && now - U.last > 3000) {
            for (const l of g.loot || []) if (l && Math.hypot(l.x - p.x, l.y - p.y) < 750) U.skip.set(l, now + 20000);
            U.last = now; U.n++; U.buf.length = 0; }
        } catch (e) { } }, 100); }
        if (window.__ncUnstick) o.lootFlip = String(window.__ncUnstick.n); } catch (e) { }
      // ใบคูณ exp/job/drop ของร้านเพชร: [มีกี่ใบ, ใบที่ใช้อยู่เหลือกี่วินาที]
      try { const G = window.NC && NC.GemShop, pl = window.__nc?.game?.player;
        if (G && G.have && G.boostLeftMs && pl && G.state && G.state.open) { o.boost = {};
          for (const [k, id] of [['exp', 'gx_expx'], ['job', 'gx_jobx'], ['drop', 'gx_drop']]) o.boost[k] = [G.have(pl, id), Math.ceil(G.boostLeftMs(k) / 1000)]; } } catch (e) {}
      // DPS: ฟังเหตุการณ์ดาเมจที่เซิร์ฟเวอร์ส่งให้หน้าเกมอยู่แล้ว (ฟังอย่างเดียว ไม่ส่งอะไรกลับ) สะสมไว้ในหน้า แล้วส่งให้แอปทีละก้อนตอนอ่านจอ
      // เกมไม่บอกธาตุมากับดาเมจ: ใช้ธาตุของสกิล ไม่มีก็ธาตุอาวุธ · ดาเมจต่อเนื่องแยกตามที่เกมแยกสี (ไฟเผา เลือดไหล นอกนั้นพิษ)
      try { const N = window.NC;
        if (!(window.__ncDps && window.__ncDps.tap) && N && N.OnlineWorld && N.Online && N.Online.handlers) {
""" + DpsFeedJs + """
          const D = { b: fresh(), fresh, win: [], last: -1e9 }, hear = (ev) => { try { feed(D, ev); } catch (e) { } };
          D.tap = () => tap(hear); window.__ncDps = D;
        }
        const D = window.__ncDps;
        if (D && D.tap) D.tap(); // เกมต่อเซิร์ฟเวอร์ใหม่แล้วล้างตัวฟัง = ฟังใหม่
        if (D && (D.b.Damage > 0 || D.b.Misses > 0)) { const { el, sk, ...b } = D.b, now = performance.now(); let s = 0;
          for (const w of D.win) if (now - w[0] < 10000) s += w[1];
          o.dps = { ...b, Now: s / 10, Elements: Object.values(el), Skills: Object.values(sk) };
          D.b = D.fresh(); } } catch (e) { }

    """ + DungeonRoomJs + """

      return JSON.stringify(o);
    })()
    """;

    DpsStats? _dps;

    /// <summary>หลายส่วนของแอปอ่านจอได้ (ไม่ใช่แค่รอบหลัก): เก็บก้อนดาเมจไว้ก่อน จนรอบหลักมาหยิบ</summary>
    void KeepDps(JsonElement d)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (d.Deserialize<DpsStats>() is not { } got) return;
            got = got with { Since = now, Last = now, MaxHit = got.MaxHit == null ? null : got.MaxHit with { At = now }, MaxCrit = got.MaxCrit == null ? null : got.MaxCrit with { At = now } };
            _dps = _dps?.Merge(got) ?? got;
        }
        catch (JsonException) { }
    }

    public DpsStats? TakeDps() => Interlocked.Exchange(ref _dps, null);

    public async Task<Observation> ObserveAsync(CancellationToken ct)
    {
        string? minimized;
        JsonElement o;
        try
        {
            minimized = await WindowStateProblemAsync(ct);
            var json = await EvalAsync<string>(ObserveJs, ct);
            o = JsonDocument.Parse(json!).RootElement;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentNullException || IsDeadLink(ex, ct))
        {
            var why = ex is OperationCanceledException ? "หน้าเกมไม่ตอบ" : ex.Message;
            return new Observation { Screen = GameScreen.Blocked, Unreadable = true, BlockReason = "อ่านหน้าเกมไม่ได้: " + why };
        }

        string? Str(string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool B(string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        if (o.TryGetProperty("dps", out var dps) && dps.ValueKind == JsonValueKind.Object) KeepDps(dps);

        if (!(Str("url") ?? "").Contains("nightcamp"))
            return new Observation { Screen = GameScreen.Blocked, BlockReason = "แท็บที่เชื่อมอยู่ไม่ใช่หน้าเกม" };
        // ถูกย่อ: เกมยังเล่นต่อ (เปิดเบราว์เซอร์แบบไม่พักหน้าเกม) อ่านจอตามปกติ ไม่เปิดหน้าต่างขึ้นมาทับงานผู้ใช้จนกว่าจะต้องกด (EnsureInputAllowed)
        // (เจ้าของ 16 ธ.ค. 2026: เดิมย่อแล้วแอปหยุดทั้งหมด ตัวละครฟาร์มต่อจนกระเป๋าหนัก 90% AUTO หยุดแล้วตาย)
        bool mini = minimized != null;
        if (!mini && Str("vis") == "hidden")
            return new Observation { Screen = GameScreen.Blocked, BlockReason = "แท็บเกมถูกซ่อน (สลับแท็บหรือย่อหน้าต่าง)" };
        if (!mini && o.GetProperty("w").GetInt32() < _s.MinViewportWidth && !await WidenWindowAsync(ct))
            return new Observation { Screen = GameScreen.Blocked, BlockReason = $"หน้าต่างเกมแคบกว่า {_s.MinViewportWidth}px" };

        var zone = Str("zone");
        var (hp, hpMax) = Pair(Str("hp"));
        if (Int(Str("hpTop")) is { } top && top > 0 && hpMax is { } full && top < full) hpMax = top;
        var (wt, wtMax) = Pair(Str("wt"));
        GameScreen screen =
            B("dead") ? GameScreen.Dead :
            B("summary") ? GameScreen.Summary :
            B("server") ? GameScreen.ServerSelect :
            B("login") ? GameScreen.Login :
            B("charSel") || B("srvDown") ? GameScreen.CharacterSelect :
            zone != null && hp != null ? GameScreen.InGame :
            B("loading") ? GameScreen.Loading :
            GameScreen.Unknown;

        return new Observation
        {
            Screen = screen,
            Minimized = mini,
            MapName = Str("mapTitle") ?? zone,
            MapId = Str("mapId"),
            CharName = Str("name"),
            SelectedCharacter = Str("selected"),
            EnteringGame = o.TryGetProperty("csBusy", out var csb) && csb.ValueKind == JsonValueKind.True,
            EnteringNote = Str("csMsg"),
            ServerDown = (o.TryGetProperty("srvDown", out var sdn) && sdn.ValueKind == JsonValueKind.True)
                         || (screen == GameScreen.ServerSelect && ServerUnderMaintenance(Str("ssText"), _s.Server)),
            ServerName = Str("srv"),
            CharacterNames = o.TryGetProperty("chars", out var chars) && chars.ValueKind == JsonValueKind.Array && chars.GetArrayLength() > 0
                ? chars.EnumerateArray().Select(c => c.GetString() ?? "").ToList() : null,
            Level = Int(Str("lv")),
            Hp = hp,
            HpMax = hpMax,
            Gold = Long(Str("coins")),
            VaultCoins = o.TryGetProperty("vaultCoins", out var vc) && vc.ValueKind == JsonValueKind.Number ? vc.GetInt64() : null,
            VaultMoves = o.TryGetProperty("vaultMoves", out var vm) && vm.ValueKind == JsonValueKind.Array && vm.GetArrayLength() > 0
                ? [.. vm.EnumerateArray().Select(x => new VaultCoinMove(
                    x.GetProperty("key").GetString() ?? "",
                    x.GetProperty("op").GetString() ?? "",
                    x.GetProperty("coins").GetInt64(),
                    x.GetProperty("vaultCoins").GetInt64(),
                    x.TryGetProperty("hero", out var hr) && hr.ValueKind == JsonValueKind.String ? hr.GetString() : null,
                    x.GetProperty("at").GetInt64()))] : null,
            MailClaims = o.TryGetProperty("mailClaims", out var mc) && mc.ValueKind == JsonValueKind.Array && mc.GetArrayLength() > 0
                ? [.. mc.EnumerateArray().Select(x => new MailCoinClaim(
                    x.GetProperty("key").GetString() ?? "",
                    x.GetProperty("gold").GetInt64(),
                    x.GetProperty("marketGold").GetInt64(),
                    x.GetProperty("otherGold").GetInt64(),
                    x.GetProperty("letters").GetInt32(),
                    x.TryGetProperty("at", out var atp) && atp.ValueKind == JsonValueKind.Number ? atp.GetInt64() : 0))] : null,
            Kills = Long(Str("kills")),
            BossKills = o.TryGetProperty("bossKills", out var bks) && bks.ValueKind == JsonValueKind.Array
                ? bks.EnumerateArray().ToDictionary(x => x[0].GetString() ?? "", x => new BossKill(x[2].GetString() ?? "", x[1].GetInt32())) : null,
            Weight = wt,
            WeightMax = wtMax,
            ExpPercent = ExpMax(Str("xp")) ? 100 : Exp(Str("xp")),
            ExpMax = ExpMax(Str("xp")),
            JobLevel = Int(Str("jobLv")),
            JobPercent = o.TryGetProperty("jobPct", out var jpc) && jpc.ValueKind == JsonValueKind.Number ? jpc.GetDouble() : null,
            JobMax = B("jobMax"),
            AutoOn = B("auto"),
            AutoSkipsHere = Int(Str("skipMons")),
            AutoBuffsOff = Int(Str("buffsOff")),
            RedPotions = Int(Str("red")),
            RedBySize = o.TryGetProperty("reds", out var reds) && reds.ValueKind == JsonValueKind.Object
                ? reds.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()) : null,
            Vit = Int(Str("vit")),
            Int = Int(Str("int")),
            SpMax = Int(Str("spmax")),
            BluePotions = Int(Str("blue")),
            BlueBySize = o.TryGetProperty("blues", out var blues) && blues.ValueKind == JsonValueKind.Object
                ? blues.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()) : null,
            LootValue = Long(Str("loot")),
            KilledBy = o.TryGetProperty("killer", out var kl) && kl.ValueKind == JsonValueKind.Object && kl.GetProperty("name").GetString() is { Length: > 0 } kn
                ? new KillerInfo(kn.Length > 60 ? kn[..60] : kn, Int(kl.GetProperty("lv").GetString()), kl.GetProperty("kind").GetString()) : null,
            MinDurability = Int(Str("dur")),
            LootFlipFixes = Int(Str("lootFlip")),
            WindowOpen = screen == GameScreen.InGame && B("otherWin"),
            OthersOnMap = Int(Str("others")),
            PartyOnMap = Int(Str("partyHere")) ?? 0,
            PageUpSeconds = o.TryGetProperty("up", out var upv) && upv.ValueKind == JsonValueKind.Number ? upv.GetInt64() : null,
            BossesNear = o.TryGetProperty("bossNear", out var bn) && bn.ValueKind == JsonValueKind.Array ? [.. bn.EnumerateArray().Select(x => x.GetString() ?? "")] : null,
            FightingBoss = Str("fightBoss"),
            FightingBossName = Str("fightBossName"),
            SantaSeen = B("santaSeen"),
            MailOpen = o.TryGetProperty("mailOpen", out var mo) && mo.TryGetInt32(out var mon) ? mon : null,
            SantaFight = B("santaFight"),
            Room = ParseRoom(o),
            BossNews = o.TryGetProperty("bossNews", out var bw) && bw.ValueKind == JsonValueKind.Array
                ? [.. bw.EnumerateArray().Select(x => new BossSpotNews(x[0].GetString() ?? "", x[1].GetString() ?? "", x[2].GetString() ?? ""))] : null,
            InParty = B("inParty"),
            Channel = Str("ch"),
            Boosts = o.TryGetProperty("boost", out var bst) && bst.ValueKind == JsonValueKind.Object
                ? bst.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 2)
                    .ToDictionary(p => p.Name, p => new BoostInfo(p.Value[0].GetInt32(), p.Value[1].GetInt32())) : null,
        };
    }

    // ---------- Season Pass ----------

    /// <summary>
    /// ทุกข้อของ Season Pass พร้อมความคืบหน้า (NC.SeasonPass = ข้อมูลเดียวกับหน้า Season Pass ในร้านไอเทม) · อ่านอย่างเดียว
    /// ยังไม่เคยเปิดหน้านั้น = ขอตารางซีซันจากเซิร์ฟเวอร์ก่อน (คำขอเดียวกับที่หน้านั้นขอ)
    /// </summary>
    public async Task<SeasonInfo?> ReadSeasonAsync(CancellationToken ct)
    {
        var json = await EvalAsync<string>("""
            (async () => {
              const S = window.NC && NC.SeasonPass; if (!S) return '';
              // (ความคืบหน้าในตารางของเกมไม่อัปเดตเอง: ขอจากเซิร์ฟเวอร์ใหม่ทุกครั้งที่อ่าน ไม่งั้นทำครบแล้วแอปยังเห็น 0)
              try { await S.load(); } catch (e) {}
              if (!S.on()) return '';
              const MAT = NC.MATERIALS || {}, IT = NC.ITEMS || {};
              const rw = (r) => (r || []).map(x => x.type === 'gold' ? (x.amount || 0).toLocaleString('en-US') + ' ทอง'
                : x.type === 'gems' ? (x.amount || 0) + ' เพชร'
                : (x.name_th || (MAT[x.itemId] || IT[x.itemId] || {}).name || x.itemId || x.type) + ((x.qty || 0) > 1 ? ' ×' + x.qty : '')).join(' + ');
              const steps = S.steps(Date.now()).map(s => ({ no: s.no, kind: (s.quest && s.quest.kind) || '', words: s.words || S.questWords(s.quest) || '',
                have: Math.floor(s.have || 0), need: Math.floor(s.need || 0), open: !!s.open, done: !!s.done,
                claim: s.freeState === 'claim' || s.premiumState === 'claim', reward: rw(s.free) }));
              return JSON.stringify({ title: S.title() || '', end: S.endAt() || 0, premium: !!S.premium(), steps });
            })()
            """, ct, awaitPromise: true);
        if (string.IsNullOrEmpty(json)) return null;
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        var steps = r.GetProperty("steps").EnumerateArray().Select(s => new SeasonStep(
            s.GetProperty("no").GetInt32(), s.GetProperty("kind").GetString() ?? "", s.GetProperty("words").GetString() ?? "",
            s.GetProperty("have").GetInt32(), s.GetProperty("need").GetInt32(), s.GetProperty("open").GetBoolean(), s.GetProperty("done").GetBoolean(),
            s.GetProperty("claim").GetBoolean(), s.GetProperty("reward").GetString() ?? "")).ToList();
        var end = r.GetProperty("end").GetDouble();
        return new SeasonInfo(r.GetProperty("title").GetString() ?? "", end > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)end) : null,
            r.GetProperty("premium").GetBoolean(), steps);
    }

    /// <summary>กดรับรางวัลข้อนี้ (ฟังก์ชันเดียวกับปุ่ม "รับ" ในหน้า Season Pass) แล้วรอเซิร์ฟเวอร์ตอบ</summary>
    async Task<CommandResult> ClaimSeason(ClaimSeasonCmd c, CancellationToken ct)
    {
        var ok = await EvalAsync<bool>($$"""
            (async () => {
              const S = window.NC && NC.SeasonPass; if (!S || !S.on()) return false;
              const s = S.step({{c.No}}, Date.now()); if (!s || !(s.freeState === 'claim' || s.premiumState === 'claim')) return false;
              try { return !!(await S.claim({{c.No}})); } catch (e) { return false; }
            })()
            """, ct, awaitPromise: true);
        return ok ? CommandResult.Success("รับแล้ว") : CommandResult.Fail("เกมไม่ให้รับ (อาจรับไปแล้ว หรือรางวัลต้องเลือกเอง)");
    }

    /// <summary>ปิดเบราว์เซอร์เกม รอให้ปิดจริง แล้วเปิดใหม่ + เกาะแท็บเกม (ReconnectingCdp เปิดเบราว์เซอร์เองเมื่อช่องเชื่อมหลุด)</summary>
    async Task<CommandResult> RestartBrowser(CancellationToken ct)
    {
        if (!await EdgeLauncher.CloseAsync(_s.CdpPort, ct)) return CommandResult.Fail("ปิดเบราว์เซอร์ไม่ลง");
        await Wait(1500, ct); // ให้โปรไฟล์ปลดล็อกก่อนเปิดใหม่
        for (int i = 0; i < 3; i++)
        {
            try
            {
                if (await EvalAsync<bool>("location.href.includes('nightcamp')", ct)) return CommandResult.Success("ปิดแล้วเปิดใหม่");
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            await Wait(3000, ct);
        }
        return CommandResult.Fail("ปิดแล้ว แต่เปิดใหม่ไม่ขึ้น (แอปจะลองเปิดเองรอบถัดไป)");
    }

    async Task<string?> WindowStateProblemAsync(CancellationToken ct)
    {
        try
        {
            var r = await _cdp.SendAsync("Browser.getWindowForTarget", null, ct);
            var state = r.GetProperty("bounds").GetProperty("windowState").GetString();
            return state == "minimized" ? "หน้าต่างเกมถูกย่ออยู่" : null;
        }
        catch (CdpException) { return null; }
    }

    // ---------- commands ----------

    public async Task<CommandResult> ExecuteAsync(GameCommand command, CancellationToken ct)
    {
        try
        {
            return command switch
            {
                SelectServerCmd c => await SelectServer(c, ct),
                SubmitLoginCmd => await SubmitLogin(ct),
                OpenServerListCmd => await OpenServerList(ct),
                ReloadPageCmd => await EvalAsync<bool>("(setTimeout(() => location.reload(), 50), true)", ct)
                    ? CommandResult.Success() : CommandResult.Fail("รีโหลดไม่ได้"),
                RestartBrowserCmd => await RestartBrowser(ct),
                ClaimSeasonCmd c => await ClaimSeason(c, ct),
                LifeWorkCmd c => await LifeWork(c, ct),
                LifeStopCmd => await LifeStop(ct),
                NextCharacterCmd c => await SelectCharacter(c, ct),
                EnterGameCmd c => await EnterGame(c, ct),
                DismissSummaryCmd => await DismissSummary(ct),
                CloseWindowsCmd => await CloseWindows(ct),
                ReturnToCampCmd => await ClickSelector("#sq .win[data-sq=fallen] [data-a=go]", ct)
                    ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นปุ่มกลับค่าย"),
                BuySuppliesCmd => await GoShopNow(ct),
                DrinkPotionCmd => await ClickSelector("#sq [data-a=pot1]", ct)
                    ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นช่องยาแดง"),
                RestCmd => await ClickSelector("#sq [data-a=rest]", ct)
                    ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นปุ่มพักฟื้น"),
                SetAutoCmd c => await SetAuto(c, ct),
                WearSetCmd c => await WearSet(c, ct),
                SetArtsCmd c => await SetArts(c, ct),
                PressArtsCmd c => await PressArts(c, ct),
                SetAutoPotionCmd c => await SetAutoPotion(c, ct),
                ShopTripCmd c => await ShopTripAndPost(c.Plan, ct),
                MarketPostCmd c => await MarketPostTrip(c, ct),
                SellPicksCmd c => await SellPicksTrip(c, ct),
                CheckStoreCmd c => await CheckStore(c, ct),
                MailCmd c => await Mail(c, ct),
                LootDropsCmd c => await LootDrops(c, ct),
                DailyCmd c => await Daily(c, ct),
                BuildCmd c => await Build(c, ct),
                SelectAllMonstersCmd => await SelectAllMonsters(ct),
                ApplyGameAutoCmd c => await ApplyGameAuto(c.Config, ct),
                SetAutoSpPotionCmd c => await SetAutoSp(c, ct),
                ChangeChannelCmd c => await ChangeChannel(c, ct),
                WarpToFriendCmd c => await WarpToFriend(c, ct),
                UseBoostCmd c => await UseBoost(c, ct),
                WalkToCampCmd c => await WalkToCamp(c, ct),
                WarpToCampCmd c => await Travel(new TravelCmd(c.Camp, true, null, null), ct, warpOnly: true),
                // แมปที่รู้รหัส (แมปบอส/ชั้นดันเจี้ยน) หรือแมปพิเศษไม่มีโซนในแผนที่ (Region ว่าง): ใช้ระบบเส้นทางของเกมตรง ๆ
                TravelCmd c when c.Map.Id is { Length: > 0 } || string.IsNullOrEmpty(c.Map.Region) => await TravelById(c, ct),
                TravelCmd c => await Travel(c, ct),
                HuntBossCmd c => await HuntBoss(c, ct),
                EnterDungeonCmd c => await EnterDungeon(c, ct),
                OpenDungeonChestCmd => await OpenDungeonChest(ct),
                LeaveDungeonCmd => await LeaveDungeon(ct),
                ClaimNightmareBoxCmd => await ClaimNightmareBox(ct),
                _ => CommandResult.Fail("ไม่รู้จักคำสั่ง"),
            };
        }
        catch (InputBlockedException ex) { return CommandResult.Fail("หยุดกด: " + ex.Message); }
        catch (CdpException ex) { return CommandResult.Fail("CDP: " + ex.Message); }
        catch (Exception ex) when (IsDeadLink(ex, ct)) { return CommandResult.Fail("หน้าเกมไม่ตอบ"); }
    }

    /// <summary>ช่องเชื่อมกับหน้าเกมตาย/ไม่ตอบในเวลา (ไม่ใช่ผู้ใช้กดหยุด)</summary>
    static bool IsDeadLink(Exception ex, CancellationToken ct) => !ct.IsCancellationRequested
        && ex is CdpException or OperationCanceledException or System.Net.WebSockets.WebSocketException or HttpRequestException or ObjectDisposedException;

    /// <summary>
    /// แอปอ่านจอเกมจากข้อความภาษาไทย: เบราว์เซอร์ใหม่ที่ตั้งภาษาอังกฤษไว้ให้สลับเกมเป็นไทยก่อน (เกมจำไว้เอง)
    /// </summary>
    async Task EnsureThai(CancellationToken ct)
    {
        if (await EvalAsync<string>("document.documentElement.lang || ''", ct) == "th") return;
        if (await ClickSelector("button[data-lang=th], [data-a=lang][data-l=th]", ct)) await Pause(ct);
    }

    async Task<CommandResult> SelectServer(SelectServerCmd c, CancellationToken ct)
    {
        await EnsureThai(ct);
        // หน้าต่างเลือกเซิร์ฟเวอร์ที่ลอยอยู่ข้างบน (ถ้ามี) ไม่งั้นหน้าแรกเต็มจอ (.ss-root อยู่นอก #sq)
        var scope = await EvalAsync<bool>("(() => { const w = document.querySelector('#sq .win[data-p=server]'); return !!w && w.getBoundingClientRect().width > 0; })()", ct)
            ? "#sq .win[data-p=server]" : ".ss-root";
        // หน้าการ์ด (Season 2): หาชื่อในการ์ดเท่านั้น แถบบนสุดของหน้ามีป้ายชื่อเซิร์ฟเวอร์ที่อยู่ตอนนี้ด้วย (กดแล้วแค่เปิดหน้านี้ซ้ำ)
        var cards = scope == ".ss-root" && await EvalAsync<bool>("!!document.querySelector('.ss-root .ss-cards .ss-card')", ct);
        if (!await ClickRegex("^" + Regex.Escape(c.Server) + "$", ct, cards ? ".ss-root .ss-card .ss-nm" : scope + " *"))
            return CommandResult.Fail("ไม่เห็นการ์ดเซิร์ฟเวอร์ " + c.Server);
        await Pause(ct);
        // อยู่อีกเซิร์ฟเวอร์แล้วเลือกการ์ดอื่น ปุ่มเปลี่ยนเป็น "ย้ายไปเซิร์ฟเวอร์นี้"
        if (!await ClickRegex("^(Enter game|เข้าเกม|เข้าเล่น|ย้ายไปเซิร์ฟเวอร์นี้|Move to this server)$", ct, scope + " button"))
            return CommandResult.Fail("ไม่เห็นปุ่มเข้าเกมในหน้าเลือกเซิร์ฟเวอร์");
        return CommandResult.Success();
    }

    async Task<CommandResult> OpenServerList(CancellationToken ct)
    {
        await CloseWindows(ct); // หน้าต่างสมัคร/เข้าสู่ระบบบังปุ่มเซิร์ฟเวอร์อยู่
        return await ClickSelector(".cs-root .cs-srv", ct) ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นปุ่มเปลี่ยนเซิร์ฟเวอร์");
    }

    async Task<CommandResult> SubmitLogin(CancellationToken ct)
    {
        await EnsureThai(ct);
        // Character-select page without a session shows "เข้าสู่ระบบ" in the account box first.
        if (!await IsVisibleText("#sq .tab", "เข้าสู่ระบบ", ct))
        {
            await ClickRegex("^เข้าสู่ระบบ$", ct, "#sq button, #sq .bt, .cs-acct button");
            await Pause(ct);
        }
        await ClickRegex("^เข้าสู่ระบบ$", ct, "#sq .tab");
        await Pause(ct);
        // Focus the password box: Chromium only exposes autofilled values to the page after a user gesture.
        await ClickSelector("#sq input[type=password]", ct);
        await Pause(ct);
        var filled = await EvalAsync<bool>("""
            (() => { const v = e => e && e.getBoundingClientRect().width > 0;
              const pw = [...document.querySelectorAll('#sq input[type=password]')].find(v);
              // ช่องอีเมลของเกมไม่มีแอตทริบิวต์ type ([type=text] จับไม่ได้) จึงดูจากชนิดจริงของช่อง
              const em = [...document.querySelectorAll('#sq input')].filter(e => e.type === 'email' || e.type === 'text').find(v);
              return !!pw && pw.value.length > 0 && !!em && em.value.length > 0; })()
            """, ct);
        if (!filled) return CommandResult.Fail("ยังไม่ได้ล็อกอินเกม: ล็อกอินเองในหน้าต่างเบราว์เซอร์ที่แอปเปิดไว้ (ครั้งแรกครั้งเดียว) แล้วแอปจะทำต่อเอง");
        // ข้อความ "รหัสผ่านไม่ถูกต้อง" ค้างจากรอบก่อน: กดซ้ำในหน้าเดิมก็ไม่ผ่าน · รีเฟรชก่อน
        if (await LoginRejected(ct)) return await ReloadAfterRejectedLogin(ct);
        if (!await ClickRegex("^ตกลง$", ct, "#sq button")) return CommandResult.Fail("ไม่เห็นปุ่มตกลง");
        // เกมตอบ "อีเมลหรือรหัสผ่านไม่ถูกต้อง" ทั้งที่เบราว์เซอร์กรอกให้ถูกแล้ว: รีเฟรชหน้า แล้วรอบถัดไปกดตกลงใหม่ (ไม่พิมพ์อะไรลงช่อง)
        for (int i = 0; i < 16; i++)
        {
            await Wait(500, ct);
            if (await LoginRejected(ct)) return await ReloadAfterRejectedLogin(ct);
            if (!await IsVisibleText("#sq .tab", "เข้าสู่ระบบ", ct)) break;
        }
        return CommandResult.Success();
    }

    /// <summary>หน้าต่างเข้าสู่ระบบขึ้นข้อความว่าอีเมล/รหัสผ่านไม่ถูกต้อง</summary>
    Task<bool> LoginRejected(CancellationToken ct) => EvalAsync<bool>("""
        (() => { const w = [...document.querySelectorAll('#sq .win')].find(w => !w.closest('[hidden]') && w.getBoundingClientRect().width > 0
            && (w.querySelector('.tb')?.textContent || '').trim().startsWith('เข้าสู่ระบบ'));
          return !!w && /รหัสผ่านไม่ถูกต้อง/.test(w.innerText || ''); })()
        """, ct);

    async Task<CommandResult> ReloadAfterRejectedLogin(CancellationToken ct)
    {
        await EvalAsync<bool>("(setTimeout(() => location.reload(), 50), true)", ct);
        await Wait(8000, ct); // รอหน้าโหลดใหม่ให้เสร็จก่อนรอบถัดไป
        return CommandResult.Fail("เกมบอกว่าอีเมลหรือรหัสผ่านไม่ถูกต้อง: รีเฟรชหน้าแล้ว จะกดตกลงใหม่");
    }

    /// <summary>
    /// หน้าเลือกเซิร์ฟเวอร์: แถวของเซิร์ฟเวอร์เรามีป้าย "ปิดปรับปรุง" (เช่น "Stardust ใหม่ ปิดปรับปรุง เล่นล่าสุด")
    /// ดูเฉพาะข้อความไทยหลังชื่อ ก่อนชื่อเซิร์ฟเวอร์ถัดไป (ภาษาอังกฤษ) จะได้ไม่ไปจับป้ายของแถวอื่น
    /// </summary>
    public static bool ServerUnderMaintenance(string? listText, string server) =>
        !string.IsNullOrEmpty(listText) && !string.IsNullOrWhiteSpace(server)
        && Regex.IsMatch(listText, Regex.Escape(server.Trim()) + "[^A-Za-z]{0,40}?ปิดปรับปรุง(?!อยู่)", RegexOptions.IgnoreCase);

    async Task<CommandResult> SelectCharacter(NextCharacterCmd c, CancellationToken ct)
    {
        // เกม Season 2: กดป้ายชื่อเหนือหัวตัวที่ต้องการตรง ๆ (ไม่ต้องกด → ไล่ทีละตัว)
        if (c.Want is { } w && await ClickRegex("^" + Regex.Escape(w) + "$", ct, ".cs-root .cs-plates .cs-plate b")) return CommandResult.Success();
        return await Key("ArrowRight", ct);
    }

    async Task<CommandResult> EnterGame(EnterGameCmd c, CancellationToken ct)
    {
        var name = await EvalAsync<string>("(document.querySelector('.cs-root .cs-bar:not([hidden]) .cs-name') || document.querySelector('.cs-card-name'))?.textContent.trim() ?? ''", ct);
        if (name != c.Character) return CommandResult.Fail($"แผงขวาเป็น {name} ไม่ใช่ {c.Character}");
        // เกม Season 2: หน้าเลือกตัวอยู่นอก #sq (.cs-root ใต้ body) ปุ่มเข้าเล่นคือ .cs-play
        if (!await ClickSelector(".cs-root .cs-play", ct) && !await ClickRegex("^เข้าเล่น$", ct, "#sq button")) return CommandResult.Fail("ไม่เห็นปุ่มเข้าเล่น");
        return CommandResult.Success();
    }

    async Task<CommandResult> DismissSummary(CancellationToken ct)
    {
        if (await ClickRegex("^เยี่ยม", ct, "#sq button")) return CommandResult.Success();
        await Key("Escape", ct);
        return CommandResult.Success("กด Esc แทน");
    }

    /// <summary>การ์ดแจ้งเตือนมุมจอ (คำขอเป็นเพื่อน ฯลฯ): กด Esc ไม่ปิด ต้องกด "ไว้ทีหลัง ×" · ไม่กดรับ/ไม่รับแทนผู้เล่น</summary>
    const string NotifyLater = "#sq [data-sq=notify] [data-nn=later]";
    /// <summary>ปุ่ม × ที่แถบหัวหน้าต่าง</summary>
    const string WindowCloseBtn = "#sq .win [data-sqb=close], .kw-panel:not([hidden]) .kw-x";

    async Task<CommandResult> CloseWindows(CancellationToken ct)
    {
        var seen = await OpenWindowNames(ct);
        // การ์ดแจ้งเตือนก่อน: กด Esc ตอนมีแค่การ์ด เกมจะเปิดหน้าเมนูขึ้นมาแทน (เคยกด Esc วนอยู่ครึ่งชั่วโมง ไม่ไปร้าน ไม่กลับไปฟาร์ม)
        for (int i = 0; i < 5 && await ClickSelector(NotifyLater, ct); i++) await Pause(ct);
        // กด Esc เฉพาะตอนมีหน้าต่างเปิดอยู่ (ทีละบาน) · ไม่มีอะไรเปิดแล้วกด Esc เกมจะเปิดหน้าเมนูขึ้นมาแทน
        for (int i = 0; i < 3 && await AnyWindowOpen(ct); i++)
        {
            await Key("Escape", ct);
            await Pause(ct);
        }
        // Esc ไม่ปิด: กดปุ่ม × ของหน้าต่างนั้นเอง
        for (int i = 0; i < 3 && await AnyWindowOpen(ct) && await ClickSelector(WindowCloseBtn, ct); i++) await Pause(ct);
        if (await AnyWindowOpen(ct)) return CommandResult.Fail($"ปิดไม่ได้ทั้ง Esc และปุ่มปิด: {await OpenWindowNames(ct)}");
        return CommandResult.Success(seen.Length > 0 ? seen : null);
    }

    /// <summary>ชื่อหน้าต่างที่เปิดอยู่ (จดลงบันทึก ไว้ดูว่าอะไรค้าง)</summary>
    async Task<string> OpenWindowNames(CancellationToken ct) => await EvalAsync<string>("""
        (() => [...document.querySelectorAll('#sq .win, .kw-panel')].filter(w => !w.closest('[hidden]') && w.getBoundingClientRect().width > 0)
          .map(w => (w.querySelector('.tb, .kw-title') || w).textContent.replace(/\s+/g, ' ').trim().slice(0, 60) || w.dataset.sq || w.id || '?').join(' | '))()
        """, ct) ?? "";

    async Task<CommandResult> SelectAllMonsters(CancellationToken ct)
    {
        if (!await OpenAutoWindow(ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดหน้าต่าง AUTO ไม่ได้"); }
        bool ok = await ClickAuto("[data-af][data-all=on]", ct);
        await CloseWindows(ct);
        return ok ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นปุ่มเลือกมอนทั้งหมด");
    }

    async Task<CommandResult> SetAuto(SetAutoCmd c, CancellationToken ct)
    {
        if (c.On && c.WarpBack is { } wb)
        {
            var r = await EnsurePremiumWarpBack(wb, ct);
            if (!r.Ok) return r;
        }
        if (await AutoIsOn(ct) == c.On) return CommandResult.Success("สถานะตรงอยู่แล้ว");
        await CloseWindows(ct);
        if (await PressAutoAsync(c.On, ct)) return CommandResult.Success();
        if (c.On && await EvalAsync<bool>("(() => { const g = window.__nc && window.__nc.game; return !!(g && NC.Auto && NC.Auto.nothingHere && NC.Auto.nothingHere(g.mapId)); })()", ct))
            return CommandResult.Fail("แมปนี้ไม่มีมอน (กด Z ที่นี่เกมจะเปิด AUTO เควสแทน) · ไม่กด");
        return CommandResult.Fail(c.On ? "กด Z แล้ว AUTO ไม่เปิด" : "กด Z แล้ว AUTO ไม่ปิด");
    }

    /// <summary>
    /// เปิด/ปิด AUTO ด้วยปุ่ม Z ของเกม (ไม่คลิกปุ่มบนจอ) · กดแล้วรอจอเปลี่ยนสูงสุด 2 วิ ก่อนเช็ก
    /// (เช็กทันทีแล้วกดซ้ำจะไปสลับกลับ) ลองได้ 3 ครั้ง
    /// </summary>
    async Task<bool> PressAutoAsync(bool want, CancellationToken ct)
    {
        // เกมเวอร์ชันใหม่: Z ตอน AUTO เควส/อาชีพเสริมทำงาน = ปิดตัวนั้น (ไม่เปิด AUTO ฟาร์ม) และ Z บนแมปไม่มีมอน (ค่าย)
        // = เริ่ม AUTO เควส (เดินไปทำเควส/ตัดไม้ขุดแร่) · แอปหยุดตัวที่ค้างก่อน และไม่กด Z บนแมปไม่มีมอน
        await StopQuestAuto(ct);
        if (want && await EvalAsync<bool>("(() => { const g = window.__nc && window.__nc.game; return !!(g && NC.Auto && NC.Auto.nothingHere && NC.Auto.nothingHere(g.mapId)); })()", ct))
            return false;
        bool now = await AutoIsOn(ct);
        for (int tryNo = 0; tryNo < 3 && now != want; tryNo++)
        {
            await Key("z", ct);
            for (int w = 0; w < 8 && now != want; w++)
            {
                await Wait(250, ct);
                now = await AutoIsOn(ct);
            }
            if (await StopQuestAuto(ct)) return false; // Z ไปเริ่ม AUTO เควสแทน: หยุดแล้วถือว่าเปิดไม่สำเร็จ
        }
        return now == want;
    }

    /// <summary>AUTO เควส / AUTO อาชีพเสริม (NC.QuestAuto) เปิดค้าง = หยุด · แอปฟาร์มอยู่ ห้ามให้มันพาตัวละครเดินไปที่อื่น</summary>
    async Task<bool> StopQuestAuto(CancellationToken ct) =>
        await EvalAsync<bool>("(() => { const QA = window.NC && NC.QuestAuto; if (!QA || !QA.on) return false; QA.stop('แอปฟาร์มอยู่ ปิด AUTO เควส/อาชีพเสริม'); return true; })()", ct);

    /// <summary>
    /// Premium "เปิด AUTO ที่อื่นแล้ววาร์ปไปจุดฟาร์มนี้เอง": off on backup maps (so AUTO farms where we stand),
    /// back on for the main map. Only touched when a farm spot is saved; never re-saves the spot.
    /// </summary>
    async Task<CommandResult> GoShopNow(CancellationToken ct)
    {
        if (!await OpenAutoWindow(ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดแผงออโต้ไม่ได้"); }
        if (!await ClickAuto("[data-tab=prem]:not(.lk)", ct) && !await ClickRegex("^ตั้งค่า Premium$", ct, "#sq button")) { await CloseWindows(ct); return CommandResult.Fail("ไม่มี Premium"); }
        await Pause(ct);
        await ClickRegex("^ขายของ$", ct, "#sq .ap-rb");
        await Pause(ct);
        bool ok = await ClickSelector("#sq button[data-ap=gonow]", ct);
        await Pause(ct);
        await CloseWindows(ct);
        return ok ? CommandResult.Success() : CommandResult.Fail("ไม่เห็นปุ่มไปร้านเลย");
    }

    async Task<CommandResult> EnsurePremiumWarpBack(bool wanted, CancellationToken ct)
    {
        // ไม่มีแพ็ก Premium = ไม่ต้องเปิดหน้าต่าง (ไม่ถ่วงการเปิด AUTO) · เปิดหน้าต่าง AUTO ไม่ได้ = ข้ามสวิตช์นี้ ไม่ให้ขวางการเปิด AUTO
        if (!await EvalAsync<bool>("(() => { try { const P = window.NC && NC.AutoPremium; return !!(P && P.has && P.has()); } catch (e) { return false; } })()", ct))
            return CommandResult.Success("ไม่มี Premium");
        if (!await OpenAutoWindow(ct)) { await CloseWindows(ct); return CommandResult.Success("เปิดแผงออโต้ไม่ได้ · ข้าม"); }
        if (!await ClickAuto("[data-tab=prem]:not(.lk)", ct) && !await ClickRegex("^ตั้งค่า Premium$", ct, "#sq button"))
        {
            await CloseWindows(ct);
            return CommandResult.Success("ไม่มี Premium");
        }
        await Pause(ct);
        await ClickRegex("^จุดฟาร์ม$", ct, "#sq .ap-rb");
        await Pause(ct);
        var info = await EvalAsync<string>("""
            (() => { const sw = document.querySelector('#sq span.sw[data-ap=spotgo]'); if (!sw) return 'none';
              const pane = sw.closest('.ap-pane'); const saved = !(pane?.textContent || '').includes('ยังไม่ได้บันทึก');
              const on = sw.classList.contains('on') || sw.getAttribute('aria-checked') === 'true';
              return (saved ? 'saved' : 'nosave') + ':' + (on ? 'on' : 'off'); })()
            """, ct) ?? "none";
        if (info.StartsWith("saved") && info.EndsWith(wanted ? "off" : "on"))
        {
            await ClickSelector("#sq span.sw[data-ap=spotgo]", ct);
            await Pause(ct);
        }
        await CloseWindows(ct);
        return CommandResult.Success(info);
    }

    static readonly Regex LvRange = LvRx();

    async Task<CommandResult> Travel(TravelCmd c, CancellationToken ct, bool warpOnly = false)
    {
        await StopQuestAuto(ct);
        await CloseWindows(ct);
        long warpCost = await EvalAsync<long>($$"""
            (name => { try { const id = Object.keys(NC.MAPS).find(k => NC.MAPS[k].name === name), w = id && NC.MapWin.kit.warpOf(id);
              return w && typeof w.cost === 'number' ? Math.round(w.cost) : 0; } catch (e) { return 0; } })({{JsonSerializer.Serialize(c.Map.Name)}})
            """, ct);
        // เงินไม่พอค่าวาร์ป: ปุ่มวาร์ปกดได้แต่ไม่ไปไหน แอปเคยรอ/กดซ้ำจนยาหมดแล้วตาย · อ่านราคาไม่ได้ = ลองวาร์ปตามเดิม
        bool noGold = warpCost > 0 && await EvalAsync<bool>($$"""
            (cost => { try { const p = window.__nc.game.player; return (p.coins ?? p.gold ?? Infinity) < cost; } catch (e) { return false; } })({{warpCost}})
            """, ct);
        if (noGold && (warpOnly || c.FromField)) return CommandResult.Fail(FailCodes.NoGold);
        // ตัวละครใหม่/เงินหมด: เดินไปเอง (วาร์ปแมประหว่างทางที่จ่ายไหว) แทนกดวาร์ปที่ไม่ไปไหน (เคยกดซ้ำ 3 รอบแล้วค้าง 5 นาที)
        if (noGold) return await WalkRoute(c, ct);
        var startZone = await Zone(ct);
        await Key("m", ct);
        await WaitUntil(() => EvalAsync<bool>("!!document.querySelector('#sq .tabs .tab, #sq [data-a=M]')", ct), 1200, ct);
        if (!await IsVisibleText("#sq .tabs .tab", c.Map.Region, ct))
        {
            await ClickSelector("#sq [data-a=M]", ct);
            await WaitUntil(() => IsVisibleText("#sq .tabs .tab", c.Map.Region, ct), 1200, ct);
        }
        if (!await ClickRegex("^" + Regex.Escape(c.Map.Region) + "$", ct, "#sq .tabs .tab"))
        {
            await CloseWindows(ct);
            return CommandResult.Fail(FailCodes.MapNotFound);
        }
        await WaitUntil(() => EvalAsync<bool>("document.querySelectorAll('#mw-pins .mw-pin').length > 0", ct), 1200, ct);
        var pin = await EvalAsync<string>($$"""
            (() => { const e = [...document.querySelectorAll('#mw-pins .mw-pin')].find(e => e.querySelector('.mw-tag b')?.textContent.trim() === {{JsonSerializer.Serialize(c.Map.Name)}});
              return e ? 'ok' : 'missing'; })()
            """, ct);
        if (pin != "ok")
        {
            await CloseWindows(ct);
            // (ป้าย "ดันเจี้ยน" บนหมุด = แมปนี้มีดันเจี้ยนอยู่ข้างใต้ ไม่ใช่ตัวดันเจี้ยน: วาร์ปไปแมปบนดินได้ปกติ · เดิมเข้าใจผิดแล้วไม่วาร์ป เช่น ย่านวิหาร)
            return CommandResult.Fail(FailCodes.MapNotFound);
        }
        var detail = await SelectPinDetail(c.Map.Name, ct);
        if (detail != null && await ClickRegex("^ยกเลิกนำทาง$", ct, "#sq button"))
        {
            // A route left from an earlier try hides the warp/hunt buttons.
            await Wait(120, ct);
            detail = await SelectPinDetail(c.Map.Name, ct);
        }
        if (detail == null)
        {
            await CloseWindows(ct);
            return CommandResult.Fail("เลือกหมุดแมปไม่ติด");
        }
        var m = LvRange.Match(detail);
        if (c.MinLevel is { } min && c.MaxLevel is { } max)
        {
            if (!m.Success) { await CloseWindows(ct); return CommandResult.Fail(FailCodes.LevelOutOfRange); }
            int lo = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), hi = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (lo < min || hi > max) { await CloseWindows(ct); return CommandResult.Fail(FailCodes.LevelOutOfRange); }
        }
        bool sent = false;
        if (warpOnly) sent = await ClickRegex("^วาร์ป", ct, "#sq button");
        // วาร์ปเสมอถ้ามีปุ่ม: ต่อให้ลงแมปข้าง ๆ (เช่นขอบแมป) แล้วให้บอทเดินต่อ ก็ยังเร็วกว่าเดินจากแคมป์ทั้งทาง
        else if (c.AllowWarp && await ClickRegex("^วาร์ป", ct, "#sq button"))
        {
            // วาร์ปลงปุ๊บกด AUTO (ปุ่มขวาล่าง) ทันที ไม่ยืนให้มอนรุม ไม่เปิดแผนที่/บอทต่อ
            // ลงโซนข้างเคียง (เช่นขอบแมป) ก็ฟาร์มตรงนั้นเลย แอปจำไว้ว่าแมปนี้วาร์ปแล้วลงโซนนั้น
            await CloseWindows(ct);
            string? zone = null;
            for (int i = 0; i < 60; i++)
            {
                await Wait(120, ct);
                zone = await Zone(ct);
                if (!string.IsNullOrEmpty(zone) && zone != startZone) break;
            }
            bool on = await PressAutoAsync(true, ct); // กด Z ทันทีที่ลง
            var what = zone == c.Map.Name ? "วาร์ปถึงแมป" : $"วาร์ปลง {zone}";
            return on ? CommandResult.Success(what + " เปิด AUTO แล้ว") with { LandedMap = zone, WarpCost = warpCost > 0 ? warpCost : null }
                      : CommandResult.Fail(what + " แต่เปิด AUTO ไม่ติด") with { WarpCost = warpCost > 0 ? warpCost : null };
        }
        else
        {
            // ไม่มีปุ่มวาร์ป = ยังไม่เคยไปแมปนี้: วาร์ปไปแมปที่เคยไปซึ่งใกล้ที่สุด แล้วเดินต่อด้วยระบบนำทางของเกม
            await CloseWindows(ct);
            // วาร์ปตรงจากแมปฟาร์ม: ไม่เดินจากกลางแมปมอน ให้ Engine กลับแคมป์ก่อน
            if (c.FromField) return CommandResult.Fail(FailCodes.NoWarp);
            return await WalkRoute(c, ct);
        }
        if (!sent) { await CloseWindows(ct); return CommandResult.Fail(warpOnly ? "ไม่เห็นปุ่มวาร์ป" : "ไม่เห็นปุ่ม ให้บอทล่าตัวนี้"); }
        await Pause(ct);
        if (await AnyWindowOpen(ct)) await Key("Escape", ct);
        return CommandResult.Success(m.Success ? $"Lv {m.Groups[1].Value}–{m.Groups[2].Value}" : null) with { WarpCost = sent && warpCost > 0 ? warpCost : null };
    }

    sealed record WalkPlan(string? To, int Here, string? WarpId, string? WarpName, int WarpHops, long WarpCost, string? Err);

    /// <summary>
    /// แมปที่ยังไม่เคยไป (วาร์ปตรงไม่ได้): หาแมปที่วาร์ปได้ซึ่งเดินไปแมปเป้าหมายใกล้สุด วาร์ปไปที่นั่น
    /// แล้วสั่งระบบนำทางของเกม (เหมือนกด "นำทางไปที่นี่") เดินต่อ · ถ้าจุดที่ยืนอยู่ใกล้กว่าก็เดินจากตรงนี้เลย
    /// ระหว่างเดินแอปยังกินยาและเปิด AUTO สู้กลับเองตามปกติ · ไปถึงครั้งแรกแล้ว ครั้งต่อไปวาร์ปตรงได้
    /// </summary>
    async Task<CommandResult> WalkRoute(TravelCmd c, CancellationToken ct, bool autoOnArrival = true)
    {
        var json = await EvalAsync<string>($$"""
            ((name, allowWarp) => {
              const g = window.__nc && window.__nc.game, R = NC.MapRoute, K = NC.MapWin && NC.MapWin.kit;
              if (!g || !g.player || !R || !R.pathTo || !NC.Travel || !NC.Travel.go) return JSON.stringify({ err: 'เกมไม่มีระบบนำทาง' });
              const to = {{JsonSerializer.Serialize(c.Map.Id ?? "")}} || Object.keys(NC.MAPS).find(id => NC.MAPS[id].name === name);
              if (to && !NC.MAPS[to]) return JSON.stringify({ err: 'no-map' });
              if (!to) return JSON.stringify({ err: 'no-map' });
              const ph = R.pathTo(g.mapId, to);
              if (!ph) return JSON.stringify({ err: 'ไม่มีทางเดินจากที่นี่ไป ' + name });
              const coins = g.player.coins ?? g.player.gold ?? 0;
              let best = null;
              if (allowWarp && K && K.warpOf) for (const id of Object.keys(NC.MAPS)) {
                const W = NC.MapWin, pins = (W && W.pins && W.pins()) || {};
                const rt = W && W.rootOf && W.rootOf(id), rg = W && W.regOf && W.regOf(id);
                if (!rt || !rg || !pins[rt]) continue;
                let w = null; try { w = K.warpOf(id); } catch (e) {}
                if (!w || w.cost == null || coins < w.cost) continue;
                const p = R.pathTo(id, to); if (!p) continue;
                const hops = p.length - 1;
                if (!best || hops < best.hops || (hops === best.hops && w.cost < best.cost)) best = { id, name: NC.MAPS[id].name, hops, cost: w.cost };
              }
              const warp = best && best.hops < ph.length - 1 ? best : null;
              return JSON.stringify({ to, here: ph.length - 1, warpId: warp && warp.id, warpName: warp && warp.name, warpHops: warp ? warp.hops : 0, warpCost: warp ? warp.cost : 0 });
            })({{JsonSerializer.Serialize(c.Map.Name)}}, {{(c.AllowWarp ? "true" : "false")}})
            """, ct) ?? "";
        WalkPlan plan;
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            long L(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
            plan = new WalkPlan(S("to"), (int)L("here"), S("warpId"), S("warpName"), (int)L("warpHops"), L("warpCost"), S("err"));
        }
        catch (JsonException) { return CommandResult.Fail("อ่านเส้นทางจากเกมไม่ได้"); }
        if (plan.Err == "no-map") return CommandResult.Fail(FailCodes.MapNotFound);
        if (plan.Err != null || plan.To == null) return CommandResult.Fail(plan.Err ?? "อ่านเส้นทางจากเกมไม่ได้");

        string how;
        if (plan.WarpId != null)
        {
            // กดผ่านหน้าต่างแผนที่ของเกมเหมือนคนเล่น ไม่เรียกฟังก์ชันวาร์ปของเกมตรง ๆ (เดิมล่าบอส/ดันเจี้ยนวาร์ปหายไปเลยโดยไม่เปิดแผนที่)
            var why = await WarpViaMapWindow(plan.WarpId, ct);
            if (why != null) { await CloseWindows(ct); return CommandResult.Fail($"วาร์ปไป {plan.WarpName} ไม่ได้: {why}"); }
            bool landed = false;
            for (int i = 0; i < 80 && !landed; i++)
            {
                await Wait(250, ct);
                landed = await EvalAsync<string>("(window.__nc && window.__nc.game && window.__nc.game.mapId) || ''", ct) == plan.WarpId;
            }
            if (!landed) return CommandResult.Fail($"วาร์ปไป {plan.WarpName} (จุดใกล้ {c.Map.Name} ที่สุด) ไม่สำเร็จ");
            await Wait(600, ct);
            if (plan.WarpHops == 0)
            {
                bool on = await PressAutoAsync(true, ct); // วาร์ปลงปุ๊บเปิด AUTO ไม่ยืนให้มอนรุม
                return CommandResult.Success($"วาร์ปถึง {c.Map.Name}" + (on ? " เปิด AUTO แล้ว" : "")) with { LandedMap = c.Map.Name, WarpCost = plan.WarpCost > 0 ? plan.WarpCost : null };
            }
            how = $"วาร์ปไป {plan.WarpName} ({plan.WarpCost:N0} เหรียญ) แล้วเดินต่อ {plan.WarpHops} แมป";
        }
        else how = $"เดินจากที่นี่ {plan.Here} แมป";

        bool started = await EvalAsync<bool>($$"""
            ((to, name) => { const g = window.__nc && window.__nc.game; if (!g || !NC.Travel) return false;
              return !!NC.Travel.go(g, { map: to, x: 0, y: 0, name, r: 1e9 }); })({{JsonSerializer.Serialize(plan.To)}}, {{JsonSerializer.Serialize(c.Map.Name)}})
            """, ct);
        await Wait(1200, ct);
        if (!started || !await EvalAsync<bool>("!!(window.NC && NC.Travel && NC.Travel.on)", ct))
            return CommandResult.Fail($"{how} แต่เริ่มเดินไม่ได้ (ระบบนำทางของเกมไม่ทำงาน)");
        // ก้าวเข้าแมปเป้าหมายปุ๊บเปิด AUTO ในเกมทันที ไม่รอแอปเห็นรอบถัดไป (เคยยืนเฉยให้มอนรุมจนตายตอนถึง)
        if (!autoOnArrival)
        {
            // กลับแคมป์: ไม่เปิด AUTO ตอนถึง และเลิกเฝ้าแมปฟาร์มที่ค้างจากรอบก่อน (ไม่งั้นเปิด AUTO กลางทางแล้วหยุดเดิน)
            await EvalAsync<bool>("(() => { if (window.__ncWalkWatch) clearInterval(window.__ncWalkWatch); window.__ncWalkWatch = null; return true; })()", ct);
            return CommandResult.Success(how) with { Walking = true, WarpCost = plan.WarpCost > 0 ? plan.WarpCost : null };
        }
        await ArriveWatch(plan.To, null, null, 0, ct);
        return CommandResult.Success($"ยังไม่เคยไป {c.Map.Name}: {how}") with { Walking = true, WarpCost = plan.WarpCost > 0 ? plan.WarpCost : null };
    }

    /// <summary>
    /// วาร์ปผ่านหน้าต่างแผนที่ของเกมเหมือนคนกด: M → แท็บภูมิภาค → หมุดแมป → (ชั้นดันเจี้ยน: กดชั้นลงไปทีละชั้นในแผงรายละเอียด) → ปุ่มวาร์ป
    /// แต่ละขั้นเว้น MapStepDelay · คืนเหตุผลถ้ากดไม่ครบ (null = กดวาร์ปแล้ว)
    /// </summary>
    async Task<string?> WarpViaMapWindow(string mapId, CancellationToken ct)
    {
        if (!Regex.IsMatch(mapId, "^[A-Za-z0-9_-]+$")) return "รหัสแมปแปลก";
        var json = await EvalAsync<string>($$"""
            (id => { const W = NC.MapWin, M = NC.MAPS && NC.MAPS[id]; if (!W || !M || !W.rootOf || !W.regOf) return '';
              const root = W.rootOf(id), R = (NC.WORLD_REGIONS || []).find(r => r.id === W.regOf(id));
              if (!root || !R || !NC.MAPS[root] || !((W.pins && W.pins()) || {})[root]) return '';
              const chain = []; for (let k = id, n = 0; k && k !== root && n < 20; k = (NC.MAPS[k] || {}).parent, n++) chain.unshift(k);
              return JSON.stringify({ region: R.name, root: NC.MAPS[root].name, floors: chain.map(k => [k, NC.MAPS[k].name]) }); })({{JsonSerializer.Serialize(mapId)}})
            """, ct) ?? "";
        if (json.Length == 0) return "แมปนี้ไม่มีหมุดในหน้าต่างแผนที่";
        string region, root;
        List<(string Id, string Name)> floors;
        using (var d = JsonDocument.Parse(json))
        {
            var r = d.RootElement;
            region = r.GetProperty("region").GetString() ?? "";
            root = r.GetProperty("root").GetString() ?? "";
            floors = [.. r.GetProperty("floors").EnumerateArray().Select(f => (f[0].GetString() ?? "", f[1].GetString() ?? ""))];
        }
        await CloseWindows(ct);
        await Key("m", ct);
        await WaitUntil(() => EvalAsync<bool>("!!document.querySelector('#sq .tabs .tab, #sq [data-a=M]')", ct), 1200, ct);
        if (!await IsVisibleText("#sq .tabs .tab", region, ct))
        {
            await ClickSelector("#sq [data-a=M]", ct);
            await WaitUntil(() => IsVisibleText("#sq .tabs .tab", region, ct), 1200, ct);
        }
        if (!await ClickRegex("^" + Regex.Escape(region) + "$", ct, "#sq .tabs .tab")) return $"ไม่เห็นแท็บ {region}";
        await WaitUntil(() => EvalAsync<bool>("document.querySelectorAll('#mw-pins .mw-pin').length > 0", ct), 1200, ct);
        var detail = await SelectPinDetail(root, ct);
        if (detail != null && await ClickRegex("^ยกเลิกนำทาง$", ct, "#sq button"))
        {
            await Wait(120, ct);
            detail = await SelectPinDetail(root, ct);
        }
        if (detail == null) return $"เลือกหมุด {root} ไม่ติด";
        foreach (var (id, name) in floors)
        {
            if (!await ClickInView($"#sq button[data-map=\"{id}\"]:not(.mw-pin)", ct)) return $"ไม่เห็นปุ่มชั้น {name}";
            await WaitUntil(async () => (await MapPanel(ct)).StartsWith(name, StringComparison.Ordinal), 1200, ct);
            if (!(await MapPanel(ct)).StartsWith(name, StringComparison.Ordinal)) return $"เลือกชั้น {name} ไม่ติด";
        }
        return await ClickInView($"#sq [data-warp=\"{mapId}\"]:not([disabled])", ct) ? null : "ไม่เห็นปุ่มวาร์ป";
    }

    async Task<CommandResult> WalkToCamp(WalkToCampCmd c, CancellationToken ct)
    {
        await StopQuestAuto(ct);
        await CloseWindows(ct);
        return await WalkRoute(new TravelCmd(c.Camp, false, null, null), ct, autoOnArrival: false);
    }

    async Task<CommandResult> TravelById(TravelCmd c, CancellationToken ct)
    {
        await StopQuestAuto(ct);
        await CloseWindows(ct);
        return await WalkRoute(c, ct);
    }

    /// <summary>
    /// เฝ้าในหน้าเกม: ถึงแมป (และถ้าให้จุด ถึงใกล้จุดนั้น/เดินหยุด) ปุ๊บเปิด AUTO ทันที ไม่รอแอปเห็นรอบถัดไป
    /// ช่วงข้ามประตูแมปเกมอาจไม่รับการเปิด AUTO: ลองซ้ำทุก 1 วิ จนเห็นว่าเปิดจริง (สูงสุด 10 ครั้ง)
    /// </summary>
    Task<bool> ArriveWatch(string? mapId, double? x, double? y, int r, CancellationToken ct) => EvalAsync<bool>($$"""
        ((to, x, y, r) => {
          if (window.__ncWalkWatch) clearInterval(window.__ncWalkWatch);
          const t0 = Date.now(), log = window.__ncWalkLog = [];
          let tries = 0, lastTry = 0;
          const done = why => { clearInterval(window.__ncWalkWatch); window.__ncWalkWatch = null; log.push(why); };
          window.__ncWalkWatch = setInterval(() => {
            const g = window.__nc && window.__nc.game, p = g && g.player, T = window.NC && NC.Travel;
            if (!g || Date.now() - t0 > 30 * 60000) return done('timeout');
            if (g.mapId !== to || !p || p.dead > 0) return;
            if (x != null && T && T.on && Math.hypot(p.x - x, p.y - y) > r) return; // ยังเดินไปจุดนั้นอยู่
            if (NC.Auto && NC.Auto.on) return done('auto-on after ' + tries);
            if (tries >= 10) return done('gave up');
            if (Date.now() - lastTry < 1000) return;
            lastTry = Date.now(); tries++;
            try { if (NC.QuestAuto && NC.QuestAuto.on) NC.QuestAuto.stop(''); } catch (e) { log.push('qa ' + e); }
            try { if (T && T.on) T.stop(''); } catch (e) { log.push('travel ' + e); }
            try { if (NC.Auto && !NC.Auto.on) NC.Auto.toggle(g); } catch (e) { log.push('toggle ' + e); }
          }, 150);
          return true;
        })({{JsonSerializer.Serialize(mapId)}}, {{(x is { } xx ? xx.ToString(CultureInfo.InvariantCulture) : "null")}}, {{(y is { } yy ? yy.ToString(CultureInfo.InvariantCulture) : "null")}}, {{r}})
        """, ct);

    /// <summary>
    /// ค่าพลังบอสจากวิกิของเกม (play.nightcamp.app/wiki/data/wiki_en.js · โดเมนเดียวกับเกม จึงโหลดจากในหน้าเกมได้เลย)
    /// คืนเฉพาะบอส · ชื่อธาตุ/สถานะ/เผ่า และโบนัสเซ็ตแปลเป็นไทยด้วยตารางของเกม · อ่านอย่างเดียว ไม่แตะตัวละคร
    /// </summary>
    public async Task<(DateTimeOffset? At, IReadOnlyList<BossWiki> Bosses)?> ReadBossWikiAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (async () => { if (!window.NC) return '';
                  const r = await fetch('/wiki/data/wiki_en.js', { cache: 'no-cache' }); if (!r.ok) return '';
                  const t = await r.text(), W = JSON.parse(t.slice(t.indexOf('{'), t.lastIndexOf('}') + 1));
                  const EL = id => id ? (((NC.ELEMENT_INFO || {})[id] || {}).th || id) : null;
                  const STH = { blind: 'ตาบอด', poison: 'พิษ', burn: 'ไหม้', stun: 'มึนงง', slow: 'ช้าลง', bleed: 'เลือดไหล', freeze: 'แช่แข็ง', chill: 'หนาวสั่น', shock: 'ช็อต', curse: 'คำสาป', silence: 'ใบ้' };
                  const ST = id => id ? (((NC.STATUS || {})[id] || {}).th || STH[id] || id) : null;
                  const n = x => Array.isArray(x) ? x : [x, x];
                  const bosses = (W.monsters || []).filter(m => m && m.boss).map(m => { const S = (NC.BOSS_SETS || {})[m.id] || {}, a = n(m.atk || 0);
                    return { id: m.id, hp: m.hp || 0, a0: a[0] || 0, a1: a[1] || 0, def: m.def || 0, mdef: m.mdef || 0, hit: m.hit || 0, flee: m.flee || 0, exp: m.exp || 0, jexp: m.jexp || 0,
                      atkEl: EL(m.atkEl), st: ST(m.st), race: m.race ? ((NC.RACES || {})[m.race] || m.race) : null, setName: S.name || null, setText: S.text || null }; });
                  return JSON.stringify({ at: W.at || null, bosses }); })()
                """, ct, awaitPromise: true) ?? "";
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var root = d.RootElement;
            DateTimeOffset? at = root.TryGetProperty("at", out var a) && a.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(a.GetString(), out var at0) ? at0 : null;
            var list = new List<BossWiki>();
            foreach (var b in root.GetProperty("bosses").EnumerateArray())
            {
                string? S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                long L(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
                int I(string k) => (int)L(k);
                list.Add(new BossWiki(S("id") ?? "", L("hp"), I("a0"), I("a1"), I("def"), I("mdef"), I("hit"), I("flee"), I("exp"), I("jexp"),
                    S("atkEl"), S("st"), S("race"), S("setName"), S("setText")));
            }
            return (at, list);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>เลเวลตัวละครตอนนี้ · null = ยังไม่ได้อยู่ในเกม</summary>
    public async Task<int?> ReadLevelAsync(CancellationToken ct) =>
        await EvalAsync<int?>("(() => { const p = window.__nc && __nc.game && __nc.game.player; return p && p.lv > 0 ? p.lv : null; })()", ct);

    /// <summary>
    /// ข้อมูลทุกแมปจากข้อมูลของเกมเอง (ไม่ต้องเปิดแผนที่): แมปที่มีมอนทั้งหมดรวมชั้นดันเจี้ยน/หอคอย
    /// EXP ที่นี่ = NC.JobFit.mapExp (ตัวเดียวกับในการ์ดแมปของเกม) · แพ้ธาตุ/ต้านธาตุ = NC.mapInfo (good/bad)
    /// เข้าไม่ได้: บันไดลงชั้นเหมืองถามเลเวลขุดแร่ (mineLv) ตลอดทาง · เหมืองปิด · ไม่มีเส้นทาง · ข้ามแมปลับที่ยังไม่รู้จักและแมป PvP/สงครามกิลด์
    /// </summary>
    public async Task<IReadOnlyList<MapInfo>?> ReadMapBookAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (() => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!g || !p || !window.NC || !NC.MAPS || !NC.mapInfo) return '';
                  const W = NC.MapWin, L = NC.Life, QN = NC.QuarryNet;
                  let web = null; try { web = NC.JobFit && NC.JobFit.web && NC.JobFit.web(); } catch (e) {}
                  // รายการเดียวกับปุ่ม "แมพที่เหมาะกับเรา" ในแผนที่ (ตัวจัดอันดับของเกมเอง) แต่ขอยาวกว่าที่เกมโชว์
                  const rank = {}; try { NC.JobFit.best(web, p.job, p.lv, 12).forEach((b, i) => { rank[b.map] = i + 1; }); } catch (e) {}
                  const fitOf = id => { try { const f = NC.JobFit.fit(web, p.job, id); return f ? (NC.JobFit.VERDICT || {})[f.verdict] || null : null; } catch (e) { return null; } };
                  const RN = Object.fromEntries((NC.WORLD_REGIONS || []).map(r => [r.id, r.name]));
                  const TH = id => ((NC.ELEMENT_INFO || {})[id] || {}).th || id;
                  let mine = 0; try { mine = L && L.lvOf ? L.lvOf(p, 'mine') || 0 : 0; } catch (e) {}
                  const out = [];
                  // ดันเจี้ยนรายวัน (โพรงเนื้อหนาม ฯลฯ): ไม่ใช่แมปฟาร์ม ไม่เอาเข้ารายชื่อแมปเลย (ไม่เลือก/ไม่ทดสอบ/ไม่เดินทางไป)
                  const daily = new Set(Object.values(NC.MAPS).map(m => m && m.dailyDun).filter(Boolean));
                  for (const [id, M] of Object.entries(NC.MAPS)) {
                    if (!M || !M.name || M.pvp || M.gwar) continue;
                    if (M.dailyDun || daily.has(id)) continue;
                    if (M.secret && !(NC.secretKnown && NC.secretKnown(id))) continue;
                    let info = null; try { info = NC.mapInfo(id); } catch (e) {}
                    let lv = info && info.lv;
                    // ชั้นดันเจี้ยนที่เกมไม่ได้ลงรายชื่อมอนไว้ (เช่น หลุมดาว ชั้น 2) mapInfo ไม่บอกเลเวล: ใช้เลเวลมอนที่เกิดในแมปแทน (เลขเดียวกับการ์ดแมปในเกม)
                    // (เหมืองหินขุดแร่มีตัวเลขเลเวลแต่การ์ดเกมเขียนว่า "ไม่มีมอน" = ไม่เอา)
                    if (!(lv && lv[1] > 0) && M.lv && !/ไม่มีมอน/.test(M.lvText || '')) {
                      const ls = (M.spawns || []).map(s => M.lv[s[0]]).filter(x => x && x[1] > 0);
                      if (ls.length) lv = [Math.min(...ls.map(x => x[0])), Math.max(...ls.map(x => x[1]))];
                    }
                    if (!lv || !(lv[1] > 0)) continue; // ไม่มีมอน = ฟาร์มไม่ได้
                    let reg = null; try { reg = W && W.regOf ? W.regOf(id) : null; } catch (e) {}
                    let ex = null; try { ex = web ? NC.JobFit.mapExp(web, id, p.lv) : null; } catch (e) {}
                    let path = null; try { path = id === g.mapId ? [id] : NC.MapRoute.pathTo(g.mapId, id); } catch (e) {}
                    const way = [...(path || []), id];
                    let regName = RN[reg] || reg || '';
                    let root = null; try { root = W && W.rootOf ? W.rootOf(id) : null; } catch (e) {}
                    let hasPin = false; try { hasPin = !!(root && W && W.pins && (W.pins() || {})[root]); } catch (e) {}
                    let specialDun = !reg || !regName || !hasPin || /^ng_|^elite/i.test(id) || !!(M.elite || M.nightGlass || M.special);
                    const needMine = Math.max(0, ...way.map(k => (NC.MAPS[k] || {}).mineLv || 0));
                    let blocked = null;
                    if (needMine > mine) blocked = `ต้องขุดแร่ Lv ${needMine} (ตอนนี้ Lv ${mine})`;
                    else if (QN && QN.shut && way.some(k => { try { return QN.shut(k); } catch (e) { return false; } })) blocked = 'เหมืองปิดอยู่ (เข้าได้ทางระบบเหมืองเท่านั้น)';
                    else if (!path) blocked = 'ยังไม่มีเส้นทางไปแมปนี้';
                    else if (specialDun) blocked = 'ดันพิเศษ / ต้องเข้าผ่านประตูหรือเงื่อนไขเฉพาะของเกม';
                    let spawns = 0;
                    for (const s of (M.spawns || [])) spawns += (s && s[1]) || 0;
                    const matDrops = [];
                    if (spawns > 0 && info && info.mons && typeof info.mons.forEach === 'function' && NC.MAT_DROPS && NC.MATERIALS) {
                      const bossSp = new Set([...Object.keys(NC.BOSSES || {}), ...Object.keys(NC.DUNGEON_BOSSES || {}), ...Object.keys(NC.STORY_BOSSES || {})]);
                      const common = new Set(), bossMat = new Set();
                      for (const sp in NC.MAT_DROPS) for (const x of NC.MAT_DROPS[sp] || []) (bossSp.has(sp) ? bossMat : common).add(x[0]);
                      for (const cm of common) bossMat.delete(cm);
                      let totalW = 0; info.mons.forEach(mv => { totalW += (mv && mv.w) || 0; });
                      if (totalW > 0) {
                        const perMat = new Map();
                        info.mons.forEach((mv, sp) => {
                          const share = ((mv && mv.w) || 0) / totalW;
                          for (const dr of (NC.MAT_DROPS[sp] || [])) {
                            const mid = dr[0], MM = NC.MATERIALS[mid];
                            if (!MM || MM.noNpc || MM.keep || MM.handPrice > 0) continue;
                            if (!mid.startsWith('mat_') || /rune|card|box|chest/i.test(mid) || /^mat_(opt_stone|drill_stone|polish)(_|$)/.test(mid) || bossMat.has(mid)) continue;
                            const base = +(MM.base || MM.price || 0); if (!(base > 0)) continue;
                            const avgQ = dr[2] ? (dr[3] && dr[3] !== dr[2] ? (dr[2] + dr[3]) / 2 : dr[2]) : 1;
                            const rate = share * (dr[1] || 0) * avgQ;
                            const cur = perMat.get(mid) || { id: mid, name: MM.name || mid, base: Math.round(base), rate: 0 };
                            cur.rate += rate;
                            perMat.set(mid, cur);
                          }
                        });
                        const arr = [...perMat.values()].sort((a, b) => b.rate - a.rate);
                        let anyCore = arr.some(x => x.rate >= 0.04);
                        arr.forEach((x, idx) => matDrops.push({ id: x.id, name: x.name, base: x.base, rate: Math.round(x.rate * 10000) / 10000, core: x.rate >= 0.04 || (!anyCore && idx === 0) }));
                      }
                    }
                    out.push({ id, name: M.name, region: regName, lo: lv[0] || 0, hi: lv[1] || 0, dun: !!(M.dungeon || M.dungeonFloor || M.parent || specialDun),
                      parent: M.parent && NC.MAPS[M.parent] ? NC.MAPS[M.parent].name : null, exp: ex == null || isNaN(ex) ? null : Math.round(ex * 100),
                      els: (info.els || []).map(TH), weak: (info.good || []).map(TH), resist: (info.bad || []).map(TH), mineLv: needMine || null, blocked, rank: rank[id] || null, fit: fitOf(id),
                      spawns: Math.round(spawns * 10) / 10, matDrops });
                  }
                  return JSON.stringify(out); })()
                """, ct) ?? "";
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var list = new List<MapInfo>();
            foreach (var m in d.RootElement.EnumerateArray())
            {
                string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                int? I(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : null;
                double D(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
                List<string> A(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
                var matDrops = m.TryGetProperty("matDrops", out var md) && md.ValueKind == JsonValueKind.Array
                    ? md.EnumerateArray().Select(x => new MapMatDrop(
                        S(x, "id") ?? "", S(x, "name") ?? "", I(x, "base") ?? 0, D(x, "rate"),
                        x.TryGetProperty("core", out var cr) && cr.ValueKind == JsonValueKind.True))
                        .Where(x => x.Id.Length > 0).ToList()
                    : null;
                list.Add(new MapInfo(S(m, "region") ?? "", S(m, "name") ?? "", I(m, "lo") ?? 0, I(m, "hi") ?? 0)
                {
                    Id = S(m, "id"), Dungeon = m.TryGetProperty("dun", out var dn) && dn.ValueKind == JsonValueKind.True, Parent = S(m, "parent"),
                    ExpPct = I(m, "exp"), Elements = A("els"), WeakTo = A("weak"), Resist = A("resist"), MineLv = I(m, "mineLv"), Blocked = S(m, "blocked"), Rank = I(m, "rank"), Fit = S(m, "fit"),
                    Spawns = D(m, "spawns"), MatDrops = matDrops is { Count: > 0 } ? matDrops : null,
                });
            }
            return list;
        }
        catch (JsonException) { return null; }
    }

    public async Task<MatEconomySnapshot?> ReadMatEconomyAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (() => { const g = window.__nc && window.__nc.game, p = g && g.player, N = window.NC;
                  if (!p || !N || !N.MATERIALS) return '';
                  const sn = N.Online && N.Online.snap ? (typeof N.Online.snap === 'function' ? N.Online.snap() : N.Online.snap) : null;
                  const self = sn && sn.self, est = N.Econ && N.Econ.state || {};
                  const mkt = (self && self.market) || {}, eco = (self && self.econ) || est;
                  const mDay = (mkt.day ?? est.day) | 0, eDay = (eco.day ?? est.day) | 0;
                  const prices = {}, bases = {};
                  for (const [id, M] of Object.entries(N.MATERIALS)) {
                    if (!id.startsWith('mat_') || !M || M.noNpc || M.keep || M.handPrice > 0) continue;
                    const base = +(M.base || M.price || 0); if (!(base > 0)) continue;
                    bases[id] = Math.round(base);
                    const lp = mkt.prices && mkt.prices[id] != null ? +mkt.prices[id] : (N.Econ && N.Econ.priceOf ? N.Econ.priceOf(id, p) : null);
                    if (lp != null) prices[id] = Math.round(lp || 0);
                  }
                  const bossSp = new Set([...Object.keys(N.BOSSES || {}), ...Object.keys(N.DUNGEON_BOSSES || {}), ...Object.keys(N.STORY_BOSSES || {})]);
                  const common = new Set(), bossMat = new Set();
                  for (const sp in (N.MAT_DROPS || {})) for (const x of N.MAT_DROPS[sp] || []) (bossSp.has(sp) ? bossMat : common).add(x[0]);
                  for (const cm of common) bossMat.delete(cm);
                  return JSON.stringify({
                    mDay, eDay,
                    sold: eco.sold || {}, prices, bases,
                    bag: p.mats || {}, store: p.matStore || {}, boss: [...bossMat], craft: CRAFT_MATS
                  }); })()
                """.Replace("CRAFT_MATS", CraftMatsJs), ct) ?? "";
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            static Dictionary<string, int> Dict(JsonElement parent, string prop)
            {
                var dict = new Dictionary<string, int>();
                if (!parent.TryGetProperty(prop, out var obj) || obj.ValueKind != JsonValueKind.Object) return dict;
                foreach (var p in obj.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Number && p.Value.GetInt32() is { } v) dict[p.Name] = v;
                return dict;
            }
            static HashSet<string>? Ids(JsonElement parent, string prop) => parent.TryGetProperty(prop, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToHashSet()
                : null;
            return new MatEconomySnapshot(
                r.GetProperty("mDay").GetInt32(),
                r.GetProperty("eDay").GetInt32(),
                Dict(r, "sold"), Dict(r, "prices"), Dict(r, "bases"), Dict(r, "bag"), Dict(r, "store"), Ids(r, "boss"), Ids(r, "craft"));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// มอนทุกชนิดในทุกแมปที่ฟาร์มได้ (NC.mapInfo(id).mons) พร้อมของดรอปตามเลเวล (NC.MapDrops.dropsOf) · อ่านอย่างเดียว
    /// ใช้กับช่องค้นหาแมปจากชื่อมอน/ไอเทม
    /// </summary>
    public async Task<IReadOnlyList<MonEntry>?> ReadMonBookAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (() => { const g = window.__nc && window.__nc.game; if (!g || !window.NC || !NC.MAPS || !NC.mapInfo || !NC.MONSTERS) return '';
                  const KIND = { mat: 'วัตถุดิบ', weapon: 'อาวุธ', hat: 'หมวก', outfit: 'ชุด', card: 'การ์ด', rune: 'รูน', acc: 'เครื่องประดับ' };
                  const sp = new Map();
                  for (const [id, M] of Object.entries(NC.MAPS)) {
                    if (!M || !M.name || M.pvp || M.gwar) continue;
                    if (M.secret && !(NC.secretKnown && NC.secretKnown(id))) continue;
                    let info = null; try { info = NC.mapInfo(id); } catch (e) {}
                    if (!info || !info.mons || typeof info.mons.forEach !== 'function') continue;
                    info.mons.forEach((m, t) => {
                      const S = t && NC.MONSTERS[t]; if (!S) return;
                      const L = m && Array.isArray(m.lv) ? m.lv : m && typeof m.lv === 'number' ? [m.lv, m.lv] : [0, 0];
                      const o = sp.get(t) || { id: t, name: S.name || t, lo: 0, hi: 0, boss: false, maps: [] };
                      if (L[0] > 0 && (!o.lo || L[0] < o.lo)) o.lo = L[0];
                      if ((L[1] || L[0]) > o.hi) o.hi = L[1] || L[0];
                      if (m && m.boss) o.boss = true;
                      if (!o.maps.includes(id)) o.maps.push(id);
                      sp.set(t, o);
                    });
                  }
                  const out = [];
                  for (const o of sp.values()) {
                    let drops = [];
                    try { drops = NC.MapDrops.dropsOf(o.id, { lv: [o.lo || 1, o.hi || o.lo || 1], boss: o.boss }).map(d => ({
                      name: (d.kind === 'mat' ? (NC.MATERIALS[d.id] || {}).name : (NC.ITEMS[d.id] || {}).name) || d.id, kind: KIND[d.kind] || d.kind || '', pct: +d.pct || 0, n: d.n ? String(d.n) : null })); } catch (e) {}
                    out.push({ ...o, drops });
                  }
                  return JSON.stringify(out); })()
                """, ct) ?? "";
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var list = new List<MonEntry>();
            foreach (var m in d.RootElement.EnumerateArray())
            {
                string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                int I(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
                var maps = m.TryGetProperty("maps", out var mp) && mp.ValueKind == JsonValueKind.Array ? mp.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [];
                var drops = m.TryGetProperty("drops", out var dr) && dr.ValueKind == JsonValueKind.Array
                    ? dr.EnumerateArray().Select(x => new BossDrop(S(x, "name") ?? "", S(x, "kind") ?? "", x.TryGetProperty("pct", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0, S(x, "n")))
                        .Where(x => x.Name.Length > 0).ToList()
                    : [];
                list.Add(new MonEntry(S(m, "id") ?? "", S(m, "name") ?? "", I("lo"), I("hi"), m.TryGetProperty("boss", out var b) && b.ValueKind == JsonValueKind.True, maps, drops));
            }
            return list;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// ตารางบอสจากเมนู "แข่งล่าบอส" (คำขอเดียวกับที่เกมถามเองทุกนาทีตอนมีบอสบนแถบ) · เวลาในเกมเป็น ms
    /// </summary>
    public async Task<IReadOnlyList<BossInfo>?> ReadBossesAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (async () => { const R = window.NC && NC.BossRace; if (!R || !R.fetch) return '';
                  const a = await R.fetch(''); if (!a || !a.ok || !Array.isArray(a.bosses)) return '';
                  window.__ncBossIds = [...new Set(a.bosses.map(b => b && b.boss).filter(Boolean))]; // ให้ตัวอ่านหน้าจอรู้จักบอส (หนีบอส)
                  // ธาตุบอส · ธาตุที่ตีบอสแรงขึ้น (ตารางธาตุของเกม ≥ 120% เหมือนที่เกมบอกว่า "แพ้ธาตุ") · ของดรอป (ตารางดรอปของเกม)
                  const TH = id => ((NC.ELEMENT_INFO || {})[id] || {}).th || id;
                  const ATK = ['neutral', 'water', 'earth', 'fire', 'wind', 'poison', 'holy', 'shadow'];
                  const KIND = { mat: 'วัตถุดิบ', weapon: 'อาวุธ', hat: 'หมวก', outfit: 'ชุด', card: 'การ์ด', rune: 'รูน', acc: 'เครื่องประดับ' };
                  const bossMore = b => {
                    const S = (NC.MONSTERS || {})[b.boss] || {}, el = S.element || 'neutral';
                    let weak = []; try { weak = ATK.map(x => [x, NC.elementMod(x, el)]).filter(x => x[1] >= 1.2).sort((x, y) => y[1] - x[1]).map(x => TH(x[0])); } catch (e) {}
                    let drops = []; try { drops = NC.MapDrops.dropsOf(b.boss, { lv: [b.lv || 1, b.lv || 1], boss: true }).map(d => ({
                      name: (d.kind === 'mat' ? (NC.MATERIALS[d.id] || {}).name : (NC.ITEMS[d.id] || {}).name) || d.id, kind: KIND[d.kind] || d.kind || '', pct: +d.pct || 0, n: d.n ? String(d.n) : null })); } catch (e) {}
                    const hits = {}; try { for (const x of NC.ELEMENTS) hits[TH(x)] = +NC.elementMod(x, el) || 0; } catch (e) {}
                    return { el: TH(el), weak, drops, hits };
                  };
                  return JSON.stringify(a.bosses.filter(b => b && b.boss && (b.map || b.area)).map(b => { const id = b.map || b.area, m = NC.MAPS && NC.MAPS[id];
                    return { key: b.key, boss: b.boss, name: b.name || b.boss, lv: b.lv || 0, map: id, mapName: (m && m.name) || (R.where ? R.where(b) : id),
                      roam: !!(b.area && !b.map), start: b.start || 0, end: b.end || 0, next: b.next || 0,
                      down: (() => { const x = (window.__ncBossDown || {})[b.key], ch = NC.OnlineChannels ? NC.OnlineChannels.current() : null; return !!(x && b.live && x.t >= (b.start || 0) && String(x.ch) === String(ch)); })(),
                      ...bossMore(b),
                      // บอส "ย่าน": แมปทั้งหมดในย่านที่บอสสุ่มไปเกิด เรียงจากโอกาสมากสุด
                      area: b.area && !b.map ? (() => { const X = NC.RootBoss && NC.RootBoss.B && NC.RootBoss.B[b.boss], w = (X && X.maps) || {};
                        return Object.entries(w).filter(([id]) => NC.MAPS[id]).map(([id, n], i) => ({ id, name: NC.MAPS[id].name, w: +n || 0, i }))
                          .sort((x, y) => (y.w - x.w) || (x.i - y.i)).map(x => ({ id: x.id, name: x.name, w: x.w })); })() : null }; })); })()
                """, ct, awaitPromise: true) ?? ""; // ถามเซิร์ฟเวอร์เกม: ต้องรอคำตอบ
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var list = new List<BossInfo>();
            static DateTimeOffset? T(JsonElement e, string k) =>
                e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)v.GetDouble()) : null;
            foreach (var b in d.RootElement.EnumerateArray())
            {
                string S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                int lv = b.TryGetProperty("lv", out var l) && l.ValueKind == JsonValueKind.Number ? (int)l.GetDouble() : 0;
                List<BossSpot>? area = null;
                if (b.TryGetProperty("area", out var ar) && ar.ValueKind == JsonValueKind.Array)
                    area = [.. ar.EnumerateArray().Select(x => new BossSpot(x.GetProperty("id").GetString() ?? "", x.GetProperty("name").GetString() ?? "",
                        x.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number ? (int)w.GetDouble() : 0)).Where(x => x.Id.Length > 0)];
                List<string>? weak = b.TryGetProperty("weak", out var wk) && wk.ValueKind == JsonValueKind.Array ? [.. wk.EnumerateArray().Select(x => x.GetString() ?? "")] : null;
                List<BossDrop>? drops = b.TryGetProperty("drops", out var dr) && dr.ValueKind == JsonValueKind.Array
                    ? [.. dr.EnumerateArray().Select(x => new BossDrop(x.GetProperty("name").GetString() ?? "", x.GetProperty("kind").GetString() ?? "",
                        x.GetProperty("pct").GetDouble(), x.TryGetProperty("n", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null))]
                    : null;
                var hits = b.TryGetProperty("hits", out var hs) && hs.ValueKind == JsonValueKind.Object
                    ? hs.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Number).ToDictionary(x => x.Name, x => x.Value.GetDouble()) : null;
                list.Add(new BossInfo(S("key"), S("boss"), S("name"), lv, S("map"), S("mapName"),
                    b.TryGetProperty("roam", out var ro) && ro.ValueKind == JsonValueKind.True, T(b, "start"), T(b, "end"), T(b, "next"), area is { Count: > 0 } ? area : null,
                    S("el") is { Length: > 0 } el ? el : null, weak, drops)
                    { DownHere = b.TryGetProperty("down", out var dn) && dn.ValueKind == JsonValueKind.True, Hits = hits is { Count: > 0 } ? hits : null });
            }
            return list;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// อยู่แมปบอสแล้ว (เกมโหลดมอนทั้งแมป ถ้าบอสอยู่แมปนี้จะเห็นทันที):
    /// เห็นบอสไกล = ปิด AUTO แล้วเดินตรงไปหาบอส ไม่แวะตีมอนข้างทาง (AUTO ของเกมสู้ตอบตัวที่ตีเรา เลยโดนดึงไปตีมอนตลอดทาง)
    /// ใกล้บอส (≤ 320) = เปิด AUTO แล้วล็อกบอสเป็นเป้า · ไม่เห็นบอส = เดินไปจุดเกิด (ถ้ามี) · เลือดต่ำกว่า 35% ระหว่างเดิน = หยุด เปิด AUTO สู้/กินยา ถึง 60% ค่อยเดินต่อ
    /// ตัวเฝ้าในหน้าเกม: ถึงบอส/ถึงจุดเกิด/เลือดต่ำ ปุ๊บเปิด AUTO ทันที ไม่รอรอบตรวจของแอป
    /// </summary>
    async Task<CommandResult> HuntBoss(HuntBossCmd c, CancellationToken ct)
    {
        var json = await EvalAsync<string>($$"""
            ((boss, name, settled, lowStop, area, roundStart) => {
              const g = window.__nc && window.__nc.game, p = g && g.player, A = NC.Auto, T = NC.Travel;
              if (!g || !p) return JSON.stringify({ err: 'ยังไม่อยู่ในเกม' });
              const isBoss = x => x && (x.type === boss || x.stype === boss) && !x.dead && !(x.hp <= 0);
              const nearest = (gg, pp) => (gg.enemies || []).filter(isBoss).sort((a, b) => Math.hypot(a.x - pp.x, a.y - pp.y) - Math.hypot(b.x - pp.x, b.y - pp.y))[0];
              const d = (x, y) => Math.round(Math.hypot(x - p.x, y - p.y));
              const hpOf = pp => pp.maxHp > 0 ? pp.hp / pp.maxHp : 1;
              const autoOn = gg => { try { if (NC.QuestAuto && NC.QuestAuto.on) NC.QuestAuto.stop(''); } catch (e) {} try { if (A && !A.on) A.toggle(gg); } catch (e) {} };
              const stopWalk = () => { try { if (T && T.on) T.stop(''); } catch (e) {} };
              const walking = !!(T && T.on && T.target && T.target.map === g.mapId);
              const hpf = hpOf(p), canWalk = !lowStop || (walking ? hpf >= 0.35 : hpf >= 0.6); // ปิด "หยุดสู้ระหว่างเดินทาง" = เดินต่อ กินยาไประหว่างทาง
              const e = nearest(g, p);
              // เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว / หมดเวลารอบแข่ง (รอบนี้: หลังเวลาเริ่มรอบ) และไม่เห็นบอส: ข้ามได้เลย ไม่ต้องยืนรอ
              // (เดิมนับข่าว 35 นาทีล่าสุด ข่าวของรอบก่อนเลยติดมา: เห็นบอสเลือด 92-100% แล้วข้าม เสียค่าวาร์ปฟรี 65 รอบในคืนเดียว)
              const ch = NC.OnlineChannels ? NC.OnlineChannels.current() : null;
              const since = roundStart > 0 ? roundStart : Date.now() - 35 * 60000;
              const dn = !e && Object.values(window.__ncBossDown || {}).find(x => x && x.boss === boss && x.t >= since && String(x.ch) === String(ch));
              if (dn) return JSON.stringify({ down: true, phase: dn.phase });
              // เกมประกาศว่าบอสย่านอยู่แมปไหน (25 นาทีล่าสุด แชนแนลนี้): อยู่คนละแมป = ให้แอปไปแมปนั้นเลย
              const H = (window.__ncRootBoss || {})[boss], hint = !e && H && H.out && H.map && Date.now() - H.t < 25 * 60000 && String(H.ch) === String(ch) ? H : null;
              if (hint && hint.map !== g.mapId) return JSON.stringify({ hint: hint.map, hintName: (NC.MAPS[hint.map] && NC.MAPS[hint.map].name) || hint.map, zone: hint.zone });
              let goal = null;
              if (e) goal = { x: e.x, y: e.y, far: d(e.x, e.y) > 320, r: 200 };
              else {
                const sp = ((g.world && g.world.spawns) || []).find(s => s && s[0] === boss);
                if (sp) goal = { x: sp[1], y: sp[2], far: d(sp[1], sp[2]) > (settled ? 1200 : 450), r: 300 }; // ถึงจุดเกิดแล้ว: ให้ AUTO ตีมอนรอบ ๆ ไม่ดึงกลับทุกครั้ง
                else if ((() => { // ข่าวบอสบอกโซนในแมปนี้: เดินไปโซนนั้นก่อน ถึงแล้วไม่เห็นค่อยกวาดหาทั้งแมป
                  const z = hint && hint.map === g.mapId && window.__ncHintDone !== hint.t && ((NC.MAPS[g.mapId] || {}).zones || []).find(q => q.name === hint.zone && q.rect);
                  if (!z) return false;
                  const cx = Math.round((z.rect[0] + z.rect[2]) / 2), cy = Math.round((z.rect[1] + z.rect[3]) / 2);
                  if (d(cx, cy) <= 600) { window.__ncHintDone = hint.t; return false; }
                  goal = { x: cx, y: cy, far: true, r: 400 }; return true; })()) {}
                else if (!area) {
                  // บอสแมปเดียวที่ไม่มีจุดเกิดในข้อมูลแมป: เกมส่งมอนมาให้แค่รอบตัว (~1,700) ไปยืนกลางแมปจุดเดียว (เห็นได้เกือบทั้งแมป) ไม่เดินวน
                  const M = (NC.MAPS && NC.MAPS[g.mapId]) || {};
                  if (M.W > 0 && M.H > 0) { const cx = Math.round(M.W / 2), cy = Math.round(M.H / 2); goal = { x: cx, y: cy, far: d(cx, cy) > (settled ? 1200 : 450), r: 300 }; }
                }
              }
              const bossHp = e && e.maxHp ? Math.round(100 * e.hp / e.maxHp) : null;
              // เกมเดินเองแล้วยอมแพ้ ("ติดทาง เดินต่อเองนะ": มอนยืนขวางทางแคบ ชนกำแพง): ไม่สั่งเดินซ้ำทันที
              // (เดิมสั่งใหม่ทุกรอบตรวจ ~3 วิ AUTO ได้ตีมอนที่ขวางไม่กี่วิก็โดนปิด เดินชนที่เดิมวนเกือบ 2 นาที เลือดลดจนต้องกินยา)
              // ให้ AUTO ตีมอนรอบตัว/ขยับออกจากมุมก่อน 10 วิ ติดซ้ำที่แมปเดิมรอบละ +10 วิ (สูงสุด 30) แล้วค่อยเดินใหม่
              const SK = window.__ncBossStuck;
              if (SK && (SK.map !== g.mapId || SK.boss !== boss)) window.__ncBossStuck = null;
              if (goal && !goal.far) window.__ncBossStuck = null;
              const stuckLeft = SK && SK.map === g.mapId && SK.boss === boss ? Math.ceil((SK.t + Math.min(30, 10 * SK.n) * 1000 - Date.now()) / 1000) : 0;
              if (goal && goal.far && canWalk && T && T.go && !walking && stuckLeft > 0) {
                autoOn(g);
                return JSON.stringify({ seen: !!e, walking: true, stuck: stuckLeft, dist: d(goal.x, goal.y), hp: bossHp, map: g.mapId });
              }
              if (goal && goal.far && canWalk && T && T.go) {
                const fresh = !(walking && Math.hypot(T.target.x - goal.x, T.target.y - goal.y) < 150);
                if (fresh) {
                  T.go(g, { map: g.mapId, x: goal.x, y: goal.y, name, r: goal.r });
                  if (window.__ncBossWatch) clearInterval(window.__ncBossWatch);
                  const t0 = Date.now(), map = g.mapId; let lastTry = 0;
                  window.__ncBossWatch = setInterval(() => {
                    const g2 = window.__nc && window.__nc.game, p2 = g2 && g2.player, T2 = NC.Travel;
                    const done = () => { clearInterval(window.__ncBossWatch); window.__ncBossWatch = null; };
                    if (!g2 || !p2 || g2.mapId !== map || p2.dead > 0 || Date.now() - t0 > 180000) return done();
                    const b2 = nearest(g2, p2), close = b2 && Math.hypot(b2.x - p2.x, b2.y - p2.y) <= 320;
                    if (!close && (!lowStop || hpOf(p2) >= 0.35) && T2 && T2.on) return; // ยังเดินอยู่
                    // เกมหยุดเดินเองทั้งที่ยังไม่ถึงเป้า (ติดทาง) = จำไว้ รอบตรวจถัดไปพักเดินให้ AUTO เคลียร์ทางก่อน
                    if (!lastTry && !close && T2 && !T2.on && (!lowStop || hpOf(p2) >= 0.35) && Math.hypot(goal.x - p2.x, goal.y - p2.y) > goal.r + 60) {
                      const s0 = window.__ncBossStuck, again = s0 && s0.map === map && s0.boss === boss && Date.now() - s0.t < 90000;
                      window.__ncBossStuck = { map, boss, t: Date.now(), n: again ? s0.n + 1 : 1 };
                    }
                    if (Date.now() - lastTry < 1000) return;
                    lastTry = Date.now();
                    try { if (T2 && T2.on) T2.stop(''); } catch (er) {}
                    autoOn(g2);
                    if (close) try { NC.Auto.pick(g2, b2); } catch (er) {}
                    if (NC.Auto.on) done();
                  }, 150);
                }
                return JSON.stringify({ seen: !!e, walking: true, fresh, dist: d(goal.x, goal.y), hp: bossHp, map: g.mapId });
              }
              if (!e && !(g.enemies || []).length) return JSON.stringify({ loading: true }); // มอนในแมปยังไม่โหลด: ยังนับว่าดูแล้วไม่ได้
              stopWalk(); autoOn(g);
              let picked = false;
              if (e && !goal.far) try { picked = A.target === e || !!A.pick(g, e); } catch (er) {}
              return JSON.stringify({ seen: !!e, dist: goal ? d(goal.x, goal.y) : null, hp: bossHp, picked, auto: !!A.on, low: !!(goal && goal.far), spot: !!goal });
            })({{JsonSerializer.Serialize(c.BossId)}}, {{JsonSerializer.Serialize(c.Name)}}, {{(c.Settled ? "true" : "false")}}, {{(c.StopWhenLow ? "true" : "false")}}, {{(c.Area ? "true" : "false")}}, {{(c.RoundStart?.ToUnixTimeMilliseconds() ?? 0)}})
            """, ct) ?? "";
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            double? N(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            if (r.TryGetProperty("err", out var er)) return CommandResult.Fail(er.GetString() ?? "อ่านเกมไม่ได้");
            var hp = N("hp") is { } h ? $" · เลือดบอส {h:0}%" : "";
            int? bossHp = N("hp") is { } bh ? (int)Math.Round(bh) : null;
            if (B("loading")) return CommandResult.Success("รอมอนในแมปโหลด") with { Walking = true };
            if (r.TryGetProperty("hint", out var hm) && hm.GetString() is { Length: > 0 } hmap)
                return CommandResult.Success($"เกมมีข่าวว่าบอสอยู่ที่ {(r.TryGetProperty("hintName", out var hn) ? hn.GetString() : hmap)}" + (r.TryGetProperty("zone", out var hz) && hz.GetString() is { Length: > 0 } zn ? $" แถว{zn}" : ""))
                    with { BossHintMap = hmap };
            if (B("down"))
                return CommandResult.Success(r.TryGetProperty("phase", out var ph) && ph.GetString() == "gone" ? "เกมแจ้งว่าหมดเวลารอบแข่งในแชนแนลนี้แล้ว" : "เกมแจ้งว่าแชนแนลนี้ล้มบอสแล้ว")
                    with { BossDown = true };
            if (N("stuck") is { } sl)
                return CommandResult.Success($"ติดทางไปหาบอส ให้ AUTO ตีมอนแถวนี้ก่อน อีก {sl:0} วิ ค่อยเดินต่อ · ห่าง {N("dist"):0}{hp}")
                    with { Walking = true, BossSeen = B("seen"), BossHpPercent = bossHp };
            if (B("walking"))
                return CommandResult.Success(B("seen") ? $"เห็นบอส เดินตรงไปหา อีก {N("dist"):0}{hp}" : $"เดินไปจุดเกิดบอส อีก {N("dist"):0}") with { Walking = true, BossSeen = B("seen"), BossHpPercent = bossHp };
            if (B("seen"))
                return CommandResult.Success(B("low") ? $"เห็นบอสห่าง {N("dist"):0} แต่เลือดต่ำ สู้/กินยาก่อน{hp}" : $"สู้บอส{hp}" + (B("picked") ? " · ล็อกบอสเป็นเป้าแล้ว" : "")) with { BossSeen = true, BossHpPercent = bossHp };
            return CommandResult.Success(B("spot") ? $"ถึงจุดเกิดบอสแล้ว ยังไม่เห็นบอส (AUTO {(B("auto") ? "เปิด" : "ปิด")})" : $"ยังไม่เห็นบอสในแมปนี้ (AUTO {(B("auto") ? "เปิด" : "ปิด")})")
                with { BossAtSpot = B("spot") && !B("low") };
        }
        catch (JsonException) { return CommandResult.Fail("อ่านผลจากเกมไม่ได้"); }
    }

    [GeneratedRegex(@"Lv\s*(\d+)\s*[–-]\s*(\d+)")]
    private static partial Regex LvRx();

    // ---------- primitives ----------

    // ---------- ย้าย CH ----------

    sealed record ChannelPick(string? Here, int? HereHeroes, string? Pick, int? PickHeroes, int Free, int Count, string? Err, int? MinOtherHeroes = null);

    /// <summary>จำนวนคนในแมปฟาร์มของทุก CH (ระบบแชนแนลของเกม) แล้วเลือก CH ที่แมปนั้นไม่มีใครก่อน:
    /// ถ้าไม่มี CH ไหนว่างเลย เลือก CH ที่แมปนี้มีคนน้อยที่สุด (เฉพาะ CH ที่คนนอกตี้น้อยกว่าที่นี่)</summary>
    async Task<ChannelPick> ReadChannels(string mapId, CancellationToken ct, bool allowOccupied = false, int keepHereHeroes = 1, int? maxFallbackHeroes = null)
    {
        await EvalAsync<bool>($$"""
            (() => { const C = window.NC && NC.OnlineChannels; window.__ncHop = null;
              if (!C || !C.loads) { window.__ncHop = JSON.stringify({ err: 'เกมไม่มีระบบแชนแนล' }); return true; }
              C.loads({{JsonSerializer.Serialize(mapId)}}).then(L => {
                const rows = L.channels || [], here = rows.find(r => r.here), grp = (here && here.group) || '';
                const allowOcc = {{(allowOccupied ? "true" : "false")}};
                const maxFb = {{(maxFallbackHeroes is { } mf ? mf.ToString() : $"(here && here.heroes != null ? Math.max(0, here.heroes - {keepHereHeroes} - 1) : 0)")}};
                const othersAll = rows.filter(r => !r.here && !r.full && !r.estimated && r.heroes != null);
                const minOtherHeroes = othersAll.length ? Math.min(...othersAll.map(r => r.heroes)) : null;
                const empty = rows.filter(r => !r.here && !r.full && !r.estimated && r.heroes === 0)
                  .sort((a, b) => (((a.group || '') === grp ? 0 : 1) - ((b.group || '') === grp ? 0 : 1))
                    || ((a.world ?? 1e9) - (b.world ?? 1e9)) || (a.ch - b.ch));
                let chosen = empty[0] || null;
                if (!chosen && (allowOcc || maxFb >= 1)) {
                  const occ = rows.filter(r => !r.here && !r.full && (allowOcc || (!r.estimated && r.heroes <= maxFb)))
                    .sort((a, b) => ((a.estimated ? 1 : 0) - (b.estimated ? 1 : 0))
                      || ((a.heroes ?? 1e9) - (b.heroes ?? 1e9))
                      || (((a.group || '') === grp ? 0 : 1) - ((b.group || '') === grp ? 0 : 1))
                      || ((a.world ?? 1e9) - (b.world ?? 1e9)) || (a.ch - b.ch));
                  chosen = occ[0] || null;
                }
                window.__ncHop = JSON.stringify({
                  here: here ? here.ch : C.current(),
                  hereHeroes: here ? here.heroes : null,
                  pick: chosen ? chosen.ch : null,
                  pickHeroes: chosen && chosen.heroes != null ? chosen.heroes : null,
                  free: empty.length,
                  count: rows.length,
                  minOtherHeroes
                });
              }).catch(e => { window.__ncHop = JSON.stringify({ err: String((e && e.message) || e) }); });
              return true; })()
            """, ct);
        for (int i = 0; i < 40; i++)
        {
            await Wait(500, ct);
            var s = await EvalAsync<string>("window.__ncHop || ''", ct);
            if (string.IsNullOrEmpty(s)) continue;
            using var d = JsonDocument.Parse(s);
            var r = d.RootElement;
            string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            int? I(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            return new ChannelPick(S("here"), I("hereHeroes"), S("pick"), I("pickHeroes"), I("free") ?? 0, I("count") ?? 0, S("err"), I("minOtherHeroes"));
        }
        return new ChannelPick(null, null, null, null, 0, 0, "เกมไม่ตอบจำนวนคนในแต่ละ CH ใน 20 วิ");
    }

    Task<string?> ChannelWhy(string ch, CancellationToken ct) =>
        EvalAsync<string>($"(() => {{ const C = window.NC && NC.OnlineChannels; return C && C.why ? C.why({JsonSerializer.Serialize(ch)}) : 'เกมไม่มีระบบแชนแนล'; }})()", ct);

    /// <summary>มีคนอื่นในแมปฟาร์ม: ดูก่อนว่ามี CH ว่างไหม (ไม่มีก็ฟาร์มต่อ ไม่วาร์ป) → วาร์ปกลับฐาน → ปิด AUTO (ฐานไม่มีมอน)
    /// → รอให้พ้นการต่อสู้ → อ่านใหม่แล้วย้ายไป CH ที่แมปฟาร์มไม่มีใคร · แอปพากลับไปฟาร์มต่อเองในรอบถัดไป</summary>
    async Task<CommandResult> WarpToFriend(WarpToFriendCmd c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.FriendName)) return CommandResult.Fail("ยังไม่ได้ระบุชื่อหัวตี้");
        var startMap = await Zone(ct) ?? "";
        await CloseWindows(ct);
        bool win = false;
        // กดปุ่ม "เพื่อน" บนเมนูบนตรง ๆ ก่อน ถ้าไม่เจอค่อยกด P เปิดหน้าต่างปาร์ตี้แล้วตรวจ/สลับไปหน้า "เพื่อน"
        if (await ClickRegex(@"^\s*เพื่อน\s*$", ct, "#sq button, #sq [role=button], #sq .btn, #sq a"))
        {
            for (int i = 0; i < 6 && !win; i++) { await Wait(150, ct); win = await AnyWindowOpen(ct); }
        }
        if (!win)
        {
            await Key("p", ct);
            for (int i = 0; i < 10 && !win; i++) { await Wait(150, ct); win = await AnyWindowOpen(ct); }
            if (!win) return CommandResult.Fail("กด P เปิดหน้าต่างปาร์ตี้/เพื่อนไม่ขึ้น");
            // เกมจำหน้าล่าสุดในหน้าต่าง P ไว้: ถ้าเปิดมาอยู่หน้า "เพื่อน" แล้ว (pg-friends แสดงอยู่) ไม่ต้องหาปุ่มสลับหน้า
            bool alreadyFriends = await EvalAsync<bool>("""
                (() => {
                  const pg = document.querySelector('#sq .win[data-sq=party] [data-f=pg-friends]');
                  if (pg && !pg.closest('[hidden]') && getComputedStyle(pg).display !== 'none' && pg.getBoundingClientRect().width > 0) return true;
                  const kw = document.querySelector('.kw-panel:not([hidden]) [data-pwtab=friends].on, .kw-panel:not([hidden]) [data-chtab=fr].on');
                  return !!kw;
                })()
                """, ct);
            if (!alreadyFriends)
            {
                bool clickedFriendTab =
                    await ClickRegex(@"^\s*เพื่อน", ct, "#sq .win button, #sq .win [role=button], #sq .win .btn, #sq .win a")
                    || await ClickSelector(".kw-panel:not([hidden]) [data-pwtab=friends], .kw-panel:not([hidden]) [data-chtab=fr]", ct);
                if (!clickedFriendTab)
                {
                    await CloseWindows(ct);
                    return CommandResult.Fail("ไม่เจอปุ่ม \"เพื่อน\" ในหน้าต่างปาร์ตี้");
                }
            }
        }

        string pos = "";
        for (int attempt = 0; attempt < 10 && string.IsNullOrEmpty(pos); attempt++)
        {
            await Wait(150, ct);
            pos = await EvalAsync<string>($$"""
                (() => { const want = {{JsonSerializer.Serialize(c.FriendName.Trim())}}.toLowerCase();
                  for (const w of document.querySelectorAll('#sq .win, .kw-panel')) {
                    if (w.closest('[hidden]') || w.getBoundingClientRect().width < 1) continue;
                    const btns = [...w.querySelectorAll('button, [role=button], .btn')].filter(b => !b.closest('[hidden]') && b.textContent.trim() === 'วาร์ป' && b.getBoundingClientRect().width > 0);
                    for (const b of btns) {
                      let row = b.parentElement;
                      for (let i = 0; i < 5 && row && row !== w; i++) {
                        const txt = (row.textContent || '').trim().toLowerCase();
                        if (txt.includes(want) && row.querySelectorAll('button, [role=button], .btn').length <= 6) {
                          const dis = !!b.disabled || b.classList.contains('disabled') || getComputedStyle(b).pointerEvents === 'none';
                          const r = b.getBoundingClientRect();
                          return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2, dis });
                        }
                        row = row.parentElement;
                      }
                    }
                  }
                  return ''; })()
                """, ct) ?? "";
        }
        if (string.IsNullOrEmpty(pos))
        {
            await CloseWindows(ct);
            return CommandResult.Fail($"ไม่พบปุ่ม \"วาร์ป\" ของ {c.FriendName} ในหน้าเพื่อน");
        }
        using var pd = JsonDocument.Parse(pos);
        if (pd.RootElement.GetProperty("dis").GetBoolean())
        {
            await CloseWindows(ct);
            return CommandResult.Fail($"ปุ่ม \"วาร์ป\" ของ {c.FriendName} กดไม่ได้ตอนนี้");
        }

        if (!await ClickAt(pos, ct))
        {
            await CloseWindows(ct);
            return CommandResult.Fail($"กดปุ่ม \"วาร์ป\" ของ {c.FriendName} ไม่สำเร็จ");
        }
        string? curMap = null, curCh = null;
        for (int i = 0; i < 80; i++)
        {
            await Wait(120, ct);
            curMap = await Zone(ct);
            curCh = await EvalAsync<string>("(window.NC && NC.OnlineChannels && NC.OnlineChannels.current()) || ''", ct);
            bool leftStart = !string.IsNullOrEmpty(curMap) && !string.Equals(curMap, startMap, StringComparison.Ordinal);
            bool mapOk = c.TargetMap == null ? (curMap != null && !_s.CampNames.Contains(curMap)) : string.Equals(curMap, c.TargetMap.Name, StringComparison.Ordinal);
            bool chOk = string.IsNullOrEmpty(c.TargetChannel) || string.Equals(curCh, c.TargetChannel, StringComparison.Ordinal);
            if ((mapOk || leftStart && c.TargetMap != null && !_s.CampNames.Contains(curMap!)) && chOk) break;
        }
        bool landedField = !string.IsNullOrEmpty(curMap) && !_s.CampNames.Contains(curMap);
        if (landedField) await PressAutoAsync(true, ct);
        await CloseWindows(ct);
        if (!string.IsNullOrEmpty(c.TargetChannel) && !string.Equals(curCh, c.TargetChannel, StringComparison.Ordinal))
            return CommandResult.Fail($"วาร์ปหน้าเพื่อนแล้วแต่ยังอยู่ CH {curCh} (หัวตี้อยู่ CH {c.TargetChannel})");
        // ต้องย้ายออกจากแมปเดิมจริงเท่านั้น (เดิมอยู่แมปมอนอื่นที่ไม่ใช่ camp และกดไม่ติด ดันถือว่าสำเร็จแล้ววนค้าง)
        bool movedMap = !string.IsNullOrEmpty(curMap) && !string.Equals(curMap, startMap, StringComparison.Ordinal);
        if (c.TargetMap != null && !string.Equals(curMap, c.TargetMap.Name, StringComparison.Ordinal) && movedMap && !_s.CampNames.Contains(curMap ?? ""))
            return CommandResult.Success($"วาร์ปหน้าเพื่อนมาอยู่ที่ {curMap}");
        return c.TargetMap == null && (movedMap || !string.IsNullOrEmpty(curMap) && !_s.CampNames.Contains(curMap))
            || c.TargetMap != null && string.Equals(curMap, c.TargetMap.Name, StringComparison.Ordinal)
            ? CommandResult.Success($"วาร์ปหน้าเพื่อนตาม {c.FriendName} แล้ว")
            : CommandResult.Fail($"กดวาร์ปหน้าเพื่อนแล้วแต่ยังอยู่ที่ {curMap}");
    }

    async Task<CommandResult> ChangeChannel(ChangeChannelCmd c, CancellationToken ct)
    {
        await StopQuestAuto(ct);
        var mapId = await EvalAsync<string>("(window.__nc && window.__nc.game && window.__nc.game.mapId) || ''", ct) ?? "";
        if (mapId == "") return CommandResult.Fail("ไม่รู้ว่าอยู่แมปไหน");
        int moveWait = await EvalAsync<int>("(() => { const s = window.NC && NC.Online && NC.Online.snap && NC.Online.snap.self; return Math.max(0, Math.ceil(((+(s && s.channelMoveAt) || 0) + 300000 - Date.now()) / 1000)); })()", ct);
        if (moveWait > 0) return CommandResult.Fail($"เกมให้ย้าย CH ห่างกัน 5 นาที (อีก {moveWait} วิ)") with { ChannelWaitSeconds = moveWait };

        string? wantCh = c.TargetChannel is { Length: > 0 } tc ? tc : null;
        string? from = null;
        int freeCount = 0;
        int? pickHeroes = null;
        int keepHeroes = 1 + Math.Max(0, c.PartyHere);
        int maxFallback = 0;
        if (wantCh == null)
        {
            var first = await ReadChannels(mapId, ct, allowOccupied: c.ForDepleted, keepHereHeroes: keepHeroes);
            if (first.Err != null) return CommandResult.Fail(first.Err);
            int strangers = first.HereHeroes is { } hh ? Math.Max(0, hh - keepHeroes) : 0;
            if (!c.ForDepleted && strangers < Math.Max(1, c.MinOthers))
                return CommandResult.Fail(strangers == 0 ? "คนอื่นออกจากแมปไปแล้ว" : $"คนอื่นเหลือน้อยกว่า {Math.Max(1, c.MinOthers)} คนแล้ว");
            maxFallback = Math.Max(0, strangers - 1);
            if (first.Pick == null)
                return CommandResult.Fail(first.MinOtherHeroes is { } mo
                    ? $"ทุก CH มีคนอย่างน้อย {mo} คน (ที่นี่คนอื่น {strangers} คน · ดู {first.Count} CH)"
                    : strangers > 1
                        ? $"ไม่มี CH ไหนที่ {c.FarmMap.Name} ว่างหรือคนน้อยกว่า {strangers} คน (ดู {first.Count} CH)"
                        : $"ไม่มี CH ไหนที่ {c.FarmMap.Name} ว่าง (ดู {first.Count} CH)") with { ChannelNoBetter = !c.ForDepleted };
            var why0 = await ChannelWhy(first.Pick, ct) ?? "";
            if (why0 != "" && !Regex.IsMatch(why0, "ต่อสู้|ร่ายเวท")) return CommandResult.Fail(why0);
            from = first.Here;
        }
        else
        {
            from = await EvalAsync<string>("(window.NC && NC.OnlineChannels && NC.OnlineChannels.current()) || ''", ct);
            if (string.Equals(from, wantCh, StringComparison.Ordinal)) return CommandResult.Success($"อยู่ CH {wantCh} แล้ว");
            var why0 = await ChannelWhy(wantCh, ct) ?? "";
            if (why0 != "" && !Regex.IsMatch(why0, "ต่อสู้|ร่ายเวท")) return CommandResult.Fail(why0);
        }

        await CloseWindows(ct);
        bool alreadyAtCamp = _s.CampNames.Contains(await Zone(ct) ?? "");
        if (!alreadyAtCamp)
        {
            var t = await Travel(new TravelCmd(c.Camp, true, null, null), ct, warpOnly: true);
            if (!t.Ok) return CommandResult.Fail("กลับฐานไม่ได้: " + t.Detail);
            bool arrived = false;
            for (int i = 0; i < 60 && !arrived; i++)
            {
                await Wait(1000, ct);
                arrived = _s.CampNames.Contains(await Zone(ct) ?? "");
            }
            if (!arrived) return CommandResult.Fail("วาร์ปแล้วแต่ไม่ถึงฐานใน 60 วิ");
        }
        if (await AutoIsOn(ct)) await PressAutoAsync(false, ct); // ฐานไม่มีมอน ปิดได้ ไม่ใช่กลางการสู้
        // เพิ่งกลับจากแมปมอน → ยืนรอที่ฐานให้ครบเวลาที่ตั้ง (ค่าตั้งต้น 60 วิ) ให้เซิร์ฟเวอร์พ้นสถานะต่อสู้
        // อยู่ฐานตั้งแต่แรกแล้ว → ไม่ต้องรอ 60 วิเปล่า (ลูป ChannelWhy ด้านล่างเช็ก "ต่อสู้/รออีก" ให้ต่อ)
        if (!alreadyAtCamp)
            await Task.Delay(TimeSpan.FromSeconds(c.WaitSeconds), ct);

        string targetCh;
        if (wantCh != null) targetCh = wantCh;
        else
        {
            var pick = await ReadChannels(mapId, ct, allowOccupied: c.ForDepleted, maxFallbackHeroes: c.ForDepleted ? int.MaxValue : maxFallback);
            if (pick.Err != null) return CommandResult.Fail(pick.Err);
            if (pick.Pick == null) return CommandResult.Fail($"ระหว่างรอ CH ว่าง/คนน้อยกว่าเดิมเต็มหมด (ดู {pick.Count} CH)") with { ChannelNoBetter = !c.ForDepleted };
            from = pick.Here ?? from;
            freeCount = pick.Free;
            pickHeroes = pick.PickHeroes;
            targetCh = pick.Pick;
        }
        var why = await ChannelWhy(targetCh, ct) ?? "";
        for (int i = 0; i < 15 && Regex.IsMatch(why, "ต่อสู้|ร่ายเวท|รออีก"); i++)
        {
            await Wait(2000, ct);
            why = await ChannelWhy(targetCh, ct) ?? "";
        }
        if (why != "") return CommandResult.Fail(why);

        await EvalAsync<bool>($$"""
            (() => { const C = NC.OnlineChannels, O = NC.Online; window.__ncHopRes = null; window.__ncHopMsg = '';
              if (!window.__ncHopL && O && O.on) { window.__ncHopL = 1; O.on('channel', e => { if (e && e.state !== 'moving') window.__ncHopMsg = e.message || e.state; }); }
              Promise.resolve(C.to({{JsonSerializer.Serialize(targetCh)}})).then(ok => { window.__ncHopRes = ok ? 'ok' : 'no'; })
                .catch(e => { window.__ncHopRes = 'no'; window.__ncHopMsg = String((e && e.message) || e); });
              return true; })()
            """, ct);
        string? res = null;
        for (int i = 0; i < 90 && string.IsNullOrEmpty(res); i++)
        {
            await Wait(1000, ct);
            res = await EvalAsync<string>("window.__ncHopRes || ''", ct);
        }
        var now = await EvalAsync<string>("(window.NC && NC.OnlineChannels && NC.OnlineChannels.current()) || ''", ct);
        if (res == "ok" && now == targetCh)
            return CommandResult.Success(wantCh != null
                ? $"ย้ายตามหัวตี้ CH {from} → {now}"
                : freeCount > 0
                    ? $"ย้าย CH {from} → {now} ({c.FarmMap.Name} ที่ CH นี้ไม่มีคน · ว่าง {freeCount} CH)"
                    : $"ย้าย CH {from} → {now} ({c.FarmMap.Name} ไม่มี CH ว่าง · ไป CH ที่คนน้อยสุด{(pickHeroes is { } ph ? $" {ph} คน" : "")})");
        var msg = await EvalAsync<string>("window.__ncHopMsg || ''", ct);
        return CommandResult.Fail(string.IsNullOrEmpty(res) ? "ย้าย CH ไม่เสร็จใน 90 วิ" : "เกมไม่ให้ย้าย CH" + (string.IsNullOrEmpty(msg) ? "" : ": " + msg));
    }

    async Task<CommandResult> UseBoost(UseBoostCmd c, CancellationToken ct)
    {
        var r = await EvalAsync<string>($$"""
            (() => { const G = window.NC && NC.GemShop, g = window.__nc && window.__nc.game, p = g && g.player, id = {{JsonSerializer.Serialize(c.ItemId)}};
              if (!G || !G.use || !p) return 'ไม่มีร้านเพชรในเกม';
              if (p.dead > 0) return 'ตัวละครหมดแรงอยู่';
              if (G.have(p, id) < 1) return 'ไม่มีใบเหลือ';
              if (G.boostLeftMs({{JsonSerializer.Serialize(c.Kind)}}) > 0) return 'ใบเดิมยังไม่หมดเวลา';
              return G.use(g, id) ? 'ok' : 'เกมไม่รับคำสั่งใช้'; })()
            """, ct);
        return r == "ok" ? CommandResult.Success("ใช้แล้ว") : CommandResult.Fail(r ?? "อ่านผลไม่ได้");
    }

    async Task<bool> AutoIsOn(CancellationToken ct) =>
        await EvalAsync<bool>("(() => { const e = document.querySelector('#sq [data-a=autoT] [data-f=afon]'); return !!e && !e.hidden; })()", ct);

    async Task<bool> AnyWindowOpen(CancellationToken ct) =>
        await EvalAsync<bool>("[...document.querySelectorAll('#sq .win, .kw-panel')].some(w => !w.closest('[hidden]') && w.getBoundingClientRect().width > 0)", ct);

    async Task<bool> IsVisibleText(string selector, string text, CancellationToken ct) =>
        await EvalAsync<bool>($"[...document.querySelectorAll({JsonSerializer.Serialize(selector)})].some(e => e.getBoundingClientRect().width > 0 && e.textContent.trim() === {JsonSerializer.Serialize(text)})", ct);

    Task<bool> ClickText(string text, CancellationToken ct, bool exact) =>
        ClickRegex(exact ? "^" + Regex.Escape(text) + "$" : Regex.Escape(text), ct, "#sq *");

    /// <summary>Click the smallest visible element under <paramref name="selector"/> whose text matches.</summary>
    async Task<bool> ClickRegex(string pattern, CancellationToken ct, string selector)
    {
        var js = $$"""
            (() => { const re = new RegExp({{JsonSerializer.Serialize(pattern)}}); let best = null;
              for (const e of document.querySelectorAll({{JsonSerializer.Serialize(selector)}})) {
                if (e.closest('[hidden]')) continue; const t = e.textContent.trim(); if (!re.test(t)) continue;
                const r = e.getBoundingClientRect(); if (r.width < 1 || r.height < 1) continue;
                const x = r.x + r.width / 2, y = r.y + r.height / 2; if (x < 0 || y < 0 || x > innerWidth || y > innerHeight) continue;
                if (!best || r.width * r.height < best.a) best = { x, y, a: r.width * r.height }; }
              return best ? JSON.stringify(best) : ''; })()
            """;
        return await ClickAt(await EvalAsync<string>(js, ct), ct);
    }

    async Task<bool> ClickSelector(string selector, CancellationToken ct)
    {
        var js = $$"""
            (() => { const e = [...document.querySelectorAll({{JsonSerializer.Serialize(selector)}})].find(e => !e.closest('[hidden]') && e.getBoundingClientRect().width > 0);
              if (!e) return ''; const r = e.getBoundingClientRect(); return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2 }); })()
            """;
        return await ClickAt(await EvalAsync<string>(js, ct), ct);
    }

    const string DetailMarker = "คลิกแมพเพื่อดูรายละเอียด";

    /// <summary>Clicks the pin (dragging the map if the pin is outside its viewport) and returns the
    /// detail panel text, only once the panel shows this map. Null if it never does.</summary>
    async Task<string?> SelectPinDetail(string name, CancellationToken ct)
    {
        int zooms = 0;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            var drag = await EvalAsync<string>($$"""
                (() => { const e = [...document.querySelectorAll('#mw-pins .mw-pin')].find(e => e.querySelector('.mw-tag b')?.textContent.trim() === {{JsonSerializer.Serialize(name)}});
                  if (!e) return '';
                  let vp = e.parentElement; while (vp && vp !== document.body) { const cs = getComputedStyle(vp); if (/(hidden|clip|auto|scroll)/.test(cs.overflow + cs.overflowX)) break; vp = vp.parentElement; }
                  const v = (vp || document.body).getBoundingClientRect(), r = e.getBoundingClientRect();
                  const x = r.x + r.width / 2, y = r.y + r.height / 2, m = 12;
                  if (x > v.left + m && x < v.right - m && y > v.top + m && y < v.bottom - m) return 'in';
                  const cx = v.x + v.width / 2, cy = v.y + v.height / 2;
                  return JSON.stringify({ cx, cy, dx: Math.max(-v.width / 2 + 20, Math.min(v.width / 2 - 20, cx - x)), dy: Math.max(-v.height / 2 + 20, Math.min(v.height / 2 - 20, cy - y)) }); })()
                """, ct);
            if (string.IsNullOrEmpty(drag)) return null;
            if (drag != "in")
            {
                var d = JsonDocument.Parse(drag).RootElement;
                double cx = d.GetProperty("cx").GetDouble(), cy = d.GetProperty("cy").GetDouble();
                double dx = d.GetProperty("dx").GetDouble(), dy = d.GetProperty("dy").GetDouble();
                await EnsureInputAllowed(ct);
                await Mouse("mouseMoved", cx, cy, ct);
                await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mousePressed", x = cx, y = cy, button = "left", clickCount = 1 }, ct);
                for (int i = 1; i <= 8; i++)
                    await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x = cx + dx * i / 8, y = cy + dy * i / 8, button = "left", buttons = 1 }, ct);
                await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x = cx + dx, y = cy + dy, button = "left", clickCount = 1 }, ct);
                await MapPause(ct);
                continue;
            }
            if (!await ClickPin(name, ct))
            {
                // ทั้งหมุดโดนป้ายบอกทางไปภูมิภาคอื่นบัง (ภูมิภาคที่แมปเยอะ หมุดเล็ก): กดซูมเข้า (+) ของเกม แล้วเลื่อนหาหมุดใหม่
                if (zooms++ >= 2 || !await ClickInView("#mw-world .wmr-zoom [data-z=\"1.5\"]", ct)) return null;
                await MapPause(ct);
                continue;
            }
            string panel = "";
            await WaitUntil(async () => { panel = await MapPanel(ct); return panel.StartsWith(name, StringComparison.Ordinal); }, 1200, ct);
            if (panel.StartsWith(name, StringComparison.Ordinal)) return panel;
        }
        return null;
    }

    async Task<bool> WaitUntil(Func<Task<bool>> ready, int maxMs, CancellationToken ct, int stepMs = 90)
    {
        for (int elapsed = 0; elapsed < maxMs; elapsed += stepMs)
        {
            if (await ready()) return true;
            await Wait(stepMs, ct);
        }
        return await ready();
    }

    /// <summary>ข้อความแผงรายละเอียดของหน้าต่างแผนที่ (เริ่มที่ชื่อแมปที่เลือกอยู่) · "" ถ้าไม่ได้เปิด</summary>
    async Task<string> MapPanel(CancellationToken ct)
    {
        var text = await EvalAsync<string>("""
            (() => { const w = [...document.querySelectorAll('#sq .win')].find(w => w.getBoundingClientRect().width > 0 && (w.querySelector('.tb')?.textContent || '').includes('แผนที่'));
              return w ? w.innerText : ''; })()
            """, ct) ?? "";
        var i0 = text.IndexOf(DetailMarker, StringComparison.Ordinal);
        return i0 >= 0 ? text[(i0 + DetailMarker.Length)..].TrimStart() : "";
    }

    /// <summary>เลื่อนปุ่มให้อยู่ในจอก่อน (ปุ่มในแผงรายละเอียดที่เลื่อนได้) แล้วคลิกตรงกลางปุ่ม</summary>
    async Task<bool> ClickInView(string selector, CancellationToken ct)
    {
        var js = $$"""
            (() => { const e = [...document.querySelectorAll({{JsonSerializer.Serialize(selector)}})].find(e => !e.closest('[hidden]') && e.getBoundingClientRect().width > 0);
              if (!e) return ''; e.scrollIntoView({ block: 'center', inline: 'nearest' }); const r = e.getBoundingClientRect();
              const x = r.x + r.width / 2, y = r.y + r.height / 2; if (x < 0 || y < 0 || x > innerWidth || y > innerHeight) return '';
              return JSON.stringify({ x, y }); })()
            """;
        return await ClickAt(await EvalAsync<string>(js, ct), ct);
    }

    /// <summary>Harness helper: open the map and read a pin's detail without travelling.</summary>
    public async Task<string?> ProbePinAsync(MapRef map, CancellationToken ct)
    {
        await CloseWindows(ct);
        await ClickSelector("#sq [data-a=M]", ct);
        await Pause(ct);
        await ClickRegex("^" + Regex.Escape(map.Region) + "$", ct, "#sq .tabs .tab");
        await Pause(ct);
        var d = await SelectPinDetail(map.Name, ct);
        await CloseWindows(ct);
        return d;
    }

    /// <summary>
    /// กดหมุดตรงจุดที่เห็นหมุดจริง: กลางหมุดอาจมีป้ายบอกทางไปภูมิภาคอื่นทับอยู่ (เคยกดโดนป้ายแทนหมุด ไร่ฟักทอง ทุกครั้ง
    /// ล่าบอสนางพญามดวาร์ปไม่ได้) จึงไล่หาจุดบนหมุดที่ไม่มีอะไรบัง ใกล้กลางหมุดที่สุด · false = ไม่เจอหมุด หรือโดนบังทั้งหมุด
    /// </summary>
    async Task<bool> ClickPin(string name, CancellationToken ct)
    {
        var js = $$"""
            (() => { const e = [...document.querySelectorAll('#mw-pins .mw-pin')].find(e => e.querySelector('.mw-tag b')?.textContent.trim() === {{JsonSerializer.Serialize(name)}});
              if (!e) return ''; let r = e.getBoundingClientRect();
              if (r.x + r.width / 2 < 0 || r.y + r.height / 2 < 0 || r.x + r.width / 2 > innerWidth || r.y + r.height / 2 > innerHeight) { e.scrollIntoView({ block: 'center', inline: 'center' }); r = e.getBoundingClientRect(); }
              const f = [0.5, 0.35, 0.65, 0.2, 0.8], pts = [];
              for (const fy of f) for (const fx of f) pts.push([r.x + r.width * fx, r.y + r.height * fy, Math.hypot(fx - 0.5, fy - 0.5)]);
              pts.sort((a, b) => a[2] - b[2]);
              for (const [x, y] of pts) { if (x < 0 || y < 0 || x > innerWidth || y > innerHeight) continue;
                const h = document.elementFromPoint(x, y); if (h && h.closest('.mw-pin') === e) return JSON.stringify({ x, y }); }
              return ''; })()
            """;
        return await ClickAt(await EvalAsync<string>(js, ct), ct);
    }

    async Task<bool> ClickAt(string? pointJson, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(pointJson)) return false;
        var p = JsonDocument.Parse(pointJson).RootElement;
        double x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble();
        await EnsureInputAllowed(ct);
        await Mouse("mouseMoved", x, y, ct);
        await Mouse("mousePressed", x, y, ct);
        await Mouse("mouseReleased", x, y, ct);
        return true;
    }

    async Task Mouse(string type, double x, double y, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _cdp.SendAsync("Input.dispatchMouseEvent", new { type, x, y, button = type == "mouseMoved" ? "none" : "left", clickCount = 1 }, ct);
    }

    async Task<CommandResult> Key(string key, CancellationToken ct)
    {
        await EnsureInputAllowed(ct);
        var (code, vk, text) = key switch
        {
            "ArrowRight" => ("ArrowRight", 39, (string?)null),
            "Escape" => ("Escape", 27, null),
            "m" => ("KeyM", 77, "m"),
            "z" => ("KeyZ", 90, "z"),
            "b" => ("KeyB", 66, "b"),
            "y" => ("KeyY", 89, "y"),
            "t" => ("KeyT", 84, "t"),
            "i" => ("KeyI", 73, "i"),
            "j" => ("KeyJ", 74, "j"),
            "p" => ("KeyP", 80, "p"),
            _ => (key, 0, null),
        };
        ct.ThrowIfCancellationRequested();
        await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = text == null ? "rawKeyDown" : "keyDown", key, code, windowsVirtualKeyCode = vk, text }, ct);
        ct.ThrowIfCancellationRequested();
        await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = "keyUp", key, code, windowsVirtualKeyCode = vk }, ct);
        return CommandResult.Success();
    }

    /// <summary>Checked before every input: right tab, visible, not minimized, wide enough.</summary>
    async Task EnsureInputAllowed(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (await WindowStateProblemAsync(ct) is { } w && !await RestoreWindowAsync(ct)) throw new InputBlockedException(w + " เปิดกลับขึ้นมาเองไม่ได้");
        var s = await EvalAsync<string>("location.href + '|' + document.visibilityState + '|' + innerWidth", ct) ?? "";
        var parts = s.Split('|');
        if (parts.Length < 3 || !parts[0].Contains("nightcamp")) throw new InputBlockedException("แท็บไม่ใช่หน้าเกม");
        if (parts[1] != "visible") throw new InputBlockedException("แท็บเกมไม่ได้แสดงอยู่");
        if (int.TryParse(parts[2], out var w2) && w2 < _s.MinViewportWidth && !await WidenWindowAsync(ct))
            throw new InputBlockedException("หน้าต่างแคบเกินไป");
    }

    /// <summary>หน้าต่างเกมถูกย่อแต่ต้องกด: เปิดกลับเป็นหน้าต่างปกติ แล้วรอจนหน้าเกมแสดงอยู่จริงก่อนกด (ตำแหน่งปุ่มถูกต้อง)</summary>
    async Task<bool> RestoreWindowAsync(CancellationToken ct)
    {
        try
        {
            var r = await _cdp.SendAsync("Browser.getWindowForTarget", null, ct);
            int id = r.GetProperty("windowId").GetInt32();
            await _cdp.SendAsync("Browser.setWindowBounds", new { windowId = id, bounds = new { windowState = "normal" } }, ct);
            for (int i = 0; i < 20; i++)
            {
                await Wait(250, ct);
                if (await WindowStateProblemAsync(ct) == null && await EvalAsync<string>("document.visibilityState", ct) == "visible")
                {
                    await Wait(500, ct); // ให้หน้าเกมวาดใหม่ครบก่อนกด
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex) when (ex is CdpException or JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    /// <summary>
    /// หน้าต่างเกมแคบเกิน (เช่นจัดหน้าต่างไว้ครึ่งจอ): ขยายให้กว้างพอเอง ไม่หยุดกดกลางทาง
    /// (เคยวาร์ปไปแล้วกด AUTO ไม่ได้เพราะหน้าต่างแคบ ตัวละครยืนเฉยจนตาย)
    /// </summary>
    async Task<bool> WidenWindowAsync(CancellationToken ct)
    {
        try
        {
            var r = await _cdp.SendAsync("Browser.getWindowForTarget", null, ct);
            int id = r.GetProperty("windowId").GetInt32();
            var b = r.GetProperty("bounds");
            if (b.GetProperty("windowState").GetString() != "normal")
                await _cdp.SendAsync("Browser.setWindowBounds", new { windowId = id, bounds = new { windowState = "normal" } }, ct);
            int width = b.TryGetProperty("width", out var bw) ? bw.GetInt32() : 0, height = b.TryGetProperty("height", out var bh) ? bh.GetInt32() : 0;
            await _cdp.SendAsync("Browser.setWindowBounds", new { windowId = id, bounds = new { width = Math.Max(width, 1280), height = Math.Max(height, 860) } }, ct);
            await Wait(400, ct);
            var w = await EvalAsync<int>("innerWidth", ct);
            return w >= _s.MinViewportWidth;
        }
        catch (Exception ex) when (ex is CdpException or JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    // หน่วงทุกจุดเป็นเลขสุ่ม: เว้นเท่ากันเป๊ะทุกครั้ง (เช่น 0.70 วิทุกปุ่มทุกรอบ) ดูออกง่ายว่าไม่ใช่คนกด
    Task Pause(CancellationToken ct) => Sleep(StepDelay ?? RandomBetween(_s.ClickDelayMinSec, _s.ClickDelayMaxSec), ct);
    Task MapPause(CancellationToken ct) => Sleep(MapStepDelay ?? RandomBetween(_s.MapDelayMinSec, _s.MapDelayMaxSec), ct);
    /// <summary>รอเกมโหลด/วนเช็กซ้ำ: สุ่ม 90–140% ของเวลาที่ระบุ (ไม่สั้นกว่าเดิมมาก เกมยังต้องมีเวลาโหลด)</summary>
    static Task Wait(int ms, CancellationToken ct) => Sleep(TimeSpan.FromMilliseconds(ms * (0.9 + Random.Shared.NextDouble() * 0.5)), ct);
    static Task Sleep(TimeSpan d, CancellationToken ct) => d > TimeSpan.Zero ? Task.Delay(d, ct) : Task.CompletedTask;
    public static TimeSpan RandomBetween(double minSec, double maxSec)
    {
        if (maxSec < minSec) (minSec, maxSec) = (maxSec, minSec);
        return TimeSpan.FromSeconds(Math.Max(0, minSec + Random.Shared.NextDouble() * (maxSec - minSec)));
    }

    async Task<T?> EvalAsync<T>(string expression, CancellationToken ct, bool awaitPromise = false)
    {
        var r = await _cdp.SendAsync("Runtime.evaluate", new { expression, returnByValue = true, awaitPromise }, ct);
        if (r.ValueKind != JsonValueKind.Object) return default;
        if (r.TryGetProperty("exceptionDetails", out var ex))
            throw new CdpException("JS error: " + ex.GetProperty("text").GetString());
        if (!r.TryGetProperty("result", out var res) || !res.TryGetProperty("value", out var v)) return default;
        return v.Deserialize<T>();
    }

    // ---------- parsing ----------

    static (int?, int?) Pair(string? s)
    {
        if (s == null) return (null, null);
        var p = s.Split('/');
        return p.Length == 2 ? (Int(p[0]), Int(p[1])) : (null, null);
    }

    static int? Int(string? s) => s != null && int.TryParse(Digits(s), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    static long? Long(string? s) => s != null && long.TryParse(Digits(s), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    static string Digits(string s) => new(s.Where(char.IsAsciiDigit).ToArray());

    /// <summary>เลเวลสูงสุด: เกมขึ้น "EXP MAX" แทน % (เดิมอ่านไม่ออก = ไม่จดความคืบหน้า/เงินเลยทั้งคืน)</summary>
    public static bool ExpMax(string? s) => s != null && s.Contains("MAX", StringComparison.OrdinalIgnoreCase);

    public static double? Exp(string? s)
    {
        if (s == null) return null;
        var m = Regex.Match(s, @"(\d+(?:\.\d+)?)\s*%");
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }
}
