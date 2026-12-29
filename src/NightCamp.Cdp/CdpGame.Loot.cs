using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

public sealed partial class CdpGame
{
    /// <summary>
    /// เดินเก็บของที่ดรอปรอบตัว (ไม่เกิน 1,100) ทีละชิ้น ใกล้สุดก่อน · ตัวเดินอยู่ในหน้าเกม ไม่ต้องรอรอบตรวจของแอป
    /// ข้าม: ของที่ตัวกรองของผู้เล่นไม่เอา กระเป๋าเต็ม ของหนัก เต็มกอง · เดินไปทับแล้ว 3 วิยังไม่ได้ = ข้ามชิ้นนั้น
    /// เลือดต่ำกว่า 35% = หยุดเดิน เปิด AUTO สู้/กินยา ถึง 60% ค่อยเก็บต่อ · ครบเวลา = เลิก
    /// </summary>
    internal const string LootDropsJs = """
        ((sec, stop) => {
          const G = () => window.__nc && window.__nc.game, g = G(), p = g && g.player, N = window.NC;
          const S0 = window.__ncBossLoot;
          const autoOn = gg => { try { if (N.Auto && !N.Auto.on) N.Auto.toggle(gg); } catch (e) {} };
          const end = S => { clearInterval(S.h); S.over = true; try { if (N.Travel && N.Travel.on && N.Travel.target && N.Travel.target.ncLoot) N.Travel.stop(''); } catch (e) {} const g2 = G(); if (g2 && g2.player && !(g2.player.dead > 0)) autoOn(g2); };
          if (stop) { const out = S0 ? { left: 0, taken: S0.taken, missed: S0.missed.size } : { left: 0, taken: 0, missed: 0 };
            if (S0 && !S0.over) { out.left = S0.list().length; end(S0); } window.__ncBossLoot = null; return JSON.stringify(out); }
          if (!g || !p || !N || !N.Travel || !N.Travel.go) return JSON.stringify({ err: 'ยังไม่อยู่ในเกม' });
          if (p.dead > 0) return JSON.stringify({ err: 'ตัวละครล้มอยู่' });
          const isBoss = e => !e.dead && e.hp > 0 && !e.dummy && !!(e.boss || e.s2Kind === 'boss' || (N.BOSSES || {})[e.type] || (N.BOSSES || {})[e.stype]) && Math.hypot(e.x - p.x, e.y - p.y) < 900;
          if ((g.enemies || []).some(isBoss)) return JSON.stringify({ alive: true });
          let S = S0;
          if (!S || S.map !== g.mapId || S.over) {
            if (S) clearInterval(S.h);
            S = window.__ncBossLoot = { map: g.mapId, taken: 0, missed: new Set(), known: new Set(), on: null, t0: Date.now(), over: false, h: 0 };
            const spot = l => l.fx0 !== undefined && l.fy0 !== undefined ? [l.fx0, l.fy0] : [l.x, l.y];
            const far = l => { const q = G().player, s = spot(l); return Math.hypot(s[0] - q.x, s[1] - q.y); };
            const wants = l => { const gg = G(), q = gg.player;
              if (!l || l.done || S.missed.has(l)) return false;
              if (l.inst && N.GEAR && N.GEAR.room && !N.GEAR.room(q)) return false;
              if (l.mat && N.matFull && N.matFull(q, l.mat)) return false;
              if (N.loadHolds && N.loadHolds(q, l)) return false;
              // ตัวกรองของผู้เล่น (ไม่ใช่กติกา "รอสัตว์เลี้ยงก่อน 20 วิ" ที่แอปครอบไว้)
              N.__ncInLoot = (N.__ncInLoot || 0) + 1;
              try { if (N.LootFilter && N.LootFilter.leaves && N.LootFilter.leaves(l)) return false; } finally { N.__ncInLoot--; }
              return far(l) <= 1100; };
            S.list = () => { const gg = G(); return gg && gg.player ? (gg.loot || []).filter(wants) : []; };
            const tick = () => { try {
              const g2 = G(), q = g2 && g2.player;
              if (!g2 || !q || g2.mapId !== S.map || q.dead > 0) { clearInterval(S.h); S.over = true; return; }
              if (Date.now() - S.t0 > sec * 1000) return end(S);
              const now = new Set(g2.loot || []);
              for (const l of S.known) if (!now.has(l) || l.done) { S.known.delete(l); if (!S.missed.has(l)) S.taken++; }
              const all = S.list(); for (const l of all) S.known.add(l);
              const hp = q.maxHp > 0 ? q.hp / q.maxHp : 1;
              if (S.rest ? hp < 0.6 : hp < 0.35) {
                if (!S.rest) { S.rest = true; S.on = null; if (N.Travel.on && N.Travel.target && N.Travel.target.ncLoot) N.Travel.stop(''); }
                return autoOn(g2);
              }
              S.rest = false;
              // สัตว์เลี้ยงกำลังคาบชิ้นไหนอยู่ ไปชิ้นอื่นก่อน
              const mine = all.filter(l => !l.petHeld).sort((a, b) => far(a) - far(b));
              if (S.on && !mine.includes(S.on.l)) S.on = null;
              if (!S.on) { if (!mine.length) return; S.on = { l: mine[0], t: Date.now(), near: 0 }; }
              const on = S.on, s = spot(on.l), d = far(on.l);
              if (d < 45) { on.near = on.near || Date.now(); if (Date.now() - on.near > 3000) { S.missed.add(on.l); S.on = null; return; } }
              if (Date.now() - on.t > 9000) { S.missed.add(on.l); S.on = null; return; }
              const T = N.Travel, same = T.on && T.target && T.target.ncLoot === on.l;
              if (d > 12 && !same) T.go(g2, { map: g2.mapId, x: s[0], y: s[1], r: 10, name: 'เก็บของ', ncLoot: on.l });
            } catch (e) { } };
            S.h = setInterval(tick, 150); tick();
          }
          return JSON.stringify({ left: S.over ? 0 : S.list().length, taken: S.taken, missed: S.missed.size });
        })
        """;

    async Task<CommandResult> LootDrops(LootDropsCmd c, CancellationToken ct)
    {
        var js = await EvalAsync<string>(LootDropsJs + $"({c.Seconds}, {(c.Stop ? "true" : "false")})", ct);
        if (string.IsNullOrEmpty(js)) return CommandResult.Fail("อ่านของที่ดรอปไม่ได้");
        using var d = JsonDocument.Parse(js);
        var r = d.RootElement;
        if (r.TryGetProperty("err", out var e)) return CommandResult.Fail(e.GetString() ?? "อ่านของที่ดรอปไม่ได้");
        if (r.TryGetProperty("alive", out _)) return CommandResult.Success("บอสยังอยู่") with { Loot = new(0, 0, 0, true) };
        int N(string k) => r.GetProperty(k).GetInt32();
        return CommandResult.Success($"เก็บแล้ว {N("taken")} ชิ้น เหลือ {N("left")}") with { Loot = new(N("left"), N("taken"), N("missed")) };
    }
}
