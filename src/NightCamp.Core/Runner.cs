namespace NightCamp.Core;

/// <summary>Runs Engine ticks until stopped. Pause keeps observing but sends nothing.</summary>
public sealed class Runner
{
    readonly Engine _engine;
    readonly IClock _clock;
    readonly AppSettings _s;
    CancellationTokenSource? _cts;
    Task? _loop;
    readonly SemaphoreSlim _turn = new(1, 1);

    public Runner(Engine engine, IClock clock, AppSettings settings)
    {
        _engine = engine;
        _clock = clock;
        _s = settings;
    }

    public bool Running => _loop is { IsCompleted: false };
    bool _paused;
    /// <summary>พัก = ดูอย่างเดียว · มีผลทันที ไม่รอรอบถัดไป: การปิดหน้าต่างที่กำลังกดอยู่หยุดด้วย (ไม่แย่งหน้าต่างที่ผู้ใช้เปิด)</summary>
    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (value) _engine.PauseNow(); }
    }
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
                await _turn.WaitAsync(ct);
                TickReport r;
                try
                {
                    _engine.ObserveOnly = Paused;
                    r = await _engine.TickAsync(ct);
                }
                finally { _turn.Release(); }
                Ticked?.Invoke(r);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Faulted?.Invoke(ex); }
            // รอบตรวจจอสุ่ม 85–125% ของที่ตั้ง: ไม่ให้แอปกดตรงจังหวะเดิมทุก 3.00 วิ
            try { await _clock.Delay(TimeSpan.FromSeconds(_s.TickSeconds * (0.85 + Random.Shared.NextDouble() * 0.4)), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>ทำงานสั้น ๆ ที่ต้องกดในเกม คั่นระหว่างรอบ: รอรอบที่ทำอยู่จบ และยังไม่เริ่มรอบใหม่จนกว่างานนี้เสร็จ (ไม่กดแย่งกัน)</summary>
    public async Task<T> BetweenTicksAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _turn.WaitAsync(ct);
        try { return await work(); }
        finally { _turn.Release(); }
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
