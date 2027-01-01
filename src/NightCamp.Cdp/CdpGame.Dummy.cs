using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

/// <summary>ระหว่างตีหุ่น: Seconds = ตีไปแล้วกี่วินาที · Stats null = ยังไม่โดนครั้งแรก</summary>
public sealed record DummyHit(DpsStats? Stats, double Seconds, bool Full, string? Note);

// ตีหุ่นไล่กาในแคมป์: เดินไปยืนข้างหุ่น เปิด AUTO ของเกมในวงแคบสุดจนเหลือหุ่นตัวเดียวในระยะ แล้วนับดาเมจที่โดนหุ่นตัวนั้น
public sealed partial class CdpGame
{
    const int DummyFirstHit = 20;

    const string DummyFindJs = """
        const N = window.NC, g = window.__nc && window.__nc.game, p = g && g.player, all = ((g && g.enemies) || []).filter(q => q && q.dummy && q.sid);
        const e = all.find(q => q.stype === type);
        """;

    /// <summary>เดินไปข้างหุ่นด้วยระบบนำทางของเกม · จุดยืนต้องไกลหุ่นตัวอื่นเกินวง 200 ของ AUTO</summary>
    const string DummyWalkJs = "((type) => {" + DummyFindJs + """
        if (!e) return 'none';
        const D = (x, y, q) => Math.hypot(x - q.x, y - q.y), A = N.Auto; if (A && A.on) A.stop(g, 'ไปทดสอบหุ่น');
        const spot = [[0, 80], [0, 100], [-80, 40], [80, 40], [0, -90], [-90, 0], [90, 0]].map(o => [e.x + o[0], e.y + o[1]])
          .find(s => g.world.fits(s[0], s[1], 20) && all.every(q => q === e || D(s[0], s[1], q) > 235)) || [e.x, e.y + 80];
        if (D(p.x, p.y, { x: spot[0], y: spot[1] }) < 30) return 'there';
        return N.Travel.go(g, { map: g.mapId, x: spot[0], y: spot[1], r: 25, name: e.name }) === false ? 'noway' : 'go'; })
        """;

    /// <summary>
    /// เริ่มตี: จำค่า AUTO ของผู้เล่นไว้ก่อน แล้วคืนให้เองในหน้าเกมเมื่อครบเวลา AUTO หยุด หรือแอปหายไป (ไม่มาอ่านเกิน 15 วิ)
    /// </summary>
    const string DummyStartJs = "((type, secs, wait) => {" + DummyFindJs + "if (!e) return false; if (window.__ncDummy) window.__ncDummy.end('ใหม่');" + DpsFeedJs + """
        const A = N.Auto, S = A.set, keep = {}; for (const k of ['range', 'radius', 'group', 'noDummy', 'stand']) keep[k] = S[k];
        const T = window.__ncDummy = { b: fresh(), win: [], last: -1e9, t0: 0, asked: performance.now(), from: performance.now(), why: null, secs: 0 };
        const hear = (ev) => { try { if (T.why || !ev || ev.targetId !== e.sid) return; const n = T.b.Damage, m = T.b.Misses; feed(T, ev);
          if (!T.t0 && (T.b.Damage > n || T.b.Misses > m)) T.t0 = performance.now(); } catch (q) { } };
        T.end = (why) => { if (T.why) return; T.why = why; T.secs = T.t0 ? Math.min(secs, (performance.now() - T.t0) / 1000) : 0;
          clearInterval(T.h); untap(hear);
          try { if (A.on) A.stop(g, 'จบทดสอบหุ่น'); } catch (q) { }
          Object.assign(S, keep); try { A.saveSet(); } catch (q) { }
          const M = window.__ncDps; if (M) { M.b = M.fresh(); M.win = []; } };
        if (!tap(hear)) { T.end('off'); return false; }
        Object.assign(S, { range: 'near', radius: 200, group: false, noDummy: false, stand: false });
        try { if (A.on) A.stop(g, 'เริ่มทดสอบหุ่น'); A.toggle(g); } catch (q) { }
        if (!A.on) { T.end('off'); return false; }
        T.h = setInterval(() => { const now = performance.now();
          if (T.t0 && now - T.t0 >= secs * 1000) T.end('full');
          else if (!T.t0 && now - T.from > wait * 1000) T.end('nohit');
          else if (g.mapId !== 'camp') T.end('left');
          else if (!A.on) T.end('off');
          else if (now - T.asked > 15000) T.end('app'); }, 100);
        return true; })
        """;

    const string DummyReadJs = """
        (() => { const T = window.__ncDummy; if (!T) return ''; const now = T.asked = performance.now(), { el, sk, ...b } = T.b, secs = T.why ? T.secs : T.t0 ? (now - T.t0) / 1000 : 0;
          let s = 0; for (const w of T.win) if (now - w[0] < 10000) s += w[1];
          return JSON.stringify({ why: T.why, secs, hit: !!T.t0, dps: { ...b, ActiveSeconds: secs, Now: T.why ? 0 : s / Math.max(1, Math.min(10, secs)), Elements: Object.values(el), Skills: Object.values(sk) } }); })()
        """;

