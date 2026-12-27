using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

/// <summary>
/// ดันเจี้ยนรายวัน (NC.DailyDunUI) และแดนฝันร้าย (NC.NightmareUI): อ่านจากค่าที่หน้าต่างของเกมใช้โชว์
/// เข้า/ใช้ตั๋ว/เปิดหีบ กดในหน้าต่างของเกมแบบผู้เล่น · การเดินและสู้ในห้องเป็นของ AUTO ในเกม
/// </summary>
public sealed partial class CdpGame
{
    /// <summary>ห้องดันที่ยืนอยู่ (ต่อท้ายสคริปต์อ่านจอ) → o.room</summary>
    const string DungeonRoomJs = """
        try { const N = window.NC, D = N && N.DailyDunUI, M = N && N.NightmareUI;
          if (D && D.inRoom && D.inRoom()) { const s = D.state ? D.state() : null, n = s ? s.need.length : 0, z = Math.min(s ? s.open : 0, Math.max(0, n - 1));
            o.room = { k: 'daily', tier: (s && s.tier) || null, prep: !!(s && s.prep > 0), cleared: !!(s && s.cleared), chest: !!(D.chestWaits && D.chestWaits()), left: s ? Math.round(s.left) : null,
              zone: n ? Math.min(s.open, n) + 1 : 0, zones: n ? n + 1 : 0, kills: n ? s.kills[z] | 0 : 0, need: n ? s.need[z] | 0 : 0, boss: !!(n && s.open >= n), falls: 0, max: 0 }; }
          else if (M && M.inRoom && M.inRoom()) { const s = M.state ? M.state() : null, m = M.mine ? M.mine() : null, won = !!(s && s.over && s.won);
            o.room = { k: 'nightmare', tier: s && s.tier ? String(s.tier) : null, prep: false, cleared: won, chest: !!(won && m && m.chest && !m.saved), left: s ? Math.max(0, Math.round((s.endAt - performance.now()) / 1000)) : null,
              zone: 0, zones: 0, kills: s ? s.down | 0 : 0, need: s ? s.need | 0 : 0, boss: !!(s && s.lead && s.lead.length), falls: s ? s.falls | 0 : 0, max: s ? s.maxFalls | 0 : 0 }; } } catch (e) {}
        """;

