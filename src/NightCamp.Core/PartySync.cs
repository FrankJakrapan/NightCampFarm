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
    DateTimeOffset UpdatedUtc);

/// <summary>คำขอนัดเทรดเงินส่วนเกินระหว่าง 2 จอ (เขียนลง party-sync.json)</summary>
public sealed record GoldTradeRequest(
    string FromName,
    string ToName,
    long Amount,
    string? Channel,
    bool AtCamp,
    DateTimeOffset UpdatedUtc);

/// <summary>ไฟล์สื่อสารกลางระหว่างแอป 2 จอ (อ่าน-เขียนข้ามโปรเซสด้วย lock + retry)</summary>
public sealed class PartySyncStore
{
    sealed record Data(Dictionary<string, PartyLeaderState> Leaders, GoldTradeRequest? TradeRequest = null);

    static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);
    static readonly TimeSpan TradeStaleAfter = TimeSpan.FromMinutes(2);
    readonly object _gate = new();
    readonly string? _path;
    Dictionary<string, PartyLeaderState> _leaders = new(StringComparer.OrdinalIgnoreCase);
    GoldTradeRequest? _tradeReq;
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
        var sig = $"{state.Character}|{state.Channel}|{state.TargetMap?.Name}|{state.TargetMap?.Id}|{state.CurrentMap}|{state.Farming}|{state.AtCamp}|{state.BossHunting}|{state.Running}";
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

    public void PublishTradeRequest(GoldTradeRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.FromName) || string.IsNullOrWhiteSpace(req.ToName) || req.Amount <= 0) return;
        lock (_gate)
        {
            LoadFromDisk();
            _tradeReq = req;
            WriteToDisk();
        }
    }

    public void ClearTradeRequest(string? fromName)
    {
        lock (_gate)
        {
            LoadFromDisk();
            if (_tradeReq == null) return;
            if (!string.IsNullOrWhiteSpace(fromName) && !string.Equals(_tradeReq.FromName, fromName, StringComparison.OrdinalIgnoreCase))
                return;
            _tradeReq = null;
            WriteToDisk();
        }
    }

    public GoldTradeRequest? GetTradeRequest(string? toName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(toName)) return null;
        lock (_gate)
        {
            LoadFromDisk();
            if (_tradeReq is not { } r) return null;
            if (now - r.UpdatedUtc > TradeStaleAfter) return null;
            return string.Equals(r.ToName, toName.Trim(), StringComparison.OrdinalIgnoreCase) ? r : null;
        }
    }

    void PruneOld(DateTimeOffset now)
    {
        foreach (var k in _leaders.Where(kv => now - kv.Value.UpdatedUtc > TimeSpan.FromMinutes(30)).Select(kv => kv.Key).ToList())
            _leaders.Remove(k);
        if (_tradeReq is { } tr && now - tr.UpdatedUtc > TradeStaleAfter)
            _tradeReq = null;
    }

    void LoadFromDisk()
    {
        if (_path == null || !File.Exists(_path)) return;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var raw = File.ReadAllText(_path);
                if (JsonSerializer.Deserialize<Data>(raw) is { } d)
                {
                    if (d.Leaders != null)
                        _leaders = new Dictionary<string, PartyLeaderState>(d.Leaders, StringComparer.OrdinalIgnoreCase);
                    _tradeReq = d.TradeRequest;
                }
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
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(new Data(_leaders, _tradeReq)));
                return;
            }
            catch (IOException)
            {
                if (i < 2) Thread.Sleep(15);
            }
        }
    }
}
