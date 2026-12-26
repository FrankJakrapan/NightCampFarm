namespace NightCamp.Core;

public sealed partial class Engine
{
    static readonly (string Id, string Name) SantaId = ("santa_hunt", "ซานต้าต้องสาป");
    DateTimeOffset? _santaSeenAt;

    /// <summary>ตีซานต้ามานานเกินกำหนดแล้วยังไม่ตาย: ปล่อยไปจนกว่าตัวนี้จะหายไป</summary>
    bool SantaGivenUp => _fightHoldId == SantaId.Id && _fightHoldWarned;

    /// <summary>ไปหาซานต้าได้ตอนนี้: ติ๊กไว้ ไม่ได้อยู่ค่าย ยายังพอ ไม่ได้กำลังหนีบอส และไม่ได้อยู่แมปของบอสที่กำลังล่า</summary>
    bool SantaAllowed(Observation o) =>
        _s.AutoSanta && !IsCamp(o.MapName) && !o.IsDead && !LowRed(o) && State.Avoid == null
        && !(State.BossKey != null && OnTarget(o.MapName, Target));

    /// <summary>AUTO กำลังตีซานต้าอยู่: ตีให้ตายก่อน ไม่วาร์ป/ไม่ย้ายแมป</summary>
    bool SantaHeld(Observation o) => o.SantaFight && SantaAllowed(o);

    /// <summary>
    /// เห็นซานต้าในแมปแต่ AUTO ถูกจำกัดไว้ (ระยะล่ารอบตัว ยืนตี เกาะกลุ่ม หรือเลือกเฉพาะบางมอน) เกมจะไม่เดินไปหา:
    /// เปิดให้ตีทั้งแมปจนซานต้าตาย แล้วค่อยคืนค่าเดิม · ซานต้าหลุดจากจอชั่วครู่ (ไม่ถึง 20 วิ) ไม่นับว่าตาย กันสลับค่าไปมา
    /// </summary>
    bool SantaChaseWanted(Observation o, DateTimeOffset now)
    {
        if (o.SantaSeen) _santaSeenAt = now;
        if (!SantaAllowed(o) || State.TestQueue != null || SantaGivenUp) return false;
        if (State.BossKey != null && !o.SantaFight) return false;
        if (_santaSeenAt is not { } t || now - t >= TimeSpan.FromSeconds(20)) return false;
        return _s.AutoRange == "near" || _s.AutoStand || _s.AutoGroup || !_s.AutoAllMonsters;
    }
}
