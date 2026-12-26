using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightCamp.Core;

/// <summary>ค่าสถานะหนึ่งค่าของชิ้น เช่น ATK 42–55 (ช่วงที่สุ่มได้ 38–59)</summary>
public sealed record ItemStat(string Label, string Value, string? Range)
{
    /// <summary>ตัวเลขไว้เรียงลำดับ · ค่าเป็นช่วง (42–55) ใช้ค่ากลาง</summary>
    public double Number
    {
        get
        {
            var n = System.Text.RegularExpressions.Regex.Matches(Value.Replace(",", ""), @"\d+(\.\d+)?")
                .Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            return n.Count == 0 ? 0 : n.Average() * (Value.TrimStart().StartsWith('-') || Value.TrimStart().StartsWith('−') ? -1 : 1);
        }
    }
}

/// <summary>ออปหนึ่งแถว · Tier 0 ธรรมดา 1 ดี 2 เทพ 3 ดารา · Full = ข้อความทั้งแถวตามที่เกมเขียนเอง (เช่น ตี 2% ร่ายฟ้าผ่า) ใช้แทน ชื่อ +ค่า</summary>
public sealed record ItemOption(string Name, string? Sub, double Value, int Tier, string? TierName, string? Color, string? Full = null)
{
    [JsonIgnore] public string FullName => string.IsNullOrEmpty(Sub) ? Name : $"{Name} {Sub}";
    /// <summary>ชื่อพร้อมค่า · ออปที่เกมตั้งชื่อให้ลงท้ายด้วยเครื่องหมายลบ (ความแค้น −) ไม่ใส่ + ซ้ำ</summary>
    [JsonIgnore] public string Text => Full ?? (FullName.EndsWith('−') || FullName.EndsWith('-') ? $"{FullName}{Value:0.##}" : $"{FullName} +{Value:0.##}");
}

/// <summary>ราคาที่ผู้เล่นซื้อขายกันจริงในตลาดกลางช่วง 7 วันล่าสุด (ทุกคะแนน ทุกออปของชื่อนี้รวมกัน)</summary>
public sealed record MarketPrice(long Median, long Low, long High, long Last, int Sales, int Pieces = 0);

/// <summary>ของชื่อนี้ที่วางขายอยู่ในตลาดกลางตอนนี้: ราคาถูกสุดต่อชิ้น กี่รายการ และรวมกี่ชิ้น · Cheapest 0 = ไม่มีใครวางขาย</summary>
public sealed record MarketAsk(long Cheapest, int Listings, int Count = 0);

