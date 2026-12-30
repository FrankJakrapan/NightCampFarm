namespace NightCamp.Core;

public sealed partial class Engine
{
    PartyLeaderState? _followLeader;
    string? _followPrevMap;
    DateTimeOffset _friendWarpCooldownUntil;
    DateTimeOffset _partyMaintainAt;

    /// <summary>ไฟล์สื่อสารกลางระหว่าง 2 จอ (null = ไม่ได้เปิดใช้)</summary>
    public PartySyncStore? PartySync { get; set; }

    public void StopPartySync() =>
        PartySync?.MarkStopped(State.Character ?? _s.CharacterName, _clock.UtcNow);

    /// <summary>ลูกตี้ในโหมดล่าบอสปาร์ตี้ (เปิดทั้งสองจอ): ล่าเฉพาะตัวที่หัวตี้เรียก ไม่ใช้รายการบอสของตัวเอง</summary>
    bool PartyBossFollower => _s.PartySync == PartySyncMode.Follower && _s.PartyBossHunt && _followLeader?.PartyBoss == true;

    /// <summary>แมปที่ลูกตี้ต้องไป: ปกติ = แมปของหัวตี้ · ล่าบอสปาร์ตี้ = แมปฟาร์มเดิม จนกว่าหัวตี้จะเจอบอสแล้วเรียก</summary>
    MapRef? FollowTarget => _s.PartySync != PartySyncMode.Follower || _followLeader is not { } l ? null
        : !PartyBossFollower ? l.TargetMap
        : _boss != null && l.BossCall is { } c && c.Boss.Key == _boss.Key ? c.Map
        : l.FarmMap ?? l.TargetMap;

    /// <summary>บอสที่หัวตี้เรียกให้ไปช่วยตอนนี้ · Area = null: รู้แมปแน่แล้ว ไม่ต้องไล่ดูทั้งย่าน</summary>
    BossInfo? CalledBoss(DateTimeOffset now)
    {
        if (_followLeader?.BossCall is not { } c || !c.Boss.LiveAt(now) || State.BossSkip.ContainsKey(c.Boss.Key)) return null;
        return c.Boss with { MapId = c.Map.Id ?? c.Boss.MapId, MapName = c.Map.Name, Area = null };
    }

    string FollowText(PartyLeaderState l, MapRef target) =>
        !PartyBossFollower ? $"ตามหัวตี้ {l.Character} ({target.Name})"
        : _boss is { } b ? $"ล่าบอสปาร์ตี้ {b.Name} · หัวตี้ {l.Character} เจอแล้วที่ {target.Name}"
        : l.BossHunting ? $"ฟาร์มรอที่ {target.Name} · หัวตี้ {l.Character} กำลังหาบอส"
        : $"ตามหัวตี้ {l.Character} ({target.Name})";

    /// <summary>ลูกตี้อ่านสถานะหัวตี้ก่อนเลือกบอส จะได้ไปตามสัญญาณในรอบเดียวกัน</summary>
    void ReadPartyLeader(Observation obs, DateTimeOffset now)
    {
        if (PartySync == null || _s.PartySync != PartySyncMode.Follower) { _followLeader = null; return; }
        var self = obs.CharName is { Length: > 0 } cn ? cn : State.Character ?? _s.CharacterName;
        _followLeader = PartySync.GetLeader(_s.PartyLeaderName, self, now);
    }