    /// <summary>อยู่นอกแคมป์ = วาร์ปกลับก่อน · คืนข้อความ = ไปไม่ได้</summary>
    public async Task<string?> GoDummiesAsync(MapRef camp, CancellationToken ct)
    {
        if (await ReachCamp(camp, ct) is { } fail) return fail.Detail == FailCodes.NoGold ? "เงินไม่พอค่าวาร์ปกลับแคมป์ · เดินกลับแคมป์เองแล้วกดอีกครั้ง" : fail.Detail;
        return null;
    }

    /// <summary>ตีหุ่นหนึ่งตัวให้ครบเวลา · ct ยกเลิก = หยุด AUTO คืนค่า แล้วส่งผลเท่าที่ตีได้ (Full = false)</summary>
    public async Task<DummyHit> HitDummyAsync(DummyKind kind, int seconds, Action<DummyHit> progress, CancellationToken ct)
    {
        var type = JsonSerializer.Serialize(kind.Type);
        string went = "";
        // เพิ่งเข้าแคมป์: รอเซิร์ฟเวอร์ส่งหุ่นมาก่อน · ยังไกลอยู่เกมอาจไม่ส่งหุ่นมา ให้เดินไปที่ลานฝึกก่อน
        if (!await WaitSeconds(async () => (went = await EvalAsync<string>(DummyWalkJs + $"({type})", ct) ?? "") != "none", 3, ct))
        {
            await EvalAsync<bool>($$"""
                ((type) => { const N = window.NC, g = window.__nc.game, K = N.DUMMY_KINDS && N.DUMMY_KINDS[['dummy_plain', 'dummy_armored', 'dummy_undead'].indexOf(type)];
                  if (!K) return false; N.Travel.go(g, { map: 'camp', x: K.x, y: K.y + 80, r: 40, name: K.name }); return true; })({{type}})
                """, ct);
            await WaitTravel(ct);
            if (!await WaitSeconds(async () => (went = await EvalAsync<string>(DummyWalkJs + $"({type})", ct) ?? "") != "none", 5, ct))
                return new(null, 0, false, $"ไม่เห็น{kind.Name}ที่ลานฝึกในแคมป์");
        }
        if (went == "noway") return new(null, 0, false, $"เดินไปหา{kind.Name}ไม่ได้");
        if (went == "go") await WaitTravel(ct);
        if (!await EvalAsync<bool>("((type) => {" + DummyFindJs + $"return !!e && Math.hypot(p.x - e.x, p.y - e.y) < 180; }})({type})", ct))
            return new(null, 0, false, $"เดินไปไม่ถึง{kind.Name}");
        await Wait(500, ct);

        try
        {
            if (!await EvalAsync<bool>(DummyStartJs + $"({type}, {seconds}, {DummyFirstHit})", ct))
                return new(null, 0, false, "เปิด AUTO ในเกมไม่ได้");
            while (true)
            {
                await Wait(500, ct);
                if (await ReadDummy(ct) is not { } now) return new(null, 0, false, "หน้าเกมถูกโหลดใหม่ระหว่างทดสอบ");
                if (now.Why is null) { progress(now.Hit); continue; }
                return now.Hit with { Full = now.Why == "full", Note = now.Why switch
                {
                    "full" => null,
                    "nohit" => $"AUTO ไม่ได้ตี{kind.Name}ใน {DummyFirstHit} วินาที · เช็กว่าใส่อาวุธและมี SP หรือลูกธนูพอ",
                    "left" => "ตัวละครออกจากแคมป์ระหว่างทดสอบ",
                    _ => "AUTO ในเกมหยุดก่อนครบเวลา",
                } };
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await StopDummy();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return (await ReadDummy(limit.Token))?.Hit ?? new(null, 0, false, null);
        }
        finally { await StopDummy(); }
    }

    async Task WaitTravel(CancellationToken ct)
    {
        try { await WaitSeconds(() => EvalAsync<bool>("!(window.NC && NC.Travel && NC.Travel.on)", ct), 60, ct); }
        finally { await Quiet("(() => { const T = window.NC && NC.Travel; if (T && T.on) T.stop(''); return true; })()"); }
    }

    Task StopDummy() => Quiet("(() => { const T = window.__ncDummy; if (T) T.end('stop'); return true; })()");

    /// <summary>เก็บกวาดในหน้าเกม แม้ผู้ใช้กดหยุดไปแล้ว · หน้าเกมไม่ตอบ = ในหน้าคืนค่าเองตอนแอปเงียบไป</summary>
    async Task Quiet(string js)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await EvalAsync<bool>(js, limit.Token); }
        catch (Exception e) when (IsDeadLink(e, CancellationToken.None)) { }
    }

    async Task<(string? Why, DummyHit Hit)?> ReadDummy(CancellationToken ct)
    {
        var js = await EvalAsync<string>(DummyReadJs, ct);
        return string.IsNullOrEmpty(js) ? null : ParseDummy(js, DateTimeOffset.UtcNow);
    }

    public static (string? Why, DummyHit Hit) ParseDummy(string js, DateTimeOffset now)
    {
        var o = JsonDocument.Parse(js).RootElement;
        double secs = o.GetProperty("secs").GetDouble();
        var d = o.GetProperty("hit").GetBoolean() ? o.GetProperty("dps").Deserialize<DpsStats>() : null;
        if (d != null) d = d with { Since = now.AddSeconds(-secs), Last = now, Elements = [.. d.Elements.OrderByDescending(x => x.Damage)], Skills = [.. d.Skills.OrderByDescending(x => x.Damage)] };
        return (o.GetProperty("why").GetString(), new(d, secs, false, null));
    }
}
