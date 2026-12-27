using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แท็บ ตลาดกลาง: สรุปรายการที่วางขาย และข้อความเวลา</summary>
public sealed class MarketTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    static MarketListing L(string id, string seller, long price, int n = 1, double ageHours = 1) => new()
    {
        Id = id, Seller = seller, Price = price, Count = n, CountStart = n,
        At = Now - TimeSpan.FromHours(ageHours), Expires = Now - TimeSpan.FromHours(ageHours) + TimeSpan.FromDays(7),
    };

    [Fact]
    public void Listings_Summary_CountsPiecesNotRows()
    {
        var list = new MarketListings("mat:x", [L("a", "A", 100, 3), L("b", "B", 500), L("c", "A", 900)], 3);
        Assert.True(list.Complete);
        Assert.Equal(100, list.Cheapest);
        Assert.Equal(900, list.Dearest);
        Assert.Equal(5, list.Pieces);
        Assert.Equal(2, list.Sellers);
        Assert.Equal(100, list.Median); // 100 100 100 500 900 → ชิ้นกลาง = 100
        Assert.False(new MarketListings("mat:x", [L("a", "A", 100)], 40).Complete);
        Assert.Null(new MarketListings("mat:x", [], 0).Cheapest);
    }

    [Fact]
    public void Listing_AgeAndTimeLeft()
    {
        var l = L("a", "A", 100, ageHours: 50);
        Assert.Equal("2 วัน 2 ชม.", MarketText.Span(l.Age(Now)));
        Assert.Equal("4 วัน 22 ชม.", MarketText.Span(l.Left(Now)));
        Assert.Equal("3 ชม. 5 นาที", MarketText.Span(TimeSpan.FromMinutes(185)));
        Assert.Equal("1 นาที", MarketText.Span(TimeSpan.FromSeconds(10)));
        Assert.Equal("1 นาที", MarketText.Span(TimeSpan.FromHours(-2)));
    }

    [Fact]
    public void Price_ShowsGemMark()
    {
        Assert.Equal("19,998", MarketText.Price(19998, "coin"));
        Assert.Equal("💎 50", MarketText.Price(50, "gem"));
    }

    [Fact]
    public void Option_GameTextWins()
    {
        Assert.Equal("ตี 2% ร่ายฟ้าผ่า · ตัน", new ItemOption("ร่ายเวท", "lightning", 2, 2, "เทพ", null, "ตี 2% ร่ายฟ้าผ่า · ตัน").Text);
        Assert.Equal("ร่ายเวท lightning +2", new ItemOption("ร่ายเวท", "lightning", 2, 2, "เทพ", null).Text);
    }

    [Fact]
    public void ShelfAndHeldSummary_FormatsListingsSalesAndLowestPrice()
    {
        var card = new MarketCard { Key = "mat:mat_opt_stone", Cheapest = 22890, Count = 1379, Listings = 49, Sellers = 39 };
        var price = new MarketPrice(23897, 117, 46995, 22895, 1207, 13117);
        var a1 = MarketText.ShelfActivity(card, price, histReady: true);
        Assert.Equal("ตอนนี้มีขาย 1,379 ชิ้น (49 รายการ)", a1.Listings);
        Assert.Equal("ขายออกแล้ว 13,117 ชิ้น (1,207 ครั้ง) · 7 วัน", a1.Sales);
        Assert.True(a1.HasSales);

        var a0 = MarketText.ShelfActivity(card, null, histReady: true);
        Assert.Equal("7 วัน ยังขายไม่ออก", a0.Sales);
        Assert.False(a0.HasSales);

        var hLoad = MarketText.HeldSummary(null, null, statsReady: false);
        Assert.Equal("กำลังอ่านราคา...", hLoad.AskTop);
        Assert.False(hLoad.HasAsk);

        var hSome = MarketText.HeldSummary(new MarketAsk(22890, 49, 1379), price, statsReady: true);
        Assert.Equal("ถูกสุด 22,890", hSome.AskTop);
        Assert.True(hSome.HasAsk);
        Assert.Contains("ตอนนี้มีขาย 1,379 ชิ้น (49 รายการ)", hSome.Summary);
        Assert.Contains("ขายออกแล้ว 13,117 ชิ้น (1,207 ครั้ง", hSome.Summary);

        var hNone = MarketText.HeldSummary(new MarketAsk(0, 0, 0), null, statsReady: true);
        Assert.Equal("ไม่มีคนวางขาย", hNone.AskTop);
        Assert.False(hNone.HasAsk);
        Assert.Contains("ตอนนี้มีขาย 0 ชิ้น (0 รายการ)", hNone.Summary);
        Assert.Contains("7 วัน ยังขายไม่ออก", hNone.Summary);

        var ml = new MarketListings("mat:test", [new() { Price = 100, Count = 40, CountStart = 100 }, new() { Price = 120, Count = 50, CountStart = 50 }], 2);
        Assert.Equal(90, ml.Pieces);
        Assert.Equal(150, ml.StartPieces);
        Assert.Equal(60, ml.SoldInActive);
    }
}