/// <summary>อุปกรณ์หนึ่งชิ้นในกระเป๋าหรือคลัง</summary>
public sealed record BagItem
{
    /// <summary>รหัสประจำชิ้นของเกม (ไม่ซ้ำ)</summary>
    public long U { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool InStore { get; init; }
    public string Slot { get; init; } = "";
    public string SlotName { get; init; } = "";
    public string? WType { get; init; }
    public string? WTypeName { get; init; }
    public string? Element { get; init; }
    public string? ElementName { get; init; }
    public string? RarityName { get; init; }
    public int RarityRank { get; init; }
    public string? RarityColor { get; init; }
    public int Level { get; init; }
    public int Refine { get; init; }
    /// <summary>คะแนนชิ้นที่เกมคิดให้ 0–100 · null = ชิ้นเก่าที่เกมไม่มีคะแนน</summary>
    public int? Score { get; init; }
    public string? Band { get; init; }
    public int Stars { get; init; }
    public string? Luck { get; init; }
    public List<ItemStat> Stats { get; init; } = [];
    public List<ItemOption> Options { get; init; } = [];
    /// <summary>ชิ้นนี้มีออปได้สูงสุดกี่แถว (เกม: GEAR.MAX_ROWS = 4) · 0 = ชิ้นที่ไม่มีออป (ของชุด/ชิ้นเก่า)</summary>
    public int OptMax { get; init; }
    /// <summary>จำนวนออปแบบ 1/4 · ชิ้นที่ไม่มีช่องออป = ""</summary>
    public string OptCount => OptMax > 0 ? $"{Options.Count}/{OptMax}" : Options.Count > 0 ? Options.Count.ToString() : "";
    /// <summary>ราคาที่ลุงโกโก้รับซื้อ</summary>
    public long Price { get; init; }
    /// <summary>อาชีพเราใส่ได้ไหม (ดูจากชนิดอาวุธ)</summary>
    public bool Usable { get; init; } = true;
    public bool Worn { get; init; }
    public bool InSet { get; init; }
    public bool Kept { get; init; }
    public bool NoSale { get; init; }
    /// <summary>ข้อมูลชุดเซ็ต (ชื่อเซ็ต ชิ้นในเซ็ต โบนัส 2/3 ชิ้น หรือพาสซีฟเซ็ต)</summary>
    public List<string> SetInfo { get; init; } = [];

    /// <summary>ผูกกับตัวหรือบัญชี วางขายในตลาดกลางไม่ได้</summary>
    public bool NoTrade { get; init; }
    /// <summary>ใส่สมุดสะสมได้ · ชิ้นที่ตีบวก มีประกาย หรือฝังเพชร เกมไม่ใส่ให้ทีละหลายชิ้น แอปก็ไม่ใส่</summary>
    public bool BookOk { get; init; }

    /// <summary>ความทนที่เหลือ (%) · null = ไม่มีการสึก หรือเกมไม่บอก</summary>
    public int? Durability { get; init; }
    /// <summary>เทียบกับชิ้นที่ใส่อยู่ · null = เทียบไม่ได้ (ใส่อยู่แล้ว อาชีพใส่ไม่ได้ ของแฟชั่น)</summary>
    public WearCompare? Compare { get; init; }

    public bool IsWeapon => Slot == "weapon";
    /// <summary>ขายไม่ได้เพราะอะไร · null = เลือกขายได้</summary>
    public string? Blocked => Worn ? "ใส่อยู่" : InSet ? "อยู่ในชุดที่ตั้งไว้" : NoSale ? "ขายไม่ได้" : Kept ? "ล็อกอยู่" : null;
    public string MarketKey => "item:" + Id;
}

/// <summary>วัตถุดิบและของใช้ หนึ่งชนิดในกระเป๋าหรือคลัง</summary>
public sealed record BagMaterial(string Id, string Name, string? Kind, long Count, bool InStore, long Price)
{
    /// <summary>หลังล็อก/ปลดล็อกในเกม: ของที่ล็อกขายไม่ได้ ปลดแล้วขายได้ถ้าลุงโกโก้รับซื้อ</summary>
    public BagMaterial WithLock(bool on) => this with { Locked = on, CanSell = !on && Price > 0, Quote = Quote > 0 ? Quote : Price * Count };

    /// <summary>หมวดตามแท็บในกระเป๋าของเกม (ชื่อไทยดูที่ Groups)</summary>
    public string Group { get; init; } = "mat";
    /// <summary>ลุงโกโก้รับซื้อและเกมไม่ได้ล็อกไว้</summary>
    public bool CanSell { get; init; }
    public bool Locked { get; init; }
    /// <summary>ขายหมดกองนี้วันนี้ได้เท่าไร (ขายชนิดเดิมมาก ๆ ในวันเดียวราคาตก)</summary>
    public long Quote { get; init; }
    /// <summary>รายละเอียดเพิ่ม เช่น การ์ดวิชา: สกิล พาสซีฟ ค่าติดตัว (บรรทัดละข้อ)</summary>
    public List<string> Detail { get; init; } = [];

    /// <summary>เลขประจำแถวในลิสต์ขาย: ติดลบเสมอ ไม่ชนกับเลขชิ้นของอุปกรณ์ · ชนิดเดียวกันในกระเป๋ากับในคลังคนละเลข</summary>
    [JsonIgnore]
    public long U
    {
        get
        {
            ulong h = 14695981039346656037;
            foreach (var c in (InStore ? "store:" : "bag:") + Id) h = (h ^ c) * 1099511628211;
            return -(long)(h >> 2) - 1;
        }
    }

    /// <summary>หมวดทั้งหมด เรียงแบบเดียวกับแท็บในกระเป๋าของเกม</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> Groups =
        [("mat", "วัสดุ"), ("card", "การ์ด"), ("food", "วัตถุดิบอาหาร"), ("ore", "แร่"), ("junk", "ขยะ"), ("worth", "ของมีค่า"), ("use", "ของใช้"), ("fashion", "แฟชั่น")];

