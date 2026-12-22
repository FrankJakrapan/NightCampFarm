using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

public sealed partial class CdpGame
{
    // ---------- อาชีพเสริม (Auto Season) ----------
    //
    // ทำแบบผู้เล่นกดเอง: ใช้ฟังก์ชันเดียวกับที่ปุ่ม B ของเกมเรียก (NC.Life.work = เริ่มทำที่ต้นไม้/สายแร่/แปลง/ริมบ่อ,
    // NC.Life.strike = ฟัน/เคาะ) และกด B ค้าง/ปล่อยตอนตกปลา · ไม่ใช้ AUTO อาชีพเสริมของเกม (NC.QuestAuto ต้องใช้ Premium)
    // ทำที่ฟาร์มหิ่งห้อย (homefarm): แมปปลอดภัย ไม่มีมอน มีต้นไม้ ลานหิน บ่อบัว และแปลงผักครบ
    // ตัวทำงานผูกกับรอบเฟรมของเกม (จังหวะกดต้องไวกว่ารอบตรวจของแอป) · แอปสั่งซ้ำทุกรอบตรวจ: ติดตั้งครั้งเดียว อัปเดตโค้ดทุกครั้ง

    const string LifeRunnerJs = """
        (() => {
          const NC = window.NC, g0 = NC && NC.game, p0 = g0 && g0.player, L = NC && NC.Life;
          if (%JOB% === null && !window.__ncLife) return JSON.stringify({ st: 'idle', msg: '' });
          if (!g0 || !p0 || !L || !L.work || !NC.Travel || !NC.partyUpdate) return JSON.stringify({ st: 'none', msg: 'ยังไม่เข้าเกม' });
          const R = window.__ncLife || (window.__ncLife = { job: null, st: 'idle', msg: '' });
          const JOB = %JOB%, TARGET = %TARGET% || 'homefarm', HOME = 'homefarm', TAU = Math.PI * 2;
          const dist = (a, b, c, d) => Math.hypot(a - c, b - d);
          const say = (st, msg) => { R.st = st; R.msg = msg; };
          const tag = (s) => { if (!R.msg.endsWith(s)) R.msg += s; }; // (ต่อท้ายข้อความครั้งเดียว: บางรอบไม่ได้ say ใหม่)
          const typing = () => { const t = document.activeElement; return !!t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA'); };
          // (กดที่ body เหมือนคีย์บอร์ดจริง: ตัวตกปลาของเกมดักไว้ที่ window ขาลงแล้วหยุดต่อ · กดที่ window ตรง ๆ ร้านลุงโกโก้ (B) เปิดด้วย)
          const key = (type) => document.body.dispatchEvent(new KeyboardEvent(type, { code: 'KeyB', key: 'b', bubbles: true, cancelable: true }));
          const OW = NC.OnlineWorld, online = () => !!(OW && OW.ready), srv = () => (OW && OW.snap && OW.snap.self) || {};
          const down = (game) => { if (!R.held && !game.paused && !typing()) { key('keydown'); R.held = true; } };
          const up = () => { if (R.held) { key('keyup'); R.held = false; } };
          const nodesHere = (game) => { const out = []; for (const f of L.finders) { const a = f(game); if (a) for (const n of a) out.push(n); } return out; };
          const byWarp = (game, x, y) => (game.portals || []).some((pt) => ((x - pt.x) / 200) ** 2 + ((y - pt.y) / 126) ** 2 < 1);
          function standAt(game, p, n) {
            const w = game.world, D = Math.max(50, Math.min(85, (n.reach || 120) - 38)), a0 = Math.atan2(p.y - n.y, p.x - n.x);
            for (const da of [0, 0.5, -0.5, 1, -1, 1.6, -1.6, 2.2, -2.2, Math.PI]) {
              const x = n.x + Math.cos(a0 + da) * D, y = n.y + Math.sin(a0 + da) * D * 0.7;
              if ((!w.fits || w.fits(x, y, 24)) && !byWarp(game, x, y)) return [x, y];
            }
            return byWarp(game, n.x, n.y + 40) ? null : [n.x, n.y + 40];
          }
          const go = (game, x, y, r, name) => NC.Travel.go(game, { map: game.mapId, x, y, r, name });

          // ---- ฟัน/เคาะ: กดตอนจุดอยู่ในรอยขวาน / ประกายสว่าง (ได้ของเพิ่ม) · รอนานเกินก็กดเลย (ยังนับเป็นการฟันปกติ)
          function strikeFrame(game, p) {
            const a = p.lifeAct, m = a.mg;
            say('work', (a.node && a.node.label) || L.SKILLS[a.skill].name);
            if (!m || a.cd > 0 || a.queued) return;
            const since = (performance.now() - (R.lastStrike || 0)) / 1000;
            if (since < 0.5) return;
            let good;
            if (m.kind === 'ring') good = Math.abs(Math.atan2(Math.sin(m.ang - m.notch), Math.cos(m.ang - m.notch))) < m.half * 0.7;
            else { const b = (1 - Math.cos((m.t / m.per) * TAU)) / 2; good = b > m.thr + 0.03 && m.t > m.per * 0.22; }
            if (good || since > 2.2) { L.strike(game, p); R.lastStrike = performance.now(); }
          }
          // ---- ตกปลา: ออนไลน์เซิร์ฟเวอร์เป็นคนตัดสิน (ปลากิน ดึงได้ หลุด) · กดตามช่วงของเซิร์ฟเวอร์ ไม่ใช่ของจอ
          //      กดค้างให้แรงเหวี่ยงขึ้นแล้วปล่อย · รอทุ่นจม (ห้ามกด = ดึงเบ็ดกลับ) · ปลากินกดทันที · ดึง: กดค้าง/ปล่อยให้เข็มอยู่ช่องเขียว
          const grp = (ph) => ({ ready: 'i', aim: 'i', fly: 'o', wait: 'o', nibble: 'o', bite: 'b', reel: 'r', lift: 'd', claim: 'd', show: 'd', lost: 'd' })[ph] || ph;
          function fishFrame(game, p, dt) {
            const a = p.fishAct, sf = online() ? srv().fishing : null, ph = sf ? sf.phase : a.phase;
            // จอกับเซิร์ฟเวอร์ไม่ตรงกันนานเกิน 4 วิ (เช่นปลาหลุดฝั่งเซิร์ฟเวอร์แต่จอยังค้างท่าดึง): เลิกแล้วเริ่มใหม่
            if (sf && grp(sf.phase) !== grp(a.phase)) R.desync = (R.desync || 0) + dt; else R.desync = 0;
            if (R.desync > 4) { R.desync = 0; up(); L.stopFishing(game, p); R.look = 1.5; R.movedAt = performance.now(); R.lost = (R.lost || 0) + 1; say('fish', 'จอค้าง · เริ่มตกใหม่'); return; }
            if (ph !== 'ready') R.readyT = 0;
            if (ph !== 'aim') R.aimT = 0;
            switch (ph) {
              case 'ready': up(); if ((R.readyT = (R.readyT || 0) + dt) > 0.7 && a.phase === 'ready') { R.readyT = 0; down(game); } say('fish', 'เหวี่ยงเบ็ด'); break;
              case 'aim': {
                R.aimT = (R.aimT || 0) + dt;
                const pw = sf && typeof sf.power === 'number' ? sf.power : a.power;
                if (!R.held) { if (a.phase === 'ready' || a.phase === 'aim') down(game); }
                else if (pw >= 0.8 || R.aimT > 1.4) up();
                say('fish', 'เหวี่ยงเบ็ด'); break;
              }
              case 'fly': case 'wait': case 'nibble': up(); R.biteT = 0; say('fish', 'รอปลากินเบ็ด'); break;
              case 'bite':
                // (จอยังไม่เห็นปลากิน: กดตอนนี้ = ดึงเบ็ดกลับบนจอ · รอจอตามทันแป๊บเดียว)
                if ((a.phase === 'wait' || a.phase === 'nibble') && (R.biteT = (R.biteT || 0) + dt) < 0.25) break;
                down(game); say('fish', 'ปลากินเบ็ด ตวัด!'); break;
              case 'reel': {
                const T = sf && typeof sf.T === 'number' ? sf.T : a.T, lo = (sf && sf.gLo) || a.gLo || 0.36, hi = (sf && sf.gHi) || a.gHi || 0.7;
                const mid = (lo + hi) / 2, band = Math.max(0.02, (hi - lo) * 0.18);
                if (T < mid - band) down(game); else if (T > mid + band) up();
                say('fish', 'ดึงปลา ' + Math.round(((sf && sf.C) || a.C || 0) * 100) + '%'); break;
              }
              default: up();
            }
          }
          function gatherTick(game, p, skill) {
            const S = L.SKILLS[skill], have = L.lvOf(p, skill), tier = L.toolTier(p, S.tool), now = performance.now();
            if (!R.bad) R.bad = new Map();
            if (now < (R.workT || 0)) return; // (เกมยังไม่ตอบการเริ่มครั้งก่อน: ไม่กดรัว)
            const n0 = R.node;
            if (n0) {
              R.node = null;
              if ((!n0.ok || n0.ok()) && dist(p.x, p.y, n0.x, n0.y) < (n0.reach || 130) + 20) {
                R.workT = now + 1200;
                L.work(game, p, n0);
                R.lastStrike = performance.now();
                if (!p.lifeAct && !(p.casting || p.channel || p.skillLock > 0)) R.bad.set(n0, now + 60000);
                return;
              }
              if (!n0.ok || n0.ok()) R.bad.set(n0, now + 30000);
            }
            const list = nodesHere(game).filter((m) => m.skill === skill && !(R.bad.get(m) > now) && (!m.ok || m.ok()) && have >= (m.lv || 1) && (!m.tier || tier >= m.tier));
            // (เลเวลสูงสุดที่ทำได้ก่อน: ได้ EXP อาชีพมากกว่า · ข้อ Season นับทุกชิ้นเท่ากัน)
            list.sort((a, b) => (b.lv || 1) - (a.lv || 1) || dist(a.x, a.y, p.x, p.y) - dist(b.x, b.y, p.x, p.y));
            const m = list[0];
            if (!m) {
              R.depleted = true;
              // ระหว่างรอเกิดใหม่: ไปดูแปลงผักที่ปลูกค้างไว้ (เฉพาะฟาร์มหิ่งห้อย)
              if (game.mapId === HOME && careTick(game, p, false)) { tag(' (ระหว่างรอ' + (skill === 'mine' ? 'แร่' : 'ต้นไม้') + 'เกิด)'); return; }
              say('wait', skill === 'mine' ? 'รอสายแร่เกิดใหม่' : 'รอต้นไม้เกิดใหม่'); return;
            }
            R.depleted = false;
            R.node = m;
            if (dist(p.x, p.y, m.x, m.y) < (m.reach || 130) - 10 && !byWarp(game, p.x, p.y)) { say('work', 'เริ่ม' + S.name); return; }
            const sp = standAt(game, p, m);
            if (!sp) { R.bad.set(m, now + 600000); R.node = null; return; }
            go(game, sp[0], sp[1], 26, S.name);
            say('walk', 'เดินไป' + (m.label || S.name));
          }
          function fishTick(game, p) {
            const ponds = (game.world && game.world.ponds) || [];
            if (!ponds.length || !NC.Water || !NC.Water.shorePoint) { say('error', 'ไม่เจอบ่อปลาในฟาร์ม'); return; }
            let best = null;
            for (const pond of ponds) { const s = NC.Water.shorePoint(pond, p.x, p.y); if (!best || s.d < best.d) best = { pond, x: s.x, y: s.y, d: s.d }; }
            const now = performance.now();
            if (best.d < 110) {
              const n = L.nearest(game, p);
              // (เซิร์ฟเวอร์ไม่รับการเริ่มตกตอนตัวยังเดิน: ตกในจอได้แต่ไม่นับ ไม่ได้ปลาจริง · ยืนนิ่งให้ครบก่อน)
              if (n && n.skill === 'fish' && now - (R.movedAt || 0) < 1200) { say('fish', 'ยืนนิ่งก่อนเริ่มตก'); return; }
              if (n && n.skill === 'fish') { if (now < (R.workT || 0)) return; R.workT = now + 1500; R.readyT = 0; R.fishGo = 0; L.work(game, p, n); say('fish', 'เริ่มตกปลา'); return; }
              R.shoreTry = (R.shoreTry || 0) + 1; // (ต้นไม้ใกล้กว่าบ่อ: ขยับไปจุดอื่นริมบ่อ)
            }
            // จุดยืน: ฟาร์มหิ่งห้อยใช้ปลายทางเดินเหนือบ่อก่อน · ไปไม่ถึง (เดิน 3 รอบแล้วยังไกล) ค่อยวนไปจุดอื่นรอบบ่อ
            if ((R.fishGo = (R.fishGo || 0) + 1) % 3 === 0) R.shoreTry = (R.shoreTry || 0) + 1;
            const k = R.shoreTry || 0;
            if (game.mapId === HOME && k === 0) go(game, 720, 1872, 24, 'ริมบ่อ');
            else {
              const ang = Math.atan2(best.y - best.pond.y, best.x - best.pond.x) + (k % 6) * 0.6;
              const s = NC.Water.shorePoint(best.pond, best.pond.x + Math.cos(ang) * (best.pond.rx + 45), best.pond.y + Math.sin(ang) * (best.pond.ry + 35));
              go(game, s.x + Math.cos(ang) * 40, s.y + Math.sin(ang) * 30, 30, 'ริมบ่อ');
            }
            say('walk', 'เดินไปริมบ่อบัว');
          }
          function buySeeds(game, p, plots, crop) {
            const m = L.mentors.find((x) => x.id === 'rabbit'), cr = L.CROPS[crop] || {}, nm = 'เมล็ด' + (cr.name || crop);
            if (!m) { say('error', 'ไม่เจอยายกระต่าย'); return; }
            if (dist(p.x, p.y, m.x, m.y) > 140) { go(game, m.x + 40, m.y + 70, 50, m.name); say('walk', 'ไปซื้อ' + nm + 'ที่ยายกระต่าย'); return; }
            const now = performance.now();
            if (now < (R.buyT || 0)) return;
            R.buyT = now + 2000;
            if ((R.buys = (R.buys || 0) + 1) > 4) { R.buys = 0; R.buyT = now + 60000; say('error', 'ซื้อ' + nm + 'ไม่ได้ (เหรียญไม่พอ?) · ลองใหม่อีก 1 นาที'); return; }
            const n = Math.max(1, Math.min(12, plots.filter((q) => q.verb === 'ปลูกผัก' || q.verb === 'พรวนดิน').length));
            if ((p.coins || 0) < (cr.price || 5) * n) { say('error', 'เหรียญไม่พอซื้อเมล็ด'); return; }
            if (m.act) m.act(game, p, 'seed', crop, { dataset: { act: 'seed:' + crop + ':' + n } });
            say('buy', 'ซื้อ' + nm + ' ' + n + ' ถุง');
          }
          // ---- แปลงผัก: ไล่อีกา (ยืนใกล้ = บินหนี ไม่งั้นจิกผักเสียดาว) · เก็บที่สุก · รดน้ำ · (plant) พรวน ปลูก ซื้อเมล็ด
          //      ทำทั้งตอนข้อปลูกผัก และตอนรอแร่/ต้นไม้เกิดใหม่ (plant = false: ดูแลผักที่ปลูกค้างไว้ ไม่ปลูกเพิ่ม)
          function crowNow(p) {
            if (!online()) return null;
            const now = performance.now(), list = (srv().farmCrows || []).filter((c) => c.phase !== 'out' && !(R.crowSkip && R.crowSkip.get(c.id) > now));
            list.sort((x, y) => dist(x.x, x.y, p.x, p.y) - dist(y.x, y.y, p.x, p.y));
            return list[0] || null;
          }
          function careTick(game, p, plant, crop) {
            const now = performance.now();
            crop = crop || 'carrot';
            const seed = (L.CROPS[crop] || {}).seed || 'sd_' + crop;
            if (!R.crowSkip) R.crowSkip = new Map();
            const c = crowNow(p);
            if (c) {
              if (dist(p.x, p.y, c.x, c.y) > 100) { go(game, c.x, c.y + 50, 30, 'ไล่อีกา'); say('walk', 'ไปไล่อีกาที่แปลงผัก'); R.crowAt = 0; return true; }
              // (ยืนใกล้แล้วไม่ยอมไป 8 วิ: ไม่สนตัวนี้ 1 นาที)
              if (!R.crowAt) R.crowAt = now; else if (now - R.crowAt > 8000) { R.crowSkip.set(c.id, now + 60000); R.crowAt = 0; }
              say('work', 'ไล่อีกา'); return true;
            }
            R.crowAt = 0;
            const pop = document.querySelector('.lf-pop:not([hidden])');
            if (pop) { const b = plant && pop.querySelector('button[data-seed="' + crop + '"]:not([disabled])'); if (b) b.click(); else if (L.closePop) L.closePop(); return true; }
            const plots = (game.world.lfPlots || []).filter((n) => !n.ok || n.ok());
            if (!plots.length) return false;
            if (NC.matCount(p, seed) > 0) R.buys = 0;
            if (!R.plotT) R.plotT = new Map();
            const free = plots.filter((n) => !(R.plotT.get(n) > now));
            let want = free.find((n) => n.verb === 'เก็บเกี่ยว') || free.find((n) => n.verb === 'รดน้ำ');
            if (!want && plant) want = free.find((n) => n.verb === 'ปลูกผัก') || free.find((n) => n.verb === 'พรวนดิน');
            if (want && want.verb === 'ปลูกผัก' && NC.matCount(p, seed) <= 0) {
              if (takeTrip(p, seed, Math.min(stored(p, seed), 24))) { tripTick(game, p); return true; } // (เมล็ดที่ฝากคลังไว้: เบิกก่อนซื้อใหม่)
              buySeeds(game, p, plots, crop); return true;
            }
            if (!want) return false;
            if (dist(p.x, p.y, want.x, want.y) > 80) { go(game, want.x, want.y + 46, 30, 'แปลงผัก'); say('walk', 'เดินไปแปลงผัก (' + want.verb + ')'); return true; }
            const verb = want.verb;
            L.work(game, p, want);
            R.plotT.set(want, now + 1800);
            say('work', verb + 'แปลงที่ ' + (want.plot.i + 1));
            return true;
          }
          // แปลงผักต้องดูแลตอนนี้ไหม (อีกาลง · สุกแล้ว · ต้องรดน้ำ · แปลงว่างที่ปลูกได้)
          function farmDue(game, p) {
            if (crowNow(p)) return true;
            const now = performance.now(), plots = (game.world.lfPlots || []).filter((n) => (!n.ok || n.ok()) && !(R.plotT && R.plotT.get(n) > now));
            const seedOk = !(R.buyT - now > 10000); // (ซื้อเมล็ดไม่ได้เพิ่งล้ม: ไม่นับแปลงว่าง ตกปลาต่อ)
            return plots.some((n) => n.verb === 'เก็บเกี่ยว' || n.verb === 'รดน้ำ' || (seedOk && (n.verb === 'ปลูกผัก' || n.verb === 'พรวนดิน')));
          }
          function farmTick(game, p) {
            if (careTick(game, p, true)) return;
            const plots = (game.world.lfPlots || []).filter((n) => !n.ok || n.ok());
            if (!plots.length) { say('wait', 'รอแปลงผักโหลด'); return; }
            const lb = plots.map((n) => String(n.label || '')).find((s) => /อีก/.test(s));
            const grow = lb ? 'รอผักโต ' + lb.replace(/^.*?อีก\s*/, 'อีก ').replace(/\s*★.*$/, '') : 'รอผักโต';
            // ระหว่างรอผักโต: ไปตกปลาที่บ่อข้างแปลงไปพลาง (ผักต้องดูแลเมื่อไร เลิกตกแล้วกลับมาที่แปลง)
            const ponds = (game.world && game.world.ponds) || [];
            if (ponds.length && NC.Water && NC.Water.shorePoint && !(R.fishOffT > performance.now())) { fishTick(game, p); R.msg = grow + ' · ' + R.msg; return; }
            say('wait', grow);
          }
          // ---- ตลาดกลาง (ร้านลุงโกโก้ กลางค่าย): ดูราคาได้จากทุกที่ ซื้อต้องยืนที่ร้าน
          //      ซื้อเฉพาะวัตถุดิบที่ไม่มีในตัวและปลูก/ตกเองตอนนี้ไม่ได้ · เท่าที่ต้องใช้ · ถูกสุดก่อน · ไม่เกินชิ้นละ MK_UNIT_MAX
          const MK_UNIT_MAX = 10000, MK_AGE = 300000;
          const payOf = (p) => (NC.Bound && NC.Bound.free ? NC.Bound.free(p, 'gold') : p.coins || 0);
          const matName = (id) => ((NC.MATERIALS || {})[id] || {}).name || id;
          function mkHook() {
            if (R.mkHooked || !OW || !OW.eventHooks) return;
            R.mkHooked = true; R.mk = R.mk || {}; R.mkAsk = [];
            OW.eventHooks.push((ev) => {
              if (!ev) return;
              if (ev.type === 'cmarket' && ev.kind === 'find') {
                const i = ev.seq && OW.commandSeq ? R.mkAsk.findIndex((x) => OW.commandSeq(x[1]) === ev.seq) : R.mkAsk.length ? 0 : -1;
                if (i < 0) return;
                const id = R.mkAsk.splice(i, 1)[0][0];
                R.mk[id] = { t: performance.now(), list: ((ev.listings && ev.listings.list) || []).map((l) => ({ id: l.id, n: l.n, price: l.price, mine: !!l.mine, ok: l.buyable !== false && !(Array.isArray(l.band) && (l.price < l.band[0] || l.price > l.band[1])) })) };
              } else if (ev.type === 'cmarket' && ev.kind === 'buy' && R.trip) R.trip.done = true;
              else if (ev.type === 'error' && R.trip && R.trip.sentAt && performance.now() - R.trip.sentAt < 5000) R.trip.err = String(ev.message || ev.code || 'ทำไม่ได้');
            });
          }
          function mkAsk(ids) {
            mkHook();
            const now = performance.now();
            if (!online() || !R.mkHooked || now < (R.mkSentT || 0)) return;
            for (const id of ids) {
              const m = R.mk[id];
              if (m && now - m.t < MK_AGE) continue;
              const q = { action: 'cmarket', kind: 'find', find: { k: 'mat', ids: [id], sort: 'price', page: 0 } };
              R.mk[id] = { t: now, list: m ? m.list : null };
              R.mkAsk.push([id, q]); if (R.mkAsk.length > 16) R.mkAsk.shift();
              OW.send(q);
              R.mkSentT = now + 1500;
              return;
            }
          }
          // ร้านที่ถูกสุดที่ซื้อครบ need ได้ (ซื้อร้านแรกก่อน ที่เหลือหาใหม่รอบหน้า) · null = ซื้อไม่ครบ/แพงเกิน/เหรียญไม่พอ
          const tripBad = (kind, id) => !!(R.tripBad && R.tripBad[kind + ':' + id] > performance.now());
          function mkPick(p, id, need) {
            const m = R.mk && R.mk[id];
            if (!m || !m.list || tripBad('buy', id)) return null;
            let left = need, cost = 0, first = null;
            for (const l of m.list.slice().sort((x, y) => x.price - y.price)) {
              if (l.mine || !l.ok || l.price > MK_UNIT_MAX || !(l.n > 0)) continue;
              const n = Math.min(l.n, left);
              if (!first) first = { kind: 'buy', id, listing: l.id, n, price: l.price };
              cost += n * l.price; left -= n;
              if (left <= 0) break;
            }
            return left <= 0 && cost <= payOf(p) ? first : null;
          }
          // ของในคลังลุงโกโก้ (เกมใช้ของในคลังได้เฉพาะตอนอยู่ในค่าย: ทำที่ฟาร์มต้องเบิกใส่กระเป๋าก่อน)
          const stored = (p, id) => (NC.matStored ? NC.matStored(p, id) : (p.matStore && p.matStore[id]) || 0);
          function takeTrip(p, id, n) {
            if (n <= 0 || tripBad('take', id)) return false;
            R.trip = { kind: 'take', id, n, at: performance.now() };
            return true;
          }
          // ไปร้านลุงโกโก้ แล้วซื้อจากตลาดกลาง (buy) หรือเบิกจากคลัง (take) · true = ยังทำอยู่
          function tripTick(game, p) {
            mkHook();
            const t = R.trip, Sh = NC.Shop, now = performance.now(), nm = matName(t.id), verb = t.kind === 'take' ? 'เบิก' : 'ซื้อ';
            const quit = (why, skip) => {
              if (skip) { R.tripBad = R.tripBad || {}; R.tripBad[t.kind + ':' + t.id] = now + skip; }
              R.trip = null; if (R.mk) delete R.mk[t.id];
              if (why) say('error', why);
              return false;
            };
            if (!Sh || !Sh.npc) return quit('ไม่เจอร้านลุงโกโก้', 600000);
            if (now - t.at > 240000) return quit(verb + nm + 'ไม่สำเร็จ (นานเกินไป) · ทำอย่างอื่นก่อน', 600000);
            if (t.err) return quit(verb + nm + 'ไม่ได้: ' + t.err, /ขายหมด|ปิดไปแล้ว/.test(t.err) ? 0 : 600000);
            if (t.sentAt) {
              const got = NC.matCount(p, t.id) - t.had;
              if (got >= t.n || (got > 0 && now - t.sentAt > 8000)) { R.trip = null; if (R.mk) delete R.mk[t.id]; say(t.kind, verb + nm + ' ' + got + ' ชิ้นแล้ว'); return false; }
              if (now - t.sentAt > (t.done ? 6000 : 8000)) return quit((t.kind === 'take' ? 'คลัง' : 'ร้าน') + 'ไม่ตอบการ' + verb + nm, 120000);
              return true;
            }
            if (game.mapId !== 'camp' || dist(p.x, p.y, Sh.npc.x, Sh.npc.y) > Sh.talk - 10) {
              if (!NC.Travel.on) NC.Travel.go(game, { map: 'camp', x: Sh.npc.x, y: Sh.npc.y + 60, r: Math.max(40, Sh.talk - 60), name: 'ร้านลุงโกโก้' });
              say('walk', 'ไป' + verb + nm + ' ' + t.n + ' ชิ้นที่' + (t.kind === 'take' ? 'คลัง' : 'ตลาดกลาง') + ' (ร้านลุงโกโก้)');
              return true;
            }
            t.had = NC.matCount(p, t.id); t.sentAt = now;
            if (t.kind === 'take') {
              OW.send({ action: 'matstore', kind: 'take', itemId: t.id, count: t.n });
              say('take', 'เบิก' + nm + ' ' + t.n + ' ชิ้นจากคลัง');
              return true;
            }
            if (t.n * t.price > payOf(p)) return quit('เหรียญไม่พอซื้อ' + nm, 600000);
            OW.send({ action: 'cmarket', kind: 'buy', listingId: t.listing, count: t.n });
            say('buy', 'ซื้อ' + nm + ' ' + t.n + ' ชิ้น · ชิ้นละ ' + t.price.toLocaleString('en-US') + ' เหรียญ');
            return true;
          }

          // ---- ทำอาหาร: มีวัตถุดิบครบจานไหนก็ทำเลย (ทำได้ทุกที่นอกดันเจี้ยนเมื่อพ้นการต่อสู้ 8 วิ: NC.CraftGo)
          //      ยังไม่ครบ: แต่ละจานดูของที่ขาด (พอสำหรับจำนวนจานที่ข้อ Season ยังขาด) ·
          //        ปลาซิว/เพิร์ช = ตกเองที่บ่อบัว · ผักที่เลเวลทำฟาร์มถึง = ปลูกเอง · ที่เหลือ = ซื้อที่ตลาดกลาง
          //      เลือกจานแรกที่หาของได้ครบ · ไม่มีจานไหนครบ: ตกปลา + ปลูกแครอทเก็บเลเวลทำฟาร์ม (ปลูกสมุนไพรฮีลได้ที่ Lv 10)
          //      แล้วดูตลาดใหม่ทุก 5 นาที
          function cropOf(id) { for (const k in L.CROPS) if (L.CROPS[k].mat === id) return k; return null; }
          function dishesLeft() {
            try { const s = NC.SeasonPass.steps(Date.now()).find((x) => /ทำอาหาร/.test(x.words || '') && x.have < x.need); return s ? Math.max(1, Math.min(5, s.need - s.have)) : 1; } catch (e) { return 1; }
          }
          function cookPlans(p) {
            const C = NC.Cook, n = dishesLeft(), farmLv = L.lvOf(p, 'farm'), cookLv = L.lvOf(p, 'cook'), pot = L.toolTier(p, 'pot'), out = [];
            for (const d of C.DISHES) {
              if (d.lv > cookLv || d.pot > pot) continue;
              const pl = { d, fish: {}, grow: null, take: [], buy: [], miss: [], levelUp: true };
              for (const id in d.mats) {
                let lack = d.mats[id] * n - NC.matCount(p, id);
                if (lack <= 0) continue;
                const keep = tripBad('take', id) ? 0 : Math.min(stored(p, id), lack); // (มีในคลัง: เบิกมาใช้ก่อน ไม่หาใหม่)
                if (keep > 0) { pl.take.push({ id, n: keep }); lack -= keep; if (lack <= 0) continue; }
                const crop = cropOf(id);
                if (id === 'fs_minnow' || id === 'fs_perch') { pl.fish[id] = lack; continue; }
                if (crop && farmLv >= L.CROPS[crop].lv) { pl.grow = pl.grow || crop; continue; }
                const b = mkPick(p, id, lack);
                if (b) { pl.buy.push(b); continue; }
                pl.miss.push(id);
                if (!crop) pl.levelUp = false;
              }
              out.push(pl);
            }
            return out;
          }
          function cookTick(game, p) {
            const C = NC.Cook, now = performance.now();
            R.need = null;
            if (!C || !C.cook || !C.canCook) { say('error', 'ไม่เจอระบบทำอาหารของเกม'); return; }
            const ready = C.DISHES.find((d) => !C.canCook(p, d, 1));
            if (ready) {
              if (now < (R.cookT || 0)) { say('work', 'รอผลทำ' + ready.name); return; }
              if (NC.CraftGo && NC.CraftGo.ok && !NC.CraftGo.ok(game)) { say('wait', 'รอพ้นการต่อสู้ก่อนทำอาหาร'); return; }
              R.cookT = now + 4000;
              C.cook(game, ready.id, 1);
              say('work', 'ทำ' + ready.name);
              return;
            }
            const plans = cookPlans(p);
            mkAsk([...new Set([].concat(...plans.map((x) => x.miss.concat(x.buy.map((b) => b.id)))))]);
            const pl = plans.find((x) => !x.miss.length) || plans.find((x) => x.levelUp) || plans[0];
            if (!pl) { say('error', 'ยังไม่มีจานที่ทำได้ (เลเวลทำอาหาร/หม้อ)'); return; }
            if (!pl.miss.length && pl.take.length && takeTrip(p, pl.take[0].id, pl.take[0].n)) { tripTick(game, p); return; }
            if (!pl.miss.length && pl.buy.length) { R.trip = Object.assign({ at: now }, pl.buy[0]); tripTick(game, p); return; }
            // ผักที่ต้องใช้ปลูกเองได้: ปลูกตัวนั้น · ขาดผักที่เลเวลยังไม่ถึง (ไม่มีขายด้วย): ปลูกแครอทเก็บเลเวล
            const leveling = pl.miss.some((id) => cropOf(id));
            const crop = pl.grow || (leveling ? 'carrot' : null);
            const fishLack = Object.keys(pl.fish);
            // (ปลาครบแล้วเหลือแค่ติดเลเวล: บอกแอปเลย แอปสลับไปฝึกปลูกผักให้ถึงก่อน)
            if (leveling && !fishLack.length) {
              const need = L.CROPS[cropOf(pl.miss.find((id) => cropOf(id)))] || {};
              if (need.lv) R.need = { skill: 'farm', lv: need.lv, why: 'ปลูก' + need.name + 'ทำ' + pl.d.name };
            }
            if (careTick(game, p, !!crop, crop || 'carrot')) { tag(' (หาของทำ' + pl.d.name + ')'); return; }
            if (fishLack.length) {
              fishTick(game, p);
              R.msg = 'ตกปลาทำ' + pl.d.name + ' (ขาด' + fishLack.map((id) => matName(id) + ' ' + pl.fish[id]).join(' · ') + ') · ' + R.msg.replace(/^ตกปลาทำ.*?\) · /, '');
              return;
            }
            const missTxt = pl.miss.map(matName).join(' · ');
            if (leveling) {
              const herb = L.CROPS[cropOf(pl.miss.find((id) => cropOf(id)))] || {};
              say('wait', 'ปลูกผักเก็บเลเวลทำฟาร์ม (Lv ' + L.lvOf(p, 'farm') + '/' + (herb.lv || '?') + ') ให้ปลูก' + (herb.name || missTxt) + 'ได้ · ตลาดยังไม่มีขาย · รอผักโต');
              return;
            }
            if (pl.miss.length) { say('wait', 'ขาด ' + missTxt + ' · ตลาดกลางยังไม่มีขาย (ดูใหม่ทุก 5 นาที)'); return; }
            if (pl.grow) { say('wait', 'รอ' + (L.CROPS[pl.grow].name || 'ผัก') + 'โต'); return; }
            say('wait', 'รอทำ' + pl.d.name);
          }

          R.frame = function (game, dt) {
            const p = game.player, job = R.job;
            if (!job || !p) { up(); return; }
            if (p.dead > 0) { up(); say('dead', 'หมดแรงอยู่'); return; }
            if (p.sit && NC.Rest && NC.Rest.standUp && (R.standT = (R.standT || 0) - dt) <= 0) { R.standT = 2; NC.Rest.standUp(game); return; }
            if (NC.Travel.on || srv().moving) R.movedAt = performance.now();
            if ((job === 'fish' || job === 'cook') && p.fishAct) {
              // ตกในจออยู่แต่เซิร์ฟเวอร์ไม่ได้ตกด้วย (ไม่รับการเริ่ม): ปลาไม่นับ · เลิกแล้วเริ่มใหม่ตอนยืนนิ่ง
              const ol = NC.OnlineLife && NC.OnlineLife.fish;
              if (online() && ol && ol.started && !srv().fishing) {
                if ((R.noSrv = (R.noSrv || 0) + dt) > 3) { R.noSrv = 0; up(); L.stopFishing(game, p); R.look = 1.5; R.movedAt = performance.now(); R.lost = (R.lost || 0) + 1; say('fish', 'เกมไม่รับการตก · เริ่มใหม่'); return; }
              } else R.noSrv = 0;
              return fishFrame(game, p, dt);
            }
            // ทำฟาร์ม ตกปลารอผักโตอยู่: ตกต่อจนผักต้องดูแล (ไม่ตัดตอนปลากินเบ็ด/กำลังดึง) แล้วค่อยเลิกไปที่แปลง
            if (job === 'farm' && p.fishAct) {
              if ((R.dueT = (R.dueT || 0) - dt) <= 0) { R.dueT = 0.5; R.due = farmDue(game, p); }
              const ph = (online() && srv().fishing && srv().fishing.phase) || p.fishAct.phase;
              if (!R.due || ['bite', 'reel', 'lift', 'claim', 'show'].includes(ph)) {
                const ol = NC.OnlineLife && NC.OnlineLife.fish;
                if (online() && ol && ol.started && !srv().fishing) {
                  if ((R.noSrv = (R.noSrv || 0) + dt) > 3) { R.noSrv = 0; up(); L.stopFishing(game, p); R.look = 1.5; R.movedAt = performance.now(); R.lost = (R.lost || 0) + 1; return; }
                } else R.noSrv = 0;
                fishFrame(game, p, dt);
                if (!/^รอผักโต/.test(R.msg)) R.msg = 'รอผักโต · ' + R.msg;
                return;
              }
            }
            if ((job === 'wood' || job === 'mine') && p.lifeAct) return strikeFrame(game, p);
            up();
            if (p.lifeAct && L.stopWork) L.stopWork(game, p); // (งานอื่นค้างอยู่: ปล่อยก่อน)
            if (p.fishAct && L.stopFishing) L.stopFishing(game, p);
            if ((R.look = (R.look || 0) - dt) > 0) return;
            R.look = 0.3;
            if (R.trip && tripTick(game, p)) return;
            if (game.mapId !== TARGET) {
              if (TARGET === HOME && game.mapId === 'camp') { if (!NC.Travel.on) NC.Travel.go(game, { map: HOME, x: 1500, y: 1300, r: 160, name: 'ฟาร์มหิ่งห้อย' }); say('walk', 'เดินไปฟาร์มหิ่งห้อย'); }
              else say(TARGET === HOME ? 'need-camp' : 'need-travel', 'ต้องเดินทางไปแมปเป้าหมาย');
              return;
            }
            if (NC.Auto && NC.Auto.on && !NC.Travel.on && (R.autoT = (R.autoT || 0) - 0.3) <= 0) { R.autoT = 2; NC.Auto.toggle(game); return; }
            if (NC.Travel.on || p.skillLock > 0 || game.paused || p.lifeAct || p.fishAct) return;
            // อีกาลงแปลงผัก: ไปไล่ก่อน (ไม่งั้นจิกผักเสียดาว) แล้วค่อยทำงานต่อ
            if (job !== 'farm' && job !== 'cook' && crowNow(p) && careTick(game, p, false)) return;
            if (job === 'farm') return farmTick(game, p);
            if (job === 'cook') return cookTick(game, p);
            if (job === 'fish') return fishTick(game, p);
            return gatherTick(game, p, job);
          };
          if (!R.hooked) {
            R.hooked = true;
            NC.partyUpdate.around('ncfarm-life', function (next, game, dt) {
              const r = next(game, dt);
              try { if (R.frame) R.frame(game, dt); } catch (e) { R.err = String((e && e.message) || e); }
              return r;
            });
          }
          if (R.job !== JOB || R.target !== TARGET) {
            const g = NC.game, p = g.player;
            R.job = JOB; R.target = TARGET; R.node = null; R.bad = new Map(); R.plotT = new Map(); R.buys = 0; R.shoreTry = 0; R.err = ''; R.trip = null; R.depleted = false;
            up();
            if (p.lifeAct && L.stopWork) L.stopWork(g, p);
            if (p.fishAct && L.stopFishing) L.stopFishing(g, p);
            if (NC.Travel.on && NC.Travel.stop) NC.Travel.stop('');
            say(JOB ? 'start' : 'idle', JOB ? 'เริ่ม' : 'หยุดแล้ว');
          }
          const p = NC.game.player;
          return JSON.stringify({ st: R.st, msg: R.msg, err: R.err || '', map: NC.game.mapId, depleted: !!R.depleted,
            lv: JOB && L.lvOf ? L.lvOf(p, JOB) : 0, travel: !!NC.Travel.on,
            lvs: L.lvOf ? Object.fromEntries(['wood', 'mine', 'fish', 'farm', 'cook'].map((k) => [k, L.lvOf(p, k) | 0])) : null,
            need: R.job === 'cook' && R.need ? R.need : null });
        })()
        """;

