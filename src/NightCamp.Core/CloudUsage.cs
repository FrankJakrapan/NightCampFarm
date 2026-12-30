using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NightCamp.Core;

/// <summary>การใช้งานหนึ่งรายการของวันนี้ · Used null = Cloudflare ไม่ให้ค่านี้</summary>
public sealed record CloudUse(string Name, string Unit, double? Used, double Limit)
{
    public double? Left => Used is { } u ? Math.Max(0, Limit - u) : null;
    public double Share => Used is { } u ? Math.Clamp(u / Limit, 0, 1) : 0;
}

public sealed record CloudUsageRead(DateTimeOffset AtUtc, IReadOnlyList<CloudUse> Uses, string? Error)
{
    /// <summary>ลิมิตรายวันเริ่มนับใหม่เที่ยงคืน UTC</summary>
    public DateTimeOffset ResetsUtc => new(AtUtc.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
}

/// <summary>บัญชีกับ token ที่ใช้อ่านยอด · เก็บในเครื่องแยกจากค่าตั้ง บน Windows เข้ารหัสไว้ให้เปิดได้เฉพาะผู้ใช้คนนี้</summary>
public sealed record CloudAccount(string AccountId, string Token)
{
    sealed record Saved(string AccountId, string Secret, bool Protected);

    public bool Valid => AccountId.Length == 32 && AccountId.All(char.IsAsciiHexDigit) && Token.Length is >= 20 and <= 400 && Token.All(c => c is > ' ' and < (char)127);

    public static string PathNextTo(string statePath) => Path.Combine(Path.GetDirectoryName(statePath)!, "cloudflare.json");

    public static CloudAccount? Load(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is not { } s) return null;
            var raw = Convert.FromBase64String(s.Secret);
            if (s.Protected) { if (!OperatingSystem.IsWindows()) return null; raw = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser); }
            return new(s.AccountId, Encoding.UTF8.GetString(raw));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or CryptographicException) { return null; }
    }

    public bool Save(string path)
    {
        try
        {
            var raw = Encoding.UTF8.GetBytes(Token);
            bool win = OperatingSystem.IsWindows();
            if (OperatingSystem.IsWindows()) raw = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new Saved(AccountId, Convert.ToBase64String(raw), win)));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
    }

    public static void Forget(string path) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}

/// <summary>อ่านยอดใช้งานวันนี้ของทั้งบัญชีจาก Cloudflare GraphQL Analytics (อ่านอย่างเดียว) เทียบกับลิมิตแผนฟรี</summary>
public static class CloudUsage
{
    static readonly Uri Api = new("https://api.cloudflare.com/client/v4/graphql");

    /// <summary>ลิมิตแผนฟรีต่อวัน จากหน้าราคาของ Cloudflare (ธ.ค. 2026) · ถามแยกทีละค่า ช่องไหนอ่านไม่ได้ช่องอื่นยังใช้ได้</summary>
    static readonly (string Name, string Unit, double Limit, string Set, string Field)[] Metrics =
    [
        ("คำขอ Workers", "ครั้ง", 100_000, "workersInvocationsAdaptive", "requests"),
        ("คำขอ Durable Objects", "ครั้ง", 100_000, "durableObjectsInvocationsAdaptiveGroups", "requests"),
        ("เวลาทำงาน Durable Objects", "GB-s", 13_000, "durableObjectsPeriodicGroups", "duration"),
        ("แถวที่อ่าน", "แถว", 5_000_000, "durableObjectsPeriodicGroups", "rowsRead"),
        ("แถวที่เขียน", "แถว", 100_000, "durableObjectsPeriodicGroups", "rowsWritten"),
    ];

    public static async Task<CloudUsageRead> ReadAsync(CloudAccount a, DateTimeOffset now, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        if (!a.Valid) return new(now, [], "Account ID ต้องเป็นตัวอักษร a-f กับตัวเลขรวม 32 ตัว และต้องใส่ API token");
        using var http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 262_144 };
        var got = await Task.WhenAll(Metrics.Select(m => OneAsync(http, a, now, m, ct)));
        var bad = got.FirstOrDefault(g => g.Error != null).Error;
        return new(now, bad != null ? [] : [.. Metrics.Zip(got, (m, g) => new CloudUse(m.Name, m.Unit, g.Used, m.Limit))],
            bad ?? (got.All(g => g.Used == null) ? "Cloudflare ไม่ให้ค่าการใช้งานเลย · เช็กว่า token มีสิทธิ์ Account Analytics: Read ของบัญชีนี้" : null));
    }

    static async Task<(double? Used, string? Error)> OneAsync(HttpClient http, CloudAccount a, DateTimeOffset now, (string Name, string Unit, double Limit, string Set, string Field) m, CancellationToken ct)
    {
        // ไม่ใช้ปฏิทินของเครื่อง: Windows ภาษาไทยจะได้ปี พ.ศ.
        string At(string format) => now.UtcDateTime.ToString(format, CultureInfo.InvariantCulture);
        var day = At("yyyy-MM-dd");
        var filter = m.Set.StartsWith("workers", StringComparison.Ordinal) ? $"datetime_geq: \"{day}T00:00:00Z\", datetime_leq: \"{At("yyyy-MM-dd'T'HH:mm:ss")}Z\"" : $"date_geq: \"{day}\"";
        var query = $"query($account: string) {{ viewer {{ accounts(filter: {{accountTag: $account}}) {{ use: {m.Set}(limit: 1000, filter: {{{filter}}}) {{ sum {{ {m.Field} }} }} }} }} }}";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Api) { Content = new StringContent(JsonSerializer.Serialize(new { query, variables = new { account = a.AccountId } }), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a.Token);
            using var res = await http.SendAsync(req, ct);
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (null, "Cloudflare ไม่รับ token นี้ · เช็กว่ายังไม่หมดอายุและมีสิทธิ์ Account Analytics: Read");
            if (res.StatusCode == HttpStatusCode.TooManyRequests) return (null, "ถามถี่เกินไป รอสักครู่แล้วลองใหม่");
            if (!res.IsSuccessStatusCode) return (null, res.StatusCode == HttpStatusCode.BadRequest ? null : $"Cloudflare ตอบผิดปกติ ({(int)res.StatusCode})");
            return (Sum(await res.Content.ReadAsStringAsync(ct), m.Field), null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { return (null, "ต่อ Cloudflare ไม่ได้"); }
    }

    /// <summary>ผลรวมทุกแถว · ไม่มีแถวเลย = วันนี้ยังไม่ได้ใช้ (0) · มี error หรือไม่เห็นบัญชี = null</summary>
    static double? Sum(string json, string field)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0) return null;
            var accounts = doc.RootElement.GetProperty("data").GetProperty("viewer").GetProperty("accounts");
            return accounts.GetArrayLength() == 0 ? null : accounts[0].GetProperty("use").EnumerateArray().Sum(r => r.GetProperty("sum").GetProperty(field).GetDouble());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }
}
