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
          const nos = p.wsets.map((s, i) => s && s.weapon && I[s.weapon] ? i : -1).filter(i => i >= 0);
          return nos.map(i => { const id = p.wsets[i].weapon, it = I[id], el = it.element || 'neutral'; let why = null;
            if (i !== cur) { try { if (p.owned && p.owned.has && !p.owned.has(id)) why = 'ไม่มีอาวุธของเซ็ตนี้ในกระเป๋า'; else if (it.lvReq && p.lv < it.lvReq) why = 'เลเวลไม่ถึง'; else if (NC.canWield && !NC.canWield(p, id)) why = 'อาชีพนี้ใช้อาวุธของเซ็ตนี้ไม่ได้'; } catch (e) {} }
            return { No: i + 1, Weapon: String(it.name || id), Element: String(((NC.ELEMENT_INFO || {})[el] || {}).th || el), On: i === cur, FreeTo: nos.filter(j => free(i, j)).map(j => j + 1), Why: why }; }); };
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

    /// <summary>ใส่เซ็ตด้วยคำสั่งเดียวกับปุ่มเซ็ตในหน้าสวมใส่ แล้วรอเกมตอบ · ไม่สลับถ้าต้องถอดรูน (เสียเหรียญ)</summary>
    internal static string WearSetJs(int no) => "(async () => { " + WeaponSetsJs + $" const no = {no};" + """
         const g = window.__nc && window.__nc.game, all = readSets(); if (!all) return 'อ่านเซ็ตจากเกมไม่ได้';
          const to = all.find(s => s.No === no), on = all.find(s => s.On); if (!to) return 'เซ็ตนี้ยังไม่ได้ตั้งในเกม'; if (to.On) return '';
          if (!NC.wearWeaponSetTo) return 'เกมไม่มีคำสั่งสลับเซ็ต'; if (to.Why) return to.Why;
          if (!on || !on.FreeTo.includes(no)) return 'ต้องถอดรูนออก (เสียเหรียญ) จึงไม่สลับ';
          NC.wearWeaponSetTo(g, no - 1);
          for (let i = 0; i < 25; i++) { await new Promise(r => setTimeout(r, 100)); if ((g.player.wset | 0) === no - 1) return ''; }
          return 'เกมยังไม่ให้สลับ (ต้องไม่ได้ต่อสู้ 5 วินาที)'; })()
        """;

    async Task<CommandResult> WearSet(WearSetCmd c, CancellationToken ct) =>
        await EvalAsync<string>(WearSetJs(c.No), ct, awaitPromise: true) is { } why
            ? why.Length == 0 ? CommandResult.Success() : CommandResult.Fail(why)
            : CommandResult.Fail("เกมไม่ตอบ");
}