    void SyncPartyState(Observation obs, DateTimeOffset now)
    {
        if (PartySync == null || _s.PartySync == PartySyncMode.Off) return;
        var self = obs.CharName is { Length: > 0 } cn ? cn : State.Character ?? _s.CharacterName;
        if (_s.PartySync == PartySyncMode.Leader)
        {
            if (obs.Screen == GameScreen.InGame && !string.IsNullOrWhiteSpace(self))
            {
                var target = _boss is { } tb ? BossMap(tb) : FarmTarget;
                PartySync.PublishLeader(new PartyLeaderState(
                    Character: self,
                    Channel: obs.Channel,
                    TargetMap: target,
                    CurrentMap: obs.MapName,
                    CurrentMapId: _obsMapId,
                    Farming: obs.AutoOn && !IsCamp(obs.MapName),
                    AtCamp: IsCamp(obs.MapName),
                    BossHunting: _boss != null,
                    Running: true,
                    UpdatedUtc: now,
                    PartyBoss: _s.PartyBossHunt,
                    FarmMap: FarmTarget,
                    BossCall: _s.PartyBossHunt && _boss is { } called && State.BossEverSeen ? new(called, target) : null));
            }
            return;
        }
        var nextMap = FollowTarget?.Name;
        if (_followPrevMap != null && nextMap != null && _followPrevMap != nextMap)
        {
            if (State.FarmingMap != null) EndFarm($"ตามหัวตี้ไป {nextMap}");
            State.LeftFarmMap ??= _followPrevMap;
            if (State.StuckStep is "travel" or "friend-warp")
            {
                State.CooldownUntilUtc = null;
                State.StuckStep = State.StuckReason = null;
                State.Attempts.Clear();
            }
        }
        if (nextMap != null) _followPrevMap = nextMap;
    }

    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? FollowWaitStep(Observation o, DateTimeOffset now)
    {
        if (_s.PartySync != PartySyncMode.Follower || _followLeader != null) return null;
        var label = string.IsNullOrWhiteSpace(_s.PartyLeaderName) ? "หัวตี้อีกจอ" : _s.PartyLeaderName.Trim();
        if (!IsCamp(o.MapName))
            return ToCamp($"ลูกตี้ · รอสัญญาณจาก {label} · วาร์ปกลับแคมป์รอ", now);
        return ($"ลูกตี้ · รอสัญญาณจาก {label} (เปิดเริ่มฟาร์มที่จอหัวตี้)", null, null);
    }

    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?)? FollowChannelStep(Observation o, DateTimeOffset now, MapRef target)
    {
        if (_s.PartySync != PartySyncMode.Follower || !_s.PartyFollowChannel || _followLeader is not { Channel: { Length: > 0 } lch } ldr)
            return null;
        if (o.Channel is not { Length: > 0 } myCh || string.Equals(myCh, lch, StringComparison.Ordinal))
            return null;

        if (_s.PartyWarpViaFriend && !ldr.AtCamp && string.Equals(ldr.CurrentMap, target.Name, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(ldr.Character) && now >= _friendWarpCooldownUntil)
        {
            return ($"ลูกตี้ · อยู่ CH {myCh} (หัวตี้อยู่ CH {lch}) · กดวาร์ปหน้าเพื่อนตาม {ldr.Character}",
                new WarpToFriendCmd(ldr.Character, lch, target),
                ("friend-warp", ExpectKind.MapIs, target.Name, TimeSpan.FromSeconds(15)));
        }

        if (State.LastHopUtc is { } lh && lh + TimeSpan.FromMinutes(Math.Max(5, _s.HopCooldownMinutes)) is var next && now < next)
        {
            _hopWaitNote = $"ลูกตี้ · รอย้ายตาม CH {lch} หลัง {ToLocal(next):HH:mm}";
            return null;
        }
        if (LowRed(o)) return null;
        return ($"ลูกตี้ · อยู่ CH {myCh} (หัวตี้อยู่ CH {lch}) · กลับฐานแล้วย้าย CH ตามหัวตี้",
            new ChangeChannelCmd(target, _s.CampMap, Math.Clamp(_s.HopWaitAtCampSeconds, 5, 300), TargetChannel: lch),
            ("channel", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(30)));
    }

    (string, GameCommand?, (string, ExpectKind, string?, TimeSpan)?) FollowTravelStep(Observation o, DateTimeOffset now, MapRef target, string text, bool fromField = false)
    {
        if (_s.PartySync == PartySyncMode.Follower && _followLeader is { } ldr)
        {
            bool wrongCh = _s.PartyFollowChannel && ldr.Channel is { Length: > 0 } lch && o.Channel is { Length: > 0 } myCh && !string.Equals(myCh, lch, StringComparison.Ordinal);
            if (_s.PartyWarpViaFriend && !ldr.AtCamp && string.Equals(ldr.CurrentMap, target.Name, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(ldr.Character) && now >= _friendWarpCooldownUntil)
            {
                return ($"{text} · กดวาร์ปหน้าเพื่อนตาม {ldr.Character}",
                    new WarpToFriendCmd(ldr.Character, _s.PartyFollowChannel ? ldr.Channel : null, target),
                    ("friend-warp", ExpectKind.MapIs, target.Name, TimeSpan.FromSeconds(15)));
            }
            if (wrongCh && IsCamp(o.MapName) && !LowRed(o))
            {
                if (State.LastHopUtc is { } lh && lh + TimeSpan.FromMinutes(Math.Max(5, _s.HopCooldownMinutes)) is var next && now < next)
                    return ($"{text} · รอคูลดาวน์ย้ายตาม CH {ldr.Channel} ({ToLocal(next):HH:mm})", null, null);
                return ($"{text} · ย้าย CH ตามหัวตี้ ({o.Channel} → {ldr.Channel})",
                    new ChangeChannelCmd(target, _s.CampMap, Math.Clamp(_s.HopWaitAtCampSeconds, 5, 300), TargetChannel: ldr.Channel),
                    ("channel", ExpectKind.AtCamp, null, TimeSpan.FromSeconds(30)));
            }
        }
        var cmd = Travel(o, target);
        if (fromField) cmd = cmd with { FromField = true };
        return (text, cmd, ("travel", ExpectKind.MapIs, target.Name, TimeSpan.FromSeconds(240)));
    }

    /// <summary>รักษาพรีเซ็ทกติกาปาร์ตี้ + ชวน/รับตี้กลับอัตโนมัติทุก ~25 วินาที</summary>
    async Task MaybeMaintainPartyAsync(Observation obs, DateTimeOffset now, CancellationToken ct)
    {
        if (!_s.PartyAutoRejoin || ObserveOnly || obs.Screen != GameScreen.InGame || obs.IsDead) return;
        if (now < _partyMaintainAt) return;
        _partyMaintainAt = now + TimeSpan.FromSeconds(25);

        PartySnapshot? snap;
        try { snap = await _game.ReadPartyAsync(ct); }
        catch { return; }
        if (snap == null || !snap.Online) return;

        var wantedNames = (_s.PartyInviteNames ?? "")
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // ฝั่งหัวตี้ (หรือเมื่อตั้ง PartySync=Leader): บังคับกติกาพรีเซ็ท + ชวนรายชื่อที่หลุดกลับเข้าตี้
        if (_s.PartySync == PartySyncMode.Leader || (snap.InParty && snap.IsLeader && wantedNames.Count > 0))
        {
            if (snap.InParty && snap.IsLeader)
            {
                bool lootDiff = !string.Equals(snap.Loot, _s.PartyLootPreset, StringComparison.OrdinalIgnoreCase);
                bool expDiff = !string.Equals(snap.Exp, _s.PartyExpPreset, StringComparison.OrdinalIgnoreCase);
                bool grpDiff = !string.Equals(snap.Group, _s.PartyGroupPreset, StringComparison.OrdinalIgnoreCase);
                bool waitDiff = _s.PartyWaitPreset > 0 && snap.WaitSeconds != _s.PartyWaitPreset;
                if (lootDiff || expDiff || grpDiff || waitDiff)
                {
                    var rr = await _game.SetPartyRulesAsync(_s.PartyLootPreset, _s.PartyExpPreset, _s.PartyGroupPreset, _s.PartyWaitPreset, ct);
                    _log.Write("party_preset", new { ok = rr.Ok, detail = rr.Detail });
                }
            }

            if ((!snap.InParty || snap.IsLeader) && snap.Members.Count < 5 && wantedNames.Count > 0)
            {
                foreach (var name in wantedNames)
                {
                    if (snap.Members.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var cand = snap.Candidates.FirstOrDefault(c =>
                        string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) && c.Online && c.CanInvite);
                    if (cand == null) continue;
                    var ir = await _game.PartyActionAsync("invite", cand.Id, cand.Name, ct);
                    _log.Write("party_auto_invite", new { name = cand.Name, ok = ir.Ok, detail = ir.Detail });
                    if (ir.Ok) break; // ชวนทีละคนเพื่อไม่ให้สแปม
                }
            }
            return;
        }

        // ฝั่งลูกตี้: กดรับคำเชิญอัตโนมัติถ้าชื่อคนชวนตรงกับหัวตี้ที่ตั้งไว้
        if (!snap.InParty && snap.Incoming is { Kind: "invite" } inc)
        {
            var leaderName = !string.IsNullOrWhiteSpace(_s.PartyLeaderName)
                ? _s.PartyLeaderName.Trim()
                : _followLeader?.Character;
            if (!string.IsNullOrWhiteSpace(leaderName) && string.Equals(inc.FromName, leaderName, StringComparison.OrdinalIgnoreCase))
            {
                var ar = await _game.PartyActionAsync("accept", null, inc.FromName, ct);
                _log.Write("party_auto_accept", new { from = inc.FromName, ok = ar.Ok, detail = ar.Detail });
            }
        }
    }
}
