namespace NightCamp.Core;

/// <summary>Runs Engine ticks until stopped. Pause keeps observing but sends nothing.</summary>
public sealed class Runner
{
    readonly Engine _engine;
    readonly IClock _clock;
    readonly AppSettings _s;
    CancellationTokenSource? _cts;
    Task? _loop;

    public Runner(Engine engine, IClock clock, AppSettings settings)
    {
        _engine = engine;
        _clock = clock;
        _s = settings;
    }

    public bool Running => _loop is { IsCompleted: false };
    public bool Paused { get; set; }
    public event Action<TickReport>? Ticked;
    public event Action<Exception>? Faulted;

    public void Start()
    {
        if (Running) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => LoopAsync(ct));
    }

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                _engine.ObserveOnly = Paused;
                var r = await _engine.TickAsync(ct);
                Ticked?.Invoke(r);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Faulted?.Invoke(ex); }
            // รอบตรวจจอสุ่ม 85–125% ของที่ตั้ง: ไม่ให้แอปกดตรงจังหวะเดิมทุก 3.00 วิ
            try { await _clock.Delay(TimeSpan.FromSeconds(_s.TickSeconds * (0.85 + Random.Shared.NextDouble() * 0.4)), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Cancels the tick in progress, including any click that is waiting to be sent.</summary>
    public async Task StopAsync()
    {
        if (_cts == null) return;
        _cts.Cancel();
        if (_loop != null)
        {
            try { await _loop; } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
        _cts = null;
        _loop = null;
    }
}
