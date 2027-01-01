using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

public sealed partial class CdpGame
{
    /// <summary>
    /// เซ็ต 1-3 ที่มีอาวุธ (p.wsets) · รูนที่ใส่อยู่จริงอ่านจากเซิร์ฟเวอร์ (self.buildLoot.runes) · เซ็ตที่ไม่มี rv ไม่เปลี่ยนรูน
    /// สลับแล้วต้องถอดรูน = เกมคิดเหรียญ (กติกาเดียวกับ js/online/s2qol.js runeOut) · อ่านรูนไม่ได้ = ถือว่าเสียเหรียญ
    /// </summary>
    internal const string WeaponSetsJs = """
        const readSets = () => { const g = window.__nc && window.__nc.game, p = g && g.player; if (!p || !window.NC || !Array.isArray(p.wsets)) return null;
          const self = ((NC.OnlineWorld || {}).snap || {}).self, live = self && self.buildLoot && self.buildLoot.runes, cur = p.wset | 0, I = NC.ITEMS || {};
          const runesOf = i => i !== cur && p.wsets[i].rv ? p.wsets[i].runes || {} : live && typeof live === 'object' ? live : null;
          const free = (a, b) => { if (a === b || !p.wsets[b].rv) return true; const have = runesOf(a), want = p.wsets[b].runes || {}; if (!have) return false;
            return !Object.keys(have).some(k => (Array.isArray(have[k]) ? have[k] : []).some((r, i) => !!r && r !== ((Array.isArray(want[k]) ? want[k] : [])[i] || ''))); };
          // ราคาถอดรูนตามขั้นของรูน (NC.BL.RUNE_COST.unsock) · ต่ำกว่า Lv 40 เกมไม่คิด · ไม่รู้ราคา = null
          const price = ((NC.BL || {}).RUNE_COST || {}).unsock, cost = (a, b) => { const have = runesOf(a), want = p.wsets[b].runes || {}; if (!have || !Array.isArray(price)) return null; if (NC.LV40 && NC.LV40.free && NC.LV40.free(p)) return 0;
            let n = 0; for (const k of Object.keys(have)) (Array.isArray(have[k]) ? have[k] : []).forEach((r, i) => { if (r && r !== ((Array.isArray(want[k]) ? want[k] : [])[i] || '')) n += +price[+String(r).split(':')[1]] || 0; }); return n; };
          const costs = i => { const o = {}; for (const j of nos) if (!free(i, j)) { const c = cost(i, j); if (c != null) o[j + 1] = c; } return o; };
          const nos = p.wsets.map((s, i) => s && s.weapon && I[s.weapon] ? i : -1).filter(i => i >= 0);
          return nos.map(i => { const id = p.wsets[i].weapon, it = I[id], el = it.element || 'neutral'; let why = null;
            if (i !== cur) { try { if (p.owned && p.owned.has && !p.owned.has(id)) why = 'ไม่มีอาวุธของเซ็ตนี้ในกระเป๋า'; else if (it.lvReq && p.lv < it.lvReq) why = 'เลเวลไม่ถึง'; else if (NC.canWield && !NC.canWield(p, id)) why = 'อาชีพนี้ใช้อาวุธของเซ็ตนี้ไม่ได้'; } catch (e) {} }
            return { No: i + 1, Weapon: String(it.name || id), Element: String(((NC.ELEMENT_INFO || {})[el] || {}).th || el), On: i === cur, FreeTo: nos.filter(j => free(i, j)).map(j => j + 1), CostTo: costs(i), Why: why }; }); };
        """;

    public async Task<IReadOnlyList<WeaponSet>?> ReadWeaponSetsAsync(CancellationToken ct)
    {
        try
        {
            var json = await EvalAsync<string>("(() => { " + WeaponSetsJs + " const s = readSets(); return s ? JSON.stringify(s) : ''; })()", ct);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<List<WeaponSet>>(json);
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
    }

    /// <summary>ใส่เซ็ตด้วยคำสั่งเดียวกับปุ่มเซ็ตในหน้าสวมใส่ แล้วรอเกมตอบ · ต้องถอดรูน (เสียเหรียญ) = สลับเฉพาะเมื่อ pay</summary>
    internal static string WearSetJs(int no, bool pay) => "(async () => { " + WeaponSetsJs + $" const no = {no}, pay = {(pay ? "true" : "false")};" + """
         const g = window.__nc && window.__nc.game, all = readSets(); if (!all) return 'อ่านเซ็ตจากเกมไม่ได้';
          const to = all.find(s => s.No === no), on = all.find(s => s.On); if (!to) return 'เซ็ตนี้ยังไม่ได้ตั้งในเกม'; if (to.On) return '';
          if (!NC.wearWeaponSetTo) return 'เกมไม่มีคำสั่งสลับเซ็ต'; if (to.Why) return to.Why;
          if (!on || !on.FreeTo.includes(no) && !(pay && no in on.CostTo)) return 'ต้องถอดรูนออก (เสียเหรียญ) จึงไม่สลับ';
          NC.wearWeaponSetTo(g, no - 1);
          for (let i = 0; i < 25; i++) { await new Promise(r => setTimeout(r, 100)); if ((g.player.wset | 0) === no - 1) return ''; }
          return 'IN_COMBAT'; })()
        """.Replace("IN_COMBAT", Engine.SetInCombat);

    async Task<CommandResult> WearSet(WearSetCmd c, CancellationToken ct) =>
        await EvalAsync<string>(WearSetJs(c.No, c.Pay), ct, awaitPromise: true) is { } why
            ? why.Length == 0 ? CommandResult.Success() : CommandResult.Fail(why)
            : CommandResult.Fail("เกมไม่ตอบ");
}
