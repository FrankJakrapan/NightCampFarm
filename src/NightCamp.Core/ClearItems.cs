using System.Text.Json.Serialization;

namespace NightCamp.Core;

/// <summary>กฎของแท็บเคลียร์ของ · 0 หรือว่าง = ไม่ใช้กฎนั้น · ตรงกฎ "เก็บ" ข้อเดียวก็เก็บ ที่ไม่ตรงข้อไหนเลยถึงขาย</summary>
public sealed record ClearRules
{
    /// <summary>ราคาตลาดกลางต่ำกว่านี้ = ขายลุงโกโก้ · ถึงราคานี้ = ไปรอขายในตลาดกลาง · 0 = ไม่ดูราคา ขายลุงโกโก้หมด</summary>
    public long MarketBelow { get; init; } = 15000;
    /// <summary>ตั้งราคาวางขายเทียบกับอะไร: 0 ราคาถูกสุดที่วางขายอยู่ตอนนี้ · 1 ราคาที่ขายได้ล่าสุด · 2 ราคากลาง 7 วัน</summary>
    public int AskBase { get; init; }
    /// <summary>วางขายต่างจากราคาที่เทียบกี่ % · ติดลบ = ถูกกว่า · บวก = แพงกว่า</summary>
    public int AskPct { get; init; }
    /// <summary>ชิ้นที่ไม่มีทั้งราคาซื้อขายและคนวางขาย นับว่าราคาต่ำ · false = เก็บไว้</summary>
    public bool SellUnpriced { get; init; }
    /// <summary>เก็บชิ้นที่ดีที่สุดไว้กี่ชิ้นต่อกลุ่ม</summary>
    public int KeepBest { get; init; } = 1;
    /// <summary>กลุ่มของ "ดีที่สุด": true = ต่อชนิด (มีด ธนู เสื้อ หมวก) · false = ต่อชื่อ</summary>
    public bool BestPerKind { get; init; }
    /// <summary>คิด "ดีที่สุด" เฉพาะชิ้นที่อาชีพเราใส่ได้</summary>
    public bool BestUsableOnly { get; init; } = true;
    /// <summary>เก็บชิ้นที่มีออประดับ OptTier ขึ้นไปอย่างน้อยกี่แถว</summary>
    public int OptRows { get; init; } = 1;
    /// <summary>0 ธรรมดา 1 ดี 2 เทพ 3 ดารา</summary>
    public int OptTier { get; init; } = 2;
    /// <summary>เก็บโชคระดับนี้ขึ้นไป (คำตามเกม)</summary>
    public string Luck { get; init; } = "ท็อป";
    /// <summary>เก็บคะแนนชิ้นตั้งแต่นี้ขึ้นไป</summary>
    public int MinScore { get; init; } = 60;
    /// <summary>เก็บอาวุธชนิดนี้ทุกชิ้น (รหัสชนิดอาวุธของเกม)</summary>
    public List<string> KeepWeapons { get; init; } = [];
    /// <summary>เก็บอาวุธธาตุนี้ทุกชิ้น (รหัสธาตุของเกม)</summary>
    public List<string> KeepElements { get; init; } = [];
    /// <summary>เก็บทุกชิ้นของชุดนี้ (ชื่อชุดตามเกม)</summary>
    public List<string> KeepSets { get; init; } = [];
    /// <summary>เก็บเครื่องประดับทุกชิ้น</summary>
    public bool KeepAcc { get; init; }
    /// <summary>ของที่จะขายลุงโกโก้ ใส่สมุดสะสมในเกมก่อนจนครบ 10 ชิ้นต่อชื่อ ที่เหลือค่อยขาย</summary>
    public bool BookFirst { get; init; } = true;

    public static readonly string[] LuckWords = ["บ๊วย", "กลาง", "ท็อป"];

    /// <summary>ปิดทุกกฎ = จะกลายเป็นขายทุกชิ้น จึงไม่คิดให้</summary>
    [JsonIgnore] public bool Any => MarketBelow > 0 || KeepBest > 0 || OptRows > 0 || Luck != "" || MinScore > 0 || KeepWeapons.Count > 0 || KeepElements.Count > 0 || KeepSets.Count > 0 || KeepAcc;
}

