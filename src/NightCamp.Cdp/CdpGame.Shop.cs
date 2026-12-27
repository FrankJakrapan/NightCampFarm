using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using NightCamp.Core;

namespace NightCamp.Cdp;

/// <summary>
/// Free-AUTO helpers: walk to ลุงโกโก้ and trade, set the AUTO potion threshold, read map EXP% advice.
/// Item rules are decided from the game's own item table (NC.ITEMS) and the job's weapon types.
/// </summary>
public sealed partial class CdpGame
{
    // ---------- หน้าต่าง AUTO ของเกม (ปุ่มเฟืองข้างปุ่ม AUTO) ----------
    // ตั้งค่า AUTO ทุกอย่างด้วยการคลิกปุ่มในหน้าต่างนี้แบบคนกด ไม่เรียกฟังก์ชันของเกมตรง ๆ
    // (เกมเปลี่ยนปุ่มเปิดหน้าต่างจาก data-a=auto เป็นปุ่มเฟือง data-a=autoS: แอปเดิมเลยเปิดหน้าต่างไม่ได้)

    const string AutoWin = "#sq .win[data-sq=auto]";

    /// <summary>มอนในแมปที่ปิดไว้ตอนล่าบอส (รหัสแมป → ชนิดที่เปิดอยู่ก่อนกด "ไม่เลือก") · จบล่าบอสแล้วกดเปิดคืนเมื่ออยู่แมปนั้น</summary>
    readonly Dictionary<string, List<string>> _monsBeforeBoss = [];

    Task<bool> AutoWindowOpen(CancellationToken ct) =>
        EvalAsync<bool>($$"""(() => { const w = document.querySelector('{{AutoWin}}'); return !!w && !w.closest('[hidden]') && w.getBoundingClientRect().width > 0; })()""", ct);

    /// <summary>ปิดหน้าต่างอื่นแล้วกดปุ่มเฟืองเปิดหน้าต่าง AUTO · ไปแท็บ AUTO ธรรมดา</summary>
    async Task<bool> OpenAutoWindow(CancellationToken ct)
    {
        await CloseWindows(ct);
        if (!await ClickSelector("#sq [data-a=autoS]", ct)) return false;
        bool open = false;
        for (int i = 0; i < 10 && !(open = await AutoWindowOpen(ct)); i++) await Wait(200, ct);
        if (!open) return false;
        await Pause(ct);
        if (!await EvalAsync<bool>($"!!document.querySelector('{AutoWin} [data-tab=basic].on')", ct)
            && !await ClickAuto("[data-tab=basic]", ct)) return false;
        return true;
    }

    /// <summary>
    /// คลิกปุ่มในหน้าต่าง AUTO: เลื่อนช่องที่ปุ่มอยู่ให้เห็นก่อน (รายการมอน/คอลัมน์ขวาเลื่อนได้)
    /// และกดเฉพาะเมื่อจุดกลางปุ่มไม่มีอะไรบัง · กดแล้วรอให้หน้าต่างวาดใหม่
    /// </summary>
    async Task<bool> ClickAuto(string selector, CancellationToken ct)
    {
        var js = $$"""
            (() => { const w = document.querySelector('{{AutoWin}}'); if (!w) return '';
              const e = [...w.querySelectorAll({{JsonSerializer.Serialize(selector)}})].find(e => !e.closest('[hidden]') && e.getBoundingClientRect().width > 0);
              if (!e) return ''; e.scrollIntoView({ block: 'nearest', inline: 'nearest' });
              const r = e.getBoundingClientRect(), x = r.x + r.width / 2, y = r.y + r.height / 2, h = document.elementFromPoint(x, y);
              return h && (h === e || e.contains(h)) ? JSON.stringify({ x, y }) : ''; })()
            """;
        if (!await ClickAt(await EvalAsync<string>(js, ct), ct)) return false;
        await Pause(ct);
        return true;
    }

    sealed record AutoSlot(string Key, bool Has, bool On);
    sealed record AutoMon(string Type, bool On);
    sealed record AutoWinState(Dictionary<string, bool> Sw, string? Loot, string? Range, string? Hp, string? Sp, bool Basic, bool? Only,
        List<AutoSlot> Slots, List<AutoMon> Mons, bool? Boss, int? Radius, List<string> BuffsOff);

    /// <summary>อ่านว่าปุ่มไหนในหน้าต่าง AUTO ติดอยู่ (อ่านจากหน้าจอ ไม่กดอะไร)</summary>
    async Task<AutoWinState?> ReadAutoWindow(CancellationToken ct)
    {
        var json = await EvalAsync<string>($$"""
            (() => { const w = document.querySelector('{{AutoWin}}'); if (!w || w.closest('[hidden]')) return '';
              const q = s => [...w.querySelectorAll(s)].filter(e => !e.closest('[hidden]') && e.getBoundingClientRect().width > 0);
              const on = e => e.classList.contains('on'), ck = e => !!e.querySelector('.ck.on');
              const sw = {}; for (const k of ['share', 'group', 'flee', 'back', 'quest', 'rise', 'warpout', 'stand', 'rest', 'santa']) { const e = q('span.sw[data-af][data-' + k + ']')[0]; if (e) sw[k] = on(e); }
              const pick = a => { const e = q('[data-af][data-' + a + ']').find(on); return e ? e.dataset[a] : null; };
              const so = q('span.sw[data-p3=skillonly]')[0], rad = q('input[type=range][data-radius]')[0], boss = q('label.mo[data-boss]');
              return JSON.stringify({ sw, loot: pick('lootw'), range: pick('range'), hp: pick('hp'), sp: pick('sp'),
                basic: q('[data-p3=basic]').some(on), only: so ? on(so) : null,
                slots: q('.aw-slot[data-p3slot]').map(e => ({ k: e.dataset.p3slot, has: !!e.querySelector('.slot img'), on: ck(e) })),
                buffs: q('.aw-slot[data-af][data-keep]').filter(e => !ck(e)).map(e => e.dataset.keep),
                mons: q('label.mo[data-mon]').map(e => ({ t: e.dataset.mon, on: ck(e) })),
                boss: boss.length ? boss.some(ck) : null, radius: rad ? Math.round(+rad.value) : null }); })()
            """, ct);
        if (string.IsNullOrEmpty(json)) return null;
        var r = JsonDocument.Parse(json).RootElement;
        static string? S(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        static bool? B(JsonElement e) => e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : null;
        return new AutoWinState(
            r.GetProperty("sw").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetBoolean()),
            S(r.GetProperty("loot")), S(r.GetProperty("range")), S(r.GetProperty("hp")), S(r.GetProperty("sp")),
            r.GetProperty("basic").GetBoolean(), B(r.GetProperty("only")),
            [.. r.GetProperty("slots").EnumerateArray().Select(e => new AutoSlot(e.GetProperty("k").GetString() ?? "", e.GetProperty("has").GetBoolean(), e.GetProperty("on").GetBoolean()))],
            [.. r.GetProperty("mons").EnumerateArray().Select(e => new AutoMon(e.GetProperty("t").GetString() ?? "", e.GetProperty("on").GetBoolean()))],
            B(r.GetProperty("boss")),
            r.GetProperty("radius").ValueKind == JsonValueKind.Number ? r.GetProperty("radius").GetInt32() : null,
            [.. r.GetProperty("buffs").EnumerateArray().Select(e => e.GetString() ?? "")]);
    }

    // ---------- AUTO potion threshold ----------

    async Task<CommandResult> SetAutoPotion(SetAutoPotionCmd c, CancellationToken ct)
    {
        var v = c.HpFraction.ToString("0.#", CultureInfo.InvariantCulture); // ตรงกับ data-hp ของเกม: 0 / 0.3 / 0.5 / 0.7
        return await PickAutoChoice("hp", v, c.HpFraction > 0 ? $"ไม่เห็นตัวเลือก {c.HpFraction * 100:0}% ในหน้าต่าง AUTO" : "ไม่เห็นตัวเลือกไม่ใช้ยาแดงในหน้าต่าง AUTO", ct);
    }

    async Task<CommandResult> SetAutoSp(SetAutoSpPotionCmd c, CancellationToken ct)
    {
        var v = c.SpFraction.ToString("0.#", CultureInfo.InvariantCulture); // 0 = ปิด / 0.2 / 0.4
        return await PickAutoChoice("sp", v, c.SpFraction > 0 ? $"ไม่เห็นตัวเลือก SP {c.SpFraction * 100:0}% ในหน้าต่าง AUTO" : "ไม่เห็นตัวเลือกปิดยาฟ้าในหน้าต่าง AUTO", ct);
    }

    /// <summary>เปิดหน้าต่าง AUTO กดตัวเลือกจุดกินยา (ถ้ายังไม่ติด) แล้วดูว่าติดจริง</summary>
    async Task<CommandResult> PickAutoChoice(string attr, string v, string notFound, CancellationToken ct)
    {
        if (!await OpenAutoWindow(ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดหน้าต่าง AUTO ไม่ได้"); }
        try
        {
            if (await IsAutoChoiceOn(attr, v, ct)) return CommandResult.Success("ตรงอยู่แล้ว");
            if (!await ClickAuto($"span[data-af][data-{attr}=\"{v}\"]", ct)) return CommandResult.Fail(notFound);
            return await IsAutoChoiceOn(attr, v, ct) ? CommandResult.Success() : CommandResult.Fail(notFound);
        }
        finally { await CloseWindows(ct); }
    }

    Task<bool> IsAutoChoiceOn(string attr, string v, CancellationToken ct) =>
        EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize($"{AutoWin} span[data-af][data-{attr}=\"{v}\"].on")})", ct);

    // ---------- หน้าต่าง AUTO ทั้งหน้า ----------