/// <summary>ตลาดกลาง โหมดวางขาย: คิววางขาย จำนวนไม่เกินของจริง และการที่ engine พาไปวางตอนอยู่แคมป์</summary>
public sealed class MarketQueueTests : IDisposable
{
    const string Hero = "Rush Bullet";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-mq-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0, CharacterName = Hero, CharacterSlot = 0 };
    readonly MarketQueue _q = new();

    public MarketQueueTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    static MarketHeld Gear(long u, string id = "sg_star") => new() { K = "item", Id = id, U = u, Name = "ลูกซอง", Count = 1 };
    static MarketHeld Mat(string id, long n) => new() { K = "mat", Id = id, Name = "วัสดุ " + id, Count = n };
    MarketOrder Order(MarketHeld h, long price = 1000, long count = 1, string who = Hero) => MarketOrder.Of(h, who, price, count, _clock.UtcNow);

    [Fact]
    public void Order_CountNeverAboveWhatIsHeld()
    {
        Assert.Equal(5, Order(Mat("m1", 5), count: 99).Count);
        Assert.Equal(1, Order(Mat("m1", 5), count: 0).Count);
        Assert.Equal(1, Order(Gear(7), count: 3).Count); // อุปกรณ์ขายทีละชิ้น
        Assert.Equal("item:sg_star:7", Gear(7).Ref);
        Assert.Equal("mat:m1", Mat("m1", 2).Ref);
        Assert.Equal("วัสดุ m1 ×5", Order(Mat("m1", 5), count: 5).Label);
    }

    [Fact]
    public void Sync_DropsGoneAndClampsToRealCount_OnlyForThatCharacter()
    {
        _q.Put(Order(Mat("m1", 10), count: 10));
        _q.Put(Order(Gear(7)));
        _q.Put(Order(Mat("m2", 3), count: 3, who: "Other"));
        int gone = _q.Sync(new MarketHeldSnapshot(Hero, [Mat("m1", 4)], _clock.UtcNow));
        Assert.Equal(1, gone);
        Assert.Equal(4, _q.Get("mat:m1")!.Count);
        Assert.False(_q.Has("item:sg_star:7"));
        Assert.True(_q.Has("mat:m2")); // ของตัวละครอื่นไม่แตะ
    }

    [Fact]
    public void Apply_RemovesListedAndGone_KeepsFailedUntilRetry_WaitingStaysReady()
    {
        _q.Put(Order(Gear(1))); _q.Put(Order(Gear(2))); _q.Put(Order(Gear(3))); _q.Put(Order(Gear(4)));
        _q.Apply(new(new Dictionary<string, string> { ["item:sg_star:1"] = "ok" }, ["item:sg_star:2"],
            new Dictionary<string, string> { ["item:sg_star:3"] = "ราคาเกินราคาสูงสุด" }, new Dictionary<string, string> { ["item:sg_star:4"] = "ชั้นวางของเราเต็มแล้ว" }), _clock.UtcNow);
        Assert.Equal(["item:sg_star:3", "item:sg_star:4"], _q.Orders.Select(o => o.Ref).Order());
        Assert.Equal(["item:sg_star:4"], _q.Ready.Select(o => o.Ref));
        Assert.Equal(("ราคาเกินราคาสูงสุด", true), _q.NoteOf("item:sg_star:3"));
        Assert.Equal(("ชั้นวางของเราเต็มแล้ว", false), _q.NoteOf("item:sg_star:4"));
        Assert.Contains("วางขายแล้ว 1 รายการ", _q.LastText);
        _q.Retry();
        Assert.Equal(2, _q.Ready.Count);
    }

    [Fact]
    public void Owner_SeesOnlyOwnOrders_AndFileSurvivesRestart()
    {
        var path = Path.Combine(_dir, "market-queue.json");
        var q = new MarketQueue(path);
        q.Put(Order(Gear(1)));
        q.Put(Order(Mat("m1", 2), count: 2, who: "Other"));
        q.Apply(new(new Dictionary<string, string>(), [], new Dictionary<string, string> { ["item:sg_star:1"] = "ผูกกับตัวละคร" }, new Dictionary<string, string>()), _clock.UtcNow);
        var back = new MarketQueue(path) { Owner = Hero };
        Assert.Equal(["item:sg_star:1"], back.Orders.Select(o => o.Ref));
        Assert.Empty(back.Ready); // วางไม่ได้ค้างอยู่ ไม่ลองเองหลังเปิดแอปใหม่
        back.Owner = "Other";
        Assert.Equal(["mat:m1"], back.Ready.Select(o => o.Ref));
    }

    [Fact]
    public void Sale_EstimatesTaxNetAndDeposit()
    {
        var s = MarketText.Sale(139_999, 1, 15);
        Assert.Equal((139_999L, 20_999L, 119_000L, 2_799L), s); // มัดจำ 2% ปัดลงแบบเกม (139,999 → 2,799)
        Assert.Equal(0, MarketText.Sale(0, 5, 10).Gross);
    }

    async Task Run(TimeSpan d, Action<Engine>? setup = null)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "t");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log) { MarketQueue = _q };
        setup?.Invoke(e);
        var end = _clock.UtcNow + d;
        while (_clock.UtcNow < end)
        {
            await e.TickAsync(CancellationToken.None);
            _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds));
        }
    }

    [Fact]
    public async Task Engine_NeverGoesJustToPost_OnlyWithTheShopTrip()
    {
        _q.Put(Order(Gear(1)));
        _w.Map = FakeWorld.Main; // กำลังฟาร์มอยู่ในแมป: ไม่วาร์ปกลับเพื่อวางเอง
        await Run(TimeSpan.FromMinutes(3));
        Assert.Empty(_w.MarketPosts);
        Assert.True(_q.Has("item:sg_star:1"));

        _w.Map = FakeWorld.Camp; // อยู่แคมป์แต่ไม่มีเหตุให้ไปร้าน: ไม่เดินไปวางต่างหาก
        await Run(TimeSpan.FromMinutes(2));
        Assert.Empty(_w.MarketPosts);
        Assert.True(_q.Has("item:sg_star:1"));

        _w.Map = FakeWorld.Main;
        _w.RedPotions = 38; // ยาใกล้หมด: ไปร้าน แล้ววางในเที่ยวเดียวกัน
        await Run(TimeSpan.FromMinutes(3));
        Assert.Single(Assert.Single(_w.ShopTrips).MarketOrders);
        Assert.Empty(_w.MarketPosts);
        Assert.Empty(_q.Orders);
    }

    [Fact]
    public async Task Engine_PremiumShopped_PostsOnceAfterThatTrip()
    {
        _s.UsePremiumShop = true;
        _q.Put(Order(Gear(1)));
        _w.MarketPoster = o => new(new Dictionary<string, string>(), [], new Dictionary<string, string>(), o.ToDictionary(x => x.Ref, _ => "ชั้นวางของเราเต็มแล้ว"));
        _w.Map = FakeWorld.Main;
        await Run(TimeSpan.FromMinutes(2));
        Assert.Empty(_w.MarketPosts);
        _w.RedPotions = 38;
        await Run(TimeSpan.FromMinutes(4));
        Assert.Single(_w.MarketPosts); // ชั้นเต็ม = รอเที่ยวหน้า ไม่วนวางซ้ำ
        Assert.True(_q.Has("item:sg_star:1"));
    }

    [Fact]
    public async Task Engine_PostNow_GoesFromTheField()
    {
        _q.Put(Order(Gear(1)));
        _w.Map = FakeWorld.Main;
        await Run(TimeSpan.FromMinutes(2), e => e.RequestMarketNow());
        Assert.Single(_w.MarketPosts);
        Assert.Empty(_q.Orders);
    }

    [Fact]
    public async Task Engine_ShelfFull_DoesNotRetryEveryTick_KeepsOrder()
    {
        _q.Put(Order(Gear(1)));
        _w.Map = FakeWorld.Camp;
        _w.MarketPoster = o => new(new Dictionary<string, string>(), [], new Dictionary<string, string>(), o.ToDictionary(x => x.Ref, _ => "ชั้นวางของเราเต็มแล้ว"));
        await Run(TimeSpan.FromMinutes(10), e => e.RequestMarketNow());
        Assert.Single(_w.MarketPosts); // ไม่วนกลับไปลองซ้ำทุกรอบ
        Assert.Equal(["item:sg_star:1"], _q.Ready.Select(o => o.Ref)); // ยังอยู่ในคิว รอบหน้าลองใหม่
        Assert.Equal(("ชั้นวางของเราเต็มแล้ว", false), _q.NoteOf("item:sg_star:1"));
    }

    [Fact]
    public async Task ShopTrip_PostsQueueFirst_AndNeverSellsQueuedThingsToTheShop()
    {
        _q.Put(Order(Gear(9)));
        _q.Put(Order(Mat("mat_bone", 5), count: 5));
        _w.MarketPoster = o => new(new Dictionary<string, string>(), [], new Dictionary<string, string>(), o.ToDictionary(x => x.Ref, _ => "เกมไม่ตอบ"));
        _w.Map = FakeWorld.Main;
        _w.RedPotions = 38; // ยาใกล้หมด: กลับไปร้าน
        await Run(TimeSpan.FromMinutes(3));
        var trip = Assert.Single(_w.ShopTrips);
        Assert.Equal(2, trip.MarketOrders.Count);
        Assert.Contains(9L, trip.KeepUids);
        Assert.Contains("mat_bone", trip.KeepMaterialIds);
    }
}