    public string MarketKey => "mat:" + Id;
}

/// <summary>รูนหนึ่งเม็ดในกระเป๋ารูน (ไม่ขายให้ลุงโกโก้ · ใช้หลอมขั้นหรือวางขายในตลาดกลาง)</summary>
public sealed record BagRune(long U, string Id, string Name, string? Kind, int Tier, string RollText)
{
    [JsonIgnore] public string MarketKey => "rune:" + Id;
}

public sealed record BagSnapshot
{
    public string Character { get; init; } = "";
    public DateTimeOffset ReadUtc { get; init; }
    public int BagUsed { get; init; }
    public int BagCap { get; init; }
    public int StoreUsed { get; init; }
    public int StoreCap { get; init; }
    /// <summary>ภาษีที่หักตอนขายในตลาด (%)</summary>
    public double MarketTax { get; init; }
    public List<BagItem> Items { get; init; } = [];
    /// <summary>อุปกรณ์ที่ไม่ได้สวมอยู่ (เกมนับชิ้นที่สวมรวมไว้ในกระเป๋าด้วย)</summary>
    [JsonIgnore] public IEnumerable<BagItem> Unworn => Items.Where(i => !i.Worn);
    public List<BagMaterial> Materials { get; init; } = [];
    /// <summary>ของที่ใส่อยู่แต่ละช่อง · ไฟล์จากเวอร์ชันก่อนไม่มี (ว่าง)</summary>
    public List<EquipSlot> Equip { get; init; } = [];
    public List<BagRune> Runes { get; init; } = [];
    /// <summary>เซ็ตที่ตั้งไว้ในเกม (1 ฟาร์ม · 2 ตีบอส · 3 สำรอง)</summary>
    public List<GearSet> Sets { get; init; } = [];
    /// <summary>สมุดสะสมยังใส่ชื่อนี้ได้อีกกี่ชิ้น (ครบ 10 = ★★★) · ไม่มีในนี้ = เต็มแล้ว หรือไม่มีในสมุด</summary>
    public Dictionary<string, int> BookRoom { get; init; } = [];
}

public enum ItemAdvice { Keep, Market, Sell, Depends }

/// <summary>คำแนะนำว่าควรขายชิ้นนี้ไหม จากคะแนนของเกม อาชีพเรา และราคาตลาด</summary>
public static class ItemJudge
{
    public const int KeepScore = 75, SellScore = 40;
    /// <summary>ต้องมีคนซื้อขายอย่างน้อยเท่านี้ถึงเชื่อราคาตลาด</summary>
    public const int MinSales = 5;

    public static long? MarketNet(MarketPrice? m, double taxPercent) =>
        m is { Median: > 0 } ? (long)(m.Median * (100 - Math.Clamp(taxPercent, 0, 100)) / 100) : null;

    /// <summary>ตลาดให้มากกว่าลุงโกโก้ชัดเจน (อย่างน้อย 5 เท่า และมีคนซื้อขายจริง)</summary>
    public static bool MarketBetter(BagItem i, MarketPrice? m, double taxPercent) =>
        m is { Sales: >= MinSales } && MarketNet(m, taxPercent) is { } net && net >= Math.Max(1, i.Price) * 5;

