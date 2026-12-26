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
    public void Order_OnlySomePieces_LeavesTheRestUnsold()
    {
        _list.Add([Pick(Mat("mat_a", 7)), Pick(Mat("mat_b", 3))]);
        var (mine, other) = (_list.Picks[0].U, _list.Picks[1].U); // other = ผู้ใช้เลือกค้างไว้เอง ยังไม่ได้ยืนยันขาย
        _list.Order(SellWhen.Now, [mine]);
        Assert.Equal(SellWhen.Now, _list.When);
        Assert.Equal(mine, Assert.Single(_list.Ordered).U);
        _list.Remove([mine]);
        Assert.Equal(SellWhen.NotYet, _list.When);
        Assert.Equal(other, Assert.Single(_list.Picks).U);
        Assert.Empty(_list.Ordered);
    }

    [Fact]
    public void Filter_Wear_IsEverythingButWeapons()
    {
        BagItem[] items = [Item(1, "ปืน") with { Slot = "weapon" }, Item(2, "เสื้อ") with { Slot = "top" }, Item(3, "แหวน") with { Slot = "acc" }];
        Assert.Equal([2, 3], new BagFilter { Slot = BagFilter.Wear }.Apply(items).Select(i => i.U).Order().ToArray());
        Assert.Equal([3], new BagFilter { Slot = "acc" }.Apply(items).Select(i => i.U).ToArray());
    }

    [Fact]
    public void OptCount_ShowsUsedOfMax()
    {
        var o = new ItemOption("คริติคอล", null, 3, 1, "ดี", null);
        Assert.Equal("1/4", (Item(1, "มีด") with { Options = [o], OptMax = 4 }).OptCount);
        Assert.Equal("0/4", (Item(2, "มีด") with { OptMax = 4 }).OptCount);
        Assert.Equal("", Item(3, "ชุดเก่า").OptCount); // ชิ้นที่ไม่มีช่องออป
    }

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
        Assert.Equal([4], Ids(new() { HideUsable = true }));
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

    [Fact]
    public void Bag_LeavesOutWornGear_AndOldFilesFallBackToPlainMaterials()
    {
        var bag = new BagSnapshot { Items = [Item(1, "ดาบที่ใส่") with { Worn = true }, Item(2, "ดาบสำรอง") with { InSet = true }, Item(3, "มีด")] };
        Assert.Equal([2, 3], bag.Unworn.Select(i => i.U));

        var m = System.Text.Json.JsonSerializer.Deserialize<BagSnapshot>("""{"Materials":[{"Id":"a","Name":"ขน","Count":2,"Price":5},{"Id":"b","Name":"ถุงพิษ","Count":1,"Price":52,"Group":"worth"}]}""")!.Materials;
        Assert.Equal(["วัสดุ", "ของมีค่า"], m.Select(x => BagMaterial.Groups.Single(g => g.Key == x.Group).Name)); // ไฟล์ที่อ่านไว้ก่อนมีหมวด = วัสดุ

        var runes = System.Text.Json.JsonSerializer.Deserialize<BagSnapshot>("""{"Runes":[{"U":11,"Id":"r_split_2","Name":"รูนแยก II","Kind":"รูน · ลูกยิง","Tier":2,"RollText":"ลูกยิง +2 · ดาเมจ -30%"}]}""")!.Runes;
        var rn = Assert.Single(runes);
        Assert.Equal("rune:r_split_2", rn.MarketKey);
        Assert.True(new BagFilter { Text = "แยก ขั้น 2" }.Match(rn));
        Assert.False(new BagFilter { Where = BagFilter.Place.Store }.Match(rn));
    }

    // ---------- วัตถุดิบในลิสต์ขาย ----------

    static BagMaterial Mat(string id, long count, bool store = false, bool can = true) => new(id, id, null, count, store, 10) { CanSell = can, Quote = count * 10 };
    static SellPick Pick(BagMaterial m) => new(m.U, m.Id, m.Name, Hero, m.Quote, m.Count, true, m.InStore);

    [Fact]
    public void MaterialIds_AreNegative_StableAndDifferPerPlace()
    {
        Assert.True(Mat("mat_a", 1).U < 0);
        Assert.Equal(Mat("mat_a", 1).U, Mat("mat_a", 9).U);
        Assert.Equal(4, new[] { Mat("mat_a", 1), Mat("mat_a", 1, store: true), Mat("mat_b", 1), Mat("mat_b", 1, store: true) }.Select(m => m.U).Distinct().Count());
    }

    [Fact]
    public void Sync_FollowsMaterialCount_ButNeverRaisesItAfterTheSaleIsOrdered()
    {
        long Count(string id) => _list.Picks.Single(p => p.Id == id).Count;
        void Read(params BagMaterial[] m) => _list.Sync(new BagSnapshot { Character = Hero, Materials = [.. m] });
        _list.Add([Pick(Mat("a", 7)), Pick(Mat("b", 5)), Pick(Mat("c", 1)), Pick(Mat("d", 2))]);
        Read(Mat("a", 12), Mat("b", 5), Mat("c", 1, can: false)); // c ถูกล็อก d หมดแล้ว
        Assert.Equal(["a", "b"], _list.Picks.Select(p => p.Id).Order());
        Assert.Equal(12, Count("a"));
        Assert.Equal(120, _list.Picks.Single(p => p.Id == "a").Price);

        _list.Order(SellWhen.NextTrip);
        Read(Mat("a", 50), Mat("b", 3));
        Assert.Equal(12, Count("a")); // ฟาร์มได้เพิ่มหลังยืนยัน: ไม่ขายเกินที่เห็นตอนกด
        Assert.Equal(3, Count("b"));
        Assert.Equal(SellWhen.NextTrip, _list.When);
    }

    [Fact]
    public void List_ReadsMaterialsAndOlderFilesBack()
    {
        var path = Path.Combine(_dir, "mats.json");
        new SellList(path).Add([Pick(Mat("mat_a", 7, store: true))]);
        var p = Assert.Single(new SellList(path).Picks);
        Assert.Equal((7L, true, true, "mat:mat_a"), (p.Count, p.Material, p.InStore, p.MarketKey));
        File.WriteAllText(path, """{"When":0,"Picks":[{"U":5,"Id":"x","Name":"มีด","Character":"h","Price":9}],"Notes":{}}""");
        p = Assert.Single(new SellList(path).Picks);
        Assert.Equal((1L, false, "item:x"), (p.Count, p.Material, p.MarketKey));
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

    [Fact]
    public void ByName_PutsSameNamesTogether_AndKeepsTheSortInsideAndBetweenGroups()
    {
        BagItem[] items = [Item(1, "ข", 30), Item(2, "ก", 10), Item(3, "ข", 5), Item(4, "ค", 20), Item(5, "ก", 40)];
        var groups = BagFilter.ByName(new BagFilter { Sort = "score", Descending = false }.Apply(items), i => i.Name);
        Assert.Equal([[3L, 1], [2, 5], [4]], groups.Select(g => g.Select(i => i.U).ToArray()).ToArray());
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

    [Fact]
    public void PickedWhileSelling_IsNotSoldUntilConfirmed_ThenStaysOrderedAfterTheRound()
    {
        _list.Add([Pick(1), Pick(2)]);
        _list.Order(SellWhen.Now);
        _list.Add([Pick(3), Pick(4)]);
        Assert.Equal([1L, 2L], _list.Ordered.Select(p => p.U)); // เลือกเพิ่มเฉย ๆ ยังไม่ขาย
        _list.Order(SellWhen.Now);
        _list.Add([Pick(5)]);
        _list.Remove([4]); // เปลี่ยนใจ
        _list.Apply(new([1], [], new Dictionary<long, string> { [2] = "ขายไม่ออก" }, 100));
        Assert.Equal([3L], _list.Ordered.Select(p => p.U)); // ที่ขายไม่ออกไม่วนขายซ้ำเอง
        Assert.Equal(SellWhen.Now, _list.When);
        _list.Apply(new([3], [], new Dictionary<long, string>(), 100));
        Assert.Equal(SellWhen.NotYet, _list.When);
        Assert.Equal([2L, 5L], _list.Picks.Select(p => p.U).Order());
    }

    [Fact]
    public void OrderedMaterial_IsNotReplacedByAnotherClick_AndCancelStopsTheRest()
    {
        _list.Add([Pick(Mat("mat_a", 5))]);
        _list.Order(SellWhen.Now);
        _list.Add([Pick(Mat("mat_a", 50))]);
        Assert.Equal(5, Assert.Single(_list.Ordered).Count);
        _list.Order(SellWhen.NotYet);
        Assert.Empty(_list.Ordered);
        Assert.Single(_list.Picks);
    }

    [Fact]
    public void NextTrip_RemembersWhichPicksWereConfirmed()
    {
        var path = Path.Combine(_dir, "sell-list.json");
        var a = new SellList(path);
        a.Add([Pick(1)]);
        a.Order(SellWhen.NextTrip);
        a.Add([Pick(2)]);
        var b = new SellList(path);
        Assert.Equal([1L], b.Ordered.Select(p => p.U));
        Assert.Equal(2, b.Picks.Count);
    }

    [Fact]
    public void Tally_GrowsWhenMoreIsOrdered_AndCountsWhatSold()
    {
        var t = new SaleTally();
        Assert.False(t.Started);
        t.Apply(new(Picks: [Pick(1), Pick(2)]));
        t.Apply(new(Now: Pick(1)));
        t.Apply(new(Done: Pick(1), Sold: true));
        Assert.Equal(50, t.Percent);
        t.Add([Pick(3), Pick(4)]);
        Assert.Equal(25, t.Percent);
        t.Drop([1, 4]); // ขายไปแล้วเอาออกไม่ได้
        t.Apply(new(Done: Pick(2)));
        Assert.Equal((3, 2, 1), (t.Total, t.Done, t.Sold));
        Assert.Equal([3L], t.Waiting);
        Assert.Equal(Pick(1).Price, t.Gold);
        Assert.True(t.IsSold(1));
        Assert.False(t.IsSold(2));
    }

    // ---------- engine ----------

    [Fact]
    public async Task Engine_SellsOnlyConfirmedPicks()
    {
        _list.Add([Pick(1)]);
        _list.Order(SellWhen.Now);
        _list.Add([Pick(2)]);
        await Run(TimeSpan.FromMinutes(3));
        Assert.Equal([1L], Assert.Single(SellCommands).Picks.Select(p => p.U));
        Assert.Equal([2L], _list.Picks.Select(p => p.U));
    }

    async Task Run(TimeSpan d, Action<Engine>? setup = null)
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "t");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log) { SellList = _list };
        setup?.Invoke(e);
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

    [Theory]
    [InlineData(null)]
    [InlineData("เดินไปหาลุงโกโก้ไม่ถึง")]
    public async Task StoreCheck_GoesToCocoOnce_ReportsBack_ThenFarmsAgain(string? fails)
    {
        _w.PickShopFails = fails;
        var got = new List<CommandResult>();
        await Run(TimeSpan.FromMinutes(6), e => { e.StoreChecked += got.Add; e.RequestStoreCheck(); });
        Assert.Single(_w.Commands, c => c.cmd is CheckStoreCmd);
        Assert.Equal(fails == null, Assert.Single(got).Bag != null);
        Assert.Empty(SellCommands);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("เดินไปหาลุงโกโก้ไม่ถึง")]
    public async Task Deposit_SendsThePicksOnce_ThenFarmsAgain(string? fails)
    {
        _w.PickShopFails = fails;
        var got = new List<CommandResult>();
        DepositPick[] put = [new(7, "sword", "ดาบ"), new(-3, "ore", "แร่", true)];
        await Run(TimeSpan.FromMinutes(6), e => { e.StoreChecked += got.Add; e.RequestStoreCheck(true, put); });
        Assert.Equal(put, Assert.IsType<CheckStoreCmd>(Assert.Single(_w.Commands, c => c.cmd is CheckStoreCmd).cmd).Put);
        Assert.Equal(fails == null ? 2 : null, Assert.Single(got).Deposit?.Done);
        Assert.Equal(FakeWorld.Main, _w.Map);
        Assert.True(_w.AutoOn);
    }

    [Fact]
    public async Task BetweenTicks_HoldsTheEngineUntilTheWorkIsDone()
    {
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "t");
        _s.TickSeconds = 0;
        var runner = new Runner(new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log), new SystemClock(), _s);
        int ticks = 0;
        runner.Ticked += _ => Interlocked.Increment(ref ticks);
        runner.Start();
        while (Volatile.Read(ref ticks) < 2) await Task.Delay(5);
        bool same = await runner.BetweenTicksAsync(async () =>
        {
            await Task.Delay(50); // รายงานของรอบที่เพิ่งจบอาจตามมาทีหลังนิดเดียว
            int at = Volatile.Read(ref ticks);
            await Task.Delay(200);
            return at == Volatile.Read(ref ticks);
        }, CancellationToken.None);
        int after = Volatile.Read(ref ticks);
        for (int i = 0; i < 200 && Volatile.Read(ref ticks) == after; i++) await Task.Delay(10);
        bool resumed = Volatile.Read(ref ticks) > after;
        await runner.StopAsync();
        Assert.True(same);
        Assert.True(resumed);
    }
}
