namespace NightCamp.Core;

public sealed partial class Engine
{
    DateTimeOffset? _setReadAt, _setTriedAt;
    string? _setReadBoss, _setNote;
    int _setTries;

    void ForgetBossSet()
    {
        _setReadAt = _setTriedAt = null;
        _setReadBoss = _setNote = null;
        _setTries = 0;
    }

    /// <summary>
    /// ใส่เซ็ตที่ธาตุเหมาะกับบอสที่กำลังไปตี จบแล้วกลับมาเซ็ตหลัก · สลับไม่ได้ (เช่นกำลังต่อสู้) = ทำอย่างอื่นต่อ แล้วลองใหม่
    /// เกมจำเซ็ตของแต่ละแมปแล้วสลับเองตอนเข้าแมป จึงดูซ้ำจนถึงแมปบอส/แมปฟาร์ม
    /// </summary>
    async Task<TickReport?> MaybeWearBossSetAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        // ปิดเลือกเซ็ตให้: ไม่สลับ แต่ยังอ่านตอนล่าบอส แดชบอร์ดจะได้บอกว่าใส่เซ็ตไหน
        if (State.Pending != null || !_s.BossSetOn && !State.BossSetAway && _boss == null) return null;
        var boss = _s.BossSetOn ? _boss : null;
        bool active = boss != null || State.BossSetAway;
        if (_setReadBoss != boss?.Key) { _setReadBoss = boss?.Key; _setReadAt = null; _setTries = 0; _setNote = null; }
        if (_setReadAt is { } r && now - r < TimeSpan.FromSeconds(active ? 5 : 60)) return null;
        _setReadAt = now;
        var sets = await _game.ReadWeaponSetsAsync(ct);
        if (sets == null) return null;
        State.WeaponSets = [.. sets];
        if (!active || (boss != null ? BossSet.Pick(sets, _s.BossSetRank, _s.BossSetPay, boss) : BossSet.Home(sets, _s.BossSetRank, _s.BossSetPay)) is not { } want) return null;
        if (want.On)
        {
            _setTries = 0;
            if (boss == null && OnTarget(o.MapName, FarmTarget)) State.BossSetAway = false;
            return null;
        }
        // กำลังตีบอสหรือเลือดน้อย: ไม่ใช่เวลาเปลี่ยนของ · ลองหลายครั้งแล้วไม่ได้ = เว้นนานขึ้น (อยู่แคมป์ไม่มีการต่อสู้ ลองได้เลย)
        if (_fightBoss != null || o.HpPercent is < 50) return null;
        var gap = TimeSpan.FromSeconds(_setTries < 8 || IsCamp(o.MapName) ? 10 : 60);
        if (_setTriedAt is { } t && now - t < gap) return null;
        _setTriedAt = now;
        _setTries++;
        int cost = BossSet.Cost(sets, want.No) ?? 0;
        var cmd = new WearSetCmd(want.No, _s.BossSetPay);
        var res = await _game.ExecuteAsync(cmd, ct);
        if (res.Ok) { State.BossSetAway = true; _setNote = null; }
        if (res.Ok || _setNote != res.Detail)
            _log.Write("boss_set", new { set = want.No, element = want.Element, boss = boss?.Name, hits = boss == null ? (double?)null : BossSet.Power(boss, want.Element), cost, ok = res.Ok, detail = res.Detail, map = o.MapName });
        if (!res.Ok) { _setNote = res.Detail; return null; }
        _setReadAt = null; // ดูอีกรอบว่าติดจริง
        return Report(o, (boss != null ? $"ใส่เซ็ต {want.No} ({want.ElementText}) ไปตี {boss.Name}" : $"ล่าบอสจบ กลับมาใส่เซ็ต {want.No}") + (cost > 0 ? $" · ค่าถอดรูน {cost:N0} เหรียญ" : ""), cmd);
    }
}
