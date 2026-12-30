using System.Text.Json;

namespace NightCamp.Core;

public enum PartySyncMode { Off, Leader, Follower }

/// <summary>สถานะล่าสุดของจอหัวตี้ที่เขียนลงไฟล์กลาง เพื่อให้จอลูกตี้ตามแมปและ CH ได้อัตโนมัติ</summary>
public sealed record PartyLeaderState(
    string Character,
    string? Channel,
    MapRef? TargetMap,
    string? CurrentMap,
    string? CurrentMapId,
    bool Farming,
    bool AtCamp,
    bool BossHunting,
    bool Running,
    DateTimeOffset UpdatedUtc,
    bool PartyBoss = false,
    MapRef? FarmMap = null,
    PartyBossCall? BossCall = null);

/// <summary>หัวตี้เห็นตัวบอสแล้ว เรียกลูกตี้มาช่วย · Map = แมปที่บอสอยู่จริง (บอสย่านคือแมปที่เจอ)</summary>
public sealed record PartyBossCall(BossInfo Boss, MapRef Map);

/// <summary>ไฟล์สื่อสารกลางระหว่างแอป 2 จอ (อ่าน-เขียนข้ามโปรเซสด้วย lock + retry)</summary>
public sealed class PartySyncStore
{
    sealed record Data(Dictionary<string, PartyLeaderState> Leaders);

    static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);
    readonly object _gate = new();
    readonly string? _path;
    Dictionary<string, PartyLeaderState> _leaders = new(StringComparer.OrdinalIgnoreCase);
    DateTimeOffset _lastWrite;
    string? _lastSig;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NightCampFarm", "party-sync.json");

    public PartySyncStore(string? path = null)
    {
        _path = path;
        LoadFromDisk();
    }

    public void PublishLeader(PartyLeaderState state, bool force = false)
    {
        if (string.IsNullOrWhiteSpace(state.Character)) return;
        var sig = $"{state.Character}|{state.Channel}|{state.TargetMap?.Name}|{state.TargetMap?.Id}|{state.CurrentMap}|{state.Farming}|{state.AtCamp}|{state.BossHunting}|{state.Running}|{state.PartyBoss}|{state.FarmMap?.Name}|{state.BossCall?.Boss.Key}|{state.BossCall?.Boss.Start:O}|{state.BossCall?.Map.Name}";
        lock (_gate)
        {
            if (!force && sig == _lastSig && state.UpdatedUtc - _lastWrite < TimeSpan.FromSeconds(4)) return;
            LoadFromDisk();
            _leaders[state.Character] = state;
            PruneOld(state.UpdatedUtc);
            WriteToDisk();
            _lastSig = sig;
            _lastWrite = state.UpdatedUtc;
        }
    }

    public void MarkStopped(string? character, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(character)) return;
        lock (_gate)
        {
            LoadFromDisk();
            if (_leaders.TryGetValue(character, out var cur) && cur.Running)
            {
                _leaders[character] = cur with { Running = false, Farming = false, UpdatedUtc = now };
                WriteToDisk();
            }
            _lastSig = null;
        }
    }

    public PartyLeaderState? GetLeader(string? wantedName, string? selfCharacter, DateTimeOffset now)
    {
        lock (_gate)
        {
            LoadFromDisk();
            var fresh = _leaders.Values
                .Where(l => l.Running && now - l.UpdatedUtc <= StaleAfter)
                .Where(l => string.IsNullOrWhiteSpace(selfCharacter) || !string.Equals(l.Character, selfCharacter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (!string.IsNullOrWhiteSpace(wantedName))
                return fresh.FirstOrDefault(l => string.Equals(l.Character, wantedName.Trim(), StringComparison.OrdinalIgnoreCase));
            return fresh.OrderByDescending(l => l.UpdatedUtc).FirstOrDefault();
        }
    }

    void PruneOld(DateTimeOffset now)
    {
        foreach (var k in _leaders.Where(kv => now - kv.Value.UpdatedUtc > TimeSpan.FromMinutes(30)).Select(kv => kv.Key).ToList())
            _leaders.Remove(k);
    }

    void LoadFromDisk()
    {
        if (_path == null || !File.Exists(_path)) return;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var raw = File.ReadAllText(_path);
                if (JsonSerializer.Deserialize<Data>(raw) is { Leaders: { } map })
                    _leaders = new Dictionary<string, PartyLeaderState>(map, StringComparer.OrdinalIgnoreCase);
                return;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                if (i < 2) Thread.Sleep(15);
            }
        }
    }

    void WriteToDisk()
    {
        if (_path == null) return;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(new Data(_leaders)));
                return;
            }
            catch (IOException)
            {
                if (i < 2) Thread.Sleep(15);
            }
        }
    }
}
