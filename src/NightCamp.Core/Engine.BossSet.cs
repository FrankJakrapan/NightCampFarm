namespace NightCamp.Core;

public sealed partial class Engine
{
    DateTimeOffset? _setReadAt, _setTriedAt;
    string? _setReadBoss, _setNote, _setTriedMap, _setHeld;
    DateTimeOffset? _setHoldUntil;
    /// <summary>รอพ้นการต่อสู้นานสุดต่อแมปต่อบอส (เกมให้สลับเมื่อไม่ได้ต่อสู้ 5 วินาที)</summary>
    static readonly TimeSpan SetHoldMax = TimeSpan.FromSeconds(15);
    int _setTries;

    /// <summary>คำตอบเมื่อเกมไม่สลับให้เพราะยังนับว่าต่อสู้อยู่</summary>
    public const string SetInCombat = "เกมยังไม่ให้สลับ (ต้องไม่ได้ต่อสู้ 5 วินาที)";

    void ForgetBossSet()
    {
        _setReadAt = _setTriedAt = _setHoldUntil = null;
        _setReadBoss = _setNote = _setTriedMap = _setHeld = null;
        _setTries = 0;
    }

    /// <summary>
    /// ใส่เซ็ตที่ธาตุเหมาะกับบอสที่กำลังไปตี จบแล้วกลับมาเซ็ตหลัก · สลับไม่ได้ (เช่นกำลังต่อสู้) = ทำอย่างอื่นต่อ แล้วลองใหม่
    /// ถูกปฏิเสธที่แคมป์หรือที่แมปปลายทาง = หยุดรอให้พ้นการต่อสู้ก่อน ไม่งั้นวาร์ปถึงแล้วตีต่อเลย จะไม่มีจังหวะให้สลับอีก
    /// เกมจำเซ็ตของแต่ละแมปแล้วสลับเองตอนเข้าแมป จึงดูซ้ำจนถึงแมปบอส/แมปฟาร์ม
    /// </summary>
    async Task<TickReport?> MaybeWearBossSetAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        // ปิดเลือกเซ็ตให้: ไม่สลับ แต่ยังอ่านตอนล่าบอส แดชบอร์ดจะได้บอกว่าใส่เซ็ตไหน
        if (State.Pending != null || !_s.BossSetOn && !State.BossSetAway && _boss == null) return null;
        var boss = _s.BossSetOn ? _boss : null;
        bool active = boss != null || State.BossSetAway;
        if (_setReadBoss != boss?.Key) { _setReadBoss = boss?.Key; _setReadAt = null; _setTries = 0; _setNote = null; _setHoldUntil = null; _setHeld = null; }
        bool holding = _setHoldUntil is { } hu && now < hu && _setTriedMap == o.MapName;
        if (!holding && _setReadAt is { } r && now - r < TimeSpan.FromSeconds(active ? 5 : 60)) return null;
        _setReadAt = now;
        var sets = await _game.ReadWeaponSetsAsync(ct);
        if (sets == null) return null;
        State.WeaponSets = [.. sets];
        if (!active || (boss != null ? BossSet.Pick(sets, _s.BossSetRank, _s.BossSetPay, boss) : BossSet.Home(sets, _s.BossSetRank, _s.BossSetPay)) is not { } want) return null;
        if (want.On)
        {
            _setTries = 0; _setHoldUntil = null;
            if (boss == null && OnTarget(o.MapName, FarmTarget)) State.BossSetAway = false;
            return null;
        }
        // กำลังตีบอสหรือเลือดน้อย: ไม่ใช่เวลาเปลี่ยนของ · ลองหลายครั้งแล้วไม่ได้ = เว้นนานขึ้น (อยู่แคมป์ไม่มีการต่อสู้ ลองได้เลย)
        if (_fightBoss != null || o.HpPercent is < 50) return null;
        var gap = TimeSpan.FromSeconds(_setTries < 8 || IsCamp(o.MapName) ? 10 : 60);
        // ถึงแมปใหม่ = ลองทันที ไม่รอครบเวลา: วินาทีแรก ๆ ก่อนเริ่มตีคือจังหวะที่สลับได้
        if (!holding && _setTriedMap == o.MapName && _setTriedAt is { } t && now - t < gap) return null;
        _setTriedAt = now; _setTriedMap = o.MapName;
        _setTries++;
        int cost = BossSet.Cost(sets, want.No) ?? 0;
        var cmd = new WearSetCmd(want.No, _s.BossSetPay);
        var res = await _game.ExecuteAsync(cmd, ct);
        if (res.Ok) { State.BossSetAway = true; _setNote = null; _setHoldUntil = null; }
        if (res.Ok || _setNote != res.Detail)
            _log.Write("boss_set", new { set = want.No, element = want.Element, boss = boss?.Name, hits = boss == null ? (double?)null : BossSet.Power(boss, want.Element), cost, ok = res.Ok, detail = res.Detail, map = o.MapName });
        if (!res.Ok)
        {
            _setNote = res.Detail;
            var here = boss?.Key + "|" + o.MapName;
            if (res.Detail == SetInCombat && _setHeld != here && (IsCamp(o.MapName) || OnTarget(o.MapName, Target))) { _setHeld = here; _setHoldUntil = now + SetHoldMax; }
            if (_setHoldUntil is not { } until || now >= until) return null;
            GameCommand? off = null;
            if (o.AutoOn && !IsCamp(o.MapName)) { off = new SetAutoCmd(false); await _game.ExecuteAsync(off, ct); }
            return Report(o, $"รอพ้นการต่อสู้ 5 วินาที แล้วใส่เซ็ต {want.No}" + (boss != null ? $" ไปตี {boss.Name}" : ""), off);
        }
        _setReadAt = null; // ดูอีกรอบว่าติดจริง
        return Report(o, (boss != null ? $"ใส่เซ็ต {want.No} ({want.ElementText}) ไปตี {boss.Name}" : $"ล่าบอสจบ กลับมาใส่เซ็ต {want.No}") + (cost > 0 ? $" · ค่าถอดรูน {cost:N0} เหรียญ" : ""), cmd);
    }
}