public class MyListingTests
{
    [Fact]
    public void SoldAndOpen_TextAndNetAfterTax()
    {
        var sold = new MyListing { K = "rune", ItemId = "r1", Price = 100_000, Count = 0, CountStart = 1, Sales = 1, State = "sold", TaxPct = 10 };
        var part = new MyListing { K = "mat", ItemId = "m1", Price = 1_000, Count = 3, CountStart = 5, State = "open", TaxPct = 15 };
        var open = new MyListing { K = "item", ItemId = "i1", Price = 50_000, Count = 1, CountStart = 1, State = "open", TaxPct = 10 };
        Assert.Equal("ขายหมดแล้ว", sold.StateText);
        Assert.Equal(90_000, sold.Net);
        Assert.Equal("วางอยู่ · ขายไป 2/5", part.StateText);
        Assert.Equal(1_700, part.Net);
        Assert.Equal("วางอยู่", open.StateText);
        Assert.Equal("item:i1", open.Key);
        var snap = new MyListingsSnapshot("Hero", [sold, part, open], DateTimeOffset.UnixEpoch);
        Assert.Equal(3_000 + 50_000, snap.OpenValue);
        Assert.Equal(91_700, snap.SoldNet);
    }
}

public class MarketHeldGroupTests
{
    [Theory]
    [InlineData("mat", "bl_card_rat", "card")]
    [InlineData("mat", "fc_cyber_glasses", "look")]
    [InlineData("mat", "mat_bone", "mat")]
    [InlineData("item", "katana_1", "item")]
    [InlineData("rune", "r_crit", "rune")]
    public void CardsAndLooks_HaveTheirOwnGroup(string k, string id, string group) =>
        Assert.Equal(group, new MarketHeld { K = k, Id = id }.Group);
}
