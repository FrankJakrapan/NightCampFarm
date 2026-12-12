using System.Text.Json.Nodes;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>หน้ากระเป๋าและคลัง: กรอง เรียง ประเมิน ลิสต์ขาย และการที่ engine พาไปขาย</summary>
public sealed class SellListTests : IDisposable
{
    const string Hero = "Rush Bullet";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-sell-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 13, 11, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0, CharacterName = Hero, CharacterSlot = 0 };
    readonly SellList _list = new();

    public SellListTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    static BagItem Item(long u, string name, int? score = 50, string slot = "weapon", string? wtype = "dagger", string? el = "fire", bool store = false, bool usable = true, long price = 100) =>
        new() { U = u, Id = "id" + u, Name = name, Slot = slot, WType = wtype, Element = el, ElementName = el, Score = score, Stars = score is { } s ? (s / 20) + 1 : 0, InStore = store, Usable = usable, Price = price };

    static SellPick Pick(long u, string who = Hero) => new(u, "id" + u, "ของ " + u, who, 100);

    // ---------- กรองและเรียง ----------

    [Fact]
    public void Filter_ByPlaceKindWeaponElementAndText()
    {
        var items = new[]
        {
            Item(1, "มีดไฟ"), Item(2, "ดาบน้ำ", wtype: "sword", el: "water", store: true), Item(3, "หมวก", slot: "head", wtype: null, el: null),
            Item(4, "มีดดี", usable: false) with { Options = [new("ต้านธาตุ", "ดิน", 5, 1, "ดี", null)] }, Item(5, "มีดล็อก") with { Kept = true },
        };
        long[] Ids(BagFilter f) => f.Apply(items).Select(i => i.U).Order().ToArray();
        Assert.Equal([1, 2, 3, 4, 5], Ids(new()));
        Assert.Equal([2], Ids(new() { Where = BagFilter.Place.Store }));
        Assert.Equal([1, 3, 4, 5], Ids(new() { Where = BagFilter.Place.Bag }));
        Assert.Equal([3], Ids(new() { Slot = "head" }));
        Assert.Equal([1, 4, 5], Ids(new() { WType = "dagger" }));
        Assert.Equal([2], Ids(new() { Element = "water" }));
        Assert.Equal([1, 2, 3, 5], Ids(new() { UsableOnly = true }));
        Assert.Equal([1, 2, 3, 4], Ids(new() { HideBlocked = true }));
        Assert.Equal([4], Ids(new() { Text = "มีด ดิน" })); // ทุกคำต้องตรง หาในออปด้วย
    }

    [Fact]
    public void Sort_PutsMissingValuesLast_BothWays()
    {
        var items = new[]
        {
            Item(1, "ก", 70) with { Stats = [new("ATK", "44–56", null)] }, Item(2, "ข", null), Item(3, "ค", 20) with { Stats = [new("ATK", "60–70", null)], Options = [new("คริติคอล", null, 3, 1, null, null)] },
        };
        long[] By(string sort, bool desc, Func<string, MarketPrice?>? m = null) => new BagFilter { Sort = sort, Descending = desc }.Apply(items, m).Select(i => i.U).ToArray();
        Assert.Equal([3, 1, 2], By("score", false));
        Assert.Equal([1, 3, 2], By("score", true));
        Assert.Equal([3, 1, 2], By("stat:ATK", true));
        Assert.Equal(3, By("opt:คริติคอล", false)[0]);
        Assert.Equal(2, By("market", false, k => k == "item:id2" ? new(500, 1, 900, 500, 9) : null)[0]);
    }

    [Fact]
    public void Option_WithMinusInItsName_DoesNotGetAPlus()
    {
        Assert.Equal("ความแค้น −9", new ItemOption("ความแค้น −", null, 9, 1, "ดี", null).Text);
        Assert.Equal("ต้านธาตุ ดิน +5", new ItemOption("ต้านธาตุ", "ดิน", 5, 1, "ดี", null).Text);
    }

    // ---------- ประเมิน ----------

    [Fact]
    public void Judge_UsesScoreJobAndMarket()
    {
        ItemAdvice J(BagItem i, MarketPrice? m = null) => ItemJudge.Judge(i, m, 15).Advice;
        Assert.Equal(ItemAdvice.Keep, J(Item(1, "ก", 80)));
        Assert.Equal(ItemAdvice.Depends, J(Item(1, "ก", 50)));
        Assert.Equal(ItemAdvice.Sell, J(Item(1, "ก", 30)));
        Assert.Equal(ItemAdvice.Sell, J(Item(1, "ก", 95, usable: false)));
        Assert.Equal(ItemAdvice.Depends, J(Item(1, "ก", null)));
        // หักภาษีแล้วต้องได้ 5 เท่าของลุงโกโก้ (100 → 500): 589 เหลือ 500 · 588 เหลือ 499
        Assert.Equal(ItemAdvice.Market, J(Item(1, "ก", 30), new(589, 1, 1, 1, 20)));
        Assert.Equal(ItemAdvice.Sell, J(Item(1, "ก", 30), new(588, 1, 1, 1, 20)));
        Assert.Equal(ItemAdvice.Sell, J(Item(1, "ก", 30), new(9000, 1, 1, 1, 2))); // ซื้อขายแค่ 2 ครั้ง ยังไม่เชื่อราคา
    }

    // ---------- ลิสต์ ----------

    [Fact]
    public void List_SurvivesRestart_ButNeverSellsNowByItself()
    {
        var path = Path.Combine(_dir, "sell-list.json");
        var a = new SellList(path);
        a.Add([Pick(1), Pick(2)]);
        a.Order(SellWhen.Now);
        var b = new SellList(path);
        Assert.Equal([1L, 2L], b.Picks.Select(p => p.U));
        Assert.Equal(SellWhen.NotYet, b.When);
        b.Order(SellWhen.NextTrip);
        Assert.Equal(SellWhen.NextTrip, new SellList(path).When);
        b.Remove([1, 2]);
        Assert.Equal(SellWhen.NotYet, b.When); // ลิสต์ว่าง = ไม่มีอะไรให้ขาย
    }

    [Fact]
    public void Sync_DropsPiecesThatLeftOrMayNotBeSold_AndKeepsOtherCharacters()
    {
        _list.Add([Pick(1), Pick(2), Pick(3), Pick(4), Pick(9, "อีกตัว")]);
        var bag = new BagSnapshot { Character = Hero, Items = [Item(1, "ก"), Item(2, "ข") with { Worn = true }, Item(4, "ค") with { Id = "ของอื่นเลขซ้ำ" }] };
        Assert.Equal(3, _list.Sync(bag));
        Assert.Equal([1L, 9L], _list.Picks.Select(p => p.U).Order());
    }

    [Fact]
    public void Apply_KeepsFailedPiecesWithReason()
    {
        _list.Add([Pick(1), Pick(2), Pick(3)]);
        _list.Order(SellWhen.Now);
        int changes = 0;
        _list.Changed += () => changes++;
        _list.Apply(new([1], [2], new Dictionary<long, string> { [3] = "ใส่อยู่" }, 100));
        Assert.Equal([3L], _list.Picks.Select(p => p.U));
        Assert.Equal("ใส่อยู่", _list.NoteOf(3));
        Assert.Equal(SellWhen.NotYet, _list.When);
        Assert.Equal(1, changes);
    }

    // ---------- engine ----------

    async Task Run(TimeSpan d)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "t");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log) { SellList = _list };
        var end = _clock.UtcNow + d;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    List<JsonObject> Events(string type) => EventLog.ReadAll(Path.Combine(_dir, "logs")).Where(e => e["type"]!.ToString() == type).ToList();
    List<SellPicksCmd> SellCommands => _w.Commands.Select(c => c.cmd).OfType<SellPicksCmd>().ToList();

    [Fact]
    public async Task PickedButNotOrdered_NothingIsSold()
    {
        _list.Add([Pick(1)]);
        _w.RedPotions = 38; // มีรอบไปร้านจริงด้วย
        await Run(TimeSpan.FromMinutes(5));
        Assert.Empty(SellCommands);
        Assert.NotEmpty(_w.ShopTrips);
        Assert.All(_w.ShopTrips, t => Assert.Empty(t.Picks));
        Assert.True(_list.Has(1));
    }

    [Fact]
    public async Task SellNow_GoesHomeSellsOnce_ThenFarmsAgain()
    {
        _list.Add([Pick(1), Pick(2)]);
        _list.Order(SellWhen.Now);
        await Run(TimeSpan.FromMinutes(6));
        Assert.Equal([1L, 2L], Assert.Single(SellCommands).Picks.Select(p => p.U));
        Assert.Empty(_list.Picks);
        Assert.Single(Events("sell_picks"));
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task NextTrip_WaitsForTheNormalShopTrip()
    {
        _list.Add([Pick(1)]);
        _list.Order(SellWhen.NextTrip);
        await Run(TimeSpan.FromMinutes(5));
        Assert.Empty(SellCommands);
        Assert.Empty(_w.ShopTrips);
        Assert.True(_list.Has(1));

        _w.RedPotions = 38;
        await Run(TimeSpan.FromMinutes(5));
        Assert.Equal(1, Assert.Single(Assert.Single(_w.ShopTrips).Picks).U);
        Assert.Empty(SellCommands); // รอบซื้อยาขายให้แล้ว ไม่เดินไปซ้ำ
        Assert.Empty(_list.Picks);
    }

    [Fact]
    public async Task PieceThatCannotBeSold_StaysWithReason_AndIsNotRetried()
    {
        _w.PickFails[2] = "ล็อกอยู่ในเกม";
        _list.Add([Pick(1), Pick(2)]);
        _list.Order(SellWhen.Now);
        await Run(TimeSpan.FromMinutes(10));
        Assert.Single(SellCommands);
        Assert.Equal([2L], _list.Picks.Select(p => p.U));
        Assert.Equal("ล็อกอยู่ในเกม", _list.NoteOf(2));
    }

    [Fact]
    public async Task ShopUnreachable_GivesUpAfterThreeTries_AndKeepsFarming()
    {
        _w.PickShopFails = "เดินไปหาลุงโกโก้ไม่ถึง";
        _list.Add([Pick(1)]);
        _list.Order(SellWhen.Now);
        await Run(TimeSpan.FromMinutes(15));
        Assert.Equal(3, SellCommands.Count);
        Assert.True(_list.Has(1));
        Assert.Equal(SellWhen.NotYet, _list.When);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }
}
