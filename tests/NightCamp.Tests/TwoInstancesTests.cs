using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>เปิดแอป 2 ชุดคนละไอดี: ต้องไม่เกาะเบราว์เซอร์เกมของอีกชุด</summary>
public class TwoInstancesTests
{
    const string Mine = @"C:\Games\NightCamp 1\data\EdgeProfile", Theirs = @"C:\Games\NightCamp 2\data\EdgeProfile";

    [Theory]
    [InlineData(@"""C:\Edge\msedge.exe"" --remote-debugging-port=9485 --user-data-dir=""C:\My Games\ไอดี 2\EdgeProfile"" --no-first-run", @"C:\My Games\ไอดี 2\EdgeProfile")]
    [InlineData(@"msedge.exe ""--user-data-dir=C:\My Games\EdgeProfile"" --no-first-run", @"C:\My Games\EdgeProfile")]
    [InlineData(@"msedge.exe --user-data-dir=D:\NC\EdgeProfile --no-first-run", @"D:\NC\EdgeProfile")]
    [InlineData(@"msedge.exe --no-first-run", null)]
    [InlineData(null, null)]
    public void ProfileOf_ReadsTheFolderFromTheCommandLine(string? cmd, string? want) => Assert.Equal(want, EdgeLauncher.ProfileOf(cmd));

    [Fact]
    public void SameFolder_IgnoresCaseSlashesAndTrailingSeparator()
    {
        Assert.True(EdgeLauncher.SameFolder(@"E:\NC\data\EdgeProfile", "e:/nc/data/edgeprofile/"));
        Assert.False(EdgeLauncher.SameFolder(@"E:\NC\data\EdgeProfile", @"E:\NC2\data\EdgeProfile"));
    }

    [Fact]
    public async Task SamePort_OtherInstancesBrowser_IsNeverUsed_AndWeMoveAway()
    {
        using var b = new FakeBrowser($"msedge.exe --user-data-dir=\"{Theirs}\" --no-first-run");
        var s = new AppSettings { CdpPort = b.Port };
        Assert.Equal(PortOwner.Other, await EdgeLauncher.OwnerAsync(b.Port, Mine, default));
        // ต่อเข้าตรง ๆ ต้องไม่ยอม
        await Assert.ThrowsAsync<CdpException>(() => EdgeLauncher.EnsureStartedAsync("", b.Port, Mine, s.GameUrl, null, default));
        Assert.True(await EdgeLauncher.EnsureOwnPortAsync(s, Mine, b.Port, default));
        Assert.NotEqual(b.Port, s.CdpPort);
        Assert.Equal(PortOwner.Free, await EdgeLauncher.OwnerAsync(s.CdpPort, Mine, default));
    }

    [Fact]
    public async Task OwnBrowserLeftOpen_IsReused()
    {
        using var b = new FakeBrowser($"msedge.exe --user-data-dir=\"{Mine}\" --no-first-run");
        var s = new AppSettings { CdpPort = b.Port };
        Assert.False(await EdgeLauncher.EnsureOwnPortAsync(s, Mine, 9340, default));
        Assert.Equal(b.Port, s.CdpPort);
        await EdgeLauncher.EnsureStartedAsync("", b.Port, Mine, s.GameUrl, null, default); // ไม่เปิดเบราว์เซอร์ใหม่
    }

    [Fact]
    public async Task BrowserThatCannotTell_StopsInsteadOfGuessing()
    {
        using var b = new FakeBrowser(null);
        var s = new AppSettings { CdpPort = b.Port };
        await Assert.ThrowsAsync<CdpException>(() => EdgeLauncher.EnsureOwnPortAsync(s, Mine, 9340, default));
        Assert.Equal(b.Port, s.CdpPort);
    }

    [Fact]
    public async Task PortTakenByAnotherProgram_WeMoveAway()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            var s = new AppSettings { CdpPort = ((IPEndPoint)l.LocalEndpoint).Port };
            int was = s.CdpPort;
            Assert.True(await EdgeLauncher.EnsureOwnPortAsync(s, Mine, 9340, default));
            Assert.NotEqual(was, s.CdpPort);
        }
        finally { l.Stop(); }
    }

    /// <summary>เบราว์เซอร์จำลอง: ตอบแค่ /json/version และ SystemInfo.getInfo · commandLine ว่าง = ตอบผิดพลาด</summary>
    sealed class FakeBrowser : IDisposable
    {
        readonly HttpListener _http = new();
        public int Port { get; }

        public FakeBrowser(string? commandLine)
        {
            Port = EdgeLauncher.PickFreePort(19340);
            _http.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _http.Start();
            _ = Task.Run(async () =>
            {
                try { while (true) _ = Serve(await _http.GetContextAsync(), commandLine); }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { }
            });
        }

        async Task Serve(HttpListenerContext c, string? commandLine)
        {
            if (!c.Request.IsWebSocketRequest)
            {
                c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes($"{{\"webSocketDebuggerUrl\":\"ws://127.0.0.1:{Port}/devtools/browser/x\"}}"));
                c.Response.Close();
                return;
            }
            var ws = (await c.AcceptWebSocketAsync(null)).WebSocket;
            var buf = new byte[4096];
            while (ws.State == WebSocketState.Open)
            {
                var got = await ws.ReceiveAsync(buf, default);
                if (got.MessageType == WebSocketMessageType.Close) return;
                int id = JsonDocument.Parse(buf.AsMemory(0, got.Count)).RootElement.GetProperty("id").GetInt32();
                object answer = commandLine == null ? new { id, error = new { code = -32601, message = "not found" } } : new { id, result = new { commandLine } };
                await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(answer), WebSocketMessageType.Text, true, default);
            }
        }

        public void Dispose() => _http.Close();
    }
}
