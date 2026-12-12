using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

/// <summary>Connects lazily and reconnects (relaunching the dedicated Edge if needed) when the socket drops.</summary>
public sealed class ReconnectingCdp(AppSettings settings, string profileDir) : ICdp, IAsyncDisposable
{
    readonly SemaphoreSlim _gate = new(1, 1);
    CdpConnection? _conn;

    public async Task<JsonElement> SendAsync(string method, object? parameters, CancellationToken ct)
    {
        var c = await EnsureAsync(ct);
        try { return await c.SendAsync(method, parameters, ct); }
        catch (CdpException) when (!c.IsOpen)
        {
            c = await EnsureAsync(ct);
            return await c.SendAsync(method, parameters, ct);
        }
    }

    public async Task<CdpConnection> EnsureAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_conn is { IsOpen: true }) return _conn;
            if (_conn != null) await _conn.DisposeAsync();
            await EdgeLauncher.EnsureStartedAsync(settings.EdgePath, settings.CdpPort, profileDir, settings.GameUrl, settings.BrowserGpu, ct);
            var ws = await EdgeLauncher.FindGameTabAsync(settings.CdpPort, settings.GameUrl, ct);
            var conn = new CdpConnection();
            await conn.ConnectAsync(ws, ct);
            _conn = conn;
            return conn;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_conn != null) await _conn.DisposeAsync();
        _conn = null;
    }
}
