using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NightCamp.Cdp;

public interface ICdp
{
    Task<JsonElement> SendAsync(string method, object? parameters, CancellationToken ct);
}

public sealed class CdpException(string message) : Exception(message);

/// <summary>Minimal Chrome DevTools Protocol client over one page target websocket.</summary>
public sealed class CdpConnection : ICdp, IAsyncDisposable
{
    readonly ClientWebSocket _ws = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _waiting = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    readonly CancellationTokenSource _life = new();
    int _nextId;
    Task? _recv;

    // CDP rejects explicit nulls ("Invalid parameters"), so optional fields are left out.
    static readonly JsonSerializerOptions SendJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public bool IsOpen => _ws.State == WebSocketState.Open;

    public async Task ConnectAsync(Uri wsUrl, CancellationToken ct)
    {
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        await _ws.ConnectAsync(wsUrl, ct);
        _recv = Task.Run(ReceiveLoop);
    }

    public async Task<JsonElement> SendAsync(string method, object? parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = tcs;
        var msg = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters ?? new { } }, SendJson);
        await _sendLock.WaitAsync(ct);
        try { await _ws.SendAsync(msg, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using (timeout.Token.Register(() => tcs.TrySetCanceled()))
        {
            try { return await tcs.Task; }
            finally { _waiting.TryRemove(id, out _); }
        }
    }

    async Task ReceiveLoop()
    {
        var buf = new byte[1 << 16];
        var ms = new MemoryStream();
        try
        {
            while (_ws.State == WebSocketState.Open && !_life.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult r;
                do
                {
                    r = await _ws.ReceiveAsync(buf, _life.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                using var doc = JsonDocument.Parse(ms.ToArray());
                var root = doc.RootElement;
                if (!root.TryGetProperty("id", out var idEl)) continue; // events are ignored
                if (!_waiting.TryGetValue(idEl.GetInt32(), out var tcs)) continue;
                if (root.TryGetProperty("error", out var err))
                    tcs.TrySetException(new CdpException(err.GetProperty("message").GetString() ?? "CDP error"));
                else
                    tcs.TrySetResult(root.TryGetProperty("result", out var res) ? res.Clone() : default);
            }
        }
        catch (Exception) { }
        finally
        {
            foreach (var t in _waiting.Values) t.TrySetException(new CdpException("การเชื่อมต่อกับ Edge ขาด"));
        }
    }

    public async ValueTask DisposeAsync()
    {
        _life.Cancel();
        try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
        _ws.Dispose();
    }
}

/// <summary>ใครเปิดพอร์ตนี้อยู่: ว่าง · เบราว์เซอร์ของแอปชุดนี้ · ของคนอื่น (แอปอีกชุดหรือโปรแกรมอื่น) · เช็กไม่ได้</summary>
public enum PortOwner { Free, Ours, Other, Unknown }

/// <summary>Starts (or attaches to) a dedicated Edge profile with remote debugging and finds the game tab.</summary>
public static class EdgeLauncher
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public static string DefaultProfileDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NightCampMonitor", "EdgeProfile");

    /// <summary>เบราว์เซอร์ที่ใช้เปิดเกม: "chrome" (Chrome/Chromium) หรือ "edge" (อย่างอื่นทั้งหมด)</summary>
    public static string KindOf(string? path)
    {
        var name = Path.GetFileName((path ?? "").Replace('\\', '/'));
        return name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase)
            || name.Equals("google-chrome", StringComparison.OrdinalIgnoreCase)
            || name.Equals("google-chrome-stable", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Chromium", StringComparison.OrdinalIgnoreCase)
            || name.Equals("chromium", StringComparison.OrdinalIgnoreCase)
            || name.Equals("chromium-browser", StringComparison.OrdinalIgnoreCase)
            ? "chrome" : "edge";
    }

    static string? OnPath(params string[] names)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in names)
            {
                var full = Path.Combine(dir, name);
                if (File.Exists(full)) return full;
            }
        return null;
    }

    /// <summary>ที่ติดตั้งปกติของ Edge / Chrome ในเครื่องนี้ · null = ไม่ได้ติดตั้ง</summary>
    public static string? FindBrowser(string kind)
    {
        if (OperatingSystem.IsWindows())
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                   pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                   local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] paths = kind == "chrome"
                ? [Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"), Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"), Path.Combine(local, @"Google\Chrome\Application\chrome.exe")]
                : [Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"), Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe")];
            return paths.FirstOrDefault(File.Exists);
        }
        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] mac = kind == "chrome"
                ? [
                    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                    Path.Combine(home, "Applications/Google Chrome.app/Contents/MacOS/Google Chrome"),
                    "/Applications/Chromium.app/Contents/MacOS/Chromium",
                    Path.Combine(home, "Applications/Chromium.app/Contents/MacOS/Chromium"),
                ]
                : [
                    "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
                    Path.Combine(home, "Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"),
                ];
            return mac.FirstOrDefault(File.Exists) ?? (kind == "chrome" ? OnPath("google-chrome", "chromium") : OnPath("microsoft-edge"));
        }
        // Linux: หาใน PATH ก่อน แล้วค่อยดูที่ติดตั้งแบบแพ็กเกจ
        return kind == "chrome"
            ? OnPath("google-chrome", "google-chrome-stable", "chromium", "chromium-browser")
              ?? new[] { "/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/usr/bin/chromium", "/usr/bin/chromium-browser", "/snap/bin/chromium" }.FirstOrDefault(File.Exists)
            : OnPath("microsoft-edge", "microsoft-edge-stable")
              ?? new[] { "/usr/bin/microsoft-edge", "/usr/bin/microsoft-edge-stable", "/opt/microsoft/msedge/msedge" }.FirstOrDefault(File.Exists)
              ?? FindBrowser("chrome");
    }

    /// <summary>ที่อยู่ที่ตั้งไว้ไม่มีไฟล์ (เช่น เครื่องอื่น): หา Edge หรือ Chrome ในที่ติดตั้งปกติ</summary>
    static string? FindBrowser() => FindBrowser("edge") ?? FindBrowser("chrome");

    /// <summary>
    /// พอร์ตที่ไม่มีโปรแกรมไหนเปิดฟังอยู่ (รวมถึงเบราว์เซอร์ของแอปอื่น) เริ่มไล่จาก start
    /// ใช้ตอนเครื่องใหม่ / ตอนพอร์ตเดิมถูกโปรแกรมอื่นจอง: ผู้ใช้ไม่ต้องรู้จักพอร์ตเลย
    /// </summary>
    public static int PickFreePort(int start)
    {
        for (int port = start; port < start + 200; port++)
            if (CanBind(port)) return port;
        return start;
    }

    /// <summary>พอร์ตนี้ว่างให้เบราว์เซอร์ของเราใช้ไหม (ยังไม่มีโปรแกรมอื่นเปิดฟังอยู่)</summary>
    public static bool CanBind(int port)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch (System.Net.Sockets.SocketException) { return false; }
    }

    public static async Task<bool> IsUpAsync(int port, CancellationToken ct)
    {
        try { return (await Http.GetAsync($"http://127.0.0.1:{port}/json/version", ct)).IsSuccessStatusCode; }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    /// <summary>โฟลเดอร์โปรไฟล์จากคำสั่งที่เปิดเบราว์เซอร์ (--user-data-dir) · null = ไม่ได้ระบุ</summary>
    public static string? ProfileOf(string? commandLine)
    {
        var m = System.Text.RegularExpressions.Regex.Match(commandLine ?? "",
            "\"--user-data-dir=(?<p>[^\"]*)\"|--user-data-dir=\"(?<p>[^\"]*)\"|--user-data-dir='(?<p>[^']*)'|--user-data-dir=(?<p>.+?)(?=\\s+--|$)");
        return m.Success && m.Groups["p"].Value.Trim() is { Length: > 0 } p ? p : null;
    }

    public static bool SameFolder(string a, string b)
    {
        static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Replace('\\', Path.DirectorySeparatorChar)));
        bool windowsStyle = OperatingSystem.IsWindows()
            || System.Text.RegularExpressions.Regex.IsMatch(a, @"^[A-Za-z]:") || System.Text.RegularExpressions.Regex.IsMatch(b, @"^[A-Za-z]:");
        return string.Equals(Norm(a), Norm(b), windowsStyle ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// พอร์ตนี้เป็นเบราว์เซอร์ของแอปชุดนี้ไหม (เทียบโฟลเดอร์โปรไฟล์ที่เบราว์เซอร์ใช้อยู่จริง)
    /// เปิดแอป 2 ชุดคนละไอดีแล้วตั้งพอร์ตตรงกัน (เช่นก๊อปโฟลเดอร์ไปทั้งก้อน) ต้องไม่ไปเกาะเกมของอีกชุดแล้วสั่งผิดตัว
    /// </summary>
    public static async Task<PortOwner> OwnerAsync(int port, string profileDir, CancellationToken ct)
    {
        if (!await IsUpAsync(port, ct)) return CanBind(port) ? PortOwner.Free : PortOwner.Other;
        for (int i = 0; i < 3; i++)
        {
            if (await SystemInfoAsync(port, ct) is { } info && info.TryGetProperty("commandLine", out var cl))
                return ProfileOf(cl.GetString()) is { } p && SameFolder(p, profileDir) ? PortOwner.Ours : PortOwner.Other;
            await Task.Delay(500, ct);
        }
        return PortOwner.Unknown;
    }

    const string UnknownOwner = "เช็กไม่ได้ว่าหน้าต่างเกมที่เปิดอยู่เป็นของแอปชุดนี้ · ปิดหน้าต่างเกมแล้วเริ่มใหม่";

    /// <summary>พอร์ตที่ตั้งไว้เป็นของคนอื่น → ย้ายไปพอร์ตว่าง (คืน true = เปลี่ยนแล้ว ต้องบันทึกการตั้งค่า)</summary>
    public static async Task<bool> EnsureOwnPortAsync(NightCamp.Core.AppSettings s, string profileDir, int seed, CancellationToken ct)
    {
        switch (await OwnerAsync(s.CdpPort, profileDir, ct))
        {
            case PortOwner.Unknown: throw new CdpException(UnknownOwner);
            case PortOwner.Other: s.CdpPort = PickFreePort(seed); return true;
            default: return false;
        }
    }

    public static async Task EnsureStartedAsync(string edgePath, int port, string profileDir, string url, string? gpuChoice, CancellationToken ct)
    {
        switch (await OwnerAsync(port, profileDir, ct))
        {
            case PortOwner.Ours: return;
            case PortOwner.Unknown: throw new CdpException(UnknownOwner);
            case PortOwner.Other: throw new CdpException("ช่องเชื่อมเบราว์เซอร์ถูกแอปอีกชุดหรือโปรแกรมอื่นใช้อยู่ · กดหยุดแล้วเริ่มใหม่ แอปจะเลือกช่องใหม่ให้");
        }
        if (!File.Exists(edgePath)) edgePath = FindBrowser() ?? throw new CdpException($"ไม่พบเบราว์เซอร์ที่ {edgePath} (ติดตั้ง Edge หรือ Chrome หรือแก้ที่อยู่ในหน้าตั้งค่า)");
        Directory.CreateDirectory(profileDir);
        var psi = new ProcessStartInfo(edgePath) { UseShellExecute = false };
        foreach (var a in new[]
                 {
                     $"--remote-debugging-port={port}", $"--user-data-dir={profileDir}", "--no-first-run", "--lang=th",
                     "--disable-background-timer-throttling", "--disable-renderer-backgrounding",
                     "--disable-backgrounding-occluded-windows", "--window-size=1280,860", url,
                 })
            psi.ArgumentList.Add(a);
        // ระบุการ์ดจอเฉพาะหน้าต่างเกมนี้ (ไม่แก้ค่ากราฟิกของ Windows ซึ่งจะมีผลกับเบราว์เซอร์ที่ใช้ปกติด้วย)
        if (GpuList.Resolve(GpuList.Read(), gpuChoice) is { } gpu) psi.ArgumentList.Add($"--use-adapter-luid={gpu.Luid}");
        Process.Start(psi);
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(500, ct);
            if (await IsUpAsync(port, ct)) return;
        }
        throw new CdpException("เปิดเบราว์เซอร์แบบ remote debugging ไม่สำเร็จ");
    }

    /// <summary>การ์ดจอที่เบราว์เซอร์ที่พอร์ตนี้ใช้วาดจริง (ข้อความจากตัวเบราว์เซอร์) · null = อ่านไม่ได้</summary>
    public static async Task<string?> ActiveGpuAsync(int port, CancellationToken ct) =>
        await SystemInfoAsync(port, ct) is { } info && info.GetProperty("gpu").TryGetProperty("auxAttributes", out var aux) && aux.TryGetProperty("glRenderer", out var r) ? r.GetString() : null;

    /// <summary>ข้อมูลที่เบราว์เซอร์บอกเกี่ยวกับตัวเอง (การ์ดจอ คำสั่งที่ใช้เปิด) · null = อ่านไม่ได้</summary>
    static async Task<JsonElement?> SystemInfoAsync(int port, CancellationToken ct)
    {
        try
        {
            var ver = await Http.GetFromJsonAsync<JsonObject>($"http://127.0.0.1:{port}/json/version", ct);
            if (ver?["webSocketDebuggerUrl"]?.GetValue<string>() is not { } ws) return null;
            await using var conn = new CdpConnection();
            await conn.ConnectAsync(new Uri(ws), ct);
            return await conn.SendAsync("SystemInfo.getInfo", null, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>
    /// ปิดเบราว์เซอร์ที่พอร์ตนี้แบบปกติ (Browser.close ทางช่องของตัวเบราว์เซอร์ = บันทึกข้อมูลเว็บ/ล็อกอินลงโปรไฟล์ก่อนปิด)
    /// แล้วรอจนพอร์ตปิด · ปิดไม่ลงใน 20 วิ = ปิดโปรเซสหลักของเบราว์เซอร์ตัวนั้นทิ้ง (เฉพาะตัวที่เปิดพอร์ตนี้ ไม่แตะ Edge ตัวอื่น)
    /// </summary>
    public static async Task<bool> CloseAsync(int port, CancellationToken ct)
    {
        if (!await IsUpAsync(port, ct)) return true;
        int? pid = null;
        try
        {
            var ver = await Http.GetFromJsonAsync<JsonObject>($"http://127.0.0.1:{port}/json/version", ct);
            var ws = ver?["webSocketDebuggerUrl"]?.GetValue<string>() ?? throw new CdpException("ไม่เห็นช่องเชื่อมของเบราว์เซอร์");
            await using var conn = new CdpConnection();
            await conn.ConnectAsync(new Uri(ws), ct);
            try
            {
                var info = await conn.SendAsync("SystemInfo.getProcessInfo", null, ct);
                foreach (var p in info.GetProperty("processInfo").EnumerateArray())
                    if (p.GetProperty("type").GetString() == "browser") pid = p.GetProperty("id").GetInt32();
            }
            catch (CdpException) { }
            // ตอบกลับหรือไม่ก็ได้ (บางทีปิดช่องไปก่อนตอบ)
            try { await conn.SendAsync("Browser.close", null, ct).WaitAsync(TimeSpan.FromSeconds(5), ct); }
            catch (Exception ex) when (ex is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException) { }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is CdpException or HttpRequestException or System.Net.WebSockets.WebSocketException or JsonException) { }
        for (int i = 0; i < 40; i++)
        {
            if (!await IsUpAsync(port, ct)) return true;
            await Task.Delay(500, ct);
        }
        if (pid is not { } id) return false;
        try { using var p = Process.GetProcessById(id); p.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        for (int i = 0; i < 20; i++)
        {
            if (!await IsUpAsync(port, ct)) return true;
            await Task.Delay(500, ct);
        }
        return false;
    }

    /// <summary>ดึงแท็บเกมขึ้นมาหน้าสุด (โฟกัสหน้าต่างเบราว์เซอร์ด้วย)</summary>
    public static async Task ActivateAsync(int port, Uri tabWs, CancellationToken ct)
    {
        var id = tabWs.Segments[^1];
        try { await Http.GetAsync($"http://127.0.0.1:{port}/json/activate/{id}", ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
    }

    public static async Task<Uri> FindGameTabAsync(int port, string url, CancellationToken ct)
    {
        var host = new Uri(url).Host;
        for (int i = 0; i < 2; i++)
        {
            var list = await Http.GetFromJsonAsync<JsonArray>($"http://127.0.0.1:{port}/json/list", ct) ?? [];
            foreach (var t in list)
            {
                if (t?["type"]?.GetValue<string>() != "page") continue;
                var u = t["url"]?.GetValue<string>() ?? "";
                // เทียบที่โดเมนของแท็บ (แท็บค้นหาเว็บที่มีคำว่า nightcamp ใน URL ไม่ใช่หน้าเกม)
                var h = Uri.TryCreate(u, UriKind.Absolute, out var tu) ? tu.Host : "";
                if (h == host || h.EndsWith("nightcamp.app", StringComparison.OrdinalIgnoreCase))
                    return new Uri(t["webSocketDebuggerUrl"]!.GetValue<string>());
            }
            var req = new HttpRequestMessage(HttpMethod.Put, $"http://127.0.0.1:{port}/json/new?{url}");
            await Http.SendAsync(req, ct);
            await Task.Delay(1500, ct);
        }
        throw new CdpException("ไม่พบแท็บเกมใน Edge");
    }
}
