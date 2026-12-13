using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NightCamp.Core;

/// <summary>เวอร์ชันที่ปล่อยบน GitHub · SetupUrl/Sha256 ว่าง = ไม่มีตัวติดตั้งที่ตรวจได้ (ให้ไปโหลดเองที่หน้า Release)</summary>
public sealed record ReleaseInfo(Version Version, string Topic, string Notes, string? SetupUrl, long Size, string? Sha256)
{
    public bool CanInstall => SetupUrl != null && Sha256 != null && Size > 0;
    public string PageUrl => $"{Updates.Repo}/releases/tag/v{Version}";
}

/// <summary>อัปเดตแอปจาก GitHub Releases: ดูเวอร์ชันล่าสุด โหลดตัวติดตั้ง ตรวจรหัสไฟล์ แล้วให้ตัวติดตั้งลงทับแบบเงียบ</summary>
public static partial class Updates
{
    public const string Repo = "https://github.com/FrankJakrapan/NightCampFarm";
    public const string LatestUrl = "https://api.github.com/repos/FrankJakrapan/NightCampFarm/releases/latest";
    /// <summary>โฟลเดอร์ย่อยของชุดที่สอง (ตรงกับ installer/NightCampFarm.iss)</summary>
    public const string SecondDir = "ID2";
    const long MaxSize = 500L * 1024 * 1024;

    [GeneratedRegex(@"^NightCampFarm-Setup-v[\d.]+\.exe$")] private static partial Regex SetupName();
    [GeneratedRegex(@"^sha256:([0-9a-fA-F]{64})$")] private static partial Regex Digest();

    public static HttpClient NewClient(HttpMessageHandler? handler = null)
    {
        var http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = Timeout.InfiniteTimeSpan; // ไฟล์ใหญ่ เน็ตช้า: จำกัดเวลาเป็นช่วงที่เงียบไปแทน
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NightCampFarm", null)); // GitHub ไม่ตอบถ้าไม่ระบุชื่อโปรแกรม
        return http;
    }

    /// <summary>อ่านคำตอบของ GitHub · null = ไม่ใช่เวอร์ชันที่ใช้ได้ (ร่าง ตัวทดลอง หรือแท็กไม่ใช่เลขเวอร์ชัน)</summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) return null;
        var tag = r.GetProperty("tag_name").GetString() ?? "";
        if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var ver)) return null;
        var topic = Text(r, "name");
        if (topic.StartsWith(tag, StringComparison.Ordinal)) topic = topic[tag.Length..].TrimStart(' ', '-');
        string? url = null, sha = null;
        long size = 0;
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            if (!SetupName().IsMatch(Text(a, "name"))) continue;
            var u = Text(a, "browser_download_url");
            // รับเฉพาะไฟล์ในหน้า Release ของโปรเจกต์นี้
            if (!u.StartsWith($"{Repo}/releases/download/{tag}/", StringComparison.Ordinal)) continue;
            url = u;
            size = a.GetProperty("size").GetInt64();
            sha = Digest().Match(Text(a, "digest")) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;
            break;
        }
        return new(ver, topic.Trim(), Text(r, "body").Replace("\r\n", "\n").Trim(), url, size, sha);

        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    }

    /// <summary>เทียบแค่ 3 ตัวแรก (1.4.1 กับ 1.4.1.0 = เวอร์ชันเดียวกัน)</summary>
    public static bool IsNewer(Version latest, Version current)
    {
        static (int, int, int) Key(Version v) => (v.Major, v.Minor, Math.Max(0, v.Build));
        return Key(latest).CompareTo(Key(current)) > 0;
    }

    public static async Task<ReleaseInfo?> LatestAsync(HttpClient http, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        return Parse(await http.GetStringAsync(LatestUrl, limit.Token));
    }

    /// <summary>
    /// โหลดตัวติดตั้งลง dir แล้วคืนที่อยู่ไฟล์ · ขนาดหรือรหัส SHA-256 ไม่ตรงกับที่ GitHub บอก = ลบทิ้งและ throw (ไม่มีทางได้ไฟล์ที่ไม่ผ่านการตรวจ)
    /// เน็ตเงียบไปเกิน 60 วิ = เลิก
    /// </summary>
    public static async Task<string> DownloadAsync(HttpClient http, ReleaseInfo rel, string dir, Action<double>? progress, CancellationToken ct)
    {
        if (!rel.CanInstall || rel.Size > MaxSize) throw new InvalidDataException("เวอร์ชันนี้ไม่มีตัวติดตั้งที่ตรวจสอบได้");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"NightCampFarm-Setup-v{rel.Version}.exe");
        var part = path + ".part";
        try
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(TimeSpan.FromSeconds(60));
            using var resp = await http.GetAsync(rel.SetupUrl, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            resp.EnsureSuccessStatusCode();
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long got = 0;
            await using (var from = await resp.Content.ReadAsStreamAsync(quiet.Token))
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[81920];
                int n;
                while ((n = await from.ReadAsync(buf, quiet.Token)) > 0)
                {
                    quiet.CancelAfter(TimeSpan.FromSeconds(60));
                    got += n;
                    if (got > rel.Size) break;
                    sha.AppendData(buf, 0, n);
                    await to.WriteAsync(buf.AsMemory(0, n), quiet.Token);
                    progress?.Invoke(100.0 * got / rel.Size);
                }
            }
            if (got != rel.Size) throw new InvalidDataException("ไฟล์ที่โหลดมาขนาดไม่ตรง");
            if (Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant() != rel.Sha256) throw new InvalidDataException("ไฟล์ที่โหลดมาไม่ตรงกับที่ปล่อยไว้บน GitHub");
            File.Move(part, path, overwrite: true);
            return path;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("เน็ตเงียบไปนานเกิน 1 นาที"); }
        finally { try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>โฟลเดอร์ที่ตัวติดตั้งลงไว้ (มี unins000.exe) · แอปชุดที่สองอยู่ใน ID2 ข้างใน · null = ไม่ได้ลงจากตัวติดตั้ง (ก๊อปไฟล์มาเอง)</summary>
    public static string? InstallDir(string appDir)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir));
        if (File.Exists(Path.Combine(dir, "unins000.exe"))) return dir;
        return string.Equals(Path.GetFileName(dir), SecondDir, StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(dir) is { } up
            && File.Exists(Path.Combine(up, "unins000.exe")) ? up : null;
    }

    /// <summary>คำสั่งให้ตัวติดตั้งลงทับที่เดิมแบบมีแค่หน้าต่างความคืบหน้า แล้วเปิดชุดที่เคยเปิดอยู่กลับมา (main/second)</summary>
    public static IReadOnlyList<string> SetupArgs(string installDir, bool openMain, bool openSecond) =>
    [
        "/SILENT", "/NORESTART", $"/DIR={installDir}",
        "/OPENAFTER=" + string.Join('+', new[] { openMain ? "main" : null, openSecond ? "second" : null }.Where(x => x != null)),
    ];
}
