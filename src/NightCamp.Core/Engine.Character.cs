namespace NightCamp.Core;

/// <summary>
/// เปลี่ยนตัวละคร: state.json / exptest.json เป็นของตัวที่เล่นอยู่เสมอ ของตัวอื่นเก็บไว้ใน data\chars แล้วหยิบกลับมาใช้ตอนกลับไปเล่นตัวนั้น
/// (เดิมทุกตัวใช้ไฟล์เดียวกัน: ผลวัดแมป ทดสอบ EXP Season ฯลฯ ของตัวก่อนค้างมาโชว์และใช้ตัดสินใจกับตัวใหม่)
/// </summary>
public sealed partial class Engine
{
    /// <summary>คำขอทดสอบ EXP ที่กดไว้ก่อนเปลี่ยนตัว: รายชื่อแมปเป็นของตัวก่อน ใช้ของตัวนี้แทน</summary>
    bool _testOther;
    /// <summary>ตัวที่แอปกดเข้าเล่นล่าสุด: เข้าเกมได้ตัวนี้แล้วจดช่องในตั้งค่าไว้กับตัวนี้</summary>
    string? _enterWant;

    /// <summary>เรียกต้นรอบทุกครั้งก่อนใช้ State · อ่านชื่อไม่ได้ = ถือว่ายังเป็นตัวเดิม</summary>
    async Task UseCharacterAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (o.Screen != GameScreen.InGame || o.CharName is not { Length: > 0 } name) return;
        await SwitchCharacterAsync(o, name, now, ct);
        if (_enterWant == null) return;
        if (_enterWant == name && State.Character == name && State.CharacterSlot != _s.CharacterSlot) { State.CharacterSlot = _s.CharacterSlot; Save(); }
        _enterWant = null;
    }

    async Task SwitchCharacterAsync(Observation o, string name, DateTimeOffset now, CancellationToken ct)
    {
        if (SellList.Owner != name) SellList.Owner = name;
        if (State.Character == name) return;
        var from = State.Character;
        if (from == null)
        {
            // ไฟล์จากเวอร์ชันก่อน (ไม่มีชื่อตัว): เป็นของตัวนี้ก็ต่อเมื่อเลเวลใกล้กับที่จดไว้
            if (State.MapBookLv is { } was)
            {
                if (o.Level is not { } lv) return;
                if (lv >= was && lv <= was + 5) { Adopt(name, lv); return; }
            }
            else if (!_store.HasKept(name)) { State.Character = name; return; }
        }
        CancelTestIfAsked(now);
        if (State.LifeJob != null) await StopLifeAsync("เปลี่ยนตัวละคร", ct);
        EndFarm("เปลี่ยนตัวละคร");
        State.Pending = null;
        _log.Write("character_change", new { from, to = name });
        Save();
        SaveDps();
        var old = State;
        _store.Keep(from);
        State = _store.Take(name) is { HaltReason: null } kept ? Reopened(kept) : new RunState { StartedUtc = now };
        State.Character = name;
        // ของเซิร์ฟเวอร์ ใช้ร่วมกันทุกตัว
        if (old.BossListUtc is { } bt && !(State.BossListUtc > bt)) { State.BossList = old.BossList; State.BossListUtc = bt; }
        if (old.BossWiki is { Count: > 0 }) { State.BossWiki = old.BossWiki; State.WikiAt = old.WikiAt; State.BossWikiUtc = old.BossWikiUtc; }
        ForgetCharacter();
        _testOther = _testRequest != null;
        _log.SetSession(State.SessionId);
        _log.Write("session_start", new { character = name, main = _s.MainMap.Name });
        Save();
    }

    /// <summary>รับไฟล์เดิมเป็นของตัวนี้ ทิ้งผลที่วัดไว้ตอนเลเวลสูงกว่านี้ (เป็นของตัวอื่นแน่นอน)</summary>
    void Adopt(string name, int lv)
    {
        State.Character = name;
        foreach (var k in State.MapStats.Where(x => x.Value.Level > lv).Select(x => x.Key).ToList()) State.MapStats.Remove(k);
        foreach (var k in State.SeasonBossGaveUp.Where(x => x.Value > lv).Select(x => x.Key).ToList()) State.SeasonBossGaveUp.Remove(k);
    }

    /// <summary>สถานะที่อ่านกลับมาจากไฟล์: คำสั่งที่ค้างตอนปิดเชื่อไม่ได้แล้ว ให้อ่านจอใหม่</summary>
    static RunState Reopened(RunState s)
    {
        s.Pending = null;
        s.Baseline = null;
        // "แมปสำรองใช้ไม่ได้" เป็นผลของรายการแมปสำรองตอนนั้น: เปิดแอปใหม่ (รายการอาจแก้แล้ว) ไม่โชว์ค้าง
        if (s.Goal == FarmGoal.Main && s.GoalReason is { } gr && (gr.Contains("แมปสำรองที่ผ่านเงื่อนไข") || gr.Contains("แมปสำรองใช้ไม่ได้")))
            s.GoalReason = null;
        return s;
    }

    /// <summary>ล้างทุกอย่างที่จำไว้ในหน่วยความจำของตัวก่อน (เหมือนเพิ่งเปิดแอป) · เพิ่มตัวแปรใหม่แล้วลืมใส่ตรงนี้ เทสจะฟ้อง</summary>
    void ForgetCharacter()
    {
        Economy = new();
        lock (_dpsLock) { Dps = DpsStore.Load(DpsPath); _dpsDirty = false; _dpsSavedAt = default; } // ไฟล์ของตัวใหม่ย้ายเข้ามาแล้ว
        PotionPlan = SpPlan = null;
        _storePut = null; // ของที่เลือกฝากเป็นของตัวเดิม
        _lastPlan = _lastMap = null; _lastScreen = null; _lastAuto = null;
        _boss = null; _bossMap = null; _bossLook = null; _fightBoss = null; _santaSeenAt = null;
        _fightHoldSince = null; _fightHoldId = null; _fightHoldWarned = false;
        _mainLevelHoldUntil = null; _hopWaitNote = null; _fieldWarpNoGoldUntil = null;
        _sellRetryAt = default; _sellFails = 0;
        _premiumShopUtc = null; _marketNow = false; // คิววางขายแยกตามตัวละครเอง (MarketQueue.Owner)
        _mapNow = null; _mapSince = default;
        _campWarpBlockedUntil = null; _campWarpFails = 0; _campWarpWhy = "";
        _walkHomeMap = null; _walkHomeAt = default;
        _lastAlive = null; _lastAliveAt = default; _safeWarpAt = null; _lootFlipSeen = null;
        _lastAdvice = null; LatestCatalog = null;
        _testReplan = null; _testCancel = false; _testFresh = true; _testIdleFrom = null;
        _expReport = null; _expReportLoaded = false; _moneyReport = null; _moneyReportLoaded = false;
        _prevFarm = null; _prevFarmT = default;
        _bookTriedAt = null; _bookRefresh = true;
        _backupRejects.Clear(); _noFieldWarp.Clear();
        _seasonTriedAt = _claimTriedAt = null; _seasonRefresh = true; _claimFailed.Clear();
        _lifeWarpAt = null;
        ForgetDungeon();
        _lastLoggedGold = null;
        _bossKillsSeen = null;
        _autoHpTried = null;
        ForgetBossSet();
        ForgetBossLoot();
        ForgetDailyAndBuild();
        ForgetArts();
        _matEcon = null; _matEconAt = default; _matQuotaWaitDay = null;
        _storeSellRetryAt = default; _storeSellFails = 0;
        _prevHopBeforeAttempt = null; _noBetterChUntil = null; _noBetterChStrangers = 0;
        _seenVaultMoves.Clear();
        _seenMailClaims.Clear();
        _mailAt = null;
        _lifeSpotSkip.Clear();
        _avoidBad.Clear(); _avoidNone = null;
        _followLeader = null; _plan = null; _followPrevMap = null; _friendWarpCooldownUntil = default;
        _partyMaintainAt = default;
    }
}
