using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// สเตตัส สกิล และรูนในสกิล: อ่านจากหน้าเกม แล้วกดปุ่ม + ในหน้าต่างของเกมทีละแต้ม อ่านซ้ำทุกครั้งก่อนกดแต้มถัดไป
public sealed partial class CdpGame
{
    const int BuildClicksMax = 60;
    const string StatWin = "#sq .win[data-sq=status]", SkillWin = "#sq .win[data-sq=skill]";
    const string RuneListJs = """
        const pieces = () => { const R = NC.RunePouch, B = NC.BL; return !R || !R.list ? [] : R.list().map(r => ({ Id: +r.id, Kind: String(r.kind), Tier: +r.tier || 1, Name: String(R.name ? R.name(r) : (B.RUNES[r.kind] || {}).n || r.kind),
          Words: String((R.words && R.words(r)) || ((B.RUNES[r.kind] || {}).t || [])[r.tier - 1] || ''), Grade: String((R.gradeWord && R.gradeWord(r)) || ''), Bound: !!r.lk, Base: String(((B.RUNES[r.kind] || {}).t || [])[r.tier - 1] || '') })); };
        """;
    internal const string BuildJs = "(() => { try { " + RuneListJs + """
          const g = window.__nc.game, p = g.player, N = NC, SK = N.SKILLS, B = N.BL; if (!p || !p.base || !SK) return '';
          const W = N.OnlineS2 && N.OnlineS2.view && N.OnlineS2.view.sw, P2 = N.ProtoS2 && N.ProtoS2.SW;
          const cap = W && W.capMax > 0 ? Math.min(W.capMax, W.cap0 + W.capLv * (p.lv || 1)) : P2 && P2.capOf ? P2.capOf(p.lv || 1) : null;
          const sheet = N.statSheet ? N.statSheet(p) : null, tot = k => { const t = N.statTotal ? N.statTotal(p, sheet, k) : p.base[k]; return Number.isFinite(+t) ? +t : p.base[k]; };
          const lvOf = id => N.skillRaw ? N.skillRaw(p, id) | 0 : N.skillLv(p, id) | 0, line = N.jobLine(p.job), kinds = B && B.RUNES ? Object.keys(B.RUNES).filter(k => B.RUNES[k] && B.RUNES[k].n) : [];
          const RO = ['', 'I', 'II', 'III', 'IV', 'V'], fits = (id, k) => { try { return !!B.fits(id, k); } catch (e) { return false; } };
          const skills = [...new Set(N.jobSkills(p))].filter(id => SK[id] && !SK[id].boss && !SK[id].hidden).map(id => { const S = SK[id], max = S.max || 10, ks = B && B.fits ? kinds.filter(k => fits(id, k)) : [];
            const row = B && B.runesOf ? B.runesOf(id) || [] : [], slots = [];
            if (ks.length && B.slotLv && (N.kindOf(S) !== 'passive' || row.some(Boolean))) for (let i = 0; i < 2; i++) { const need = B.slotLv(id, i); if (!(need <= max)) continue; const c = row[i] ? String(row[i]).split(':') : null; slots.push({ Need: need, Rune: c ? ((B.RUNES[c[0]] || {}).n || c[0]) + ' ' + (RO[+c[1]] || c[1]) : null, Kind: c ? c[0] : null, Tier: c ? +c[1] || 0 : 0, Cost: c ? +(N.LV40 && N.LV40.outCost ? N.LV40.outCost(p, id, i) : B.outCost ? B.outCost(p, id, i) : 0) || 0 : 0 }); }
            const job = line.find(j => ((N.JOBS[j] || {}).skills || []).includes(id));
            return { Id: id, Name: String(S.name || id), Group: (N.SHARED_SKILLS || []).includes(id) ? 'ทั่วไป' : String((N.JOBS[job] || {}).name || 'ทั่วไป'), Level: lvOf(id), Max: max, Needs: (N.skillReq(id) || []).map(([q, l]) => ({ Id: q, Level: l })), AnyNeed: !!S.reqAny, Slots: slots, Fits: slots.length ? ks : [] }; });
          return JSON.stringify({ AtUtc: new Date().toISOString(), Character: p.name || null, Job: String((N.JOBS[p.job] || {}).name || p.job), Level: p.lv | 0, JobLevel: p.jobLv | 0, StatCap: cap, StatLeft: N.statusLeft(p) | 0, SkillLeft: N.skillLeft(p) | 0,
            Stats: N.STAT_KEYS.map(k => ({ Id: k, Name: String((N.STAT_INFO[k] || {}).th || ''), Base: p.base[k] | 0, Total: tot(k), Cost: N.statCost(p.base[k]) })),
            Skills: skills, Kinds: kinds.map(k => ({ Id: k, Name: String(B.RUNES[k].n) })), Runes: pieces(), Coins: Number.isFinite(+p.coins) ? +p.coins : null }); } catch (e) { return ''; } })()
        """;

