using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แท็บเคลียร์ของ: ชิ้นไหนเก็บ ชิ้นไหนไปลิสต์ขาย</summary>
public sealed class ClearItemsTests
{
    /// <summary>ปิดทุกกฎ แล้วเปิดเฉพาะที่จะทดสอบ</summary>
    static readonly ClearRules Off = new() { MarketBelow = 0, KeepBest = 0, OptRows = 0, Luck = "", MinScore = 0 };

    static BagItem Gear(long u, int? score = 30, string id = "a", int level = 10) =>
        new() { U = u, Id = id, Name = id, Slot = "weapon", WType = "dagger", WTypeName = "มีดคู่", Score = score, Level = level };
    static ItemOption Opt(int tier) => new("STR", null, 5, tier, null, null);
    static long[] Sold(ClearRules r, long? price, params BagItem[] items) =>
        ClearPlan.Make(new() { Items = [.. items] }, r, _ => price).Where(x => x.To is ClearTo.Sell or ClearTo.Book).Select(x => x.Item.U).ToArray();

    [Fact]
    public void MinScore_SellsLower_ButBestOptionsAndLuckSurvive()
    {
        var r = Off with { MinScore = 60, KeepBest = 1, OptRows = 1, OptTier = 2, Luck = "ท็อป" };
        BagItem[] items =
        [
            Gear(1, 80, "x"), Gear(2, 40), Gear(3, 35), Gear(4, 20) with { Options = [Opt(2)] }, Gear(5, 20) with { Luck = "ท็อป" },
            Gear(6, 20) with { Options = [Opt(1), Opt(1)], Luck = "กลาง" },
        ];
        Assert.Equal([3, 6], Sold(r, 10, items)); // 2 = ดีที่สุดของชื่อ a แม้คะแนนไม่ถึง
    }

    static ClearTo To(ClearRules r, long? price, BagItem i) => ClearPlan.Make(new() { Items = [i] }, r, _ => price).Single().To;

    [Fact]
    public void MarketPrice_AtTheLimitGoesToMarket_BelowIsSold_AndNoPriceIsKeptUnlessAllowed()
    {
        var r = Off with { MarketBelow = 1000 };
        Assert.Equal(ClearTo.Market, To(r, 1000, Gear(1)));
        Assert.Equal(ClearTo.Sell, To(r, 999, Gear(1)));
        Assert.Equal(ClearTo.Keep, To(r, null, Gear(1)));
        Assert.Equal(ClearTo.Sell, To(r with { SellUnpriced = true }, null, Gear(1)));
        Assert.Equal(ClearTo.Keep, To(r, 1000, Gear(1) with { NoTrade = true }));
        Assert.Equal(ClearTo.Keep, To(r with { KeepBest = 1 }, 1000, Gear(1))); // กฎเก็บมาก่อนราคา
        Assert.Equal(15000, new ClearRules().MarketBelow);
    }

    [Fact]
    public void AskingPrice_FollowsTheChosenBaseAndPercent()
    {
        var sold = new MarketPrice(20000, 15000, 30000, 24000, 9);
        var ask = new MarketAsk(18000, 3);
        long? P(ClearRules r, MarketPrice? s, MarketAsk? a, long shop = 500) => ClearPlan.AskOf(r, s, a, shop)?.Price;
        Assert.Equal(18000, P(Off, sold, ask)); // ค่าเริ่มต้น = เท่าราคาถูกสุดที่วางอยู่
        Assert.Equal(16200, P(Off with { AskPct = -10 }, sold, ask));
        Assert.Equal(26400, P(Off with { AskBase = 1, AskPct = 10 }, sold, ask));
        Assert.Equal(19000, P(Off with { AskBase = 2, AskPct = -5 }, sold, ask));
        Assert.Equal(18000, P(Off with { AskPct = -10 }, sold, new(0, 0))); // ไม่มีคนวาง: ใช้ราคากลางแทน
        Assert.Equal(16200, P(Off with { AskBase = 1, AskPct = -10 }, null, ask)); // ไม่เคยขาย: ใช้ราคาที่วางอยู่แทน
        Assert.Null(P(Off, null, null));
        Assert.Equal(98, P(Off with { AskPct = -1 }, null, new(99, 1), 1)); // ถูกกว่าต้องถูกกว่าจริง
        Assert.Equal(500, P(Off with { AskPct = -50 }, null, new(600, 1))); // ไม่ต่ำกว่าลุงโกโก้
    }

