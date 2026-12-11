using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NightCamp.Core;

/// <summary>
/// JSON Lines log, UTF-8. Only state changes, actions, results and problems are written.
/// Repeated problems are folded into one "repeat" record (count, first, last).
/// Files rotate at MaxFileBytes; files older than MaxDays or beyond MaxTotalBytes are deleted (oldest first).
/// </summary>
public sealed class EventLog : IDisposable
{
    public const string FilePrefix = "nightcamp-";
    readonly string _dir;
    readonly IClock _clock;
    readonly LogOptions _opt;
    readonly object _lock = new();
    string _sessionId;
    string? _currentPath;
    int _writesSinceCheck;

    string? _repCode;
    string? _repMessage;
    string? _repStep;
    int _repCount;
    DateTimeOffset _repFirst, _repLast;

    public EventLog(string dir, IClock clock, LogOptions opt, string sessionId)
    {
        _dir = dir;
        _clock = clock;
        _opt = opt;
        _sessionId = sessionId;
        Directory.CreateDirectory(dir);
        EnforceLimits();
    }

    public string Directory_ => _dir;
    public string? CurrentFile => _currentPath;
    public event Action<string>? Written;

    public void SetSession(string sessionId) => _sessionId = sessionId;

    public void Write(string type, object? fields = null)
    {
        lock (_lock)
        {
            FlushRepeatLocked();
            WriteLocked(type, fields);
        }
    }

    /// <summary>Problem record; identical codes in a row are folded.</summary>
    public void Problem(string code, string message, string? step = null, int? attempt = null)
    {
        lock (_lock)
        {
            var now = _clock.UtcNow;
            if (_repCode == code)
            {
                _repCount++;
                _repLast = now;
                _repMessage = message;
                if (now - _repFirst >= TimeSpan.FromMinutes(_opt.RepeatFlushMinutes)) FlushRepeatLocked();
                return;
            }
            FlushRepeatLocked();
            WriteLocked("problem", new { code, message, step, attempt });
            _repCode = code;
            _repMessage = message;
            _repStep = step;
            _repCount = 0;
            _repFirst = _repLast = now;
        }
    }

    public void FlushRepeats()
    {
        lock (_lock) FlushRepeatLocked();
    }

    void FlushRepeatLocked()
    {
        if (_repCode == null) return;
        if (_repCount > 0)
            WriteLocked("repeat", new
            {
                code = _repCode,
                message = _repMessage,
                step = _repStep,
                count = _repCount,
                first = _repFirst,
                last = _repLast,
            });
        _repCode = null; // a later identical problem starts a new fold
        _repCount = 0;
    }

    void WriteLocked(string type, object? fields)
    {
        var node = new JsonObject
        {
            ["t"] = _clock.UtcNow.ToString("O"),
            ["sid"] = _sessionId,
            ["type"] = type,
        };
        if (fields != null)
        {
            var extra = JsonSerializer.SerializeToNode(fields) as JsonObject;
            if (extra != null)
                foreach (var kv in extra.ToList())
                {
                    if (kv.Value is null) continue;
                    extra.Remove(kv.Key);
                    node[kv.Key] = kv.Value;
                }
        }
        var line = node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
        var bytes = Encoding.UTF8.GetBytes(line);

        if (_currentPath == null || !File.Exists(_currentPath) || new FileInfo(_currentPath).Length + bytes.Length > _opt.MaxFileBytes)
        {
            _currentPath = NewFilePath();
            EnforceLimits();
        }
        using (var fs = new FileStream(_currentPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            fs.Write(bytes);

        if (++_writesSinceCheck >= 50)
        {
            _writesSinceCheck = 0;
            EnforceLimits();
        }
        Written?.Invoke(line.TrimEnd());
    }

    string NewFilePath()
    {
        var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(_dir, $"{FilePrefix}{stamp}.jsonl");
        for (int i = 1; File.Exists(path); i++) path = Path.Combine(_dir, $"{FilePrefix}{stamp}-{i}.jsonl");
        return path;
    }

    /// <summary>Delete files older than MaxDays, then oldest files until total size fits MaxTotalBytes.</summary>
    public void EnforceLimits()
    {
        var files = new DirectoryInfo(_dir).GetFiles(FilePrefix + "*.jsonl")
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        var cutoff = _clock.UtcNow.UtcDateTime.AddDays(-_opt.MaxDays);
        foreach (var f in files.ToList())
        {
            if (f.FullName == _currentPath) continue;
            if (f.LastWriteTimeUtc < cutoff || FileStamp(f.Name) is { } st && st < cutoff)
            {
                f.Delete();
                files.Remove(f);
            }
        }
        long total = files.Sum(f => f.Exists ? f.Length : 0);
        foreach (var f in files)
        {
            if (total <= _opt.MaxTotalBytes) break;
            if (f.FullName == _currentPath) continue;
            total -= f.Length;
            f.Delete();
        }
    }

    static DateTime? FileStamp(string name)
    {
        var s = name[FilePrefix.Length..];
        if (s.Length >= 15 && DateTime.TryParseExact(s[..15], "yyyyMMdd-HHmmss", null,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var d))
            return d;
        return null;
    }

    public void Dispose() => FlushRepeats();

    public static IEnumerable<JsonObject> ReadAll(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in new DirectoryInfo(dir).GetFiles(FilePrefix + "*.jsonl").OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            string[] lines;
            using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                lines = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var l in lines)
            {
                JsonObject? o = null;
                try { o = JsonNode.Parse(l) as JsonObject; } catch (JsonException) { }
                if (o != null) yield return o;
            }
        }
    }
}