    async Task<BuildSnapshot?> ReadBuild(CancellationToken ct)
    {
        var js = await EvalAsync<string>(BuildJs, ct);
        return string.IsNullOrEmpty(js) ? null : JsonSerializer.Deserialize<BuildSnapshot>(js);
    }

    async Task<CommandResult> Build(BuildCmd c, CancellationToken ct)
    {
        if (await ReadBuild(ct) is not { } b) return CommandResult.Fail("เกมยังโหลดสเตตัสและสกิลไม่ขึ้น");
        var done = new List<string>();
        string? note = null;
        if (c.Plan is { } plan)
        {
            if (c.Stats && plan.NextStat(b) != null) (b, note) = await RaiseStats(plan, b, done, ct);
            if (c.Skills && plan.NextSkill(b) != null || c.Runes && plan.NextRune(b) != null || c.Swaps is { Count: > 0 })
            {
                (b, var n) = await RaiseSkills(c, plan, b, done, ct);
                note ??= n;
            }
        }
        return CommandResult.Success(note) with { Build = new(b, done, note) };
    }

    /// <summary>เปิดหน้าต่างด้วยปุ่มบนจอ · คืนว่าแอปเป็นคนเปิด (ต้องปิดเอง) · null = เปิดไม่ขึ้น</summary>
    async Task<bool?> OpenBuildWindow(string sq, string button, string openJs, CancellationToken ct)
    {
        if (await WindowShown(sq, ct)) return false;
        if (!await ClickSelector($"#sq [data-a=\"{button}\"]", ct) || !await WaitSeconds(() => WindowShown(sq, ct), 2, ct)) await EvalAsync<bool>(openJs, ct);
        return await WaitSeconds(() => WindowShown(sq, ct), 4, ct) ? true : null;
    }

    async Task<(BuildSnapshot, string?)> RaiseStats(BuildPlan plan, BuildSnapshot b, List<string> done, CancellationToken ct)
    {
        if (await OpenBuildWindow("status", "C", "(NC.SQ.open('status'), true)", ct) is not { } mine) return (b, "เปิดหน้าสเตตัสในเกมไม่ขึ้น");
        var from = b;
        string? note = null;
        try
        {
            await ClickSelector(StatWin + " [data-tab=stats]", ct);
            await Wait(350, ct);
            for (int i = 0; i < BuildClicksMax && plan.NextStat(b) is { } s; i++)
            {
                if (!await ClickSelector($"{StatWin} button[data-plus={JsonSerializer.Serialize(s.Id)}]:not([disabled])", ct)) { note = $"กดปุ่ม + ของ {s.Id.ToUpperInvariant()} ไม่ได้"; break; }
                BuildSnapshot? now = null;
                if (!await WaitSeconds(async () => (now = await ReadBuild(ct)) != null && now.Stats.First(x => x.Id == s.Id).Base > s.Base, 3, ct)) { note = $"กด + {s.Id.ToUpperInvariant()} แล้วแต้มไม่ขึ้น"; break; }
                b = now!;
                await Wait(Random.Shared.Next(120, 260), ct);
            }
        }
        finally { if (mine && !ct.IsCancellationRequested && await WindowShown("status", ct)) await ClickSelector(StatWin + " [data-sqb=close]", ct); }
        done.AddRange(b.Stats.Select(s => (s, was: from.Stats.First(x => x.Id == s.Id).Base)).Where(x => x.s.Base > x.was).Select(x => $"{x.s.Id.ToUpperInvariant()} {x.was} → {x.s.Base}"));
        return (b, note);
    }

