using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

public sealed partial class CdpGame
{
    /// <summary>สมุดวิชามอนจาก NC.BL.arts (ค่าที่เซิร์ฟเวอร์ส่งมา) · แต้มวันนี้นับเฉพาะเมื่อวันตรงกับวันของเกมตอนนี้</summary>
    internal const string ArtBookJs = """
        (() => { const g = window.__nc && window.__nc.game, A = ((window.NC || {}).BL || {}).arts, self = ((NC.OnlineWorld || {}).snap || {}).self;
          if (!g || !g.player || !A || !A.got || !A.LV || !A.dayOf || !self || !self.buildLoot) return '';
          const S = A.got, LV = A.LV, MA = NC.MirrorArts, plain = s => String(s || '').replace(/<[^>]*>/g, ''), day = A.dayOf(Date.now()), pas = Array.isArray(S.pas) ? S.pas : [], cards = [];
          for (const t of Object.keys(S.got || {})) { if (!(S.got[t] > 0)) continue;
            try { const a = A.artOf(t), pts = S.pts[t] | 0, el = a.el || 'neutral', next = LV.pts.find(n => n > pts), L = A.levelOfPts(pts), mirror = a.fam === 'mirror' && MA && MA.sections;
              const [does, slotPas] = mirror ? MA.sections(plain(a.d)) : [plain(a.d)], row = A.apRow ? A.apRow(t) : null;
              const pk = A.paramsOf ? A.paramsOf(a, L).pk || 1 : 1, k = A.powerOf ? A.powerOf(t) : 1;
              const pas2 = slotPas ? [{ Kind: 'ค่าติดตัว', Text: slotPas }] : row && A.apWords ? A.apWords(t).map((w, i) => ({ Kind: row[i][0] === 'P' ? 'ลุ้นโอกาส' : 'ค่าติดตัว', Text: w.join(' · ') })).sort((x, y) => (x.Kind === 'ลุ้นโอกาส') - (y.Kind === 'ลุ้นโอกาส')) : [];
              cards.push({ Id: t, Name: String(a.n || t), Mon: String(a.mon || a.n || t), Element: String(((NC.ELEMENT_INFO || {})[el] || {}).th || el), Level: L, Points: pts,
                NextAt: next == null ? null : next, Used: S.day === day ? (S.use || {})[t] | 0 : 0, Passive: pas.includes(t), Does: does,
                Power: a.fam === 'heal' || a.mul === 0 ? 1 : Math.round(k * pk * 1000) / 1000, Cd: Math.round((A.cdOf ? A.cdOf(t) : a.cd || 0) * 10) / 10,
                Perks: A.perksOf ? A.perksOf(t, L).filter(p => p[1]).map(([At, Text, On]) => ({ At, Text, On: !!On })) : [], Passives: pas2 }); } catch (e) {} }
          const open = [0, 1].filter(i => !A.slotOpen || A.slotOpen('act', i)).length;
          return JSON.stringify({ Cards: cards, Slots: [0, 1].map(i => (S.slots || [])[i] || null), Open: open, UseDay: LV.useDay || 30, Day: day }); })()
        """;

    public async Task<ArtBook?> ReadArtBookAsync(CancellationToken ct)
    {
        try
        {
            var json = await EvalAsync<string>(ArtBookJs, ct);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ArtBook>(json);
        }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
    }

    /// <summary>ใส่การ์ดด้วยคำสั่งเดียวกับปุ่มในสมุดวิชามอน แล้วรอเซิร์ฟเวอร์ตอบ · null = ไม่ยุ่งกับปุ่มนั้น</summary>
    internal static string SetArtsJs(IReadOnlyList<string?> slots) => $"(async () => {{ const want = {JsonSerializer.Serialize(slots)};" + """
         const A = ((window.NC || {}).BL || {}).arts; if (!A || !A.got || !A.setSlot) return 'เปิดสมุดวิชามอนไม่ได้';
          const S = A.got, sleep = ms => new Promise(r => setTimeout(r, ms));
          for (let i = 0; i < want.length; i++) { const t = want[i]; if (!t || S.slots[i] === t) continue;
            if (!(S.got[t] > 0)) return 'ยังไม่ได้เรียนการ์ดนี้'; if ((S.pas || []).includes(t)) return 'การ์ดนี้ใส่ช่องพาสซีฟอยู่';
            if (A.setSlot(t, i) === false) return 'เกมยังไม่รับคำสั่งสลับการ์ด';
            let ok = false; for (let n = 0; n < 25 && !ok; n++) { await sleep(100); ok = S.slots[i] === t; }
            if (!ok) return 'เกมยังไม่ให้สลับการ์ด'; }
          return ''; })()
        """;

    async Task<CommandResult> SetArts(SetArtsCmd c, CancellationToken ct) =>
        await EvalAsync<string>(SetArtsJs(c.Slots), ct, awaitPromise: true) is { } why
            ? why.Length == 0 ? CommandResult.Success() : CommandResult.Fail(why)
            : CommandResult.Fail("เกมไม่ตอบ");

    /// <summary>กดใช้การ์ดที่กำลังเก็บแต้มใส่เป้าของ AUTO (ระยะเดียวกับที่ AUTO ในเกมใช้) · ครั้งละ 1 ใบ เกมรับทีละคำสั่ง</summary>
    internal static string PressArtsJs(IReadOnlyList<string> ids) => $"(() => {{ const ids = {JsonSerializer.Serialize(ids)};" + """
         const NC = window.NC || {}, g = window.__nc && window.__nc.game, p = g && g.player, A = (NC.BL || {}).arts, e = NC.Auto && NC.Auto.on && NC.Auto.target;
          if (!p || !A || !A.got || !A.online || !A.online.cast || !e || e.dead || !(e.hp > 0) || Math.hypot(e.x - p.x, e.y - p.y) > 420) return false;
          if (p.dead > 0 || p.casting || p.channel || p.dash || p.skillLock > 0 || p.acdT > 0) return false;
          for (let i = 0; i < 2; i++) { if (!ids.includes(A.got.slots[i]) || ((p.cd || {})['blart' + i] || 0) > 0) continue;
            p.aim = Math.atan2(e.y - p.y, e.x - p.x);
            if (A.online.cast(g, i, [e.x, e.y])) return true; }
          return false; })()
        """;

    async Task<CommandResult> PressArts(PressArtsCmd c, CancellationToken ct) =>
        await EvalAsync<bool>(PressArtsJs(c.Ids), ct) ? CommandResult.Success() : CommandResult.Fail("ยังไม่ถึงจังหวะกด");
}
