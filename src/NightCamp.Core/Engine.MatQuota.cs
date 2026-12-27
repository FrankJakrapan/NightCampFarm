namespace NightCamp.Core;

public sealed partial class Engine
{
    MatEconomySnapshot? _matEcon;
    DateTimeOffset _matEconAt;
    int? _matQuotaWaitDay;

    static MapRef ToRef(MapInfo m) => new() { Region = m.Region, Name = m.Name, Id = m.Dungeon || string.IsNullOrEmpty(m.Region) ? m.Id : null };

    MapInfo? BookInfo(MapRef m)
    {
        if (State.MapBook is not { Count: > 0 } book) return null;
        return m.Id != null
            ? book.FirstOrDefault(b => b.Id == m.Id)
            : book.FirstOrDefault(b => b.Name == m.Name);
    }

    async Task MaybeReadMatEconomyAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.MatQuotaOn) return;
        if (_matEcon != null && now - _matEconAt < TimeSpan.FromSeconds(30)) return;
        _matEconAt = now;
        try
        {
            if (await _game.ReadMatEconomyAsync(ct) is { } snap) _matEcon = snap;
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.IO.IOException) { }
    }

    void ResetQuotaRoute(string reason, string action, DateTimeOffset now)
    {
        if (State.QuotaMap != null)
        {
            State.QuotaMap = null;
            EndFarm(reason);
            _log.Write("mat_quota_map", new { action, map = MainTarget.Name });
        }
        if (State.QuotaBackup)
        {
            State.QuotaBackup = false;
            SetGoal(FarmGoal.Main, reason, now);
            _log.Write("mat_quota_map", new { action, map = MainTarget.Name });
        }
    }

    void CheckMatQuota(DateTimeOffset now)
    {
        if (!_s.MatQuotaOn)
        {
            State.QuotaNote = null;
            ResetQuotaRoute("ปิดคุมราคาขาย · กลับแมปหลัก", "quota_off", now);
            return;
        }
        if (_matEcon is not { } econ || State.MapBook is not { Count: > 0 } book) return;
        foreach (var k in State.RejectedMaps.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
            State.RejectedMaps.Remove(k);

        if (State.QuotaSoldVer < 2)
        {
            State.QuotaSoldDay = null;
            State.QuotaSoldVer = 2;
        }

        // ขึ้นวันใหม่ในเกม (market.day เปลี่ยน): รีเซ็ตแมปเสริมแล้วกลับไปเช็กโควต้าแมปหลัก
        if (State.QuotaDay is { } prevDay && prevDay != econ.MarketDay)
        {
            State.QuotaDay = econ.MarketDay;
            State.QuotaSoldDay = null;
            _storeSellRetryAt = default;
            _storeSellFails = 0;
            State.QuotaMap = null;
            State.QuotaNote = null;
            if (State.QuotaBackup)
            {
                State.QuotaBackup = false;
                SetGoal(FarmGoal.Main, "ขึ้นวันใหม่ · กลับไปเช็กโควต้าแมปหลัก", now);
            }
            else if (State.FarmingMap != null && State.FarmingMap != MainTarget.Name)
            {
                EndFarm("ขึ้นวันใหม่ · กลับแมปหลัก");
            }
            _log.Write("mat_quota_newday", new { day = econ.MarketDay });
        }
        else if (State.QuotaDay == null)
        {
            State.QuotaDay = econ.MarketDay;
        }

        State.QuotaNote = MatQuotaPlanner.ProgressSummary(BookInfo(NormalTarget), _s, econ);

        if (_s.MatQuotaSellFromStore && _s.SellMonsterMaterials && State.QuotaSoldDay != econ.MarketDay && _matQuotaWaitDay != econ.MarketDay)
        {
            int waiting = econ.StoreCounts.Count(kv => kv.Value > 0 && !MatQuotaPlanner.IsKept(kv.Key, _s, econ)
                && !(_s.KeepBossItems && econ.BossMatIds?.Contains(kv.Key) == true)
                && !MatQuotaPlanner.IsFilteredOutMaterial(kv.Key)
                && econ.SoldCount(kv.Key) == 0 && !econ.IsDayReset(kv.Key));
            if (waiting > 0)
            {
                _matQuotaWaitDay = econ.MarketDay;
                _log.Write("mat_quota_wait_reset", new { day = econ.MarketDay, wait_kinds = waiting });
            }
        }

        // ไม่แทรกระหว่างทดสอบแมป หลบบอส ล่าบอส แมปสำรองจากสาเหตุตายซ้ำ/เลเวลเกินช่วง หรือโหมดลูกตี้ตามหัวตี้
        if (_s.PartySync == PartySyncMode.Follower) return;
        if (State.TestQueue != null || _boss != null || State.Avoid != null) return;
        if (State.Goal == FarmGoal.Backup && !State.QuotaBackup) return;
        if (!_s.MatQuotaRotateMap)
        {
            ResetQuotaRoute("ปิดย้ายแมปโควต้า · กลับแมปหลัก", "rotate_off", now);
            return;
        }

        bool mainResting = State.RejectedMaps.TryGetValue(MainTarget.Name, out var mainBan) && now < mainBan;
        bool mainElemBlocked = ElementBlock(MainTarget) != null;
        bool mainSat = MatQuotaPlanner.IsMapSaturated(BookInfo(MainTarget), _s, econ);
        int? nextBackupIdx = NextOpenBackupIndex(econ, now);

        if (State.QuotaMap is { } qm)
        {
            if (string.IsNullOrEmpty(qm.Region) || BookInfo(qm)?.Dungeon == true || ElementBlock(qm) != null)
            {
                if (ElementBlock(qm) == null) State.RejectedMaps[qm.Name] = now + TimeSpan.FromHours(6);
                State.QuotaMap = null;
                if (State.StuckStep == "travel") { State.CooldownUntilUtc = null; State.StuckStep = State.StuckReason = null; State.Attempts.Clear(); }
                _log.Write("mat_quota_map", new { action = ElementBlock(qm) != null ? "drop_excluded_elem_auto" : "drop_invalid_auto", map = qm.Name });
            }
        }
        if (State.QuotaMap is { } qm2)
        {
            if (!mainSat && !mainResting && !mainElemBlocked)
            {
                State.QuotaMap = null;
                State.QuotaBackup = false;
                EndFarm("โควต้าแมปหลักเปิดใหม่ · กลับแมปหลัก");
                _log.Write("mat_quota_map", new { action = "return_main", map = MainTarget.Name });
                return;
            }
            if (nextBackupIdx is { } bi)
            {
                var bak = _s.BackupMaps[bi];
                State.QuotaMap = null;
                State.BackupIndex = bi;
                State.QuotaBackup = true;
                SetGoal(FarmGoal.Backup, $"แมปสำรอง {bak.Name} ยังไม่ครบโควต้า → กลับไปฟาร์ม", now);
                return;
            }
            if (!MatQuotaPlanner.IsMapSaturated(BookInfo(qm2), _s, econ)) return;
            var excl = new HashSet<string>(StringComparer.Ordinal) { MainTarget.Name, qm2.Name };
            foreach (var b in _s.BackupMaps) excl.Add(b.Name);
            var next = _s.MatQuotaAutoFindMap
                ? MatQuotaPlanner.PickBestMap(book, _s, econ, _obsLevel, State.RejectedMaps, now, excl)
                : null;
            if (next != null)
            {
                State.QuotaMap = ToRef(next);
                EndFarm($"{qm2.Name} ครบโควต้า → ย้ายไป {next.Name}");
                _log.Write("mat_quota_map", new { action = "next_auto", from = qm2.Name, to = next.Name, spawns = next.Spawns, lv = $"{next.LvMin}-{next.LvMax}", note = State.QuotaNote });
            }
            return;
        }

        if (State.Goal == FarmGoal.Backup && State.QuotaBackup)
        {
            if (!mainSat && !mainElemBlocked)
            {
                State.QuotaBackup = false;
                SetGoal(FarmGoal.Main, "โควต้าแมปหลักเปิดใหม่ · กลับแมปหลัก", now);
                _log.Write("mat_quota_map", new { action = "return_main", map = MainTarget.Name });
                return;
            }
            if (_s.BackupMaps.Count > 0)
            {
                var curBak = BackupInRange() ?? _s.BackupMaps[State.BackupIndex % _s.BackupMaps.Count];
                if (ElementBlock(curBak) == null && !MatQuotaPlanner.IsMapSaturated(BookInfo(curBak), _s, econ)) return;
                if (nextBackupIdx is { } bi && bi != State.BackupIndex % _s.BackupMaps.Count)
                {
                    var nb = _s.BackupMaps[bi];
                    State.BackupIndex = bi;
                    State.BackupDeadlineUtc = now + TimeSpan.FromMinutes(_s.BackupMinutes);
                    EndFarm($"แมปสำรอง {curBak.Name} {(ElementBlock(curBak) ?? "ครบโควต้า")} → สลับไป {nb.Name}");
                    _log.Write("mat_quota_map", new { action = "next_backup", from = curBak.Name, to = nb.Name, note = State.QuotaNote });
                    return;
                }
            }
            if (_s.MatQuotaAutoFindMap)
            {
                var excl = new HashSet<string>(StringComparer.Ordinal) { MainTarget.Name };
                foreach (var b in _s.BackupMaps) excl.Add(b.Name);
                var best = MatQuotaPlanner.PickBestMap(book, _s, econ, _obsLevel, State.RejectedMaps, now, excl);
                if (best != null)
                {
                    State.QuotaBackup = false;
                    State.QuotaMap = ToRef(best);
                    SetGoal(FarmGoal.Main, $"แมปหลักและสำรองครบโควต้า/งดธาตุ → หาแมปฟาร์มต่อ: {best.Name}", now);
                    _log.Write("mat_quota_map", new { action = "to_auto", from = MainTarget.Name, to = best.Name, spawns = best.Spawns, lv = $"{best.LvMin}-{best.LvMax}", note = State.QuotaNote });
                }
            }
            return;
        }

        if (State.Goal == FarmGoal.Main && (mainSat || mainElemBlocked))
        {
            var whyMain = mainElemBlocked ? (ElementBlock(MainTarget) ?? "งดมอนธาตุ") : "ครบโควต้า";
            if (nextBackupIdx is { } bi)
            {
                var bak = _s.BackupMaps[bi];
                State.BackupIndex = bi;
                State.QuotaBackup = true;
                SetGoal(FarmGoal.Backup, $"{MainTarget.Name} {whyMain} → ไปแมปสำรอง {bak.Name}", now);
                _log.Write("mat_quota_map", new { action = "to_backup", from = MainTarget.Name, to = bak.Name, note = State.QuotaNote });
                return;
            }
            if (_s.MatQuotaAutoFindMap)
            {
                var excl = new HashSet<string>(StringComparer.Ordinal) { MainTarget.Name };
                foreach (var b in _s.BackupMaps) excl.Add(b.Name);
                var best = MatQuotaPlanner.PickBestMap(book, _s, econ, _obsLevel, State.RejectedMaps, now, excl);
                if (best != null)
                {
                    State.QuotaMap = ToRef(best);
                    EndFarm($"{MainTarget.Name} {whyMain} → หาแมปฟาร์มต่อ: {best.Name}");
                    _log.Write("mat_quota_map", new { action = "to_auto", from = MainTarget.Name, to = best.Name, spawns = best.Spawns, lv = $"{best.LvMin}-{best.LvMax}", note = State.QuotaNote });
                }
            }
        }
    }

    int? NextOpenBackupIndex(MatEconomySnapshot econ, DateTimeOffset now)
    {
        if (!_s.BackupEnabled) return null;
        int n = _s.BackupMaps.Count;
        if (n == 0) return null;
        for (int i = 0; i < n; i++)
        {
            int idx = (State.BackupIndex + i) % n;
            var m = _s.BackupMaps[idx];
            if (MapBlock(m) != null) continue;
            if (State.RejectedMaps.TryGetValue(m.Name, out var until) && now < until) continue;
            if (!MatQuotaPlanner.IsMapSaturated(BookInfo(m), _s, econ)) return idx;
        }
        return null;
    }

    bool NextBackupAfterDeath(DateTimeOffset now)
    {
        if (!_s.BackupEnabled || _s.BackupMaps.Count == 0) return false;
        if (_s.MatQuotaOn && _s.MatQuotaAutoFindMap && _matEcon is { } econ)
            return NextOpenBackupIndex(econ, now) != null;
        return _s.BackupMaps.Any(m => MapBlock(m) == null && !(State.RejectedMaps.TryGetValue(m.Name, out var u) && now < u));
    }

    /// <summary>ตายซ้ำที่แมปหลัก/แมปสำรองแล้วไม่มีแมปสำรองให้สลับต่อ: ถ้าเปิดหาแมปฟาร์มต่ออัตโนมัติ ให้ย้ายไปแมปฟาร์มถัดไปเลยไม่นั่งพักรอ</summary>
    bool TrySwitchQuotaOnDeath(string deadMapName, DateTimeOffset now)
    {
        if (!_s.MatQuotaOn || !_s.MatQuotaAutoFindMap || _s.PartySync == PartySyncMode.Follower) return false;
        if (_matEcon is not { } econ || State.MapBook is not { Count: > 0 } book) return false;
        State.RejectedMaps[deadMapName] = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
        var excl = new HashSet<string>(StringComparer.Ordinal) { MainTarget.Name, deadMapName };
        foreach (var b in _s.BackupMaps) excl.Add(b.Name);
        var best = MatQuotaPlanner.PickBestMap(book, _s, econ, _obsLevel, State.RejectedMaps, now, excl);
        if (best == null) return false;
        State.QuotaBackup = false;
        State.QuotaMap = ToRef(best);
        State.MainUnsafeUntilUtc = now + TimeSpan.FromMinutes(_s.MapRestMinutes);
        _log.Write("death_guard", new { action = "to_auto_quota", dead = deadMapName, to = best.Name, until = State.RejectedMaps[deadMapName] });
        if (State.Goal == FarmGoal.Backup)
            SetGoal(FarmGoal.Main, $"ตายซ้ำที่ {deadMapName} → ย้ายไปหาแมปฟาร์มต่อ: {best.Name}", now);
        else
            EndFarm($"ตายซ้ำที่ {deadMapName} → ย้ายไป {best.Name}");
        return true;
    }
}