    [Fact]
    public void AskingPrice_FlagsAListingFarBelowTheUsualPrice()
    {
        var sold = new MarketPrice(20000, 15000, 30000, 24000, 9);
        Assert.True(ClearPlan.AskOf(Off, sold, new(900, 1), 500)!.Value.Low);
        Assert.False(ClearPlan.AskOf(Off, sold, new(10000, 1), 500)!.Value.Low);
    }

    [Fact]
    public void KeepsChosenWeaponsElementsAndSets()
    {
        var bow = Gear(1) with { WType = "bow", Element = "fire", SetInfo = ["เซ็ต: ฟักทอง (2/3)", "ชิ้นในเซ็ต: หมวก · เสื้อ"] };
        var gem = Gear(2) with { SetInfo = ["เซ็ตบอส: ราชาตั๊กแตน"] };
        Assert.Equal([2], Sold(Off with { KeepWeapons = ["bow"] }, null, bow, gem));
        Assert.Equal([2], Sold(Off with { KeepElements = ["fire"] }, null, bow, gem));
        Assert.Equal([2], Sold(Off with { KeepSets = ["ฟักทอง"] }, null, bow, gem));
        Assert.Equal([1], Sold(Off with { KeepSets = ["ราชาตั๊กแตน"] }, null, bow, gem));
    }

    [Fact]
    public void KeepAcc_KeepsEveryAccessory_EvenAboveTheMarketLimit()
    {
        var ring = Gear(1) with { Slot = "acc", WType = null, WTypeName = null };
        var r = Off with { MarketBelow = 1000 };
        Assert.Equal([1, 2], Sold(r, 10, ring, Gear(2)));
        Assert.Equal([2], Sold(r with { KeepAcc = true }, 10, ring, Gear(2)));
        Assert.Equal(ClearTo.Keep, To(r with { KeepAcc = true }, 5000, ring));
    }

    [Fact]
    public void Book_TakesPlainPiecesUpToItsRoom_AndNeverMarketOrKept()
    {
        var bag = new BagSnapshot
        {
            BookRoom = new() { ["a"] = 2 },
            Items = [Gear(1, 90) with { BookOk = true }, Gear(2, 10), Gear(3, 30) with { BookOk = true }, Gear(4, 20) with { BookOk = true }, Gear(5, 40) with { BookOk = true }, Gear(6, 5, "b") with { BookOk = true }],
        };
        var r = Off with { MinScore = 60 };
        var to = ClearPlan.Make(bag, r, _ => null).ToDictionary(x => x.Item.U, x => x.To);
        Assert.Equal([ClearTo.Keep, ClearTo.Sell, ClearTo.Book, ClearTo.Book, ClearTo.Sell, ClearTo.Sell], to.OrderBy(x => x.Key).Select(x => x.Value));
        Assert.DoesNotContain(ClearPlan.Make(bag, r with { BookFirst = false }, _ => null), x => x.To == ClearTo.Book);
        Assert.DoesNotContain(ClearPlan.Make(bag, r with { MarketBelow = 100 }, _ => 100), x => x.To == ClearTo.Book);
    }

    [Fact]
    public void BookedPieces_LeaveTheSellList_ButAreNotCountedAsSold()
    {
        var pick = new SellPick(1, "a", "a", "me", 50, Book: true);
        var list = new SellList();
        list.Add([pick]);
        list.Order(SellWhen.Now);
        var tally = new SaleTally();
        tally.Apply(new(Picks: [pick]));
        tally.Apply(new(Done: pick, Booked: true));
        list.Apply(new PickSale([], [], new Dictionary<long, string>(), 0) { Booked = [1] });
        Assert.Empty(list.Picks);
        Assert.Equal((1, 0, 1, 0L), (tally.Done, tally.Sold, tally.Booked, tally.Gold));
    }

