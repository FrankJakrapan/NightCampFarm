using System.Text.Json;
using System.Text.Json.Nodes;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>
/// เหตุจริงคืน 12 ธ.ค.: ซื้อขนนกจนเงินเหลือ 2 → วาร์ปกลับแคมป์ไม่ได้ → แอปพักรอ 5 นาทีกลางมอน → ยาหมดแล้วตาย
/// </summary>
public sealed class FarmSafetyTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-safe-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 12, 11, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0, CharacterName = "Rush Bullet", CharacterSlot = 0 };

    public FarmSafetyTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    async Task Run(TimeSpan d, bool observeOnly = false)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "t");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log) { ObserveOnly = observeOnly };
        var end = _clock.UtcNow + d;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<JsonObject> Events(string type) => EventLog.ReadAll(Path.Combine(_dir, "logs")).Where(e => e["type"]!.ToString() == type).ToList();

    // ---------- เงิน ----------

    [Fact]
    public void RepeatedPotionRounds_NeverSpendTheWarpMoney()
    {
        long gold = 700, keep = ShopBudget.KeepForPotions(gold, 5000);
        for (int round = 0; round < 12; round++) gold -= 16L * ShopBudget.Affordable(gold, keep, 16, 100);
        Assert.InRange(gold, ShopBudget.WarpKeep, 100);
        // เงินน้อยกว่าที่ต้องกันไว้: ไม่ซื้อ ไม่ติดลบ
        Assert.Equal(0, ShopBudget.Affordable(40, ShopBudget.KeepForPotions(40, 5000), 16, 100));
    }

    [Fact]
    public void Feathers_LeaveTheWholeReserve()
    {
        long keep = ShopBudget.KeepForExtras(5000);
        Assert.Equal(8, ShopBudget.Affordable(12_000, keep, 800, 20));
        Assert.Equal(0, ShopBudget.Affordable(5_500, keep, 800, 20));
        Assert.Equal(ShopBudget.WarpKeep, ShopBudget.KeepForExtras(0));
    }

    // ---------- กลับแคมป์ ----------

    [Fact]
    public async Task NoGoldForWarp_WalksHomeAndShops_InsteadOfWaiting()
    {
        _w.RedPotions = 38;
        _w.NoGoldForWarp = true;
        await Run(TimeSpan.FromMinutes(3));
        Assert.Contains(_w.Commands, c => c.cmd is WalkToCampCmd);
        Assert.Single(_w.ShopTrips);
        Assert.Empty(Events("recover_fail"));
    }

    [Fact]
    public async Task NoGold_MainMapChanged_WalksViaCamp_NoStuck()
    {
        // เจ้าของ 15 ธ.ค. 2026 (ตัวละครใหม่ เงิน 0): แอปกดวาร์ปที่ไม่ไปไหนซ้ำ 3 รอบแล้วค้าง · ต้องเดินไปเองแทน
        _s.MinRedPotions = 0;
        _w.NoGoldForWarp = true;
        await Run(TimeSpan.FromMinutes(2));
        _s.MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Backup2 };
        _s.BackupMaps = [];
        await Run(TimeSpan.FromMinutes(8));
        Assert.Contains(_w.Commands, c => c.cmd is WalkToCampCmd);
        Assert.Equal(FakeWorld.Backup2, _w.Map);
        Assert.True(_w.AutoOn);
        Assert.Empty(Events("recover_fail"));
    }

    [Fact]
    public async Task WarpThatNeverLands_SwitchesToWalking()
    {
        _w.RedPotions = 38;
        _w.WarpDoesNothing = true;
        await Run(TimeSpan.FromMinutes(4));
        Assert.Single(_w.ShopTrips);
        Assert.Empty(Events("recover_fail"));
    }

    [Fact]
    public async Task CannotLeaveAtAll_FightsInsteadOfStandingStill_AndRetriesSoon()
    {
        _w.RedPotions = 38;
        _w.NoGoldForWarp = true;
        _w.WalkHomeStuck = true;
        await Run(TimeSpan.FromMinutes(8));
        var fail = Events("recover_fail").First(e => e["step"]!.ToString() == "walk-camp");
        var t = DateTimeOffset.Parse(fail["t"]!.ToString());
        Assert.True(DateTimeOffset.Parse(fail["retry_at"]!.ToString()) - t <= TimeSpan.FromSeconds(31));
        Assert.Contains(_w.Commands, c => c.cmd is SetAutoCmd { On: true } && c.at >= t && c.at < t + TimeSpan.FromSeconds(30));
        Assert.Contains(_w.Commands, c => c.cmd is WalkToCampCmd && c.at > t);
    }

    [Fact]
    public async Task WarpWorking_IsStillUsed()
    {
        _w.RedPotions = 38;
        await Run(TimeSpan.FromMinutes(3));
        Assert.DoesNotContain(_w.Commands, c => c.cmd is WalkToCampCmd);
        Assert.Single(_w.ShopTrips);
    }

    // ---------- หน้าเกมค้าง ----------

    [Fact]
    public async Task HungPage_RestartsBrowserAfterTwoMinutes_ThenFarmsAgain()
    {
        _w.PageHung = true;
        await Run(TimeSpan.FromSeconds(100));
        Assert.Equal(0, _w.BrowserRestarts);
        await Run(TimeSpan.FromMinutes(8));
        Assert.Equal(1, _w.BrowserRestarts);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task StuckLoading_ReloadsFirst()
    {
        _w.Screen = GameScreen.Loading;
        await Run(TimeSpan.FromMinutes(6));
        Assert.Equal(1, _w.Reloads);
        Assert.Equal(0, _w.BrowserRestarts);
    }

    [Fact]
    public async Task Paused_NeverTouchesAHungPage()
    {
        _w.PageHung = true;
        await Run(TimeSpan.FromMinutes(10), observeOnly: true);
        Assert.Empty(_w.Commands);
    }

    [Fact]
    public async Task HungPage_ThatStaysBroken_IsNotRestartedOverAndOver()
    {
        _w.PageHung = true;
        _w.RestartFixesPage = false;
        await Run(TimeSpan.FromMinutes(60));
        Assert.InRange(_w.BrowserRestarts, 2, 3); // นาทีที่ 2, 12, 32
    }

    sealed class DeadCdp(Func<Exception> make) : ICdp
    {
        public Task<JsonElement> SendAsync(string method, object? parameters, CancellationToken ct) => throw make();
    }

    [Fact]
    public async Task CdpTimeout_IsReportedAsUnreadable_NotThrown()
    {
        var g = new CdpGame(new DeadCdp(() => new TaskCanceledException()), _s);
        Assert.True((await g.ObserveAsync(CancellationToken.None)).Unreadable);
        Assert.False((await g.ExecuteAsync(new DrinkPotionCmd(), CancellationToken.None)).Ok);
        // ผู้ใช้กดหยุด: ต้องหยุดจริง ไม่กลืน
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => g.ObserveAsync(stop.Token));
    }
}