/// <summary>ชิ้นนี้ไปไหน: เก็บไว้ · ขายลุงโกโก้ · ใส่สมุดสะสม (ใส่ไม่ได้ก็ขายลุงโกโก้) · รอขายในตลาดกลาง</summary>
public enum ClearTo { Keep, Sell, Book, Market }

/// <summary>ชิ้นหนึ่งในแผนเคลียร์ · Keep = เก็บเพราะอะไร · Market = ราคาตลาดของชื่อนี้</summary>
public sealed record ClearRow(BagItem Item, ClearTo To, string? Keep, long? Market);

public static class ClearPlan
{
    /// <summary>ราคาตลาดของชื่อนี้: ราคากลางที่ซื้อขายจริง ไม่มีใช้ราคาถูกสุดที่วางอยู่ · null = ไม่มีราคาเลย</summary>
    public static long? PriceOf(MarketPrice? sold, MarketAsk? ask) => sold is { Median: > 0 } ? sold.Median : ask is { Cheapest: > 0 } ? ask.Cheapest : null;

    /// <summary>
    /// ราคาที่จะวางขาย: ราคาที่เลือกเทียบ ± % · ราคานั้นไม่มีใช้ PriceOf แทน · ไม่ต่ำกว่าที่ลุงโกโก้ให้
    /// Low = ต่ำกว่าครึ่งของราคากลาง 7 วัน (มักเพราะมีคนวางขายราคาหลุด) ให้ผู้ใช้ดูก่อน
    /// </summary>
    public static (long Price, bool Low)? AskOf(ClearRules r, MarketPrice? sold, MarketAsk? ask, long shop)
    {
        long want = r.AskBase switch { 1 => sold?.Last ?? 0, 2 => sold?.Median ?? 0, _ => ask?.Cheapest ?? 0 };
        if ((want > 0 ? want : PriceOf(sold, ask)) is not { } from) return null;
        var raw = from * (100m + Math.Clamp(r.AskPct, -90, 900)) / 100m;
        // ปัดไปทางที่ผู้ใช้เลือก: ถูกกว่า 1% ต้องถูกกว่าจริงแม้ราคาน้อย
        long price = Math.Max(Math.Max(1, shop), (long)(r.AskPct < 0 ? Math.Floor(raw) : Math.Ceiling(raw)));
        return (price, sold is { Median: > 0 } && price * 2 < sold.Median);
    }

    /// <summary>อุปกรณ์ที่ไม่ได้สวมทุกชิ้นในกระเป๋าและคลัง · held = เหตุผลที่ห้ามแตะจากนอกกฎ (ของที่เก็บไว้ คิววางขาย เลือกฝากไว้)</summary>
    public static List<ClearRow> Make(BagSnapshot bag, ClearRules r, Func<BagItem, long?> price, Func<BagItem, string?>? held = null)
    {
        if (!r.Any) return [];
        var rows = bag.Unworn.Select(i => (Item: i, Fixed: i.Blocked ?? held?.Invoke(i))).ToList();
        var best = rows.Where(x => x.Fixed == null && (x.Item.Usable || !r.BestUsableOnly))
            .GroupBy(x => r.BestPerKind ? x.Item.IsWeapon ? "weapon:" + x.Item.WType : x.Item.Slot : "id:" + x.Item.Id)
            .SelectMany(g => Ranked(g.Select(x => x.Item), r.BestPerKind).Take(Math.Max(0, r.KeepBest))).Select(i => i.U).ToHashSet();
        var plan = rows.Select(x =>
        {
            var p = price(x.Item);
            var keep = x.Fixed ?? Why(x.Item, r, p, best.Contains(x.Item.U));
            return new ClearRow(x.Item, keep != null ? ClearTo.Keep : r.MarketBelow > 0 && p >= r.MarketBelow ? ClearTo.Market : ClearTo.Sell, keep, p);
        }).ToList();
        if (!r.BookFirst) return plan;
        // ใส่สมุดเฉพาะที่จะขายลุงโกโก้ ชิ้นธรรมดาที่สุดก่อน (ลำดับเดียวกับปุ่ม ลงดาวทั้งหมด ของเกม)
        var book = plan.Where(x => x.To == ClearTo.Sell && x.Item.BookOk).GroupBy(x => x.Item.Id)
            .SelectMany(g => g.OrderBy(x => x.Item.Options.Count).ThenBy(x => x.Item.Score ?? 0).ThenBy(x => x.Item.U).Take(bag.BookRoom.GetValueOrDefault(g.Key))).Select(x => x.Item.U).ToHashSet();
        return [.. plan.Select(x => book.Contains(x.Item.U) ? x with { To = ClearTo.Book } : x)];
    }