    /// <summary>
    /// ตั้งหน้าต่าง AUTO ของเกมตามหน้า "AUTO ในเกม" ของแอป: เปิดหน้าต่างด้วยปุ่มเฟือง อ่านว่าอะไรติดอยู่
    /// แล้วคลิกเฉพาะปุ่มที่ไม่ตรง (เกมบันทึกเอง) ไม่แตะปุ่มเปิด/ปิด AUTO · คืนรายการที่เปลี่ยน (ว่าง = ตรงอยู่แล้ว)
    /// </summary>
    async Task<CommandResult> ApplyGameAuto(GameAutoConfig c, CancellationToken ct)
    {
        if (!await OpenAutoWindow(ct)) { await CloseWindows(ct); return CommandResult.Fail("เปิดหน้าต่าง AUTO ไม่ได้"); }
        var ch = new List<string>();
        try
        {
            if (await ReadAutoWindow(ct) is not { } s) return CommandResult.Fail("อ่านหน้าต่าง AUTO ไม่ได้");
            var mapId = await EvalAsync<string>("(window.__nc && window.__nc.game && window.__nc.game.mapId) || ''", ct) ?? "";

            // มอน: ล่าบอส = กด "ไม่เลือก" (เกมปิดเฉพาะมอนปกติของแมปนี้) จำไว้ว่าเคยเปิดตัวไหน · ปกติ = "ทั้งหมด" หรือคืนตัวที่ปิดไว้
            if (c.BossOnly)
            {
                var onNow = s.Mons.Where(m => m.On).Select(m => m.Type).ToList();
                if (onNow.Count > 0)
                {
                    if (mapId.Length > 0 && !_monsBeforeBoss.ContainsKey(mapId)) _monsBeforeBoss[mapId] = onNow;
                    if (await ClickAuto("[data-af][data-all=off]", ct)) ch.Add("ตีเฉพาะบอส");
                }
            }
            else
            {
                _monsBeforeBoss.Remove(mapId, out var kept);
                if (c.AllMonsters && s.Mons.Any(m => !m.On))
                {
                    if (await ClickAuto("[data-af][data-all=on]", ct)) ch.Add("มอนทั้งหมด");
                    // ("ทั้งหมด" ของเกมนับเฉพาะชนิดที่มันจำได้ในแมปนี้: ตัวที่ยังไม่ติดกดทีละตัว)
                    foreach (var m in (await ReadAutoWindow(ct))?.Mons.Where(m => !m.On) ?? [])
                        await ClickAuto($"label.mo[data-mon=\"{m.Type}\"]", ct);
                }
                else if (!c.AllMonsters && kept is { Count: > 0 })
                {
                    int n = 0;
                    foreach (var m in s.Mons.Where(m => !m.On && kept.Contains(m.Type)))
                        if (await ClickAuto($"label.mo[data-mon=\"{m.Type}\"]", ct)) n++;
                    if (n > 0) ch.Add("คืนรายการมอนหลังล่าบอส");
                }
            }
            // เลือกตีเฉพาะบางมอนไว้ แต่มีซานต้าในแมป: ติ๊กซานต้าให้ด้วย
            if (c.SantaChase && s.Mons.Any(m => m.Type == "santa_hunt" && !m.On) && await ClickAuto("label.mo[data-mon=\"santa_hunt\"]", ct)) ch.Add("ตีซานต้า");
            // ตีบอส: ช่องบอสมีเฉพาะแมปที่มีบอส (แมปอื่นตั้งไม่ได้ ไว้ตั้งตอนถึงแมปที่มี)
            if (s.Boss is { } boss && boss != c.Boss && await ClickAuto("label.mo[data-boss]", ct))
            {
                if ((await ReadAutoWindow(ct))?.Boss == c.Boss) ch.Add("ตีบอส" + (c.Boss ? " เปิด" : " ปิด"));
                else await ClickAuto("label.mo[data-boss]", ct); // ไม่ติด (เช่นตั้งหลบบอสตัวนี้ไว้): กดคืน
            }

            (string Key, bool Want, string Name)[] switches =
            [
                ("share", c.Share, "ไม่แย่งมอนคนอื่น"), ("group", c.Group, "เกาะกลุ่มตี้"), ("flee", c.Flee, "ถอยเมื่อเลือดน้อย"),
                ("back", c.Retaliate, "ตีสวนมอนที่รุม"), ("quest", c.Quest, "ส่งเควสเมื่อครบ"), ("rise", c.Rise, "ตายแล้วใช้ใบเกิดที่เดิม"),
                ("warpout", c.WarpOut, "HP ต่ำใช้ใบวาปกลับค่าย"), ("stand", c.Stand, "ยืนตีอยู่กับที่"), ("rest", c.Rest, "นั่งพักเมื่อยาหมด"),
                ("santa", c.Santa, "ตีซานต้าต้องสาปก่อน"),
            ];
            foreach (var (key, want, name) in switches)
                if (s.Sw.TryGetValue(key, out var on) && on != want && await ClickAuto($"span.sw[data-af][data-{key}]", ct))
                    ch.Add(name + (want ? " เปิด" : " ปิด"));

            if (s.Loot != null && s.Loot != c.Loot && await ClickAuto($"[data-af][data-lootw=\"{c.Loot}\"]", ct)) ch.Add("เก็บของ");

            // สกิล: ตีธรรมดาอย่างเดียว / ใช้ทุกสกิล (เปิดทุกช่อง) แล้วปิดช่องที่ตั้งไว้ / ไม่ตีธรรมดา รอสกิลอย่างเดียว
            if (c.Skills == "basic")
            {
                if (!s.Basic && await ClickAuto("[data-p3=basic]", ct)) ch.Add("โหมดสกิล");
            }
            else
            {
                if (s.Basic && await ClickAuto("[data-p3=useall]", ct)) { ch.Add("โหมดสกิล"); s = await ReadAutoWindow(ct) ?? s; }
                foreach (var sl in s.Slots.Where(x => x.Has))
                {
                    bool want = !c.SkillOff.Any(k => string.Equals(k, sl.Key, StringComparison.OrdinalIgnoreCase));
                    if (sl.On != want && await ClickAuto($".aw-slot[data-p3slot=\"{sl.Key}\"]", ct))
                        ch.Add($"สกิล {sl.Key.ToUpperInvariant()}" + (want ? " เปิด" : " ปิด"));
                }
                bool only = c.Skills == "only";
                if (s.Only is { } o && o != only && await ClickAuto("span.sw[data-p3=skillonly]", ct)) ch.Add("ไม่ตีธรรมดา" + (only ? " เปิด" : " ปิด"));
                // บัฟค้างไว้: บัฟนอกแถบสกิล ติ๊กไว้ทุกตัว (ตัวที่อยู่ในแถบแล้วเกมใช้จากแถบ ไม่มีให้ติ๊ก) · ตีธรรมดาอย่างเดียว = เกมไม่ร่ายสกิลเลย ไม่ต้องติ๊ก
                if (c.KeepBuffs)
                {
                    int n = 0;
                    foreach (var id in s.BuffsOff) if (await ClickAuto($".aw-slot[data-af][data-keep={JsonSerializer.Serialize(id)}]", ct)) n++;
                    if (n > 0) ch.Add($"ติ๊กบัฟค้างไว้ {n} ตัว");
                }
            }

            if (s.Range != null && s.Range != c.Range && await ClickAuto($"[data-af][data-range=\"{c.Range}\"]", ct)) { ch.Add("ระยะล่า"); s = await ReadAutoWindow(ct) ?? s; }
            if (c.Range == "near" && s.Radius is { } rad && rad != c.Radius && await WheelAutoRadius(c.Radius, ct)) ch.Add("รัศมี");

            // ตรวจซ้ำจากหน้าจอ: ตัวที่กดแล้วไม่ติดบอกไว้ในรายงาน (ไม่กดวนซ้ำ)
            var miss = new List<string>();
            if (await ReadAutoWindow(ct) is { } f)
            {
                foreach (var (key, want, name) in switches) if (f.Sw.TryGetValue(key, out var on) && on != want) miss.Add(name);
                if (f.Loot != null && f.Loot != c.Loot) miss.Add("เก็บของ");
                if ((c.Skills == "basic") != f.Basic) miss.Add("โหมดสกิล");
                if (c.KeepBuffs && c.Skills != "basic" && f.BuffsOff.Count > 0) miss.Add("บัฟค้างไว้");
                if (f.Range != null && f.Range != c.Range) miss.Add("ระยะล่า");
                if (c.BossOnly ? f.Mons.Any(m => m.On) : c.AllMonsters && f.Mons.Any(m => !m.On)) miss.Add("มอน");
            }
            var detail = string.Join(", ", ch);
            return CommandResult.Success(miss.Count > 0 ? (detail.Length > 0 ? detail + " · " : "") + "ตั้งไม่ติด: " + string.Join(", ", miss) : detail);
        }
        finally { await CloseWindows(ct); }
    }

    /// <summary>ปรับรัศมีด้วยการหมุนล้อเมาส์บนแถบรัศมี (เกมรับทีละ 100 หน่วย: หมุนขึ้น = เพิ่ม)</summary>
    async Task<bool> WheelAutoRadius(int want, CancellationToken ct)
    {
        var pt = await EvalAsync<string>($$"""
            (() => { const e = [...document.querySelectorAll('{{AutoWin}} input[type=range][data-radius]')].find(e => !e.closest('[hidden]') && e.getBoundingClientRect().width > 0);
              if (!e) return ''; e.scrollIntoView({ block: 'nearest', inline: 'nearest' }); const r = e.getBoundingClientRect();
              return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2 }); })()
            """, ct);
        if (string.IsNullOrEmpty(pt)) return false;
        var p = JsonDocument.Parse(pt).RootElement;
        double x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble();
        await EnsureInputAllowed(ct);
        await Mouse("mouseMoved", x, y, ct);
        for (int round = 0; round < 2; round++)
        {
            if ((await ReadAutoWindow(ct))?.Radius is not { } cur || cur == want) break;
            int ticks = Math.Min(20, Math.Abs(want - cur) / 100);
            for (int i = 0; i < ticks; i++)
            {
                await _cdp.SendAsync("Input.dispatchMouseEvent", new { type = "mouseWheel", x, y, deltaX = 0, deltaY = want > cur ? -100 : 100 }, ct);
                await Wait(120, ct);
            }
            await Pause(ct);
        }
        return (await ReadAutoWindow(ct))?.Radius == want;
    }

    // ---------- shop trip ----------

    async Task<string?> Zone(CancellationToken ct) =>
        await EvalAsync<string>("(() => { const e = document.querySelector('#sq [data-f=zone]'); return e ? e.textContent.trim() : ''; })()", ct);

    /// <summary>พาตัวละครกลับแคมป์ด้วยการวาร์ป · null = อยู่แคมป์แล้ว</summary>
    async Task<CommandResult?> ReachCamp(MapRef camp, CancellationToken ct)
    {
        await StopQuestAuto(ct);
        await CloseWindows(ct);
        if (!_s.CampNames.Contains(await Zone(ct) ?? ""))
        {
            // Warp (works with AUTO on, from anywhere); walking would need AUTO off on a farm map.
            var t = await Travel(new TravelCmd(camp, true, null, null), ct, warpOnly: true);
            if (!t.Ok) return CommandResult.Fail(t.Detail == FailCodes.NoGold ? FailCodes.NoGold : "กลับแคมป์ไม่ได้: " + t.Detail) with { CampUnreachable = true };
            bool arrived = false;
            for (int i = 0; i < 60 && !arrived; i++)
            {
                await Wait(1000, ct);
                arrived = _s.CampNames.Contains(await Zone(ct) ?? "")
                          && await EvalAsync<bool>("!!window.__nc?.game?.world?.shop", ct);
            }
            if (!arrived) return CommandResult.Fail("วาร์ปแล้วแต่ไม่ถึงแคมป์ใน 60 วิ") with { CampUnreachable = true };
            await Wait(400, ct);
        }
        return null;
    }

    MarketPostResult? _shopPosted;

    /// <summary>รอบไปร้าน: วางขายคิวตลาดกลางที่ถึงรอบให้ด้วย (ผลแนบไปกับผลของรอบนี้)</summary>
    async Task<CommandResult> ShopTripAndPost(ShopPlan plan, CancellationToken ct)
    {
        _shopPosted = null;
        var r = await ShopTrip(plan, ct);
        return _shopPosted is { } p ? r with { MarketPost = p } : r;
    }

    async Task<CommandResult> ShopTrip(ShopPlan plan, CancellationToken ct)
    {
        if (await ReachCamp(plan.Camp, ct) is { } fail) return fail;
        // ต้มยาที่ป้าหมีหม้อดำ ซ่อมของที่ป๋าหมูหริ่ง (ตามบทบาท NPC ของเกม) แล้วค่อยไปลุงโกโก้
        // ต้มยาก่อนขาย: ต้มใช้วัสดุมอนที่ขายได้ถูกสุด ขายก่อนก็ไม่เหลือให้ต้ม
        bool brew = plan.BrewFirst && (plan.Buy.Count > 0 || plan.Reserve.Count > 0) || plan.BrewSwiftTo > 0;
        long gBrew0 = brew ? await Gold(ct) : 0;
        var brewed = brew ? await BrewPotions(plan, ct) : null;
        long brewCost = brewed != null ? Math.Max(0, gBrew0 - await SettledGold(ct)) : 0;
        var (repair, repairCost) = plan.RepairEveryTrip ? await RepairIfWorn(100, ct)
            : plan.RepairBelowPercent > 0 ? await RepairIfWorn(plan.RepairBelowPercent, ct) : (null, 0L);
        if (!await WalkTo("shop", 85, ct)) return CommandResult.Fail("เดินไปหาลุงโกโก้ไม่ถึง");
        // คิววางขายในตลาดกลาง: วางก่อนขายของให้ร้าน
        if (plan.MarketOrders.Count > 0) _shopPosted = await PostMarket(plan.MarketOrders, ct);
        // ของที่ผู้ใช้เลือกไว้ขายเอง: ขายก่อนตัวกรองอัตโนมัติ
        var picked = plan.Picks.Count > 0 ? (await SellPicks(plan.Picks, ct)).sale : null;
        if (!await OpenShop(ct)) return CommandResult.Fail("เปิดร้านลุงโกโก้ไม่ได้ (กด B)") with { PickSale = picked, ShopBrewPaid = brewCost, ShopRepairPaid = repairCost };

        long gold0 = await Gold(ct);
        var own0 = await OwnedCounts(ct);
        var (gear, mats, unsold, quotaNote) = await SellByFilter(plan, ct);
        // ขายของในกระเป๋าให้โล่งก่อน แล้วค่อยเบิกวัสดุจากคลังมาขายต่อตามโควต้า (เดิมเบิกก่อนตอนกระเป๋าเต็ม 90% เลยเบิกไม่พอ)
        var storeSoldNote = plan.MatQuotaMinPercent > 0 && plan.MatQuotaSellFromStore
            ? await SellStoredMaterialsByQuota(plan, ct)
            : null;
        var shopQuotaNote = string.Join(" · ", new[] { storeSoldNote, quotaNote }.Where(x => !string.IsNullOrEmpty(x)));
        // ใบชุบ: ขายส่วนที่เกินจำนวนที่ให้มีในตัว (ล็อกไว้ในกระเป๋า = ขายไม่ได้ ฝากคลังแทนตอนท้าย)
        var leafSale = plan.KeepReviveLeaves > 0 ? await SellDownTo("leaf_revive", "ใบชุบ", plan.KeepReviveLeaves, ct) : null;
        // ขายทั้งหมดเงินเข้าช้ากว่าตอนกด: รอเงินนิ่งเฉพาะเมื่อมีการขายจริง (เคยรอทุกครั้งแม้ไม่มีอะไรขาย)
        bool didSell = gear > 0 || mats > 0 || leafSale != null || storeSoldNote != null;
        long gold1 = didSell ? await SettledGold(ct) : await Gold(ct);
        long sold = Math.Max(0, gold1 - gold0);
        var soldItems = didSell && own0 != null && await OwnedCounts(ct) is { } own1 ? SoldItems.Diff(own0, own1) : null;
        var bought = await BuyPotions(plan, ct);
        bool didBuyPotions = bought.Contains('+');
        long gBuy1 = didBuyPotions ? await SettledGold(ct) : gold1;
        long buyCost = Math.Max(0, gold1 - gBuy1);
        var feathers = plan.KeepFeathers > 0 ? await BuyFeathers(plan, ct) : null;
        bool didBuyFeathers = feathers != null && feathers.StartsWith("ขนนก +", StringComparison.Ordinal);
        long gold2 = didBuyFeathers ? await SettledGold(ct) : gBuy1;
        long featherCost = Math.Max(0, gBuy1 - gold2);
        long spent = Math.Max(0, gold1 - gold2);
        // ฝากคลังหลังปิดหน้าต่างร้าน (รอเซิร์ฟเวอร์ตอบการซื้อขายเฉพาะเมื่อเพิ่งซื้อ/ขายจริง)
        bool storeMats = plan.DepositKeptGear || plan.MatQuotaMinPercent > 0;
        if (plan.DepositKeptGear || plan.DepositCards || storeMats)
        {
            await CloseWindows(ct);
            if (didSell || didBuyPotions || didBuyFeathers || picked != null) await Wait(400, ct);
        }
        var (deposited, gearNote) = plan.DepositKeptGear ? await DepositGear(ct) : (0, null);
        var (matsDeposited, matsNote) = storeMats || plan.DepositCards ? await DepositMaterials(ct, storeMats, plan.DepositCards) : (0, null);
        var leaves = plan.KeepReviveLeaves > 0 ? await KeepInBag("leaf_revive", "ใบชุบ", plan.KeepReviveLeaves, ct) : null;
        // ฝากวัสดุทั้งหมดอาจพายาว่องไวไปด้วย: เบิกกลับมาให้ครบ ไม่งั้น AUTO ไม่มีดื่ม
        if (plan.BrewSwiftTo > 0 && await KeepInBag(Swift, SwiftName, plan.BrewSwiftTo, ct, putExtra: false) is { } swift) leaves = leaves == null ? swift : leaves + " · " + swift;
        // ไม่ได้ตั้งให้ซื้อยาฟ้า (ใช้ HP แทน SP) = ยาฟ้าในตัวฝากคลังให้หมด ไม่ให้เกมหยิบกิน/ถ่วงกระเป๋า
        var blues = !PotionJobs(plan).Any(j => j.id.StartsWith("blue")) ? await StoreAllPotions("blue", "ยาฟ้า", ct) : null;
        if (blues != null) leaves = leaves == null ? blues : leaves + " · " + blues;
        await CloseWindows(ct);
        return CommandResult.Success(
            (picked != null ? SaleText(picked) + " · " : "") + (brewed != null ? brewed + " · " : "") + $"ขายอุปกรณ์ {gear} ชิ้น วัตถุดิบ {mats} ชนิด" + (shopQuotaNote.Length > 0 ? $" ({shopQuotaNote})" : "") + (leafSale != null ? " " + leafSale : "") + $" ได้ {sold:N0} · ซื้อ {bought}" + (buyCost > 0 ? $" จ่าย {buyCost:N0}" : "") + (feathers != null ? ", " + feathers + (featherCost > 0 ? $" จ่าย {featherCost:N0}" : "") : "") + (spent > 0 ? $" · รวมซื้อ {spent:N0}" : "") + $" · ฝากคลัง {deposited} ชิ้น" + (gearNote != null ? $" ({gearNote})" : "") + (matsDeposited > 0 ? $" วัสดุ {matsDeposited} ชนิด" : "") + (matsNote != null ? $" ({matsNote})" : "") + (leaves != null ? " · " + leaves : "")
            + (repair != null ? " · " + repair : "") + (unsold.Count > 0 ? " · ขายไม่ออก: " + string.Join(",", unsold) : "")) with
        {
            PickSale = picked,
            ShopSold = sold,
            ShopSoldItems = soldItems,
            ShopBrewPaid = brewCost,
            ShopBuyPaid = buyCost,
            ShopFeathersPaid = featherCost,
            ShopRepairPaid = repairCost,
        };
    }