    async Task<(BuildSnapshot, string?)> RaiseSkills(BuildCmd c, BuildPlan plan, BuildSnapshot b, List<string> done, CancellationToken ct)
    {
        if (await OpenBuildWindow("skill", "K", "(NC.SqSkill.open(), true)", ct) is not { } mine) return (b, "เปิดหน้าสกิลในเกมไม่ขึ้น");
        var from = b;
        string? note = null, at = null;
        async Task Show(string id)
        {
            if (at == id) return;
            await EvalAsync<bool>($"(NC.SqSkill.open({JsonSerializer.Serialize(id)}), true)", ct); // แท็บและการ์ดของสกิลนั้น
            at = id;
            await Wait(Random.Shared.Next(300, 500), ct);
        }
        try
        {
            for (int i = 0; c.Skills && i < BuildClicksMax && plan.NextSkill(b) is { } s; i++)
            {
                await Show(s.Id);
                if (!await ClickSelector($"{SkillWin} button[data-learn={JsonSerializer.Serialize(s.Id)}]:not([disabled])", ct)) { note = $"กดเรียน {s.Name} ไม่ได้"; break; }
                BuildSnapshot? now = null;
                if (!await WaitSeconds(async () => (now = await ReadBuild(ct)) != null && now.Skill(s.Id)?.Level > s.Level, 3, ct)) { note = $"กดเรียน {s.Name} แล้วเลเวลไม่ขึ้น"; break; }
                b = now!;
                await Wait(Random.Shared.Next(150, 300), ct);
            }
            done.AddRange(b.Skills.Select(s => (s, was: from.Skill(s.Id)?.Level ?? 0)).Where(x => x.s.Level > x.was).Select(x => $"{x.s.Name} Lv {x.was} → {x.s.Level}"));
            foreach (var x in c.Swaps ?? [])
            {
                var was = b.Skill(x.Skill)?.Slots.ElementAtOrDefault(x.Slot);
                if (was?.Rune != x.Old || b.Runes.All(r => r.Id != x.Piece.Id)) { note = $"{x.SkillName} ช่อง {x.Slot + 1} ไม่เหมือนตอนที่ยืนยันแล้ว · ยังไม่ได้ถอด"; break; }
                if (was.Cost > x.Cost) { note = $"เกมคิดค่าถอด {x.Old} {was.Cost:N0} เหรียญ แพงกว่าที่ยืนยันไว้ · ยังไม่ได้ถอด"; break; }
                if (b.Coins < was.Cost) { note = $"เหรียญไม่พอค่าถอด {x.Old} ({was.Cost:N0})"; break; }
                await Show(x.Skill);
                string key = JsonSerializer.Serialize($"{x.Skill}:{x.Slot}"), pull = $"{SkillWin} [data-blunsock={key}]";
                BuildSnapshot? now = null;
                Func<Task<bool>> empty = async () => (now = await ReadBuild(ct))?.Skill(x.Skill)?.Slots.ElementAtOrDefault(x.Slot) is { Rune: null };
                if (!await ClickScroll(pull, ct)) { note = $"หาปุ่มถอด {x.Old} ในหน้าสกิลไม่เจอ"; break; }
                bool outNow = await WaitSeconds(empty, 1.5, ct);
                // รูนขั้น III เกมให้กดซ้ำใน 4 วิ · กดอีกครั้งเฉพาะตอนที่เกมรออยู่จริง ไม่งั้นอาจกดซ้ำตอนเซิร์ฟเวอร์ตอบช้า
                if (!outNow && await EvalAsync<bool>($"!!(NC.BL.outArmed && NC.BL.outArmed({JsonSerializer.Serialize(x.Skill)}, {x.Slot}))", ct)) await ClickScroll(pull, ct);
                if (!outNow && !await WaitSeconds(empty, 6, ct)) { note = $"กดถอด {x.Old} แล้วเกมยังไม่ถอด"; break; }
                b = now!;
                done.Add($"ถอด {x.Old} จาก {x.SkillName} ช่อง {x.Slot + 1}" + (was.Cost > 0 ? $" (−{was.Cost:N0} เหรียญ)" : ""));
                if (!await Put(x.Skill, x.Slot, x.Piece)) break;
            }
            for (int i = 0; c.Runes && note == null && i < 20 && plan.NextRune(b) is var (w, r); i++)
                if (!await Put(w.Skill, w.Slot, r)) break;

            async Task<bool> Put(string skill, int slotNo, RunePiece r)
            {
                await Show(skill);
                string slot = $"{skill}:{slotNo}", pick = $"{SkillWin} [data-blsockp={JsonSerializer.Serialize($"{slot}:{r.Id}")}]";
                if (!await EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(pick)})", ct)) await ClickScroll($"{SkillWin} [data-pickrune={JsonSerializer.Serialize(slot)}]", ct);
                await Wait(300, ct);
                if (!await ClickScroll(pick, ct)) { note = $"หารูน {r.Name} ในหน้าสกิลไม่เจอ"; return false; }
                BuildSnapshot? now = null;
                if (!await WaitSeconds(async () => (now = await ReadBuild(ct))?.Skill(skill)?.Slots.ElementAtOrDefault(slotNo) is { Rune: not null } && now!.Runes.All(x => x.Id != r.Id), 5, ct)) { note = $"ใส่ {r.Name} แล้วเกมยังไม่รับ"; return false; }
                b = now!;
                done.Add($"ใส่ {r.Name} ใน {b.Skill(skill)!.Name} ช่อง {slotNo + 1}");
                return true;
            }
        }
        finally { if (mine && !ct.IsCancellationRequested && await WindowShown("skill", ct)) await ClickSelector(SkillWin + " [data-sqb=close]", ct); }
        return (b, note);
    }

    internal const string RunesJs = "(() => { try { " + RuneListJs + """
          const p = window.__nc.game.player, M = NC.MATERIALS || {}, R = NC.RunePouch; if (!p || !R) return '';
          // รูนที่ใส่อยู่: เซิร์ฟเวอร์บอกมา (self.buildLoot.runes) · ไม่มี = ถามเกมทีละสกิล · ค่าในช่อง "ชนิด:ขั้น:โบนัส:ข้อเสีย"
          const B = NC.BL || {}, SK = NC.SKILLS || {}, RO = ['', 'I', 'II', 'III', 'IV', 'V'], self = ((NC.OnlineWorld || {}).snap || {}).self, live = self && self.buildLoot && self.buildLoot.runes;
          const worn = () => { const by = {}; if (live && typeof live === 'object') Object.assign(by, live); else if (B.runesOf) for (const id of new Set([...(NC.jobSkills ? NC.jobSkills(p) : []), (B.S2B || {}).basicId || 'bl_basic'])) by[id] = B.runesOf(id); else return null;
            const out = []; for (const id of Object.keys(by)) (Array.isArray(by[id]) ? by[id] : []).forEach((c, i) => { if (!c) return; const [k, t, qb, qd] = String(c).split(':'), R = (B.RUNES || {})[k] || {}, tier = +t || 1, base = String((R.t || [])[tier - 1] || ''); let w = ''; try { w = qb !== undefined && B.rollText ? B.rollText(k, tier, +qb || 0, +qd || 0) : ''; } catch (e) {}
              out.push({ Skill: id, SkillName: String((SK[id] || {}).name || (id === 'bl_basic' ? 'ตีปกติ' : id)), Slot: i, Piece: { Id: 0, Kind: k, Tier: tier, Name: String(R.n || k) + ' ' + (RO[tier] || tier), Words: String(w || base), Grade: '', Bound: false, Base: base } }); }); return out; };
          const ids = Object.keys(M).filter(id => /^(bl|fl)_runebox$/.test(id)), n = (o, id) => Math.max(0, +((o || {})[id]) || 0);
          return JSON.stringify({ AtUtc: new Date().toISOString(), Character: p.name || null, Cap: +(typeof R.max === 'function' ? R.max() : R.max) || 0, Boxes: ids.map(id => ({ Id: id, Name: String(M[id].name || id), Bag: n(p.mats, id), Store: n(p.matStore, id) })), Pieces: pieces(), Worn: worn() }); } catch (e) { return ''; } })()
        """;

    /// <summary>กล่องรูนและรูนในถุง พร้อมราคาตลาดกลาง · อ่านอย่างเดียว ไม่เปิดกล่อง · null = ยังไม่ได้อยู่ในเกม</summary>
    public async Task<RuneSnapshot?> ReadRunesAsync(CancellationToken ct)
    {
        var js = await EvalAsync<string>(RunesJs, ct);
        if (string.IsNullOrEmpty(js) || JsonSerializer.Deserialize<RuneSnapshot>(js) is not { } s) return null;
        var keys = s.Keys.ToList();
        return s with { Sold = await ReadMarketAsync(keys, ct), Asks = await ReadAsksAsync(keys, ct) };
    }

    internal const string RankJs = """
        (async (job) => { try { const N = NC, R = N.RanksWin, me = N.Store.me(), s = R.seasonNo();
          const list = (await N.Store.query('ranks', { order: ['boss', 'desc'], limit: 100, job })).filter(r => r.data.season === undefined || r.data.season === s).filter(r => (r.data.boss || 0) > 0);
          const id = me && typeof me === 'object' ? me.id || me.uid : me, rows = list.map((r, i) => ({ Place: i + 1, Name: String(r.data.name || '?'), Job: String(R.jobName(r.data.job) || ''), Level: r.data.lv | 0, Boss: Math.round(r.data.boss || 0), Guild: String((r.data.guild && r.data.guild.name) || (typeof r.data.guild === 'string' ? r.data.guild : '') || ''), Me: String(r.id) === String(id) }));
          const mine = rows.find(r => r.Me); let place = mine ? mine.Place : null, boss = mine ? mine.Boss : null;
          if (!mine) { let q = N.OnlineStore && N.OnlineStore.rankMine ? N.OnlineStore.rankMine('boss', job) : null; if (q && q.data) q = q.data; const n = q && typeof q === 'object' ? +(q.boss ?? q.score ?? q.value) : +q;
            if (n > 0) { boss = Math.round(n); try { place = (await N.Store.query('ranks', { where: [['boss', '>', n]], job })).length + 1; if (place <= rows.length) place = null; } catch (e) { } } }
          return JSON.stringify({ AtUtc: new Date().toISOString(), Season: s, DaysLeft: Math.max(0, Math.ceil(+R.daysLeft() || 0)), Jobs: R.lines().map(j => ({ Id: j, Name: String(R.jobName(j)) })), Rows: rows, MyPlace: place, MyBoss: boss }); } catch (e) { return ''; } })
        """;

    /// <summary>อันดับล่าบอสของเกม 100 คนแรก · job = all หรือรหัสสายอาชีพ · อ่านอย่างเดียว</summary>
    public async Task<BossRank?> ReadBossRankAsync(string job, CancellationToken ct)
    {
        var js = await EvalAsync<string>(RankJs + $"({JsonSerializer.Serialize(job)})", ct, awaitPromise: true);
        return string.IsNullOrEmpty(js) ? null : JsonSerializer.Deserialize<BossRank>(js);
    }
}