    [Fact]
    public void Price_UsesRealSalesFirst_ThenCheapestListing()
    {
        Assert.Equal(500, ClearPlan.PriceOf(new(500, 1, 9, 5, 3), new(90, 1)));
        Assert.Equal(90, ClearPlan.PriceOf(null, new(90, 1)));
        Assert.Null(ClearPlan.PriceOf(null, new(0, 0)));
    }

    [Fact]
    public void Options_NeedEnoughRowsOfTheTier()
    {
        var r = Off with { OptRows = 2, OptTier = 1 };
        Assert.Equal([1, 3], Sold(r, null, Gear(1) with { Options = [Opt(1), Opt(0)] }, Gear(2) with { Options = [Opt(1), Opt(3)] }, Gear(3)));
    }

    [Fact]
    public void Luck_MiddleKeepsMiddleAndTop()
    {
        Assert.Equal([1, 4], Sold(Off with { Luck = "กลาง" }, null, Gear(1) with { Luck = "บ๊วย" }, Gear(2) with { Luck = "กลาง" }, Gear(3) with { Luck = "ท็อป" }, Gear(4)));
    }

    [Fact]
    public void Best_PerNameUsesScore_PerKindUsesGamePowerThenLevel()
    {
        BagItem[] items = [Gear(1, 90, "low", 10), Gear(2, 30, "high", 60), Gear(3, 20, "high", 60)];
        Assert.Equal([3], Sold(Off with { KeepBest = 1 }, null, items));
        Assert.Equal([1, 3], Sold(Off with { KeepBest = 1, BestPerKind = true }, null, items));
        items[0] = items[0] with { Compare = new("weapon", 5, 5, 0) };
        items[1] = items[1] with { Compare = new("weapon", -20, -20, 0) };
        Assert.Equal([2, 3], Sold(Off with { KeepBest = 1, BestPerKind = true }, null, items));
    }

    [Fact]
    public void Best_CanSkipOtherJobsGear()
    {
        var other = Gear(1) with { Usable = false };
        Assert.Equal([1], Sold(Off with { KeepBest = 1 }, null, other));
        Assert.Empty(Sold(Off with { KeepBest = 1, BestUsableOnly = false }, null, other));
    }

    [Fact]
    public void NeverTouches_WornSetLockedOrHeld_AndTheyDoNotUseUpTheBestSlots()
    {
        var bag = new BagSnapshot { Items = [Gear(1, 99) with { Worn = true }, Gear(2, 98) with { InSet = true }, Gear(3, 97) with { Kept = true }, Gear(4, 96), Gear(5, 50) with { InStore = true }, Gear(6, 40)] };
        var rows = ClearPlan.Make(bag, Off with { KeepBest = 1 }, _ => null, i => i.U == 4 ? "อยู่ในคิววางขาย" : null);
        Assert.DoesNotContain(rows, x => x.Item.U == 1);
        Assert.Equal([6], rows.Where(x => x.To is ClearTo.Sell or ClearTo.Book).Select(x => x.Item.U));
        Assert.Equal("อยู่ในคิววางขาย", rows.Single(x => x.Item.U == 4).Keep);
    }

    [Fact]
    public void NoScore_IsKeptWhenAMinimumIsSet() => Assert.Empty(Sold(Off with { MinScore = 60 }, null, Gear(1, null)));

    [Fact]
    public void AllRulesOff_SellsNothing() => Assert.Empty(Sold(Off, 1, Gear(1)));

    [Fact]
    public void Rules_SurviveSettingsFile_AndOldFilesGetDefaults()
    {
        var s = new AppSettings { ClearRules = Off with { MarketBelow = 777, Luck = "กลาง", BestPerKind = true, KeepSets = ["ฟักทอง"], KeepAcc = true, BookFirst = false } };
        static string Json(ClearRules r) => JsonSerializer.Serialize(r);
        Assert.Equal(Json(s.ClearRules), Json(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!.ClearRules));
        Assert.Equal(Json(new()), Json(JsonSerializer.Deserialize<AppSettings>("{}")!.ClearRules));
    }
}