    async Task<long> Gold(CancellationToken ct) =>
        (long)(await EvalAsync<double?>("window.__nc?.game?.player?.gold ?? null", ct) ?? 0);

    /// <summary>เงินหลังซื้อขาย: รอจนตัวเลขไม่เปลี่ยน 2 ครั้งติด (สูงสุด ~2.5 วิ) เพราะเซิร์ฟเวอร์ตอบช้ากว่าการกด</summary>
    async Task<long> SettledGold(CancellationToken ct)
    {
        long prev = await Gold(ct);
        int same = 0;
        for (int i = 0; i < 10 && same < 2; i++)
        {
            await Wait(250, ct);
            long cur = await Gold(ct);
            same = cur == prev ? same + 1 : 0;
            prev = cur;
        }
        return prev;
    }

    /// <summary>Steer with W/A/S/D toward a camp NPC (world.shop / world.forge / ป้าหมีหม้อดำ = cook); detours sideways when blocked.</summary>
    async Task<bool> WalkTo(string npc, int near, CancellationToken ct)
    {
        var who = npc == "cook" ? "(window.NC && NC.Cook && NC.Cook.npc)" : $"g?.world?.{npc}";
        string posJs = $$"""
            (() => { const g = window.__nc?.game; const s = {{who}}; if (!g || !s) return '';
              return JSON.stringify({ x: g.player.x, y: g.player.y, tx: s.x, ty: s.y }); })()
            """;
        async Task<(double x, double y, double dx, double dy)?> Pos()
        {
            var js = await EvalAsync<string>(posJs, ct);
            if (string.IsNullOrEmpty(js)) return null;
            var p = JsonDocument.Parse(js).RootElement;
            double x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble();
            return (x, y, p.GetProperty("tx").GetDouble() - x, p.GetProperty("ty").GetDouble() - y);
        }
        int side = 0, fails = 0;
        for (int i = 0; i < 200; i++)
        {
            if (await Pos() is not { } a) return false;
            if (Math.Sqrt(a.dx * a.dx + a.dy * a.dy) < near) return true;
            var keys = new List<string>();
            if (Math.Abs(a.dx) > 25) keys.Add(a.dx < 0 ? "a" : "d");
            if (Math.Abs(a.dy) > 25) keys.Add(a.dy < 0 ? "w" : "s");
            await HoldKeys(keys, 300, ct);
            if (await Pos() is not { } b) return false;
            if (Math.Abs(b.x - a.x) + Math.Abs(b.y - a.y) >= 6) { fails = 0; continue; }
            // Blocked: detour perpendicular to the main direction, longer each time, switching side every 2 fails.
            if (++fails > 12) return false;
            if (fails % 2 == 0) side ^= 1;
            bool horizontal = Math.Abs(a.dx) >= Math.Abs(a.dy);
            var det = horizontal ? (side == 1 ? "s" : "w") : (side == 1 ? "d" : "a");
            await HoldKeys([det], 300 + 250 * fails, ct);
        }
        return false;
    }