    public async Task<IReadOnlyList<LifeSpot>?> ReadLifeSpotsAsync(CancellationToken ct)
    {
        string json;
        try
        {
            json = await EvalAsync<string>("""
                (() => {
                  const g = window.__nc && window.__nc.game, p = g && g.player, L = window.NC && NC.Life;
                  if (!g || !p || !window.NC || !NC.MAPS || !L || !L.SKILLS) return '';
                  const W = NC.MapWin, QN = NC.QuarryNet;
                  const RN = Object.fromEntries((NC.WORLD_REGIONS || []).map(r => [r.id, r.name]));
                  const daily = new Set(Object.values(NC.MAPS).map(m => m && m.dailyDun).filter(Boolean));
                  let mineLv = 0; try { mineLv = L.lvOf ? L.lvOf(p, 'mine') || 0 : 0; } catch (e) {}
                  const skills = ['mine', 'wood', 'fish', 'farm'];
                  const have = Object.fromEntries(skills.map(k => [k, L.lvOf ? (L.lvOf(p, k) || 1) : 1]));
                  const tier = Object.fromEntries(skills.map(k => [k, L.toolTier && L.SKILLS[k] ? (L.toolTier(p, L.SKILLS[k].tool) || 0) : 99]));
                  // ข้อมูลจุดเกิดอาชีพเสริมจาก Night Camp Wiki (ใช้เมื่อแมปยังไม่ถูกโหลด world)
                  const GUIDE = {
                    mine: {
                      homefarm:  [[1,1,14]],
                      batcave:   [[1,1,14],[3,1,17]],
                      quarry1:   [[1,1,14],[3,1,17],[6,1,24]],
                      quarry2:   [[1,1,14],[3,1,17],[6,1,24]],
                      quarry3:   [[1,1,14],[3,1,17],[6,1,24]],
                      antmine1:  [[6,1,24],[10,2,32]],
                      antmine2:  [[6,1,24],[10,2,32],[13,2,40]],
                      antmine3:  [[6,1,24],[10,2,32],[13,2,40]],
                      crypt1:    [[13,2,40],[16,2,50],[18,3,58]],
                      crypt2:    [[13,2,40],[16,2,50],[18,3,58]],
                      silver1:   [[10,2,32],[13,2,40],[16,2,50],[18,3,58]],
                      silver2:   [[13,2,40],[16,2,50],[18,3,58]],
                      canyon:    [[20,3,62]],
                      canyon2:   [[20,3,62]],
                      volcano:   [[23,3,75],[25,4,85]],
                      lavavent1: [[23,3,75],[25,4,85],[28,4,120]],
                      lavavent2: [[23,3,75],[25,4,85],[28,4,120]],
                      meteor1:   [[23,3,75],[25,4,85],[28,4,120]],
                      meteor2:   [[23,3,75],[25,4,85],[28,4,120]],
                      meteor3:   [[23,3,75],[25,4,85],[28,4,120]],
                      meteor4:   [[25,4,85],[28,4,120]],
                      meteor5:   [[25,4,85],[28,4,120]],
                      meteor6:   [[25,4,85],[28,4,120]],
                      meteor7:   [[25,4,85],[28,4,120]],
                      puppet2:   [[28,4,120]],
                      grave1:    [[28,4,120]],
                      grave2:    [[28,4,120]],
                      bell6:     [[28,4,120]],
                    },
                    wood: {
                      meadow:    [[1,1,12]],
                      homefarm:  [[1,1,14]],
                      farm:      [[1,1,14]],
                      graveyard: [[1,1,14]],
                      woods:     [[1,1,14],[5,1,22]],
                      wind:      [[5,1,22]],
                      marsh:     [[9,2,32]],
                      swamp:     [[9,2,32]],
                      swamp2:    [[9,2,32]],
                      burnt:     [[13,2,40]],
                      volcano:   [[13,2,40]],
                      canyon:    [[17,3,55]],
                      nroad:     [[21,3,70]],
                      lake:      [[5,1,22],[21,3,70]],
                      prime:     [[25,4,95]],
                    },
                    fish: {
                      homefarm:  [[1,1,10],[5,1,16],[12,1,24],[20,1,35]],
                      marsh:     [[1,1,12],[4,1,16],[6,1,20],[8,1,24],[9,1,26]],
                      graveyard: [[8,1,24],[12,1,30]],
                      woods:     [[10,1,28],[14,1,34]],
                      swamp:     [[9,1,26],[14,1,34],[16,1,38]],
                      lake:      [[1,1,12],[3,1,14],[5,1,18],[12,1,28],[15,1,36],[18,1,42],[20,1,48],[26,1,65]],
                      volcano:   [[20,3,50],[22,3,60],[28,3,90]],
                    },
                    farm: {
                      homefarm:  [[1,1,10]],
                    },
                  };
                  const out = [];
                  for (const [id, M] of Object.entries(NC.MAPS)) {
                    if (!M || !M.name || M.pvp || M.gwar) continue;
                    if (M.dailyDun || daily.has(id)) continue;
                    if (M.secret && !(NC.secretKnown && NC.secretKnown(id))) continue;
                    let path = null; try { path = id === g.mapId ? [id] : (NC.MapRoute && NC.MapRoute.pathTo ? NC.MapRoute.pathTo(g.mapId, id) : [id]); } catch (e) {}
                    if (!path) continue;
                    const way = [...path, id];
                    const needMine = Math.max(0, ...way.map(k => (NC.MAPS[k] || {}).mineLv || 0));
                    if (needMine > mineLv) continue;
                    if (QN && QN.shut && way.some(k => { try { return QN.shut(k); } catch (e) { return false; } })) continue;

                    let info = null; try { info = NC.mapInfo ? NC.mapInfo(id) : null; } catch (e) {}
                    let lv = info && info.lv;
                    if (!(lv && lv[1] > 0) && M.lv && !/ไม่มีมอน/.test(M.lvText || '')) {
                      const ls = (M.spawns || []).map(s => M.lv[s[0]]).filter(x => x && x[1] > 0);
                      if (ls.length) lv = [Math.min(...ls.map(x => x[0])), Math.max(...ls.map(x => x[1]))];
                    }
                    const hasMon = !!(lv && lv[1] > 0);
                    let reg = null; try { reg = W && W.regOf ? W.regOf(id) : null; } catch (e) {}
                    const region = RN[reg] || reg || '';

                    // รวบรวม node ทั้งจาก L.finders (จำลอง game ของแมปนั้น) และ array ใน M
                    const raw = [];
                    const fakeGame = Object.assign({}, g, { mapId: id, world: M, portals: M.portals || [] });
                    if (Array.isArray(L.finders)) {
                      for (const f of L.finders) {
                        try { const a = f(fakeGame); if (Array.isArray(a)) for (const n of a) if (n) raw.push(n); } catch (e) {}
                      }
                    }
                    for (const prop of ['ores', 'trees', 'nodes', 'fish', 'spots', 'rocks', 'veins', 'herbs', 'crops']) {
                      if (Array.isArray(M[prop])) for (const n of M[prop]) if (n) raw.push(n);
                    }
                    if (!raw.length && Array.isArray(M.ponds) && M.ponds.length) raw.push({ skill: 'fish', lv: 1, exp: 10 });
                    if (!raw.length && Array.isArray(M.lfPlots) && M.lfPlots.length) raw.push({ skill: 'farm', lv: 1, exp: 10 });
                    for (const sk of skills) {
                      const gNodes = (GUIDE[sk] && GUIDE[sk][id]) || [];
                      for (const [lv0, tr0, xp0] of gNodes) raw.push({ skill: sk, lv: lv0, tier: tr0, exp: xp0 });
                    }

                    for (const sk of skills) {
                      const usable = raw.filter(n => n.skill === sk && have[sk] >= (n.lv || 1) && (!n.tier || tier[sk] >= n.tier));
                      if (!usable.length) continue;
                      let maxLv = 1, maxExp = 0;
                      for (const n of usable) {
                        const nl = n.lv || 1;
                        if (nl > maxLv) maxLv = nl;
                        const ex = typeof n.exp === 'number' ? n.exp : (typeof n.xp === 'number' ? n.xp : nl * 10);
                        if (ex > maxExp) maxExp = ex;
                      }
                      out.push({ id, name: M.name, region, skill: sk, maxLv, exp: maxExp, nodes: usable.length, mon: hasMon });
                    }
                  }
                  out.sort((a, b) => (b.exp - a.exp) || (b.maxLv - a.maxLv) || (b.nodes - a.nodes));
                  return JSON.stringify(out);
                })()
                """, ct) ?? "";
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
        if (json.Length == 0) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var list = new List<LifeSpot>();
            foreach (var x in d.RootElement.EnumerateArray())
            {
                string S(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                int I(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                bool B(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                list.Add(new LifeSpot(S("id"), S("name"), S("region"), S("skill"), I("maxLv"), I("exp"), I("nodes"), B("mon")));
            }
            return list;
        }
        catch (JsonException) { return null; }
    }

    async Task<CommandResult> LifeRun(string? job, string? mapId, CancellationToken ct)
    {
        var js = LifeRunnerJs
            .Replace("%JOB%", job == null ? "null" : JsonSerializer.Serialize(job))
            .Replace("%TARGET%", mapId == null ? "null" : JsonSerializer.Serialize(mapId));
        var json = await EvalAsync<string>(js, ct) ?? "";
        if (string.IsNullOrEmpty(json)) return CommandResult.Fail("อ่านสถานะงานอาชีพเสริมไม่ได้");
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var st = S("st");
        var msg = S("msg") + (S("err") is { Length: > 0 } e ? $" (ข้อผิดพลาด: {e})" : "");
        if (st == "none") return CommandResult.Fail(msg) with { LifeState = st };
        bool depleted = r.TryGetProperty("depleted", out var dp) && dp.ValueKind == JsonValueKind.True;
        Dictionary<string, int>? lvs = null;
        if (r.TryGetProperty("lvs", out var lv) && lv.ValueKind == JsonValueKind.Object)
        {
            lvs = [];
            foreach (var x in lv.EnumerateObject()) if (x.Value.TryGetInt32(out var n) && n > 0) lvs[x.Name] = n;
        }
        LifeNeed? need = null;
        if (r.TryGetProperty("need", out var nd) && nd.ValueKind == JsonValueKind.Object
            && nd.TryGetProperty("skill", out var sk) && nd.TryGetProperty("lv", out var nl) && nl.TryGetInt32(out var nlv))
            need = new LifeNeed(sk.GetString() ?? "", nlv, nd.TryGetProperty("why", out var w) ? w.GetString() ?? "" : "");
        return CommandResult.Success(msg) with { LifeState = st, LifeLevels = lvs, LifeNeed = need, LifeDepleted = depleted };
    }

    Task<CommandResult> LifeWork(LifeWorkCmd c, CancellationToken ct) => LifeRun(c.Skill, c.MapId, ct);
    Task<CommandResult> LifeStop(CancellationToken ct) => LifeRun(null, null, ct);
}
