namespace NightCamp.Core;

/// <summary>
/// นับบอสที่ล้ม: เลขรวมเป็นของเซิร์ฟเวอร์เกม แอปแค่จำค่าล่าสุดไว้โชว์
/// เลขขึ้นระหว่างที่แอปดูอยู่ = เพิ่งล้ม → จดลง log ให้หน้าสรุป (boss_kill)
/// </summary>
public sealed partial class Engine
{
    /// <summary>ค่าที่อ่านได้ครั้งก่อนในรอบนี้ · null = ยังไม่มีค่าตั้งต้น (เพิ่งเริ่ม/เปลี่ยนตัว: ที่ล้มก่อนหน้านี้ไม่นับเป็นของรอบนี้)</summary>
    Dictionary<string, BossKill>? _bossKillsSeen;

    void NoteBossKills(Observation o)
    {
        if (o.Screen != GameScreen.InGame || o.BossKills is not { } now || o.CharName == null || o.CharName != State.Character) return;
        var was = _bossKillsSeen;
        _bossKillsSeen = new(now);
        // เลขลดลงหรือหายไป = ไม่ใช่ชุดเดียวกับครั้งก่อน (ข้อมูลของตัวอื่นค้างอยู่): ตั้งต้นใหม่ ไม่จดว่าล้ม
        if (was != null && was.All(x => now.TryGetValue(x.Key, out var n) && n.Count >= x.Value.Count))
            foreach (var (id, k) in now)
                if (k.Count - (was.GetValueOrDefault(id)?.Count ?? 0) is > 0 and var got)
                    _log.Write("boss_kill", new { boss = id, name = k.Name, n = got, total = k.Count, map = o.MapName });
        if (State.BossKills is { } kept && kept.Count == now.Count && now.All(x => kept.GetValueOrDefault(x.Key) == x.Value)) return;
        State.BossKills = new(now);
        Save();
    }
}