    async Task HoldKeys(IReadOnlyList<string> keys, int ms, CancellationToken ct)
    {
        await EnsureInputAllowed(ct);
        foreach (var k in keys)
            await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = "keyDown", key = k, code = "Key" + k.ToUpperInvariant(), windowsVirtualKeyCode = (int)char.ToUpperInvariant(k[0]), text = k }, ct);
        try { await Task.Delay(ms, ct); }
        finally
        {
            foreach (var k in keys)
                await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = k, code = "Key" + k.ToUpperInvariant(), windowsVirtualKeyCode = (int)char.ToUpperInvariant(k[0]) }, CancellationToken.None);
        }
    }

    Task<bool> ShopOpen(CancellationToken ct) => WindowShown("shop", ct);

    /// <summary>หน้าต่างนี้ของเกมเปิดอยู่ไหม (shop / store / bag)</summary>
    async Task<bool> WindowShown(string sq, CancellationToken ct) =>
        await EvalAsync<bool>($"(() => {{ const w = document.querySelector('#sq .win[data-sq={sq}]'); return !!w && !w.closest('[hidden]') && w.getBoundingClientRect().width > 0; }})()", ct);

    async Task<bool> OpenShop(CancellationToken ct)
    {
        for (int i = 0; i < 3; i++)
        {
            await Key("b", ct);
            for (int j = 0; j < 8; j++)
            {
                await Wait(250, ct);
                if (await ShopOpen(ct)) return true;
            }
        }
        return false;
    }

    /// <summary>Scrolls the element into view inside its list, then clicks its centre.</summary>
    async Task<bool> ClickScroll(string selector, CancellationToken ct, int settleMs = 120)
    {
        var js = $$"""
            (() => { const e = [...document.querySelectorAll({{JsonSerializer.Serialize(selector)}})].find(e => !e.closest('[hidden]'));
              if (!e) return ''; e.scrollIntoView({ block: 'center' }); const r = e.getBoundingClientRect(); if (r.width < 1) return '';
              return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2 }); })()
            """;
        var pt = await EvalAsync<string>(js, ct);
        if (string.IsNullOrEmpty(pt)) return false;
        if (settleMs > 0)
        {
            await Wait(settleMs, ct);
            pt = await EvalAsync<string>(js, ct); // position after scrolling settled
        }
        return await ClickAt(pt, ct);
    }

    /// <summary>id วัสดุที่ใช้คราฟผ้าคลุม อ่านจากสูตรของเกม (NC.ELITE_CAPE_RECIPES · เกมเพิ่มผืนใหม่ก็ตามเอง)</summary>
    const string CraftMatsJs = "[...new Set(Object.values((window.NC && NC.ELITE_CAPE_RECIPES) || {}).flatMap(r => Object.keys((r && r.craft) || {})))]";

    /// <summary>จำนวนของทุกอย่างในกระเป๋ารวมคลัง นับตามชื่อ (เทียบก่อน/หลังขาย = รู้ว่าขายอะไรไป)</summary>
    const string OwnedJs = """
        (() => { const N = window.NC, g = window.__nc && window.__nc.game, p = g && g.player, out = {};
          if (!p || !N) return '{}';
          const add = (name, n) => { if (n > 0) out[name] = (out[name] || 0) + n; };
          for (const src of [p.mats, p.matStore]) for (const [id, n] of Object.entries(src || {})) add(((N.MATERIALS || {})[id] || {}).name || id, n | 0);
          const W = N.GEAR;
          if (W && W.bag && W.store) for (const c of [...W.bag(p), ...W.store(p)]) add(((N.ITEMS || {})[c.id] || {}).name || c.id, 1);
          return JSON.stringify(out); })()
        """;

    /// <summary>อ่านไม่ได้ = null (ไม่รู้ว่าขายอะไรไป รอบร้านไปต่อตามปกติ)</summary>
    async Task<Dictionary<string, int>?> OwnedCounts(CancellationToken ct)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, int>>(await EvalAsync<string>(OwnedJs, ct) ?? "null"); }
        catch (Exception ex) when (ex is CdpException or JsonException) { return null; }
    }

    const string SellPlanJs = """
        ((cfg) => {
          const N = window.NC, pl = window.__nc.game.player, I = N.ITEMS;
          const mine = new Set(N.jobWeaponTypes(pl.job));
          const w = document.querySelector('#sq .win[data-sq=shop]');
          const gear = [], mats = []; let quotaSkip = 0;
          // ของจากบอส (ตั้งให้ไม่ขาย): อุปกรณ์บอส/ชุดบอส/หมวกบอส และวัสดุที่ดรอปจากบอสเท่านั้น (บอสโลก/ดันเจี้ยน/บอสเนื้อเรื่อง)
          // วัสดุที่มอนธรรมดาดรอปด้วย (เช่นเปลือกไข่มังกร: ลูกมังกรไพรก็ดรอป) = ของฟาร์ม ขายตามปกติ
          const bossMat = new Set(), bossSp = new Set([...Object.keys(N.BOSSES || {}), ...Object.keys(N.DUNGEON_BOSSES || {}), ...Object.keys(N.STORY_BOSSES || {})]);
          if (cfg.boss) { const common = new Set();
            for (const sp in (N.MAT_DROPS || {})) for (const x of N.MAT_DROPS[sp] || []) (bossSp.has(sp) ? bossMat : common).add(x[0]);
            for (const m of common) bossMat.delete(m); }
          const craft = new Set(cfg.craft ? CRAFT_MATS : []);
          // อุปกรณ์ของบอส = บอสดรอปเท่านั้น และมอนธรรมดาไม่ดรอป (LD.world เป็นพูลมอนทั่วไปในโลก ไม่ใช่ของบอส)
          // BOSS_GEAR_NEW = { ของมอนธรรมดา: ของบอสที่คู่กัน } (เช่น คัมภีร์จันทร์เพ็ญของผลึกดาวมีชีวิต) = ของบอสคือฝั่งค่า
          const LD = N.LOOT_DATA || {}, normalGear = new Set(), bossDrop = new Set();
          for (const sp in (LD.species || {})) for (const x of LD.species[sp] || []) normalGear.add(Array.isArray(x) ? x[0] : x);
          for (const x of (LD.world || [])) normalGear.add(Array.isArray(x) ? x[0] : x);
          for (const sp in (LD.bosses || {})) for (const x of [].concat(LD.bosses[sp] || [])) bossDrop.add(Array.isArray(x) ? x[0] : x);
          if (N.Loot && N.Loot.bossItem) for (const id in I) if (N.Loot.bossItem(id)) bossDrop.add(id);
          const bossIds = new Set([...((N.BOSS_GEAR || {}).list || []), ...Object.values(N.BOSS_GEAR_NEW || {})]);
          const isBoss = (d) => !normalGear.has(d.id)
            && !!(d.bossGear || d.bossOf || d.bossHatOf || d.bossSet || d.hc === 'boss' || bossIds.has(d.id) || bossDrop.has(d.id));
          const bossGear = (d) => !!cfg.boss && isBoss(d);
          // อาวุธ: ตัดสินจากข้อมูลชิ้น (ไม่ใช้แถวในร้าน) ทั้งในกระเป๋าและคลัง · sellW = เลขชิ้นที่ขาย
          const WG = N.GEAR, sellW = new Set(), stash = [];
          const keepW = (c, d) => cfg.keepIds.includes(String(c.id)) || cfg.keepKinds.includes(d.slot + '|' + (d.rarity || 'common')) || cfg.keepWtypes.includes(d.wtype);
          const ruleSell = (d) => !mine.has(d.wtype) ? !!cfg.offClass : !!cfg.wrongElem && (d.element || 'neutral') !== cfg.elem;
          {
            const guard = GUARD;
            const all = [...WG.bag(pl).map(c => [c, false]), ...WG.store(pl).map(c => [c, true])].filter(x => (I[x[0].id] || {}).slot === 'weapon');
            // ชิ้นที่ห้ามแตะ: ใส่อยู่/ชุดสลับ/ขายไม่ได้/ล็อกในเกม และรอวางขายในตลาดกลาง
            const safe = (c) => !!guard(c) || cfg.keepUs.includes(String(c.u));
            const byId = new Map();
            for (const [c, inStore] of all) { const d = I[c.id];
              if (safe(c) || bossGear(d)) continue;
              if (!keepW(c, d) && ruleSell(d)) { sellW.add(String(c.u)); if (inStore) stash.push(c.u); continue; }
              // ชื่อละชิ้น: อาวุธบอสเก็บทุกชิ้น
              if (cfg.bestW && !isBoss(d)) (byId.get(c.id) || byId.set(c.id, []).get(c.id)).push([c, inStore]); }
            // ชิ้นที่ดีที่สุด N ชิ้นของแต่ละชื่อ = คะแนนชิ้นสูงสุด (เท่ากันดูขั้นตีบวก แล้วจำนวนออป) · ชิ้นที่ใส่อยู่ไม่ขายอยู่แล้ว ไม่นับแข่ง
            const rank = (c) => [c.sc == null ? -1 : +c.sc, c.ref | 0, (c.rows || []).length];
            const better = (a, b) => { const x = rank(a), y = rank(b); for (let i = 0; i < x.length; i++) if (x[i] !== y[i]) return x[i] > y[i]; return a.u < b.u; };
            const keepN = Math.max(1, cfg.bestWCount | 0 || 1);
            for (const list of byId.values()) {
              list.sort((a, b) => better(a[0], b[0]) ? -1 : better(b[0], a[0]) ? 1 : 0);
              for (let i = keepN; i < list.length; i++) { const [c, inStore] = list[i]; sellW.add(String(c.u)); if (inStore) stash.push(c.u); } }
          }
          for (const b of w.querySelectorAll('[data-sellg]')) {
            const u = b.dataset.sellg; const it = pl.bag.find(i => String(i.u) === u); if (!it) continue;
            if ((I[it.id] || {}).slot === 'weapon') { if (sellW.has(u)) gear.push(u); continue; }
            // ชิ้นที่เลือกเก็บไว้ในแท็บ ของที่เก็บไว้ = ไม่ขายเลย
            if (cfg.keepIds.includes(String(it.id))) continue;
            // รอวางขายในตลาดกลาง (คิววางขาย) = ไม่ขายให้ร้าน
            if (cfg.keepUs.includes(u)) continue;
            const d = I[it.id]; if (!d || bossGear(d)) continue;
            // ชนิด|ระดับ ที่ตั้งให้เก็บ (ตารางในหน้าตัวกรองการขาย) = ไม่ขายเลย ไม่ว่ากฎอื่นจะว่าอย่างไร
            if (cfg.keepKinds.includes(d.slot + '|' + (d.rarity || 'common'))) continue;
            // ชนิดอาวุธที่ตั้งให้เก็บ (เช่น คาตานะ โนดาจิ) = ไม่ขายเลย ทุกระดับ
            const row = (b.closest('.it') || b.parentElement).innerText || '';
            const rows = +((row.match(/ออปชัน\s*(\d+)/) || [])[1] || 0);
            if (cfg.keepLuck && /โชค\s*ท็อป/.test(row)) continue;
            if (rows < cfg.armorRows) gear.push(u);
          }
          if (cfg.mats) for (const b of w.querySelectorAll('[data-sellm]')) {
            // ห้ามขายเด็ดขาด (ไม่ขึ้นกับการตั้งค่า): กล่องรูน/รูน/การ์ด/กล่องสุ่ม และหินออฟทุกแบบ (รวมผูกตัว) หินเจาะออฟ หินขัด
            const k = b.dataset.sellm; if (!k.startsWith('m:mat_') || /rune|card|box|chest/i.test(k)) continue;
            const id = k.slice(2);
            if (/^mat_(opt_stone|drill_stone|polish)(_|$)/.test(id) || bossMat.has(id)) continue;
            if (cfg.keep.includes(id) || craft.has(id)) continue;
            if (cfg.matQuota > 0) {
              const MM = (N.MATERIALS || {})[id] || {}, base = +(MM.base || MM.price || 0);
              const sn = N.Online && N.Online.snap ? (typeof N.Online.snap === 'function' ? N.Online.snap() : N.Online.snap) : null;
              const self = sn && sn.self, est = N.Econ && N.Econ.state || {};
              const mkt = (self && self.market) || {}, eco = (self && self.econ) || est;
              const mDay = (mkt.day ?? est.day) | 0, eDay = (eco.day ?? est.day) | 0;
              const sold = (eDay === mDay ? (eco.sold && eco.sold[id]) : 0) || 0;
              const mktPrice = (mkt.prices && mkt.prices[id] != null ? +mkt.prices[id] : (N.Econ && N.Econ.priceOf ? +N.Econ.priceOf(id, pl) : 0)) || 0;
              // ขึ้นวันใหม่แล้วยังไม่ได้รับราคา 100% จากเซิร์ฟเวอร์ = ยังไม่ขาย
              if (sold === 0 && base > 0 && mktPrice < base) { quotaSkip++; continue; }
              const allow = Math.max(0, (cfg.matQuota | 0) - sold);
              if (allow <= 0) { quotaSkip++; continue; }
              const have = ((pl.mats && pl.mats[id]) || 0) | 0;
              mats.push({ k, n: have > allow ? allow : 0 });
            } else {
              mats.push({ k, n: 0 });
            }
          }
          return JSON.stringify({ gear, mats, quotaSkip, store: cfg.fromStore ? stash : [] });
        })
        """;

    async Task<(int gear, int mats, List<string> unsold, string? quotaNote)> SellByFilter(ShopPlan plan, CancellationToken ct)
    {
        if (!await EvalAsync<bool>("!!document.querySelector('#sq .win[data-sq=shop] [data-tab=sell].on')", ct))
        {
            await ClickSelector("#sq .win[data-sq=shop] [data-tab=sell]", ct);
            await Wait(300, ct);
        }
        // ตัวกรองหน้าขายของเกมจำค่าที่กดค้างไว้ (เช่นกด "อุปกรณ์" เอง) = แถววัสดุไม่ขึ้นเลย ขายแต่อุปกรณ์จนกระเป๋าเต็ม
        // กลับเป็น "ทั้งหมด" และ "ทุกหมวด" ก่อนทุกครั้ง
        if (!await EvalAsync<bool>("!!document.querySelector('#sq .win[data-sq=shop] [data-filt=all].on')", ct)
            && await ClickSelector("#sq .win[data-sq=shop] [data-filt=all]", ct)) await Wait(150, ct);
        if (!await EvalAsync<bool>("!!document.querySelector(\"#sq .win[data-sq=shop] [data-mcat=''].on\")", ct)
            && await ClickSelector("#sq .win[data-sq=shop] [data-mcat='']", ct)) await Wait(150, ct);
        int quota = plan.MatQuotaMinPercent > 0 ? MatQuotaPlanner.DailyQuota(plan.MatQuotaMinPercent) : 0;
        var cfg = JsonSerializer.Serialize(new
        {
            offClass = plan.SellOffClassWeapons, wrongElem = plan.SellWrongElementWeapons, elem = plan.KeepWeaponElement,
            armorRows = plan.KeepArmorMinRows, keepLuck = plan.KeepLuckTop, keepKinds = plan.KeepGearKinds,
            keepWtypes = plan.KeepWeaponTypes, keepIds = plan.KeepItemIds, keepUs = plan.KeepUids.Select(x => x.ToString()).ToList(),
            mats = plan.SellMaterials, keep = plan.KeepMaterialIds, boss = plan.KeepBossItems, craft = plan.KeepCraftMats,
            bestW = plan.KeepBestWeaponOnly, bestWCount = Math.Max(1, plan.KeepBestWeaponCount), fromStore = plan.SellWeaponsFromStore,
            matQuota = quota,
        });
        var js = await EvalAsync<string>($"{SellPlanJs.Replace("GUARD", GuardFnJs).Replace("CRAFT_MATS", CraftMatsJs)}({cfg})", ct);
        if (string.IsNullOrEmpty(js)) return (0, 0, [], null);
        var doc = JsonDocument.Parse(js).RootElement;
        int quotaSkip = doc.TryGetProperty("quotaSkip", out var qs) ? qs.GetInt32() : 0;
        int g = 0, m = 0;
        var unsold = new List<string>();
        var gearList = doc.GetProperty("gear").EnumerateArray().Select(e => e.GetString()!).ToList();
        if (gearList.Count > 0)
        {
            var (batchSold, leftGear) = await BatchSellGear(gearList, ct);
            g += batchSold;
            foreach (var u in leftGear)
            {
                var sel = $"#sq .win[data-sq=shop] [data-sellg=\"{u}\"]";
                if (!await ClickScroll(sel, ct, settleMs: 40)) continue;
                await Wait(180, ct);
                if (!await EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(sel)})", ct)) g++;
            }
        }
        var matRows = doc.GetProperty("mats").EnumerateArray()
            .Select(e => (K: e.GetProperty("k").GetString()!, N: e.GetProperty("n").GetInt32())).ToList();
        int quotaPart = matRows.Count(x => x.N > 0);
        // ปุ่ม "ขายวัสดุทั้งหมด" ของเกม: ใช้เฉพาะเมื่อไม่ได้จำกัดโควต้า % และไม่มีของต้องเก็บปนอยู่
        if (quota <= 0 && matRows.Count > 1 && await SellAllMaterialsIfSafe(matRows.Select(x => x.K).ToList(), ct) is { } all)
        {
            m += all;
            matRows.Clear();
        }
        else if (matRows.Count > 0)
        {
            // ขายวัสดุทั้งหมด (ทั้งขายหมดกองและขายบางส่วนตามโควต้า) ทีเดียวผ่าน NC.QUIBag.sellGoods ลดเวลาจาก 15+ วิ เหลือ ~0.5 วิ
            var (batchMatSold, leftMats) = await BatchSellMaterials(matRows, ct);
            m += batchMatSold;
            matRows = leftMats;
        }
        foreach (var (k, n) in matRows)
        {
            if (n > 0)
            {
                if (await SellPartialMaterial(k[2..], n, ct)) m++;
                else unsold.Add(k[2..]);
                continue;
            }
            var sel = $"#sq .win[data-sq=shop] [data-sellm=\"{k}\"]";
            if (!await ClickScroll(sel, ct, settleMs: 40)) { unsold.Add(k[2..]); continue; } // opens the amount row (defaults to all)
            await Wait(200, ct);
            await ClickScroll("#sq .win[data-sq=shop] [data-q=all]", ct, settleMs: 40);
            await Wait(150, ct);
            if (!await ClickScroll(sel, ct, settleMs: 40)) continue; // confirm
            await Wait(250, ct);
            if (!await EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(sel)})", ct)) m++;
            else unsold.Add(k[2..]);
        }
        // อาวุธในคลังที่เข้ากฎขาย: เบิกออกมาขายทีละเท่าที่กระเป๋ามีที่ (ขายของในกระเป๋าไปก่อนแล้ว)
        var stash = doc.GetProperty("store").EnumerateArray().Select(e => e.GetInt64()).ToList();
        if (stash.Count > 0) g += await SellFromStore(stash, ct);
        var qParts = new List<string>();
        if (quotaPart > 0) qParts.Add($"ขายตามโควต้า {quotaPart} ชนิด");
        if (quotaSkip > 0) qParts.Add($"เกินโควต้าฝากคลัง {quotaSkip} ชนิด");
        return (g, m, unsold, qParts.Count > 0 ? string.Join(", ", qParts) : null);
    }

    async Task<(int sold, List<string> left)> BatchSellGear(List<string> us, CancellationToken ct)
    {
        int totalSold = 0;
        var left = new List<string>();
        foreach (var chunk in us.Chunk(25))
        {
            var sentJson = await EvalAsync<string>($$"""
                ((us) => {
                  const Q = window.NC && NC.QUIBag, W = window.NC && NC.GEAR, g = window.__nc && window.__nc.game, p = g && g.player;
                  if (!Q || !Q.sellGoods || !W || !W.saleList || !p || !(NC.Shop && NC.Shop.canTrade && NC.Shop.canTrade(g))) return '[]';
                  const want = new Set(us.map(String));
                  const saleable = new Set((W.saleList(p) || []).map(c => c.u));
                  const ens = [], sent = [];
                  for (const c of (p.bag || [])) {
                    if (!want.has(String(c.u)) || !saleable.has(c.u)) continue;
                    if (NC.GearKeep && NC.GearKeep.is && NC.GearKeep.is(c)) continue;
                    ens.push({ kind: 'item', copy: c, worn: false });
                    sent.push(String(c.u));
                  }
                  if (!ens.length) return '[]';
                  Q.sellGoods(ens);
                  return JSON.stringify(sent);
                })({{JsonSerializer.Serialize(chunk)}})
                """, ct);
            var sent = string.IsNullOrEmpty(sentJson) ? [] : JsonSerializer.Deserialize<List<string>>(sentJson) ?? [];
            if (sent.Count == 0) { left.AddRange(chunk); continue; }
            var remaining = sent;
            for (int i = 0; i < 8 && remaining.Count > 0; i++)
            {
                await Wait(120, ct);
                remaining = await EvalAsync<List<string>>($$"""
                    ((us) => { const p = window.__nc && window.__nc.game && window.__nc.game.player;
                      if (!p || !p.bag) return us;
                      const have = new Set(p.bag.map(x => String(x.u)));
                      return us.filter(u => have.has(u)); })({{JsonSerializer.Serialize(sent)}})
                    """, ct) ?? remaining;
            }
            totalSold += sent.Count - remaining.Count;
            left.AddRange(chunk.Where(u => !sent.Contains(u) || remaining.Contains(u)));
        }
        return (totalSold, left);
    }

    async Task<(int sold, List<(string K, int N)> left)> BatchSellMaterials(List<(string K, int N)> rows, CancellationToken ct)
    {
        int totalSold = 0;
        var left = new List<(string K, int N)>();
        foreach (var chunk in rows.Chunk(25))
        {
            var req = chunk.Select(x => new { k = x.K, id = x.K[2..], n = x.N }).ToList();
            var beforeJson = await EvalAsync<string>($$"""
                ((rows) => {
                  const Q = window.NC && NC.QUIBag, p = window.__nc && window.__nc.game && window.__nc.game.player;
                  if (!Q || !Q.sellGoods || !NC.invEntryAt || !p || !(NC.Shop && NC.Shop.canTrade && NC.Shop.canTrade(NC.game))) return '[]';
                  if (NC.invRefresh) NC.invRefresh();
                  const ens = [], sent = [];
                  for (const r of rows) {
                    const have = ((p.mats && p.mats[r.id]) || 0) | 0;
                    if (have <= 0) continue;
                    const en = NC.invEntryAt(r.k);
                    if (!en || en.locked || (NC.invLocked && NC.invLocked(r.id))) continue;
                    const want = r.n > 0 ? Math.min(have, r.n) : have;
                    if (want <= 0) continue;
                    en.sell = want; ens.push(en); sent.push({ k: r.k, id: r.id, before: have });
                  }
                  if (!ens.length) return '[]';
                  Q.sellGoods(ens);
                  return JSON.stringify(sent);
                })({{JsonSerializer.Serialize(req)}})
                """, ct);
            var sent = string.IsNullOrEmpty(beforeJson) ? [] : JsonDocument.Parse(beforeJson).RootElement.EnumerateArray()
                .Select(e => (K: e.GetProperty("k").GetString()!, Id: e.GetProperty("id").GetString()!, Before: e.GetProperty("before").GetInt32())).ToList();
            if (sent.Count == 0) { left.AddRange(chunk); continue; }
            var notYet = sent;
            for (int i = 0; i < 10 && notYet.Count > 0; i++)
            {
                await Wait(120, ct);
                var idsJson = JsonSerializer.Serialize(notYet.Select(x => x.Id).ToList());
                var nowMapJson = await EvalAsync<string>($$"""
                    ((ids) => { const p = window.__nc && window.__nc.game && window.__nc.game.player;
                      const out = {}; for (const id of ids) out[id] = (p && p.mats && p.mats[id]) || 0;
                      return JSON.stringify(out); })({{idsJson}})
                    """, ct) ?? "{}";
                using var nd = JsonDocument.Parse(nowMapJson);
                notYet = [.. notYet.Where(x => !nd.RootElement.TryGetProperty(x.Id, out var v) || v.GetInt32() >= x.Before)];
            }
            totalSold += sent.Count - notYet.Count;
            var failSet = notYet.Select(x => x.K).ToHashSet();
            var sentSet = sent.Select(x => x.K).ToHashSet();
            left.AddRange(chunk.Where(x => !sentSet.Contains(x.K) || failSet.Contains(x.K)));
        }
        return (totalSold, left);
    }

    /// <summary>ขายวัสดุ id จำนวน n ชิ้น (เหลือนอกจากนี้ไว้ฝากคลัง) · true = ยอดในตัวลดลงแล้ว</summary>
    async Task<bool> SellPartialMaterial(string id, int n, CancellationToken ct)
    {
        if (n <= 0) return false;
        string key = JsonSerializer.Serialize(id);
        string Bag = $"(() => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return (p && p.mats && p.mats[{key}]) || 0; }})()";
        int bag = (int)(await EvalAsync<double?>(Bag, ct) ?? 0);
        if (bag <= 0) return false;
        int want = Math.Min(bag, n);
        var r = await EvalAsync<string>($$"""
            (() => { const id = {{key}}, Q = NC.QUIBag;
              if (NC.invRefresh) NC.invRefresh();
              const en = NC.invEntryAt && NC.invEntryAt('m:' + id);
              if (!en || !Q || !Q.sellGoods || en.locked || (NC.invLocked && NC.invLocked(id))) return 'no';
              if (!(NC.Shop && NC.Shop.canTrade && NC.Shop.canTrade(NC.game))) return 'no';
              en.sell = {{want}}; Q.sellGoods([en]); return 'ok'; })()
            """, ct);
        if (r != "ok") return false;
        int now = bag;
        for (int i = 0; i < 10 && now >= bag; i++)
        {
            await Wait(120, ct);
            now = (int)(await EvalAsync<double?>(Bag, ct) ?? bag);
        }
        return now < bag;
    }

    /// <summary>
    /// ขึ้นวันใหม่แล้ว (soldToday == 0 และราคาเกม >= base): เบิกวัสดุจากคลังมาขายตามโควต้า % ของวันนั้นเป็นรอบตามน้ำหนักที่แบกไหว
    /// </summary>
    async Task<string?> SellStoredMaterialsByQuota(ShopPlan plan, CancellationToken ct)
    {
        if (!plan.SellMaterials || plan.MatQuotaMinPercent <= 0) return null;
        int dailyQuota = MatQuotaPlanner.DailyQuota(plan.MatQuotaMinPercent);
        var listJs = await EvalAsync<string>($$"""
            (() => { const N = window.NC, g = window.__nc && window.__nc.game, pl = g && g.player;
              if (!pl || !N || !N.MATERIALS || !N.MatStore || !N.Weight || !N.QUIBag) return '';
              const keep = new Set({{JsonSerializer.Serialize(plan.KeepMaterialIds)}});
              if ({{(plan.KeepCraftMats ? "true" : "false")}}) for (const id of {{CraftMatsJs}}) keep.add(id);
              const bossSp = new Set([...Object.keys(N.BOSSES || {}), ...Object.keys(N.DUNGEON_BOSSES || {}), ...Object.keys(N.STORY_BOSSES || {})]);
              const bossMat = new Set(), common = new Set();
              if ({{(plan.KeepBossItems ? "true" : "false")}}) {
                for (const sp in (N.MAT_DROPS || {})) for (const x of N.MAT_DROPS[sp] || []) (bossSp.has(sp) ? bossMat : common).add(x[0]);
                for (const m of common) bossMat.delete(m);
              }
              const sn = N.Online && N.Online.snap ? (typeof N.Online.snap === 'function' ? N.Online.snap() : N.Online.snap) : null;
              const self = sn && sn.self, est = N.Econ && N.Econ.state || {};
              const mkt = (self && self.market) || {}, eco = (self && self.econ) || est;
              const mDay = (mkt.day ?? est.day) | 0, eDay = (eco.day ?? est.day) | 0;
              const out = [];
              for (const [id, stored] of Object.entries(pl.matStore || {})) {
                if (!(stored > 0) || !id.startsWith('mat_') || /rune|card|box|chest/i.test(id)) continue;
                if (/^mat_(opt_stone|drill_stone|polish)(_|$)/.test(id) || bossMat.has(id) || keep.has(id)) continue;
                if (N.invLocked && N.invLocked(id)) continue;
                const M = N.MATERIALS[id] || {}, base = +(M.base || M.price || 0);
                if (!(base > 0) || M.noNpc || M.keep || M.handPrice > 0) continue;
                const sold = (eDay === mDay ? (eco.sold && eco.sold[id]) : 0) || 0;
                const mktPrice = (mkt.prices && mkt.prices[id] != null ? +mkt.prices[id] : (N.Econ && N.Econ.priceOf ? +N.Econ.priceOf(id, pl) : 0)) || 0;
                if (sold >= {{dailyQuota}}) continue;
                if (sold === 0 && eDay < mDay) { if (mktPrice < base) continue; }
                else if (mktPrice < Math.floor(base * {{plan.MatQuotaMinPercent}} / 100)) continue;
                const bag = (pl.mats && pl.mats[id]) || 0;
                const allow = Math.min(stored, Math.max(0, {{dailyQuota}} - sold - bag));
                if (allow <= 0) continue;
                const unit = Math.max(1, N.Weight.matUnit ? N.Weight.matUnit(id) : 1);
                out.push({ id, allow, unit, val: allow * mktPrice });
              }
              out.sort((a, b) => b.val - a.val);
              return JSON.stringify(out); })()
            """, ct);
        if (string.IsNullOrEmpty(listJs)) return null;
        using var doc = JsonDocument.Parse(listJs);
        var items = doc.RootElement.EnumerateArray().ToList();
        if (items.Count == 0) return null;
        var pending = items.Select(item => (
            Id: item.GetProperty("id").GetString()!,
            Remaining: item.GetProperty("allow").GetInt32(),
            Unit: item.GetProperty("unit").GetInt32())).ToList();
        var soldKinds = new HashSet<string>(StringComparer.Ordinal);
        int totalSold = 0;
        for (int pass = 0; pass < 3 && pending.Count > 0; pass++)
        {
            if (pass > 0) await Wait(350, ct);
            var nextPending = new List<(string Id, int Remaining, int Unit)>();
            foreach (var item in pending)
            {
                string id = item.Id;
                int remaining = item.Remaining;
                int unit = item.Unit;
                string key = JsonSerializer.Serialize(id);
                for (int round = 0; round < 12 && remaining > 0; round++)
                {
                    int freeWt = (int)(await EvalAsync<double?>("(() => { const p = window.__nc && window.__nc.game && window.__nc.game.player, w = p && window.NC && NC.Weight && NC.Weight.of ? NC.Weight.of(p) : null; return w ? Math.max(0, w.cap - w.w - 200) : 500; })()", ct) ?? 0);
                    int chunk = Math.Min(remaining, Math.Max(1, freeWt / Math.Max(1, unit)));
                    if (freeWt < unit) break;
                    int beforeBag = (int)(await EvalAsync<double?>($"(() => {{ const p = window.__nc?.game?.player; return (p?.mats?.[{key}]) || 0; }})()", ct) ?? 0);
                    if (!await EvalAsync<bool>($"!!(window.NC && NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('take', {key}, {chunk}))", ct))
                        break;
                    int nowBag = beforeBag;
                    for (int i = 0; i < 14 && nowBag <= beforeBag; i++)
                    {
                        await Wait(180, ct);
                        nowBag = (int)(await EvalAsync<double?>($"(() => {{ const p = window.__nc?.game?.player; return (p?.mats?.[{key}]) || 0; }})()", ct) ?? beforeBag);
                    }
                    int got = Math.Max(0, nowBag - beforeBag);
                    if (got <= 0) break;
                    if (await SellPartialMaterial(id, got, ct))
                    {
                        soldKinds.Add(id);
                        totalSold += got;
                        remaining -= got;
                        await Wait(150, ct);
                    }
                    else break;
                }
                if (remaining > 0) nextPending.Add((id, remaining, unit));
            }
            if (nextPending.Count == pending.Count && nextPending.Select(x => x.Remaining).SequenceEqual(pending.Select(x => x.Remaining)))
                break; // รอบนี้ไม่คืบหน้าเลย ไม่ต้องวนฟรี
            pending = nextPending;
        }
        return totalSold > 0 ? $"เบิกคลังขาย {soldKinds.Count} ชนิด {totalSold:N0} ชิ้น" : null;
    }

    /// <summary>เบิกอาวุธเหล่านี้จากคลังมาขายให้ลุงโกโก้ (ยืนข้างลุงอยู่แล้ว) · เบิกมาแล้วขายไม่ออก ฝากคืนคลัง · คืนจำนวนที่ขายได้</summary>
    async Task<int> SellFromStore(List<long> us, CancellationToken ct)
    {
        int sold = 0;
        var back = new List<long>();
        for (int round = 0; round < 20 && us.Count > 0; round++)
        {
            await CloseWindows(ct);
            var got = await Withdraw(us, ct);
            if (got.Count == 0) break; // กระเป๋าเต็ม หรือเบิกไม่ได้
            us.RemoveAll(got.Contains);
            await Wait(1500, ct);
            if (!await OpenSellTab(ct)) { back.AddRange(got); break; }
            foreach (var u in got)
            {
                var sel = $"#sq .win[data-sq=shop] [data-sellg=\"{u}\"]";
                if (!await ClickScroll(sel, ct)) { back.Add(u); continue; }
                await Wait(350, ct);
                if (!await EvalAsync<bool>($"!!document.querySelector({JsonSerializer.Serialize(sel)})", ct)) sold++;
                else back.Add(u);
            }
        }
        if (back.Count > 0) { await CloseWindows(ct); await Wait(1500, ct); await DepositGear(ct, back); }
        await OpenSellTab(ct); // ขั้นต่อไปของรอบร้าน (ขายใบชุบ ซื้อยา) ใช้หน้าต่างร้าน
        return sold;
    }

    async Task<int?> SellAllMaterialsIfSafe(List<string> wanted, CancellationToken ct)
    {
        // แถววัสดุที่ปุ่มขายทั้งหมดของเกมจะขาย: m: ที่ไม่ใช่ของขายมือเท่านั้น (หินออฟ/หินขัด/การ์ดวิชา) · ไม่นับแถวยา (p:) ปุ่มนี้ไม่ขายยา
        const string RowsJs = """
            [...document.querySelectorAll('#sq .win[data-sq=shop] [data-sellm]')].map(b => b.dataset.sellm)
              .filter(k => k.startsWith('m:') && !(window.NC && NC.SellHand && NC.SellHand.is(k.slice(2))))
            """;
        var js = $$"""
            (() => {
              const w = document.querySelector('#sq .win[data-sq=shop]'); if (!w) return null;
              const want = new Set({{JsonSerializer.Serialize(wanted)}});
              const all = {{RowsJs}};
              if (!all.length || all.some(k => !want.has(k))) return null;
              const btn = w.querySelector('[data-sellall]');
              return btn && !btn.disabled ? all.length : null;
            })()
            """;
        var n = await EvalAsync<int?>(js, ct);
        if (n is not > 0) return null;
        // ปุ่มของเกมกดสองครั้ง: ครั้งแรกขึ้น "กดอีกครั้ง" ครั้งที่สองขายจริง (ภายใน 3 วิ)
        if (!await ClickScroll("#sq .win[data-sq=shop] [data-sellall]", ct)) return null;
        await Wait(400, ct);
        if (!await ClickScroll("#sq .win[data-sq=shop] [data-sellall]", ct)) return null;
        await Wait(900, ct);
        int left = await EvalAsync<int>($"({RowsJs}).length", ct);
        // ขายไม่ออกสักชนิด = ให้ขายทีละชนิดต่อ (เดิมนับว่าขายแล้วและข้ามไป)
        return n.Value - left > 0 ? n.Value - left : null;
    }

    static readonly Dictionary<string, (string key, int price)> PotionKeys = new()
    {
        ["red"] = ("potions", 5), ["red_m"] = ("potionsM", 16), ["red_l"] = ("potionsL", 38),
        ["blue"] = ("spPotions", 3), ["blue_m"] = ("spPotionsM", 9), ["blue_l"] = ("spPotionsL", 22),
    };

    async Task<int> PotionCount(string id, CancellationToken ct) =>
        (int)(await EvalAsync<double?>($"window.__nc?.game?.player?.{(id == Swift ? "mats?." + Swift : PotionKeys[id].key)} ?? null", ct) ?? 0);

    /// <summary>ยาว่องไว: ต้มหม้อเดียวกับยาแดงยาฟ้า แต่เก็บในช่องวัสดุ ร้านไม่ขายและไม่รับซื้อ</summary>
    const string Swift = "ap_swift", SwiftName = "ยาว่องไว";

    /// <summary>ลำดับที่ต้ม/ซื้อ: ยาสำรอง (นับเฉพาะขนาดนั้น) ก่อน แล้วค่อยยาหลัก (นับทุกขนาดรวม)</summary>
    static IEnumerable<(string id, int count, bool sizeOnly)> PotionJobs(ShopPlan plan) =>
        plan.Reserve.Select(kv => (kv.Key, kv.Value, true)).Concat(plan.Buy.Select(kv => (kv.Key, kv.Value, false)));

    /// <summary>ยาสีเดียวกันทุกขนาดรวมกัน (ยาแดงเล็ก+กลาง+ใหญ่) · ใช้เทียบกับ "ให้ครบ" ที่ตั้งไว้</summary>
    async Task<int> ColorTotal(string id, CancellationToken ct)
    {
        int sum = 0;
        foreach (var k in PotionKeys.Keys.Where(k => k.StartsWith(id.StartsWith("blue") ? "blue" : "red")))
            sum += await PotionCount(k, ct);
        return sum;
    }

    /// <summary>
    /// ต้มยาที่ป้าหมีหม้อดำ (แม่ครัว · ทำอาหาร ต้มยา ตามบทบาท NPC ของเกม · หน้าต่างป๋าหมูหริ่งไม่มีหน้าต้มยา)
    /// เหมือนผู้เล่นกดเอง: เดินไปหา กด T คุย กด "เปิดหน้าทำอาหาร" หน้า "ต้มยา" แล้วกดปุ่มต้ม 100/50/10 ของเกม
    /// ต้มรอบละไม่เกิน 10 หม้อ (100 ขวด เท่าปุ่มในเกม) จนครบจำนวนที่ตั้ง · ต้มเท่าที่วัสดุและเงินพอ
    /// ยาว่องไว (ถ้าเปิดไว้) ต้มต่อท้ายที่หน้าเดียวกัน หม้อละ 5 ขวด
    /// ข้ามถ้าเกมบอกว่าขายวัสดุแล้วซื้อคุ้มกว่า (วัสดุเลเวลสูงราคาดี) · ที่ยังขาดไปซื้อต่อใน BuyPotions
    /// </summary>
    async Task<string?> BrewPotions(ShopPlan plan, CancellationToken ct)
    {
        var parts = new List<string>();
        bool atForge = false;
        // ยาแดงยาฟ้าก่อน (ขาดแล้วฟาร์มต่อไม่ได้) วัสดุที่เหลือค่อยต้มยาว่องไว
        var jobs = (plan.BrewFirst ? PotionJobs(plan) : []).Concat(plan.BrewSwiftTo > 0 ? [(Swift, plan.BrewSwiftTo, true)] : []);
        foreach (var (id, count, sizeOnly) in jobs)
        {
            if (id != Swift && !PotionKeys.ContainsKey(id) || count <= 0) continue;
            int perPot = id == Swift ? 5 : 10;
            string name = id == Swift ? SwiftName : id;
            // นับยาสีนี้ทุกขนาดรวมกัน: มีครบแล้วไม่ต้ม · ขาดเท่าไหร่ต้มขนาดที่เลือกเท่านั้น (ยาสำรอง: นับเฉพาะขนาดนั้น)
            int have = await PotionCount(id, ct), start = have, total = sizeOnly ? have : await ColorTotal(id, ct);
            if (total >= count) continue;
            if (!atForge)
            {
                if (!await WalkTo("cook", 110, ct)) return $"ไม่ได้ต้มยา (เดินไปหาป้าหมีหม้อดำไม่ถึง)";
                // เพิ่งวาร์ปลงจากแมปมอน: เกมให้ทำงานฝีมือหลังพ้นการต่อสู้
                for (int i = 0; i < 15 && !await EvalAsync<bool>("!!(NC.CraftGo && NC.CraftGo.state && NC.CraftGo.state(window.__nc.game).ok)", ct); i++)
                    await Wait(1000, ct);
                await CloseWindows(ct);
                await Key("t", ct); // คุยกับป้าหมีหม้อดำ แล้วกด "เปิดหน้าทำอาหาร" = งานฝีมือของป้า (ทำอาหาร/ต้มยา)
                await Pause(ct);
                if (await ClickSelector("#sq .win[data-sq=talk] [data-qd=open]", ct)) await Pause(ct);
                if (!await ClickSelector("#sq .win[data-sq=craft] [data-cgo=brew]", ct)) { await CloseWindows(ct); return "ไม่ได้ต้มยา (เปิดหน้าต้มยาไม่ได้)"; }
                await Pause(ct);
                atForge = true;
            }
            long gold0 = await Gold(ct), reserve = ShopBudget.KeepForPotions(gold0, plan.GoldReserve);
            string? why = null;
            for (int round = 0; round < 10 && total < count; round++)
            {
                int batches = Math.Min(10, (count - total + perPot - 1) / perPot);
                var js = $$"""
                    ((id, want, reserve) => {
                      const g = window.__nc && window.__nc.game, B = NC.Brew, p = g && g.player;
                      if (!g || !B || !B.plan || !B.brew) return '!เกมไม่มีระบบต้มยา';
                      const st = NC.CraftGo && NC.CraftGo.state ? NC.CraftGo.state(g) : { ok: true };
                      if (!st.ok) return '!' + (st.why || 'ต้มยาตอนนี้ไม่ได้');
                      let last = null, craftOnly = false;
                      const craft = new Set({{(plan.KeepCraftMats ? CraftMatsJs : "[]")}});
                      // ปุ่มในเกมมี 3 ขนาด (10/50/100 ขวด = 1/5/10 หม้อ): เลือกปุ่มใหญ่สุดที่ไม่เกินที่ขาดและวัสดุ/เงินพอ
                      for (const n of [10, 5, 1].filter(n => n <= Math.max(1, want))) {
                        const P = B.plan(p, id, n); last = P;
                        if (!P) return '!ไม่รู้จักยา ' + id;
                        if (P.save < 0 && !P.R.tonic) return '!ขายวัสดุแล้วซื้อคุ้มกว่า'; // (ยาว่องไวไม่มีขาย เทียบราคาซื้อไม่ได้)
                        // วัสดุถูกหมดแล้ว เกมจะหยิบวัสดุคราฟผ้าคลุมไปต้ม = ไม่ต้มหม้อขนาดนี้
                        if (P.ok && (P.take || []).some(t => craft.has(t[0]))) { craftOnly = true; continue; }
                        if (P.ok && (p.coins ?? p.gold ?? 0) - P.coins >= reserve) return String(n);
                      }
                      return '!' + (craftOnly ? 'เก็บวัสดุคราฟผ้าคลุมไว้' : last && last.short > 0 ? 'วัสดุมอนไม่พอ' : 'เงินไม่พอ');
                    })({{JsonSerializer.Serialize(id)}}, {{batches}}, {{reserve}})
                    """;
                var r = await EvalAsync<string>(js, ct) ?? "!";
                if (r.StartsWith('!')) { why = r[1..]; break; }
                if (!await ClickBrewButton(id, int.Parse(r, CultureInfo.InvariantCulture), ct)) { why = "ไม่เห็นปุ่มต้ม"; break; }
                // ออนไลน์เซิร์ฟเวอร์เป็นคนต้ม: รอจนจำนวนยาเพิ่ม
                int now = have;
                for (int i = 0; i < 16 && now <= have; i++) { await Wait(500, ct); now = await PotionCount(id, ct); }
                if (now <= have) { why = "เกมไม่ตอบรับการต้ม"; break; }
                total += now - have;
                have = now;
            }
            if (have > start) parts.Add($"ต้ม {name} +{have - start} จ่าย {gold0 - await Gold(ct):N0}");
            else if (why != null && total < count) parts.Add($"ไม่ได้ต้ม {name} ({why})");
        }
        if (atForge) await CloseWindows(ct);
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>กดปุ่ม "ต้ม 10/50/100" ของยาชนิดนี้ในหน้าต้มยา (แถวที่ชื่อยาตรงกัน) ด้วยเมาส์เหมือนผู้เล่น</summary>
    async Task<bool> ClickBrewButton(string id, int pots, CancellationToken ct)
    {
        var js = $$"""
            ((id, n) => { const B = NC.Brew, R = B && B.RECIPES && B.RECIPES.find(r => r.id === id); if (!R) return '';
              const w = document.querySelector('#sq .win[data-sq=craft]'); if (!w) return '';
              const row = [...w.querySelectorAll('.it')].find(it => ((it.querySelector('.n') || {}).textContent || '').trim().startsWith(R.q.name + ' ×'));
              if (!row) return '';
              const label = 'ต้ม ' + n * (B.batchOf ? B.batchOf(R) : 10);
              const el = [...row.querySelectorAll('*')].find(e => e.children.length === 0 && e.textContent.trim() === label); if (!el) return '';
              const t = el.closest('button,[data-brew],[data-brewn],[role=button]') || el; if (t.disabled || t.getAttribute('aria-disabled') === 'true') return '';
              const r = t.getBoundingClientRect(); if (r.width < 1 || r.height < 1) return '';
              return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2 }); })({{JsonSerializer.Serialize(id)}}, {{pots}})
            """;
        return await ClickAt(await EvalAsync<string>(js, ct), ct);
    }

    async Task<string> BuyPotions(ShopPlan plan, CancellationToken ct)
    {
        await ClickSelector("#sq .win[data-sq=shop] [data-tab=buy]", ct);
        await Wait(600, ct);
        var parts = new List<string>();
        long reserve = ShopBudget.KeepForPotions(await Gold(ct), plan.GoldReserve);
        foreach (var (id, count, sizeOnly) in PotionJobs(plan))
        {
            if (!PotionKeys.TryGetValue(id, out var info) || count <= 0) continue;
            // ให้ครบ: นับยาสีนี้ทุกขนาดรวมกัน แล้วซื้อขนาดที่เลือกเฉพาะส่วนที่ขาด (ยาสำรอง: นับเฉพาะขนาดนั้น)
            int have = await PotionCount(id, ct), start = have, target = count, total = sizeOnly ? have : await ColorTotal(id, ct);
            // มีในคลังก่อน: เบิกมาใช้ ไม่ซื้อใหม่
            int taken = total < target ? await TakeStoredPotions(id, target - total, ct) : 0;
            if (taken > 0) { parts.Add($"{id} เบิกจากคลัง {taken}"); total += taken; have += taken; start = have; }
            for (int round = 0; round < 12 && total < target; round++)
            {
                int n = ShopBudget.Affordable(await Gold(ct), reserve, info.price, Math.Min(100, target - total));
                if (n <= 0) break;
                if (!await CartBuy(id, n, ct)) break;
                int now = await PotionCount(id, ct);
                if (now <= have) break; // purchase did not go through
                total += now - have;
                have = now;
            }
            if (have > start) parts.Add($"{id} +{have - start}");
        }
        return parts.Count == 0 ? "ไม่ได้ซื้อ" : string.Join(", ", parts);
    }

    /// <summary>ใส่ของร้านลุงโกโก้ลงตะกร้า n ชิ้นแล้วกดซื้อ (แท็บ "ซื้อของ" ต้องเปิดอยู่) · false = กดไม่ได้</summary>
    async Task<bool> CartBuy(string id, int n, CancellationToken ct)
    {
        if (!await ClickScroll($"#sq [data-cart=\"{id}\"]", ct)) return false;
        await Wait(400, ct);
        if (!await ClickScroll($"#sq [data-inp=\"cart:{id}\"]", ct)) return false;
        await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = "rawKeyDown", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2 }, ct);
        await _cdp.SendAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2 }, ct);
        await _cdp.SendAsync("Input.insertText", new { text = n.ToString(CultureInfo.InvariantCulture) }, ct);
        await Wait(300, ct);
        if (!await ClickScroll("#sq [data-cgo=\"1\"]", ct)) return false;
        await Wait(800, ct);
        return true;
    }

    async Task<int> FeatherCount(CancellationToken ct) =>
        (int)(await EvalAsync<double?>("window.__nc?.game?.player?.feathers ?? null", ct) ?? 0);

    /// <summary>
    /// ขนนกไออุ่น (ร้านลุงโกโก้ 800 coins): หมดแรงตั้งแต่ Lv 20 เสีย EXP 1% ของหลอด · มีขนนก เกมใช้แทนอัตโนมัติ ไม่เสีย EXP
    /// ซื้อให้มีในตัวครบ keep อัน · เหลือเงินสำรองเต็มจำนวน (ยาและค่าวาร์ปสำคัญกว่า) · null = มีครบแล้ว
    /// </summary>
    async Task<string?> BuyFeathers(ShopPlan plan, CancellationToken ct)
    {
        int have = await FeatherCount(ct), start = have;
        if (have >= plan.KeepFeathers) return null;
        int price = (int)(await EvalAsync<double?>("(window.NC?.Shop?.POTIONS || []).find(q => q.id === 'feather')?.price ?? null", ct) ?? 0);
        if (price <= 0) return "ไม่ได้ซื้อขนนก (ร้านไม่มีขาย)";
        long reserve = ShopBudget.KeepForExtras(plan.GoldReserve);
        if (ShopBudget.Affordable(await Gold(ct), reserve, price, 1) == 0) return $"ไม่ได้ซื้อขนนก (กันเงินไว้ {reserve:N0} สำหรับยาและค่าวาร์ป)";
        await ClickSelector("#sq .win[data-sq=shop] [data-tab=buy]", ct);
        await Wait(600, ct);
        for (int round = 0; round < 3 && have < plan.KeepFeathers; round++)
        {
            int n = ShopBudget.Affordable(await Gold(ct), reserve, price, plan.KeepFeathers - have);
            if (n <= 0) break;
            if (!await CartBuy("feather", n, ct)) break;
            int now = have;
            // ออนไลน์เซิร์ฟเวอร์ตอบช้ากว่าการกด: รอจำนวนเพิ่ม
            for (int i = 0; i < 6 && now <= have; i++) { now = await FeatherCount(ct); if (now <= have) await Wait(500, ct); }
            if (now <= have) break; // purchase did not go through
            have = now;
        }
        return have > start ? $"ขนนก +{have - start} (มี {have})" : "ไม่ได้ซื้อขนนก";
    }

    /// <summary>
    /// ฝากอุปกรณ์ทุกชิ้นที่เหลือในกระเป๋าหลังขาย (= ของที่ตัวกรองให้เก็บ เช่นของ Lv 99 ที่ยังใส่ไม่ได้) เข้าคลังลุงโกโก้
    /// ด้วยคำสั่งเดียวกับปุ่ม "ฝากคลัง" บนการ์ดของ (gb:put ของเกม → เซิร์ฟเวอร์) ทีละชิ้น
    /// ไม่ฝากของที่ใส่อยู่และของในชุดสลับอาวุธ · ชิ้นที่ยังไม่ออกจากกระเป๋าส่งซ้ำอีกรอบ (เกมกันส่งซ้ำ 5 วิ)
    /// คืนจำนวนชิ้นที่ออกจากกระเป๋า + เหตุผลจากเกมถ้าฝากไม่ครบ
    /// (เดิมฝากผ่าน NC.QUIBag.deposit ทันทีหลังซื้อยา แล้วรอแค่ 5 วิ = ไม่เคยเข้าคลังสักชิ้น)
    /// </summary>
    async Task<(int n, string? note)> DepositGear(CancellationToken ct, List<long>? these = null)
    {
        // ข้อความที่เกมแจ้ง (toast) ระหว่างฝาก รวมคำปฏิเสธของเซิร์ฟเวอร์ที่ตอบกลับทีหลัง
        const string Listen = """
            (() => { const g = window.__nc && window.__nc.game; if (!g || g.__ncDep) return; const own = Object.prototype.hasOwnProperty.call(g, 'toast'), ot = g.toast;
              window.__ncDepSaid = []; g.__ncDep = { own, ot };
              g.toast = function (t) { try { window.__ncDepSaid.push(String(t)); } catch (e) {} return ot && ot.apply(this, arguments); }; })()
            """;
        const string Unlisten = """
            (() => { const g = window.__nc && window.__nc.game, d = g && g.__ncDep; if (d) { if (d.own) g.toast = d.ot; else delete g.toast; delete g.__ncDep; }
              const s = [...new Set(window.__ncDepSaid || [])]; window.__ncDepSaid = null; return s.slice(0, 3).join(' / '); })()
            """;
        const string Put = """
            ((only, picked) => { const g = window.__nc && window.__nc.game, p = g && g.player, W = NC.GEAR, S = NC.Shop;
              if (!p || !W || !NC.invAct || !S) return JSON.stringify({ err: 'ไม่เจอระบบคลังของเกม' });
              if (!(S.canStock || S.canTrade)(g)) return JSON.stringify({ err: 'ไม่ได้ยืนใกล้ลุงโกโก้' });
              const sets = new Set([].concat(...(Array.isArray(p.wsets) ? p.wsets : []).map(x => x ? [x.weapon, x.shield] : [])).filter(Boolean));
              const worn = W.wornUids ? W.wornUids(p) : new Set();
              const room = W.storeCap(p) - W.store(p).length;
              const guard = picked ? __GUARD__ : null;
              let us = W.bag(p).filter(c => guard ? !/^(worn|set)$/.test(guard(c)) : !sets.has(c.id) && !sets.has(c.u) && !worn.has(c.u)).map(c => c.u);
              if (only) us = us.filter(u => only.includes(u));
              us = us.slice(0, Math.max(0, room));
              for (const u of us) { try { NC.invAct(g, 'gb:put:' + u); } catch (e) { (window.__ncDepSaid || []).push(String(e && e.message || e)); } }
              return JSON.stringify({ us, full: room <= 0 });
            })
            """;
        const string Left = "((us) => { const p = window.__nc && window.__nc.game && window.__nc.game.player; return p && p.bag ? p.bag.filter(c => us.includes(c.u)).map(c => c.u) : us; })";

        await EvalAsync<object>(Listen, ct);
        string? note = null;
        int moved = 0;
        try
        {
            List<long>? only = these;
            for (int round = 0; round < 2; round++)
            {
                var js = await EvalAsync<string>($"{Put.Replace("__GUARD__", GuardFnJs)}({(only == null ? "null" : JsonSerializer.Serialize(only))}, {(these != null ? "true" : "false")})", ct);
                if (string.IsNullOrEmpty(js)) { note = "อ่านกระเป๋าไม่ได้"; break; }
                var r = JsonDocument.Parse(js).RootElement;
                if (r.TryGetProperty("err", out var err)) { note = err.GetString(); break; }
                if (r.GetProperty("full").GetBoolean()) { note = "คลังเต็ม"; break; }
                var sent = r.GetProperty("us").EnumerateArray().Select(e => e.GetInt64()).ToList();
                if (sent.Count == 0) break;
                // เซิร์ฟเวอร์ย้ายของให้ตอนส่งกระเป๋า/คลังรอบถัดไป: รอจนออกครบ (สูงสุด ~4 วิ)
                var left = sent;
                for (int i = 0; i < 16 && left.Count > 0; i++)
                {
                    await Wait(250, ct);
                    left = await EvalAsync<List<long>>($"{Left}({JsonSerializer.Serialize(sent)})", ct) ?? left;
                }
                moved += sent.Count - left.Count;
                if (left.Count == 0) break;
                only = left;
                if (round == 0) await Wait(1000, ct); // ให้พ้นช่วงกันส่งซ้ำ 5 วิของเกมก่อนส่งรอบสอง
                else note = $"ค้าง {left.Count} ชิ้น";
            }
        }
        finally
        {
            var said = await EvalAsync<string>(Unlisten, CancellationToken.None);
            if (!string.IsNullOrEmpty(said) && (note != null || moved == 0)) note = note != null ? $"{note} · เกม: {said}" : "เกม: " + said;
        }
        return (moved, note);
    }

    /// <summary>
    /// ฝากของที่ผู้ใช้เลือกไว้ (ยืนอยู่ที่ร้านแล้ว) รวมชิ้นที่ล็อกในเกม: ปุ่มฝากทั้งหมดของเกมข้ามของล็อก แต่ฝากทีละชิ้นได้
    /// ส่งอุปกรณ์รอบละ 10 ชิ้น รอให้เข้าคลังก่อนส่งรอบถัดไป · คืนเหตุผลถ้ามีที่ไม่เข้า (จะเข้าครบไหมดูจากกระเป๋าที่อ่านใหม่)
    /// </summary>
    async Task<string?> DepositPicks(IReadOnlyList<DepositPick> picks, CancellationToken ct)
    {
        string? note = null;
        foreach (var part in picks.Where(p => !p.Material).Select(p => p.U).Chunk(10))
        {
            var (n, why) = await DepositGear(ct, [.. part]);
            note = why ?? note;
            if (n == 0 && why != null) break; // คลังเต็ม หรือเกมไม่รับ: รอบต่อไปก็ไม่เข้าเหมือนกัน
        }
        var mats = picks.Where(p => p.Material).Select(p => p.Id).Distinct().ToList();
        foreach (var id in mats)
        {
            var key = JsonSerializer.Serialize(id);
            await EvalAsync<bool>($$"""
                (() => { const p = window.__nc && window.__nc.game && window.__nc.game.player, n = (p && p.mats && p.mats[{{key}}]) || 0;
                  return n > 0 && !!(window.NC && NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('put', {{key}}, n)); })()
                """, ct);
            await Wait(400, ct); // เซิร์ฟเวอร์รับได้ไม่กี่คำสั่งต่อวินาที
        }
        string Left = $"(() => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return p && p.mats ? {JsonSerializer.Serialize(mats)}.filter(id => p.mats[id] > 0).length : 0; }})()";
        for (int i = 0; mats.Count > 0 && i < 16 && await EvalAsync<double?>(Left, ct) is > 0; i++) await Wait(500, ct);
        return note;
    }

    /// <summary>ฝากวัสดุเข้าคลังลุงโกโก้ · คืนจำนวนชนิดที่ออกจากกระเป๋า + ชื่อที่ฝากไม่เข้า
    /// 1) ปุ่ม "ฝากวัสดุทั้งหมด" ของเกม: เซิร์ฟเวอร์ย้ายเฉพาะ mat_/lf_/fs_/lc_ ที่ไม่ใช่ของ "เก็บไว้" (keep: ชิ้นส่วนบอส เกล็ดมังกร
    ///    หินขัดเงา · ในกระเป๋ามีรูปกุญแจ) กับเมล็ดที่ไม่ได้ล็อก (mat_store.go putAllMats)
    /// 2) ที่ปุ่มนั้นไม่ย้าย ฝากทีละชนิดด้วยคำสั่งเดียวกับลากของเข้าคลัง: ของ keep/ของบอส การ์ดวิชา (bl_) แก่นปรับของ (fl_)
    ///    ไม่ฝาก: ยา ยาบัฟ (bp_) อาหาร ไอเทมร้านเพชร (gx_ เช่นใบคูณ) ใบชุบ (ให้มีในตัวตามที่ตั้ง)
    /// mats = ฝากวัสดุ (ข้อ 1 และของอื่นในข้อ 2) · cards = ฝากการ์ด (bl_card_) · ปุ่มของเกมไม่ย้ายการ์ด จึงแยกกันได้</summary>
    async Task<(int n, string? note)> DepositMaterials(CancellationToken ct, bool mats = true, bool cards = true)
    {
        const string Kinds = "(() => { const p = window.__nc && window.__nc.game && window.__nc.game.player; return p && p.mats ? Object.keys(p.mats).filter(k => p.mats[k] > 0).length : -1; })()";
        const string Can = "!!(window.NC && NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game))";
        string Left = $$"""
            (() => { const p = window.__nc && window.__nc.game && window.__nc.game.player, M = NC.MATERIALS || {}; if (!p || !p.mats) return '';
              const mats = {{(mats ? "true" : "false")}}, cards = {{(cards ? "true" : "false")}};
              return Object.keys(p.mats).filter(id => p.mats[id] > 0 && !(M[id] || {}).food
                  && (/^bl_card_/.test(id) ? cards : mats && /^(mat_|lf_|fs_|lc_|bl_|fl_)/.test(id)))
                .map(id => id + '|' + p.mats[id] + '|' + String((M[id] || {}).name || id).replace(/[|,]/g, ' ')).join(','); })()
            """;
        async Task<int> Settle(int from)
        {
            // เซิร์ฟเวอร์ย้ายของตามรอบส่งข้อมูลถัดไป: รอจนจำนวนชนิดในกระเป๋าเปลี่ยนแล้วนิ่ง
            int now = from;
            for (int i = 0; i < 10 && now >= from; i++) { await Wait(250, ct); now = (int)(await EvalAsync<double?>(Kinds, ct) ?? from); }
            for (int i = 0; i < 2; i++) { await Wait(250, ct); int again = (int)(await EvalAsync<double?>(Kinds, ct) ?? now); if (again == now) break; now = again; }
            return now;
        }
        int before = (int)(await EvalAsync<double?>(Kinds, ct) ?? -1);
        if (before <= 0 || !await EvalAsync<bool>(Can, ct)) return (0, null);
        int after = mats && await EvalAsync<bool>("!!NC.MatStore.send('putall')", ct) ? await Settle(before) : before;
        var left = (await EvalAsync<string>(Left, ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('|')).Where(a => a.Length == 3 && int.TryParse(a[1], out var c) && c > 0).ToList();
        if (left.Count == 0) return (Math.Max(0, before - after), null);
        foreach (var a in left)
        {
            // (เซิร์ฟเวอร์รับได้ไม่กี่คำสั่งต่อวินาที: ปุ่มของเกมเองให้ลากได้ครั้งละ 6 ชนิด)
            await EvalAsync<bool>($"!!NC.MatStore.send('put', {JsonSerializer.Serialize(a[0])}, {a[1]})", ct);
            await Wait(200, ct);
        }
        int end = await Settle(after);
        var still = (await EvalAsync<string>(Left, ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('|'))
            .Where(b => b.Length == 3 && left.Any(a => a[0] == b[0])).Select(b => b[2]).ToList();
        return (Math.Max(0, before - end), still.Count > 0 ? "ฝากไม่เข้า: " + string.Join(", ", still.Take(3)) + (still.Count > 3 ? $" และอีก {still.Count - 3} ชนิด" : "") : null);
    }

    /// <summary>ขายของชิ้นนี้ที่ร้านลุงโกโก้ให้เหลือในตัว keep ชิ้น (คำสั่งเดียวกับปุ่มขายของเกม) · null = ไม่เกิน/ล็อกไว้/ขายไม่ได้</summary>
    async Task<string?> SellDownTo(string id, string name, int keep, CancellationToken ct)
    {
        string key = JsonSerializer.Serialize(id);
        string Bag = $"(() => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return (p && p.mats && p.mats[{key}]) || 0; }})()";
        int bag = (int)(await EvalAsync<double?>(Bag, ct) ?? 0), n = bag - keep;
        if (n <= 0) return null;
        var r = await EvalAsync<string>($$"""
            (() => { const id = {{key}}, en = NC.invEntryAt && NC.invEntryAt('m:' + id), Q = NC.QUIBag;
              if (!en || !Q || !Q.sellGoods || en.locked || (NC.invLocked && NC.invLocked(id))) return 'no';
              if (!(NC.Shop && NC.Shop.canTrade && NC.Shop.canTrade(NC.game))) return 'no';
              en.sell = {{n}}; Q.sellGoods([en]); return 'ok'; })()
            """, ct);
        if (r != "ok") return null;
        int now = bag;
        for (int i = 0; i < 10 && now >= bag; i++)
        {
            await Wait(500, ct);
            now = (int)(await EvalAsync<double?>(Bag, ct) ?? bag);
        }
        return now < bag ? $"{name} {bag - now} ใบ (เหลือในตัว {now})" : null;
    }

    /// <summary>ของชิ้นนี้ให้มีในกระเป๋าพอดี keep: เกินฝากคลังลุงโกโก้ ขาดเบิกจากคลังมาเติม · null = พอดีอยู่แล้ว/ทำไม่ได้</summary>
    async Task<string?> KeepInBag(string id, string name, int keep, CancellationToken ct, bool putExtra = true)
    {
        string key = JsonSerializer.Serialize(id);
        string Count = $"(() => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return p ? [(p.mats && p.mats[{key}]) || 0, (p.matStore && p.matStore[{key}]) || 0] : null; }})()";
        if (await EvalAsync<int[]>(Count, ct) is not [var bag, var stored]) return null;
        int n = bag > keep ? (putExtra ? bag - keep : 0) : Math.Min(stored, keep - bag);
        if (n <= 0) return null;
        string kind = bag > keep ? "put" : "take";
        if (!await EvalAsync<bool>($"!!(window.NC && NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('{kind}', {key}, {n}))", ct))
            return $"{name}: ยืนไม่ถึงคลังลุงโกโก้";
        int now = bag;
        for (int i = 0; i < 10 && now == bag; i++)
        {
            await Wait(500, ct);
            now = (await EvalAsync<int[]>(Count, ct) is [var b, _]) ? b : bag;
        }
        return now == bag ? $"{name}: คลังไม่ตอบ"
            : kind == "put" ? $"{name} ฝากคลัง {bag - now} (เหลือในตัว {now})" : $"{name} เบิกจากคลัง {now - bag} (ในตัว {now})";
    }

    /// <summary>ฝากยาสีนี้ทุกขนาดในตัวเข้าคลังลุงโกโก้ (คำสั่งเดียวกับปุ่มฝากคลังของเกม) · null = ไม่มีในตัว</summary>
    async Task<string?> StoreAllPotions(string color, string name, CancellationToken ct)
    {
        int stored = 0;
        bool noReply = false;
        foreach (var id in PotionKeys.Keys.Where(k => k.StartsWith(color)))
        {
            int have = await PotionCount(id, ct);
            if (have <= 0) continue;
            string key = JsonSerializer.Serialize(id);
            if (!await EvalAsync<bool>($"!!(window.NC && NC.MatStore && NC.MatStore.send && NC.Shop && (NC.Shop.canStock || NC.Shop.canTrade)(NC.game) && NC.MatStore.send('put', {key}, {have}))", ct))
                return $"{name}: ยืนไม่ถึงคลังลุงโกโก้";
            int now = have;
            for (int i = 0; i < 10 && now == have; i++) { await Wait(500, ct); now = await PotionCount(id, ct); }
            if (now == have) noReply = true;
            stored += have - now;
        }
        return stored > 0 ? $"{name} ฝากคลัง {stored} ขวด" : noReply ? $"{name}: คลังไม่ตอบ" : null;
    }

    /// <summary>ยาที่ฝากไว้ในคลังลุงโกโก้: เบิกมาใช้ก่อนซื้อใหม่ (คืนจำนวนที่เบิกได้)</summary>
    async Task<int> TakeStoredPotions(string id, int want, CancellationToken ct)
    {
        string key = JsonSerializer.Serialize(id);
        int stored = (int)(await EvalAsync<double?>($"(() => {{ const p = window.__nc && window.__nc.game && window.__nc.game.player; return (p && p.potStore && p.potStore[{key}]) || 0; }})()", ct) ?? 0);
        int n = Math.Min(stored, want);
        if (n <= 0) return 0;
        int have = await PotionCount(id, ct);
        if (!await EvalAsync<bool>($"!!(window.NC && NC.MatStore && NC.MatStore.send && NC.MatStore.send('take', {key}, {n}))", ct)) return 0;
        int now = have;
        for (int i = 0; i < 10 && now <= have; i++) { await Wait(500, ct); now = await PotionCount(id, ct); }
        return Math.Max(0, now - have);
    }

    // ---------- repair at ป๋าหมูหริ่ง ----------

    async Task<int?> MinDurability(CancellationToken ct) =>
        (int?)await EvalAsync<double?>("""
            (() => { try { const d = JSON.parse(NC.DurUI.sig().split('|')[0]); const v = Object.values(d); return v.length ? Math.min(...v) : null; } catch (e) { return null; } })()
            """, ct);

    async Task<(string? text, long cost)> RepairIfWorn(int belowPercent, CancellationToken ct)
    {
        if (await MinDurability(ct) is not { } min || min >= belowPercent) return (null, 0);
        // ทางเดียวกับปุ่ม "ไปซ่อม" ของเกม: เดินไปหาป๋าหมูหริ่งแล้วเปิดหน้าซ่อมของเอง (กด T/Y เองเปิดหน้าต่างของ NPC ที่คุยล่าสุดแทน
        // เช่นป้าหมีหม้อดำหลังต้มยา = ไม่มีหน้าซ่อม)
        await CloseWindows(ct);
        if (!await EvalAsync<bool>("!!(window.NC && NC.CraftGo && NC.CraftGo.walkForge && (NC.CraftGo.walkForge('repair'), true))", ct))
            return ($"ความทน {min}% แต่เปิดทางไปซ่อมของเกมไม่ได้", 0);
        bool ready = false;
        for (int i = 0; i < 60 && !ready; i++)
        {
            await Wait(1000, ct);
            ready = await EvalAsync<bool>("!!document.querySelector('#sq .win[data-sq=craft] [data-durfix]')", ct);
        }
        if (!ready) { await CloseWindows(ct); return ($"ความทน {min}% แต่เดินไปหาป๋าหมูหริ่ง/เปิดหน้าซ่อมไม่ได้", 0); }
        await Pause(ct);
        long g0 = await SettledGold(ct);
        bool clicked = await ClickSelector("#sq .win[data-sq=craft] [data-durfix]", ct);
        await Wait(1500, ct);
        var after = await MinDurability(ct);
        long cost = clicked && after > min ? Math.Max(0, g0 - await SettledGold(ct)) : 0;
        await CloseWindows(ct);
        return clicked && after > min
            ? ($"ซ่อมของ {min}% → {after}%" + (cost > 0 ? $" จ่าย {cost:N0}" : ""), cost)
            : ($"ซ่อมของไม่สำเร็จ (ความทน {min}%)", 0);
    }

    // ---------- map advice ----------

    static readonly Regex ExpHere = new(@"EXP\s*ที่นี่\s*(\d+)\s*%");
    static readonly Regex BestLv = new(@"Lv\s*(\d+)\s*[–-]\s*(\d+)");

    public async Task<MapAdvice?> ReadMapAdviceAsync(MapRef target, CancellationToken ct)
    {
        try
        {
            await CloseWindows(ct);
            await Key("m", ct);
            await MapPause(ct);
            int? targetExp = null;
            if (await ClickRegex("^" + Regex.Escape(target.Region) + "$", ct, "#sq .tabs .tab"))
            {
                await MapPause(ct);
                var d = await SelectPinDetail(target.Name, ct);
                var m = d != null ? ExpHere.Match(d) : Match.Empty;
                if (m.Success) targetExp = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            if (!await ClickSelector("#sq .win[data-sq=map] [data-go=best]", ct)) { await CloseWindows(ct); return null; }
            await Pause(ct);
            var rows = await EvalAsync<string>("""
                JSON.stringify([...document.querySelectorAll('#sq [data-best]')].map(e => e.innerText.split('\n').map(s => s.trim()).filter(Boolean)))
                """, ct) ?? "[]";
            var raw = new List<(string name, int? lo, int? hi, int exp)>();
            foreach (var r in JsonDocument.Parse(rows).RootElement.EnumerateArray())
            {
                var lines = r.EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                if (lines.Count < 2) continue;
                var all = string.Join(" ", lines);
                var lv = BestLv.Match(all);
                var ex = Regex.Match(all, @"EXP\s*(\d+)\s*%");
                if (!ex.Success) continue;
                raw.Add((lines[0], lv.Success ? int.Parse(lv.Groups[1].Value) : null, lv.Success ? int.Parse(lv.Groups[2].Value) : null,
                    int.Parse(ex.Groups[1].Value)));
            }
            // The list has no region: find each name among the region maps' pins (dungeon floors have no pin).
            var tabs = await EvalAsync<string>("""
                JSON.stringify([...new Set([...document.querySelectorAll('#sq .win[data-sq=map] [data-r]')].map(e => e.textContent.trim()).filter(t => t && !t.startsWith('ไป')))])
                """, ct) ?? "[]";
            var pinRegion = new Dictionary<string, (string region, bool dungeon)>();
            var catalog = new List<MapInfo>();
            foreach (var region in JsonSerializer.Deserialize<List<string>>(tabs) ?? [])
            {
                if (!await ClickRegex("^" + Regex.Escape(region) + "$", ct, "#sq .tabs .tab")) continue;
                await Pause(ct);
                var pj = await EvalAsync<string>("""
                    JSON.stringify([...document.querySelectorAll('#mw-pins .mw-pin')].map(e => [e.querySelector('.mw-tag b')?.textContent.trim() || '', e.textContent]))
                    """, ct) ?? "[]";
                foreach (var pin in JsonDocument.Parse(pj).RootElement.EnumerateArray())
                {
                    var n = pin[0].GetString() ?? ""; var txt = pin[1].GetString() ?? "";
                    if (n.Length == 0) continue;
                    bool d = txt.Contains("ดันเจี้ยน");
                    pinRegion.TryAdd(n, (region, d));
                    var lvm = BestLv.Match(txt);
                    if (!d && lvm.Success) catalog.Add(new MapInfo(region, n, int.Parse(lvm.Groups[1].Value), int.Parse(lvm.Groups[2].Value)));
                }
            }
            await CloseWindows(ct);
            var cands = raw.Select(r =>
            {
                bool found = pinRegion.TryGetValue(r.name, out var pin);
                string? note = !found ? "ชั้นในดันเจี้ยน/ไม่มีหมุด" : pin.dungeon ? "ดันเจี้ยน" : null;
                return new MapCandidate(r.name, found ? pin.region : "", r.lo, r.hi, r.exp, found && !pin.dungeon, note);
            }).ToList();
            return new MapAdvice(targetExp, cands, catalog);
        }
        catch (InputBlockedException) { return null; }
        catch (CdpException) { return null; }
    }
}