    static DungeonRoom? ParseRoom(JsonElement o)
    {
        if (!o.TryGetProperty("room", out var r) || r.ValueKind != JsonValueKind.Object) return null;
        int N(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
        bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        return new(r.GetProperty("k").GetString() == Dungeons.Nightmare ? Dungeons.Nightmare : Dungeons.Daily,
            r.TryGetProperty("tier", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null, B("prep"), B("cleared"), B("chest"),
            r.TryGetProperty("left", out var l) && l.ValueKind == JsonValueKind.Number ? (int)l.GetDouble() : null,
            N("zone"), N("zones"), N("kills"), N("need"), B("boss"), N("falls"), N("max"));
    }

    public async Task<DungeonInfo?> ReadDungeonsAsync(CancellationToken ct)
    {
        var json = await EvalAsync<string>("""
            (() => { const N = window.NC, D = N && N.DailyDunUI, M = N && N.NightmareUI, R = N && N.NIGHTMARE; if (!D && !M) return '';
              const o = { open: false, tickets: 0, tiers: [], nm: { open: false, low: true, have: 0, box: 0, limit: 20 } };
              if (D && D.view) { const v = D.view(); o.open = !!v.open; o.tickets = v.tickets | 0;
                o.tiers = v.tiers.map(t => ({ k: t.k, lv: t.T.minLv | 0, left: t.left | 0, runs: t.runs | 0, tix: t.tix | 0, max: t.ticket ? t.max | 0 : 0, low: !!t.low, can: !!t.can, more: !!t.more })); }
              if (M && M.view) { const v = M.view(); o.nm = { open: !!v.open, low: !!v.low, have: v.have | 0, box: (v.box || []).length, limit: (R && R.boxLimit) || 20 }; }
              return JSON.stringify(o); })()
            """, ct);
        if (string.IsNullOrEmpty(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var tiers = r.GetProperty("tiers").EnumerateArray().Select(t => new DungeonTierInfo(t.GetProperty("k").GetString() ?? "",
            t.GetProperty("lv").GetInt32(), t.GetProperty("left").GetInt32(), t.GetProperty("runs").GetInt32(), t.GetProperty("tix").GetInt32(), t.GetProperty("max").GetInt32(),
            t.GetProperty("low").GetBoolean(), t.GetProperty("can").GetBoolean(), t.GetProperty("more").GetBoolean())).ToList();
        var nm = r.GetProperty("nm");
        return new(r.GetProperty("open").GetBoolean(), r.GetProperty("tickets").GetInt32(), tiers,
            nm.GetProperty("open").GetBoolean(), nm.GetProperty("low").GetBoolean(), nm.GetProperty("have").GetInt32(), nm.GetProperty("box").GetInt32(), nm.GetProperty("limit").GetInt32());
    }

    static string DungeonApi(string kind) => kind == Dungeons.Nightmare ? "NC.NightmareUI" : "NC.DailyDunUI";
    static string DungeonWin(string kind) => kind == Dungeons.Nightmare ? "nightmare" : "dailydun";

    Task<bool> InDungeonRoom(CancellationToken ct) =>
        EvalAsync<bool>("(() => { const N = window.NC || {}; return [N.DailyDunUI, N.NightmareUI].some(u => !!(u && u.inRoom && u.inRoom())); })()", ct);

    /// <summary>รอจนเงื่อนไขเป็นจริง (เช็กทุก ~0.5 วิ) · หมดเวลา = false</summary>
    async Task<bool> WaitSeconds(Func<Task<bool>> ok, double seconds, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (await ok()) return true;
            if (sw.Elapsed.TotalSeconds >= seconds) return false;
            await Wait(400, ct);
        }
    }

    /// <summary>เมนูดันเจี้ยน → การ์ดของดันนั้น → หน้าต่างของมัน</summary>
    async Task<bool> OpenDungeonWindow(string kind, CancellationToken ct)
    {
        var card = kind == Dungeons.Nightmare ? "nightmare" : "flesh";
        for (int i = 0; i < 2; i++)
        {
            await CloseWindows(ct);
            if (!await ClickSelector("#sq .hud [data-a=dg]", ct))
                await EvalAsync<bool>("(() => { if (window.NC && NC.Dungeons) NC.Dungeons.toggle(); return true; })()", ct); // (ปุ่มโดนซ่อน เช่นจอแคบ)
            if (!await WaitSeconds(() => WindowShown("dungeons", ct), 4, ct)) continue;
            await Pause(ct);
            if (await ClickScroll($"#sq .win[data-sq=dungeons] [data-dun={card}]", ct) && await WaitSeconds(() => WindowShown(DungeonWin(kind), ct), 4, ct)) return true;
        }
        return false;
    }

    /// <summary>คำที่เกมปฏิเสธครั้งล่าสุด (ว่าง = ไม่ได้ปฏิเสธ)</summary>
    async Task<string> DungeonRefusal(string kind, CancellationToken ct) =>
        await EvalAsync<string>($"(() => {{ try {{ return String({DungeonApi(kind)}.view().refused || ''); }} catch (e) {{ return ''; }} }})()", ct) ?? "";

    async Task<CommandResult> EnterDungeon(EnterDungeonCmd c, CancellationToken ct)
    {
        if (await InDungeonRoom(ct)) return CommandResult.Success("อยู่ในห้องแล้ว");
        await StopQuestAuto(ct);
        if (!await OpenDungeonWindow(c.Kind, ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดหน้าต่างดันเจี้ยนไม่ได้"); }
        var win = $"#sq .win[data-sq={DungeonWin(c.Kind)}]";
        async Task<CommandResult> Stop(string why) { await CloseWindows(ct); return CommandResult.Fail(why); }

        await Pause(ct);
        if (!await ClickScroll($"{win} [data-tier=\"{c.Tier}\"]", ct)) return await Stop("ไม่เห็นระดับที่เลือกในหน้าต่าง");
        await Pause(ct);
        if (c.Scene is { Length: > 0 } scene)
        {
            if (!await ClickScroll($"{win} [data-scene=\"{scene}\"]", ct)) return await Stop("ไม่เห็นฉากที่เลือกในหน้าต่าง");
            await Pause(ct);
        }
        if (c.UseTicket)
        {
            var can = $"(() => {{ const t = NC.DailyDunUI.view().tiers.find(x => x.k === '{c.Tier}'); return !!(t && t.can); }})()";
            if (!await EvalAsync<bool>(can, ct)) // (ใช้ตั๋วไปแล้วรอบก่อนแต่ยังไม่ได้เข้า = ไม่ใช้ซ้ำ)
            {
                if (!await ClickScroll($"{win} [data-act=ticket]", ct)) return await Stop("ไม่เห็นปุ่มใช้ตั๋วรีดัน");
                if (!await WaitSeconds(() => EvalAsync<bool>(can, ct), 8, ct))
                    return await Stop(await DungeonRefusal(c.Kind, ct) is { Length: > 0 } no ? no : "กดใช้ตั๋วรีดันแล้วรอบไม่เพิ่ม");
                await Wait(1200, ct); // เกมเปิดหน้าต่างใหม่หลังใช้ตั๋ว แล้วเลือกระดับให้เอง
                if (!await WindowShown(DungeonWin(c.Kind), ct) && !await OpenDungeonWindow(c.Kind, ct)) return await Stop("ใช้ตั๋วแล้วเปิดหน้าต่างดันเจี้ยนไม่ได้");
                if (!await ClickScroll($"{win} [data-tier=\"{c.Tier}\"]", ct)) return await Stop("ไม่เห็นระดับที่เลือกในหน้าต่าง");
                await Pause(ct);
            }
        }
        if (!await ClickScroll($"{win} [data-act=enter]:not([disabled])", ct))
        {
            var why = await DungeonRefusal(c.Kind, ct);
            return await Stop(why.Length > 0 ? why : "เกมยังไม่ให้เข้า (ปุ่มเข้ากดไม่ได้)");
        }
        // เปลี่ยนห้องแล้วต้องโหลดแมปเสร็จด้วย ไม่งั้นกด AUTO ไม่ติด
        var refused = "";
        var inside = await WaitSeconds(async () =>
        {
            if (await InDungeonRoom(ct)) return true;
            refused = await DungeonRefusal(c.Kind, ct);
            return refused.Length > 0;
        }, 25, ct);
        if (refused.Length > 0) return await Stop(refused);
        if (!inside) return await Stop("กดเข้าแล้วไม่ถึงห้องใน 25 วิ");
        await WaitSeconds(() => EvalAsync<bool>("(() => { const g = window.__nc && window.__nc.game; return !!(g && g.world && g.player && /^(flesh|nm)/.test(g.mapId || '')); })()", ct), 10, ct);
        return CommandResult.Success();
    }

    /// <summary>เปิดหีบท้ายดัน: ปุ่มในหน้าสรุปผล หรือบนป้ายห้อง · Detail = ของที่ได้</summary>
    async Task<CommandResult> OpenDungeonChest(CancellationToken ct)
    {
        await EvalAsync<bool>("""
            (() => { window.__ncDunChest = null; if (window.__ncDunHook || !NC.Online || !NC.Online.on) return true; window.__ncDunHook = 1;
              NC.Online.on('event', ev => { try { if (!ev || ev.type !== 'dailyDun' || ev.phase !== 'chest') return;
                const name = id => ((NC.ITEMS || {})[id] || (NC.MATERIALS || {})[id] || {}).name || id;
                window.__ncDunChest = [...(ev.items || []).map(name), ...Object.entries(ev.mats || {}).filter(([, n]) => n > 0).map(([id, n]) => name(id) + ' x' + n)].join(', ')
                  + (ev.mail ? ' (กระเป๋าเต็ม ส่งเข้ากล่องจดหมาย)' : ''); } catch (e) {} });
              return true; })()
            """, ct);
        if (!await ClickSelector("#sq .win[data-sq=ddresult] [data-act=chest]", ct) && !await ClickSelector("#sq [data-p=run] [data-a=chest]", ct))
            await EvalAsync<bool>("(NC.DailyDunUI.openChest(), true)", ct);
        if (!await WaitSeconds(() => EvalAsync<bool>("!NC.DailyDunUI.chestWaits()", ct), 6, ct)) return CommandResult.Fail("กดเปิดหีบแล้วยังไม่เปิด");
        await Wait(500, ct);
        return CommandResult.Success(await EvalAsync<string>("window.__ncDunChest || ''", ct) is { Length: > 0 } got ? got : null);
    }

    async Task<CommandResult> LeaveDungeon(CancellationToken ct)
    {
        if (!await InDungeonRoom(ct)) return CommandResult.Success("ออกมาแล้ว");
        await CloseWindows(ct);
        async Task<bool> Out(double s) => await WaitSeconds(async () => !await InDungeonRoom(ct), s, ct);
        if (await ClickSelector("#sq [data-p=run] [data-a=leave]", ct) && await Out(8)) return CommandResult.Success();
        await EvalAsync<bool>("(() => { for (const u of [NC.DailyDunUI, NC.NightmareUI]) if (u && u.inRoom && u.inRoom()) u.leave(); return true; })()", ct);
        return await Out(10) ? CommandResult.Success() : CommandResult.Fail("กดออกแล้วยังอยู่ในห้อง");
    }

    async Task<CommandResult> ClaimNightmareBox(CancellationToken ct)
    {
        const string win = "#sq .win[data-sq=nightmare]", count = "NC.NightmareUI.view().box.length";
        int before = await EvalAsync<int>(count, ct);
        if (before == 0) return CommandResult.Success("ไม่มีของในกล่อง");
        if (!await OpenDungeonWindow(Dungeons.Nightmare, ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดหน้าต่างแดนฝันร้ายไม่ได้"); }
        await Pause(ct);
        if (!await ClickScroll($"{win} [data-act=takeall]:not([disabled])", ct))
        {
            if (await ClickScroll($"{win} [data-act=boxes]", ct)) await Pause(ct);
            if (!await ClickScroll($"{win} [data-act=takeall]:not([disabled])", ct)) { await CloseWindows(ct); return CommandResult.Fail("ไม่เห็นปุ่มรับทั้งหมด"); }
        }
        await WaitSeconds(() => EvalAsync<bool>($"{count} === 0", ct), 6, ct);
        int left = await EvalAsync<int>(count, ct);
        var no = await DungeonRefusal(Dungeons.Nightmare, ct);
        await CloseWindows(ct);
        return left == 0 ? CommandResult.Success($"รับครบ {before} หีบ") : CommandResult.Fail($"ยังเหลือในกล่อง {left} หีบ" + (no.Length > 0 ? $" ({no})" : " (กระเป๋าอาจเต็ม)"));
    }
}
