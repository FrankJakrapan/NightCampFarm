namespace NightCamp.Core;

/// <summary>เดินเก็บของที่ดรอปรอบตัวหลังล้มบอส · Stop = เลิกเก็บ เปิด AUTO ต่อ</summary>
public sealed record LootDropsCmd(int Seconds, bool Stop = false) : GameCommand("เก็บของที่บอสดรอป");

/// <summary>Left = ของที่ยังเก็บได้และยังไม่ได้เก็บ · Taken = เก็บแล้วกี่ชิ้น · Missed = เดินไปแล้วเก็บไม่ได้ · BossAlive = บอสยังไม่ตาย (แค่ห่างกัน)</summary>
public sealed record LootResult(int Left, int Taken, int Missed, bool BossAlive = false);

/// <summary>
/// ล้มบอสแล้วเก็บของก่อนไปต่อ: เดิมพอบอสตายก็วาร์ปไปตัวถัดไปทันที (ครึ่งหนึ่งออกภายใน 4 วิ) ของที่ดรอปเลยทิ้งไว้ในแมป
/// และ AUTO ของเกมปล่อยของใกล้ตัวให้สัตว์เลี้ยงเก็บทีละชิ้นถึง 20 วิ จึงพาเดินเก็บเองตรง ๆ
/// </summary>
public sealed partial class Engine
{
    /// <summary>บอสที่เพิ่งตีอยู่: หายไปในแมปเดิมภายในเวลานี้ = เพิ่งล้ม</summary>
    static readonly TimeSpan BossLootFresh = TimeSpan.FromSeconds(20);
    /// <summary>ไม่เห็นของติดกันนานเท่านี้ = เก็บครบแล้ว (ของขึ้นช้ากว่าบอสตายเล็กน้อย)</summary>
    static readonly TimeSpan BossLootQuiet = TimeSpan.FromSeconds(3);

    (string Name, string Map, DateTimeOffset At)? _bossFought;
    (string Name, string Map, DateTimeOffset From, DateTimeOffset? EmptyAt)? _bossLoot;

    void ForgetBossLoot() { _bossFought = null; _bossLoot = null; }

    async Task<TickReport?> MaybeLootBossAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (_fightBoss is { } f && o.MapName is { } at)
        {
            _bossFought = (f.Name, at, now);
            if (_bossLoot == null) return null;
        }
        else if (_bossLoot == null && _bossFought is { } was)
        {
            _bossFought = null;
            if (_s.BossLootSeconds > 0 && _s.AutoLoot != "off" && was.Map == o.MapName && !IsCamp(o.MapName) && now - was.At <= BossLootFresh
                && !(_boss == null && State.Avoid != null) && AutoStoppedByWeight(o) == null)
                _bossLoot = (was.Name, was.Map, now, null);
        }
        if (_bossLoot is not { } l) return null;
        var spent = now - l.From;
        bool moved = l.Map != o.MapName, over = spent >= TimeSpan.FromSeconds(_s.BossLootSeconds), hurt = o.HpPercent is < 35 && o.RedPotions is 0; // เลือดน้อยแต่มียา = ตัวเก็บพักสู้เองแล้วเก็บต่อ
        var cmd = new LootDropsCmd(_s.BossLootSeconds, moved || over || hurt || _fightBoss != null);
        var r = await _game.ExecuteAsync(cmd, ct);
        var got = r.Loot;
        if (!cmd.Stop && r.Ok && got is { BossAlive: false })
        {
            if (got.Left > 0) { _bossLoot = l with { EmptyAt = null }; return Report(o, $"ล้มบอส {l.Name} แล้ว · เก็บของก่อนไปต่อ เหลือ {got.Left} ชิ้น", cmd); }
            var empty = l.EmptyAt ?? now;
            if (now - empty < BossLootQuiet) { _bossLoot = l with { EmptyAt = empty }; return Report(o, $"ล้มบอส {l.Name} แล้ว · ดูว่ามีของดรอปอีกไหม", cmd); }
        }
        if (!cmd.Stop) await _game.ExecuteAsync(new LootDropsCmd(0, true), ct);
        _bossLoot = null;
        _log.Write("boss_loot", new
        {
            boss = l.Name, map = l.Map, taken = got?.Taken, left = got?.Left, missed = got?.Missed, sec = Math.Round(spent.TotalSeconds),
            end = moved ? "ออกจากแมปแล้ว" : _fightBoss != null || got?.BossAlive == true ? "บอสยังอยู่" : hurt ? "เลือดน้อยและยาแดงหมด" : over ? "ครบเวลา" : r.Ok ? "เก็บครบ" : r.Detail,
        });
        return null;
    }
}
