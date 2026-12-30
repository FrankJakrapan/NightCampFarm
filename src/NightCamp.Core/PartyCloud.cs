using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NightCamp.Core;

/// <summary>
/// ห้องปาร์ตี้ข้ามเครื่องบน Cloudflare (โค้ดเซิร์ฟเวอร์อยู่ที่ server/party): หัวตี้ส่งสถานะล่าสุดขึ้นห้อง ลูกตี้มาอ่าน
/// ทำงานเบื้องหลังแยกจากรอบของบอท เน็ตช้าหรือเซิร์ฟเวอร์ล่มจึงไม่ทำให้การฟาร์มสะดุด
/// รหัสลูกตี้คำนวณจากรหัสหัวตี้ทางเดียว: คนที่มีรหัสลูกตี้อ่านได้อย่างเดียว ส่งแทนหัวตี้ไม่ได้
/// </summary>
public sealed class PartyCloud : IAsyncDisposable
{
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(30), PollEvery = TimeSpan.FromSeconds(10), RetryAfter = TimeSpan.FromSeconds(30);
    static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);
    const int MaxReply = 8192;

    /// <summary>สถานะที่ส่งขึ้นเน็ต: มีเท่านี้ ไม่มี log ของ หรือค่าตั้งอื่น</summary>
    sealed record Wire(string Character, string? Channel, WireMap? Target, string? Map, string? MapId, bool Farming, bool AtCamp, bool Boss, bool Running);
    sealed record WireMap(string? Region, string Name, string? Id);
    sealed record Reply(Wire? State, long AgeMs);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly AppSettings _s;
    readonly IClock _clock;
    readonly HttpClient _http;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    Task? _loop;

    PartyLeaderState? _pending, _sent, _leader;
    DateTimeOffset _sentAt, _nextAt;
    string? _room;
    bool _offline, _answered;

    public PartyCloud(AppSettings s, IClock clock, HttpMessageHandler? handler = null)
    {
        (_s, _clock) = (s, clock);
        _http = NewClient(handler);
    }

    static HttpClient NewClient(HttpMessageHandler? handler) => new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxReply };

    /// <summary>ตั้งให้เชื่อมข้ามเครื่องอยู่ไหม</summary>
    public bool On => _s.PartyCloudOn && _s.PartySync != PartySyncMode.Off;
    /// <summary>ถามเซิร์ฟเวอร์ได้คำตอบแล้วอย่างน้อยหนึ่งครั้ง (หรือรู้แล้วว่าต่อไม่ได้)</summary>
    public bool Answered { get { lock (_gate) return _answered; } }
    /// <summary>ผลล่าสุดเป็นข้อความ · ว่าง = ยังไม่ได้เชื่อม</summary>
    public string Status { get; private set; } = "";

    // ---------- รหัสห้อง ----------

    public static string NewLeaderKey() => B64(RandomNumberGenerator.GetBytes(32));
    static string FollowerKey(string leaderKey) => B64(SHA256.HashData(Encoding.UTF8.GetBytes("duo-room:" + leaderKey)));
    static string B64(byte[] b) => Convert.ToBase64String(b).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    static bool IsKey(string? k) => k is { Length: 43 } && k.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>ที่อยู่เซิร์ฟเวอร์ที่ใช้ได้ · ต้องเป็น https (ยกเว้นลองในเครื่องตัวเอง) · null = ใช้ไม่ได้</summary>
    public static Uri? ServerOf(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length > 0 && !text.Contains("://")) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var u) && u.UserInfo == "" && (u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback)) ? new Uri(u.GetLeftPart(UriPartial.Authority)) : null;
    }

    /// <summary>รหัสห้องบรรทัดเดียวที่ส่งให้เพื่อน: ที่อยู่เซิร์ฟเวอร์กับรหัสลูกตี้ · null = ยังตั้งไม่ครบ</summary>
    public static string? InviteOf(string? server, string? leaderKey) =>
        ServerOf(server) is { } u && IsKey(leaderKey) ? $"{u.GetLeftPart(UriPartial.Authority)}/#{FollowerKey(leaderKey!)}" : null;

    public static (Uri Server, string Key)? ParseInvite(string? invite)
    {
        var parts = (invite ?? "").Trim().Split('#');
        return parts.Length == 2 && IsKey(parts[1]) && ServerOf(parts[0]) is { } u ? (u, parts[1]) : null;
    }

    // ---------- ฝั่งบอท (ไม่รอเน็ต) ----------

    public void Publish(PartyLeaderState state) { if (On) lock (_gate) _pending = state; }

    public void MarkStopped(DateTimeOffset now)
    {
        lock (_gate) if (_pending is { Running: true } p) _pending = p with { Running = false, Farming = false, UpdatedUtc = now };
    }

    /// <summary>หัวตี้ที่ต้องตาม · หัวตี้หยุดหรือเงียบเกิน 3 นาที = null · ต่อเซิร์ฟเวอร์ไม่ได้ = ยึดสถานะล่าสุดที่รู้ไว้ก่อน</summary>
    public PartyLeaderState? GetLeader(DateTimeOffset now)
    {
        lock (_gate) return _leader is { Running: true } l && (_offline || now - l.UpdatedUtc <= StaleAfter) ? l : null;
    }

    // ---------- เบื้องหลัง ----------

    public void Start() => _loop ??= Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try { await StepAsync(_stop.Token); await Task.Delay(1000, _stop.Token); }
            catch (OperationCanceledException) { }
        }
    });

    public async Task StepAsync(CancellationToken ct)
    {
        if (!On) { lock (_gate) { _leader = null; _room = null; _answered = false; } Status = ""; return; }
        bool lead = _s.PartySync == PartySyncMode.Leader;
        (Uri Server, string Key)? room = lead ? (ServerOf(_s.PartyCloudServer) is { } u && IsKey(_s.PartyCloudKey) ? (u, _s.PartyCloudKey) : null) : ParseInvite(_s.PartyCloudInvite);
        if (room is not { } r)
        {
            lock (_gate) { _leader = null; _room = null; _answered = true; }
            Status = lead ? "ยังไม่ได้สร้างห้อง" : "ยังไม่ได้ใส่รหัสห้อง หรือรหัสไม่ครบ";
            return;
        }
        var now = _clock.UtcNow;
        PartyLeaderState? put;
        lock (_gate)
        {
            var id = $"{lead}|{r.Server}|{r.Key}";
            if (_room != id) { _room = id; _leader = _sent = null; _nextAt = default; _offline = _answered = false; }
            if (now < _nextAt) return;
            put = _pending;
            if (lead && (put == null || put.UpdatedUtc == _sent?.UpdatedUtc || (Same(put, _sent) && now - _sentAt < Heartbeat))) return;
        }
        try
        {
            using var req = new HttpRequestMessage(lead ? HttpMethod.Put : HttpMethod.Get, new Uri(r.Server, "/v1/room"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", r.Key);
            if (lead) req.Content = new StringContent(JsonSerializer.Serialize(ToWire(put!), Json), Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req, ct);
            if (lead)
            {
                if (!res.IsSuccessStatusCode) { Failed(now, res.StatusCode); return; }
                lock (_gate) { _sent = put; _sentAt = now; _offline = false; _answered = true; }
                Status = put!.Running ? "ส่งแมปและ CH ให้ลูกตี้อยู่" : "บอกลูกตี้แล้วว่าหยุดฟาร์ม";
                return;
            }
            var found = res.StatusCode == HttpStatusCode.NotFound ? new Reply(null, 0) : null;
            if (found == null)
            {
                if (!res.IsSuccessStatusCode) { Failed(now, res.StatusCode); return; }
                found = JsonSerializer.Deserialize<Reply>(await res.Content.ReadAsStringAsync(ct), Json);
            }
            // อายุมาจากนาฬิกาของเซิร์ฟเวอร์: นาฬิกาสองเครื่องไม่ตรงกันก็ไม่เพี้ยน
            var got = found?.State is { Character.Length: > 0 } w ? FromWire(w, now - TimeSpan.FromMilliseconds(Math.Clamp(found.AgeMs, 0, 7 * 86400_000L))) : null;
            lock (_gate) { _leader = got; _offline = false; _answered = true; _nextAt = now + PollEvery; }
            Status = got == null ? "เชื่อมห้องได้ · หัวตี้ยังไม่เคยส่งสถานะ"
                : GetLeader(now) == null ? $"เชื่อมห้องได้ · {got.Character} หยุดฟาร์มหรือหลุดอยู่"
                : $"ตาม {got.Character} · {got.TargetMap?.Name ?? got.CurrentMap}" + (got.Channel is { Length: > 0 } ch ? $" CH {ch}" : "");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) { Failed(now, null); }
    }

    void Failed(DateTimeOffset now, HttpStatusCode? code)
    {
        lock (_gate) { _offline = true; _answered = true; _nextAt = now + (code == HttpStatusCode.TooManyRequests ? 2 * RetryAfter : RetryAfter); }
        Status = Why(code) + (_s.PartySync == PartySyncMode.Follower && _leader != null ? " · ฟาร์มแมปล่าสุดที่รู้ไปก่อน" : " · จะลองใหม่เอง");
    }

    static string Why(HttpStatusCode? code) => code switch
    {
        null => "ต่อเซิร์ฟเวอร์ห้องไม่ได้",
        HttpStatusCode.Unauthorized => "เซิร์ฟเวอร์ไม่รับรหัสห้องนี้",
        HttpStatusCode.TooManyRequests => "เซิร์ฟเวอร์รับไม่ทันหรือโควตาวันนี้หมด",
        _ => $"เซิร์ฟเวอร์ห้องตอบผิดปกติ ({(int)code})",
    };

    /// <summary>ลองเชื่อมจากหน้าตั้งค่า: อ่านอย่างเดียว ไม่ส่งอะไรขึ้นห้อง</summary>
    public static async Task<(bool Ok, string Text)> TestAsync(string? invite, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        if (ParseInvite(invite) is not { } r) return (false, "ที่อยู่เซิร์ฟเวอร์หรือรหัสห้องไม่ถูกต้อง");
        try
        {
            using var http = NewClient(handler);
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(r.Server, "/v1/room"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", r.Key);
            using var res = await http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (res.StatusCode == HttpStatusCode.NotFound) return body.Contains("no_state") ? (true, "เชื่อมได้ · หัวตี้ยังไม่ได้เริ่มฟาร์ม") : (false, "ที่อยู่นี้ไม่ใช่เซิร์ฟเวอร์ห้องปาร์ตี้");
            if (!res.IsSuccessStatusCode) return (false, Why(res.StatusCode));
            return JsonSerializer.Deserialize<Reply>(body, Json) is { State: { } s } f ? (true, $"เชื่อมได้ · เห็นหัวตี้ {s.Character} เมื่อ {Math.Max(0, f.AgeMs) / 1000:N0} วินาทีก่อน") : (false, Why(res.StatusCode));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException) { return (false, Why(null)); }
    }

    static bool Same(PartyLeaderState a, PartyLeaderState? b) => b != null && ToWire(a) == ToWire(b);

    static Wire ToWire(PartyLeaderState s) => new(s.Character, s.Channel, s.TargetMap is { } t ? new(t.Region, t.Name, t.Id) : null, s.CurrentMap, s.CurrentMapId, s.Farming, s.AtCamp, s.BossHunting, s.Running);

    static PartyLeaderState FromWire(Wire w, DateTimeOffset at) => new(w.Character, w.Channel, w.Target is { Name.Length: > 0 } t ? new MapRef { Region = t.Region ?? "", Name = t.Name, Id = t.Id } : null,
        w.Map, w.MapId, w.Farming, w.AtCamp, w.Boss, w.Running, at);

    /// <summary>หยุด: บอกลูกตี้ว่าหัวตี้หยุดแล้วก่อนปิด (รอไม่เกิน 3 วินาที)</summary>
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_loop != null) await _loop;
        if (On && _s.PartySync == PartySyncMode.Leader && _pending is { Running: false })
            try { using var last = new CancellationTokenSource(TimeSpan.FromSeconds(3)); _nextAt = default; await StepAsync(last.Token); } catch (OperationCanceledException) { }
        _http.Dispose();
        _stop.Dispose();
    }
}