    public static (ItemAdvice Advice, string Text, string Why) Judge(BagItem i, MarketPrice? m, double taxPercent)
    {
        bool market = MarketBetter(i, m, taxPercent);
        var price = market ? $" · ตลาดกลางขายกันราว {m!.Median:N0} หักภาษีเหลือ {MarketNet(m, taxPercent):N0} ลุงโกโก้ให้ {i.Price:N0}" : "";
        if (i.Score is not { } sc) return (ItemAdvice.Depends, "แล้วแต่", "เกมไม่มีคะแนนของชิ้นนี้" + price);
        if (i.Usable && sc >= KeepScore) return (ItemAdvice.Keep, "น่าเก็บ", $"คะแนน {sc} และอาชีพเราใส่ได้" + price);
        if (i.Usable && sc >= SellScore) return (ItemAdvice.Depends, "แล้วแต่", $"คะแนน {sc} กลาง ๆ" + price);
        var why = !i.Usable ? $"อาชีพเราใส่ไม่ได้ · คะแนน {sc}" : $"คะแนน {sc} ต่ำ";
        return market ? (ItemAdvice.Market, "น่าลงตลาด", why + price) : (ItemAdvice.Sell, "น่าขาย", why);
    }
}

/// <summary>ตัวกรองและการเรียงของหน้ากระเป๋าและคลัง · ค่าว่าง = ทั้งหมด</summary>
public sealed record BagFilter
{
    public enum Place { All, Bag, Store }
    public Place Where { get; init; }
    /// <summary>ช่องใส่ในเกม (weapon top pants hat acc ...) · Wear = อุปกรณ์สวมใส่ทุกชนิด (ทุกอย่างที่ไม่ใช่อาวุธ)</summary>
    public string Slot { get; init; } = "";
    public const string Wear = "wear";
    public string WType { get; init; } = "";
    public string Element { get; init; } = "";
    public int Stars { get; init; }
    public string Text { get; init; } = "";
    public bool UsableOnly { get; init; }
    /// <summary>ซ่อนทุกชิ้นที่อาชีพเราใส่ได้ (ตรงข้ามกับ UsableOnly) ไว้เลือกขายของอาชีพอื่น</summary>
    public bool HideUsable { get; init; }
    public bool HideBlocked { get; init; }
    /// <summary>score, price, market, level, rarity, element, name, stat:ชื่อค่า, opt:ชื่อออป</summary>
    public string Sort { get; init; } = "score";
    public bool Descending { get; init; }

    public bool InPlace(bool inStore) => Where == Place.All || Where == Place.Store == inStore;

    public bool Match(BagItem i) =>
        InPlace(i.InStore)
        && (Slot == "" || (Slot == Wear ? !i.IsWeapon : i.Slot == Slot))
        && (WType == "" || i.WType == WType)
        && (Element == "" || i.Element == Element)
        && (Stars == 0 || i.Stars == Stars)
        && (!UsableOnly || i.Usable)
        && (!HideUsable || !i.Usable)
        && (!HideBlocked || i.Blocked == null)
        && Words(Text).All(w => Has(i.Name, w) || Has(i.SlotName, w) || Has(i.WTypeName, w) || Has(i.ElementName, w)
                                || i.Options.Any(o => Has(o.FullName, w)) || i.Stats.Any(s => Has(s.Label, w)));

    public bool Match(BagMaterial m) => InPlace(m.InStore) && Words(Text).All(w => Has(m.Name, w) || Has(m.Kind, w));

    public bool Match(BagRune r) =>
        Where != Place.Store
        && Words(Text).All(w => Has(r.Name, w) || Has(r.Kind, w) || Has(r.RollText, w) || Has($"ขั้น {r.Tier}", w));

    public List<BagItem> Apply(IEnumerable<BagItem> items, Func<string, MarketPrice?>? market = null)
    {
        var list = items.Where(Match).ToList();
        if (Sort == "name" || Sort == "element")
        {
            Func<BagItem, string> text = Sort == "name" ? i => i.Name : i => i.ElementName ?? "";
            var ord = Descending ? list.OrderByDescending(text, StringComparer.CurrentCulture) : list.OrderBy(text, StringComparer.CurrentCulture);
            // ชิ้นที่ไม่มีธาตุ (ไม่ใช่อาวุธ) ไว้ท้ายเสมอ
            return (Sort == "element" ? ord.OrderBy(i => i.ElementName == null) : ord).ToList();
        }
        // ไม่มีค่านี้ = ไว้ท้ายเสมอ ไม่ว่าจะเรียงทางไหน
        double? Key(BagItem i) => Sort switch
        {
            "price" => i.Price,
            "market" => market?.Invoke(i.MarketKey)?.Median,
            "level" => i.Level,
            "rarity" => i.RarityRank,
            _ when Sort.StartsWith("stat:") => i.Stats.FirstOrDefault(s => s.Label == Sort[5..])?.Number,
            _ when Sort.StartsWith("opt:") => i.Options.Where(o => o.Name == Sort[4..]).Select(o => (double?)o.Value).Sum() is { } v && i.Options.Any(o => o.Name == Sort[4..]) ? v : null,
            _ => i.Score,
        };
        var keyed = list.Select(i => (i, k: Key(i))).OrderBy(x => x.k == null);
        return (Descending ? keyed.ThenByDescending(x => x.k) : keyed.ThenBy(x => x.k)).ThenBy(x => x.i.Name, StringComparer.Ordinal).Select(x => x.i).ToList();
    }