    /// <summary>ชื่อชุดของชิ้นนี้ จากข้อมูลชุดที่อ่านมา (ชิ้นเดียวอยู่ได้หลายชุด)</summary>
    public static IEnumerable<string> SetsOf(BagItem i) => i.SetInfo.Where(s => s.StartsWith("เซ็ต", StringComparison.Ordinal) && s.Contains(": "))
        .Select(s => s[(s.IndexOf(": ", StringComparison.Ordinal) + 2)..].Split([" (", " · "], StringSplitOptions.None)[0].Trim()).Where(s => s != "").Distinct();

    static string? Why(BagItem i, ClearRules r, long? price, bool best)
    {
        if (best) return "ดีที่สุดใน" + (r.BestPerKind ? i.WTypeName ?? i.SlotName : "ชื่อนี้");
        if (r.MinScore > 0 && i.Score is { } sc && sc >= r.MinScore) return $"คะแนน {sc}";
        if (r.OptRows > 0 && i.Options.Count(o => o.Tier >= r.OptTier) is var n && n >= r.OptRows) return $"ออปตรง {n} แถว";
        if (r.Luck != "" && Array.IndexOf(ClearRules.LuckWords, i.Luck) is >= 0 and var k && k >= Array.IndexOf(ClearRules.LuckWords, r.Luck)) return "โชค " + i.Luck;
        if (r.KeepAcc && i.Slot == "acc") return "เครื่องประดับที่เก็บ";
        if (i.WType is { } w && r.KeepWeapons.Contains(w)) return "อาวุธที่เก็บ: " + (i.WTypeName ?? w);
        if (i.Element is { } el && r.KeepElements.Contains(el)) return "ธาตุที่เก็บ: " + (i.ElementName ?? el);
        if (SetsOf(i).FirstOrDefault(r.KeepSets.Contains) is { } set) return "ชุดที่เก็บ: " + set;
        // ชิ้นที่เกมไม่ให้คะแนน เทียบกับขั้นต่ำที่ตั้งไว้ไม่ได้: ไม่เดาว่าต่ำ
        if (r.MinScore > 0 && i.Score == null) return "ไม่มีคะแนน";
        if (r.MarketBelow > 0 && price == null && !r.SellUnpriced) return "ไม่มีราคาตลาด";
        if (r.MarketBelow > 0 && price >= r.MarketBelow && i.NoTrade) return $"ตลาดราว {price:N0} แต่ชิ้นนี้ซื้อขายไม่ได้";
        return null;
    }

    /// <summary>คะแนนชิ้นเทียบกันได้เฉพาะชื่อเดียวกัน · ข้ามชื่อใช้ตัวเทียบพลังของเกมก่อน แล้วเลเวล แล้วค่อยคะแนน</summary>
    static IEnumerable<BagItem> Ranked(IEnumerable<BagItem> items, bool acrossNames) =>
        (acrossNames ? items.OrderByDescending(i => i.Compare?.Power ?? double.NegativeInfinity).ThenByDescending(i => i.Level) : items.OrderBy(_ => 0))
            .ThenByDescending(i => i.Score ?? -1).ThenByDescending(i => i.Options.Sum(o => o.Tier + 1)).ThenByDescending(i => i.Refine).ThenBy(i => i.U);
}