    /// <summary>เอาของชื่อเดียวกันมาไว้ติดกัน · ในกลุ่มคงลำดับที่เรียงมา และกลุ่มไหนมีชิ้นที่มาก่อน กลุ่มนั้นอยู่ก่อน</summary>
    public static List<List<T>> ByName<T>(IEnumerable<T> sorted, Func<T, string> name) => sorted.GroupBy(name).Select(g => g.ToList()).ToList();

    static string[] Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    static bool Has(string? s, string w) => s != null && s.Contains(w, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// ของที่ผู้ใช้เลือกไว้ขาย · Id กับ Character ไว้ตรวจซ้ำตอนขายว่าเป็นของเดิมจริง
/// วัตถุดิบ (Material) ขายไม่เกิน Count ที่ผู้ใช้เห็นตอนสั่ง ที่ฟาร์มได้เพิ่มทีหลังไม่ขาย · Price = ราคารวมทั้งกอง
/// </summary>
public sealed record SellPick(long U, string Id, string Name, string Character, long Price, long Count = 1, bool Material = false, bool InStore = false, bool Book = false)
{
    [JsonIgnore] public string MarketKey => (Material ? "mat:" : "item:") + Id;
    [JsonIgnore] public string Label => Material ? $"{Name} ×{Count:N0}" : Name;
}

/// <summary>ผลการขายของในลิสต์: ขายได้ชิ้นไหน ชิ้นไหนไม่ได้เพราะอะไร · Gone = ไม่อยู่ในกระเป๋าหรือคลังแล้ว</summary>
public sealed record PickSale(IReadOnlyList<long> Sold, IReadOnlyList<long> Gone, IReadOnlyDictionary<long, string> Failed, long Gold)
{
    /// <summary>ใส่สมุดสะสมแทนการขาย</summary>
    public IReadOnlyList<long> Booked { get; init; } = [];
}

/// <summary>ขายของในลิสต์ไปถึงไหน · Picks = รอบนี้จะขายอะไรบ้าง (ส่งตอนเริ่ม) · Now = กำลังขายชิ้นนี้ · Done = จบไปหนึ่งรายการ (Sold = ขายออก) · End = ปิดร้านแล้ว จบรอบ</summary>
public sealed record SellProgress(IReadOnlyList<SellPick>? Picks = null, SellPick? Now = null, SellPick? Done = null, bool Sold = false, bool End = false, bool Booked = false);

/// <summary>นับความคืบหน้าไว้โชว์เป็นหลอด · เพิ่มของเข้ามาระหว่างขายได้ (จำนวนทั้งหมดเพิ่มตาม)</summary>
public sealed class SaleTally
{
    readonly Dictionary<long, SellPick> _all = [];
    readonly HashSet<long> _done = [], _sold = [];
    public int Total => _all.Count;
    public int Done => _done.Count;
    public int Sold => _sold.Count;
    /// <summary>ใส่สมุดสะสมไปแล้วกี่ชิ้น</summary>
    public int Booked { get; private set; }
    /// <summary>ราคาที่ลุงโกโก้ให้ของที่ขายออกไปแล้ว</summary>
    public long Gold { get; private set; }
    public string Now { get; private set; } = "";
    /// <summary>ถึงลุงโกโก้และเริ่มขายแล้ว</summary>
    public bool Started { get; private set; }
    public double Percent => Total == 0 ? 0 : 100.0 * Done / Total;
    public bool IsSold(long u) => _sold.Contains(u);

    public void Add(IEnumerable<SellPick> picks) { foreach (var p in picks) _all[p.U] = p; }
    /// <summary>ผู้ใช้เอาออกจากลิสต์ก่อนถึงคิว</summary>
    public void Drop(IEnumerable<long> us) { foreach (var u in us) if (!_done.Contains(u)) _all.Remove(u); }
    public IEnumerable<long> Waiting => _all.Keys.Where(u => !_done.Contains(u));

    public void Apply(SellProgress p)
    {
        Started = true;
        if (p.Picks != null) Add(p.Picks);
        if (p.Now != null) Now = p.Now.Label;
        if (p.Done is not { } d) return;
        _all[d.U] = d;
        if (_done.Add(d.U) && p.Booked) Booked++;
        if (p.Sold && _sold.Add(d.U)) Gold += d.Price;
    }
}

/// <summary>ขายเมื่อไหร่: ยังไม่สั่ง · ไปขายเลย · ขายตอนตัวละครอยู่แคมป์รอบหน้า</summary>
public enum SellWhen { NotYet, Now, NextTrip }

/// <summary>ลิสต์ของที่จะขายให้ลุงโกโก้ · ผู้ใช้แก้จากหน้าจอ engine อ่านตอนทำงาน (คนละเธรด) เก็บลงไฟล์ทุกครั้งที่เปลี่ยน</summary>
public sealed class SellList
{
    sealed record Data(SellWhen When, List<SellPick> Picks, Dictionary<long, string> Notes, List<long>? Ordered = null);

    readonly object _gate = new();
    readonly string? _path;
    readonly Dictionary<long, SellPick> _picks = [];
    readonly Dictionary<long, string> _notes = [];
    /// <summary>ชิ้นที่ผู้ใช้ยืนยันสั่งขายแล้ว · ที่เลือกเพิ่มทีหลังยังไม่ขายจนกว่าจะกดยืนยัน</summary>
    readonly HashSet<long> _ordered = [];
    SellWhen _when;

    public SellList(string? path = null)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        try
        {
            if (JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is not { Picks: { } picks } d) return;
            foreach (var p in picks) _picks[p.U] = p;
            foreach (var n in d.Notes ?? []) _notes[n.Key] = n.Value;
            // ปิดแอปไปแล้วเปิดใหม่: ไม่พาตัวละครไปขายเองทันที ให้กดสั่งใหม่
            _when = d.When == SellWhen.NextTrip ? SellWhen.NextTrip : SellWhen.NotYet;
            if (_when != SellWhen.NotYet) _ordered.UnionWith((d.Ordered ?? [.. _picks.Keys]).Where(_picks.ContainsKey));
            if (_ordered.Count == 0) _when = SellWhen.NotYet;
        }
        catch (JsonException) { }
    }

    /// <summary>มีการเปลี่ยน (อาจมาจากเธรดของ engine)</summary>
    public event Action? Changed;

    string? _owner;
    /// <summary>
    /// ตัวละครที่เล่นอยู่: เห็นและขายเฉพาะของตัวนี้ ของตัวอื่นเก็บไว้ในไฟล์เดิม · null = ยังไม่รู้ (เห็นทั้งหมด)
    /// เปลี่ยนตัว = "ขายตอนนี้" ที่สั่งค้างไว้ยกเลิก (กลับมาแล้วไม่พาไปขายเองทันที เหมือนปิดแอปแล้วเปิดใหม่)
    /// </summary>
    public string? Owner
    {
        get { lock (_gate) return _owner; }
        set
        {
            bool change;
            lock (_gate)
            {
                if (_owner == value) return;
                change = _when == SellWhen.Now && _owner != null;
                if (!change) _owner = value;
            }
            if (change) Edit(() => { _ordered.Clear(); _owner = value; }); else Changed?.Invoke();
        }
    }
    bool Mine(SellPick p) => _owner == null || p.Character == _owner;
    bool MineOrdered => _ordered.Any(u => _picks.TryGetValue(u, out var p) && Mine(p));

    public SellWhen When { get { lock (_gate) return MineOrdered ? _when : SellWhen.NotYet; } }
    public IReadOnlyList<SellPick> Picks { get { lock (_gate) return _picks.Values.Where(Mine).ToList(); } }
    /// <summary>ของที่ยืนยันสั่งขายแล้ว (engine ขายเฉพาะพวกนี้)</summary>
    public IReadOnlyList<SellPick> Ordered { get { lock (_gate) return _picks.Values.Where(p => _ordered.Contains(p.U) && Mine(p)).ToList(); } }
    public bool IsOrdered(long u) { lock (_gate) return _ordered.Contains(u); }
    public bool Has(long u) { lock (_gate) return _picks.ContainsKey(u); }
    /// <summary>ขายรอบก่อนไม่ได้เพราะอะไร</summary>
    public string? NoteOf(long u) { lock (_gate) return _notes.GetValueOrDefault(u); }

    public void Add(IEnumerable<SellPick> picks) => Edit(() => { foreach (var p in picks) if (!_ordered.Contains(p.U)) { _picks[p.U] = p; _notes.Remove(p.U); } });
    public void Remove(IEnumerable<long> us) => Edit(() => { foreach (var u in us) { _picks.Remove(u); _notes.Remove(u); _ordered.Remove(u); } });
    public void Clear() => Remove(Picks.Select(p => p.U).ToList());
    /// <summary>สั่งขายทุกชิ้นที่อยู่ในลิสต์ตอนนี้ (only = เฉพาะเลขชิ้นเหล่านี้ ที่เหลือในลิสต์ยังไม่ขาย) · กดซ้ำระหว่างขาย = ขายชิ้นที่เลือกเพิ่มต่อด้วย · NotYet = เลิกขายชิ้นที่ยังไม่ได้ขาย</summary>
    public void Order(SellWhen when, IReadOnlyCollection<long>? only = null) => Edit(() =>
    {
        if (when != SellWhen.NotYet) _when = when; // ยังไม่สั่ง: ไม่เหลือใครสั่งค้างไว้แล้ว Edit ตั้งให้เอง
        var mine = _picks.Values.Where(p => Mine(p) && only?.Contains(p.U) != false).Select(p => p.U).ToList();
        if (when == SellWhen.NotYet) _ordered.ExceptWith(mine); else _ordered.UnionWith(mine);
    });

    /// <summary>อ่านกระเป๋าใหม่แล้ว: ชิ้นของตัวนี้ที่ไม่อยู่แล้ว หรือขายไม่ได้แล้ว (ใส่/ล็อก) เอาออกจากลิสต์ · คืนจำนวนที่เอาออก</summary>
    public int Sync(BagSnapshot bag)
    {
        var ok = bag.Items.Where(i => i.Blocked == null).ToDictionary(i => i.U, i => i.Id);
        foreach (var m in bag.Materials.Where(m => m.CanSell && m.Count > 0)) ok[m.U] = m.Id;
        var drop = Picks.Where(p => p.Character == bag.Character && ok.GetValueOrDefault(p.U) != p.Id).Select(p => p.U).ToList();
        if (drop.Count > 0) Remove(drop);
        // จำนวนวัตถุดิบเปลี่ยนได้: ยังไม่สั่งขาย = ตามของจริง · สั่งแล้ว = ลดได้ แต่ไม่เพิ่มเกินที่ผู้ใช้ยืนยันไว้
        var now = bag.Materials.ToDictionary(m => m.U);
        var fresh = Picks.Where(p => p.Material && p.Character == bag.Character && now.ContainsKey(p.U))
            .Select(p => (p, m: now[p.U])).Where(x => IsOrdered(x.p.U) ? x.m.Count < x.p.Count : x.m.Count != x.p.Count || x.m.Quote != x.p.Price)
            .Select(x => x.p with { Count = x.m.Count, Price = x.m.Quote }).ToList();
        if (fresh.Count > 0) Edit(() => { foreach (var p in fresh) if (_picks.ContainsKey(p.U)) _picks[p.U] = p; });
        return drop.Count;
    }

    /// <summary>
    /// ขายเสร็จรอบหนึ่ง: ที่ขายได้หรือไม่อยู่แล้วเอาออก ที่ขายไม่ได้ค้างไว้พร้อมเหตุผล และไม่ไปขายซ้ำเองจนกว่าจะกดใหม่
    /// ชิ้นที่ผู้ใช้สั่งเพิ่มระหว่างขายไม่อยู่ในผลรอบนี้ ยังสั่งค้างไว้ = ไปขายต่อ
    /// </summary>
    public void Apply(PickSale r) => Edit(() =>
    {
        foreach (var u in r.Sold.Concat(r.Gone).Concat(r.Booked)) { _picks.Remove(u); _notes.Remove(u); _ordered.Remove(u); }
        foreach (var (u, why) in r.Failed) { _ordered.Remove(u); if (_picks.ContainsKey(u)) _notes[u] = why; }
    });

    void Edit(Action change)
    {
        lock (_gate)
        {
            change();
            if (_ordered.Count == 0) _when = SellWhen.NotYet;
            if (_path != null) AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(new Data(_when, [.. _picks.Values], new(_notes), [.. _ordered])));
        }
        Changed?.Invoke();
    }
}
