namespace NightCamp.Core;

/// <summary>ของหนึ่งชื่อบนชั้นตลาดกลาง (รวมทุกรายการที่วางขายอยู่) · Key แบบ item:รหัส mat:รหัส pot:รหัส</summary>
public sealed record MarketCard
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>ชนิดตามที่เกมเรียก เช่น "อาวุธ · Lv 99" "วัสดุ"</summary>
    public string Kind { get; init; } = "";
    public string Currency { get; init; } = "coin";
    /// <summary>ราคาถูกสุดต่อชิ้นที่วางขายอยู่</summary>
    public long Cheapest { get; init; }
    /// <summary>จำนวนชิ้นรวมทุกรายการ</summary>
    public int Count { get; init; }
    public int Listings { get; init; }
    public int Sellers { get; init; }
    /// <summary>คะแนนชิ้นสูงสุดที่วางขาย · null = ของที่ไม่มีคะแนน</summary>
    public int? ScoreMax { get; init; }
    /// <summary>รายการล่าสุดลงขายเมื่อไหร่</summary>
    public DateTimeOffset? LastAt { get; init; }
}

/// <summary>หนึ่งหน้าของชั้นตลาด (เกมให้หน้าละ 24 ชื่อ)</summary>
public sealed record MarketShelf(List<MarketCard> Cards, int Total, int Page, int Per)
{
    public int Pages => Per <= 0 ? 1 : Math.Max(1, (Total + Per - 1) / Per);
}

/// <summary>ของหนึ่งรายการที่ผู้เล่นวางขาย</summary>
public sealed record MarketListing
{
    public string Id { get; init; } = "";
    public string Seller { get; init; } = "";
    public string Currency { get; init; } = "coin";
    /// <summary>ราคาต่อชิ้น</summary>
    public long Price { get; init; }
    /// <summary>เหลือกี่ชิ้น · CountStart = ตอนลงขายมีกี่ชิ้น</summary>
    public int Count { get; init; }
    public int CountStart { get; init; }
    public DateTimeOffset At { get; init; }
    public DateTimeOffset Expires { get; init; }
    public int? Score { get; init; }
    public string? Band { get; init; }
    public int Stars { get; init; }
    public int Refine { get; init; }
    public List<ItemOption> Options { get; init; } = [];
    public List<ItemStat> Stats { get; init; } = [];
    /// <summary>ของที่ตัวละครเราวางขายเอง</summary>
    public bool Mine { get; init; }
    public int TaxPct { get; init; }

    /// <summary>ลงขายมานานแค่ไหน · ช่วงที่เหลือก่อนหมดอายุ (ติดลบ = หมดแล้ว)</summary>
    public TimeSpan Age(DateTimeOffset now) => now - At;
    public TimeSpan Left(DateTimeOffset now) => Expires - now;
}

/// <summary>ทุกรายการของชื่อเดียว เรียงจากถูกไปแพง · Total = จำนวนรายการทั้งหมดในตลาด (อ่านมาไม่ครบถ้าเกินที่ขอ)</summary>
public sealed record MarketListings(string Key, List<MarketListing> List, int Total, List<string>? SetInfo = null)
{
    public bool Complete => List.Count >= Total;
    public long? Cheapest => List.Count == 0 ? null : List.Min(l => l.Price);
    public long? Dearest => List.Count == 0 ? null : List.Max(l => l.Price);
    public int Pieces => List.Sum(l => l.Count);
    public int StartPieces => List.Sum(l => Math.Max(l.CountStart, l.Count));
    public int SoldInActive => Math.Max(0, StartPieces - Pieces);
    public int Sellers => List.Select(l => l.Seller).Distinct().Count();

    /// <summary>ราคากลางของที่วางขายอยู่ (นับทีละชิ้น ไม่ใช่ทีละรายการ)</summary>
    public long? Median
    {
        get
        {
            var each = List.Where(l => l.Count > 0).OrderBy(l => l.Price).SelectMany(l => Enumerable.Repeat(l.Price, Math.Min(l.Count, 10_000))).ToList();
            return each.Count == 0 ? null : each[each.Count / 2];
        }
    }
}

public static class MarketText
{
    /// <summary>"3 วัน 4 ชม." "5 ชม. 20 นาที" "12 นาที" · ใช้กับทั้งเวลาที่ผ่านมาและเวลาที่เหลือ</summary>
    public static string Span(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalDays >= 1) return t.Hours > 0 ? $"{(int)t.TotalDays} วัน {t.Hours} ชม." : $"{(int)t.TotalDays} วัน";
        if (t.TotalHours >= 1) return t.Minutes > 0 ? $"{(int)t.TotalHours} ชม. {t.Minutes} นาที" : $"{(int)t.TotalHours} ชม.";
        return $"{Math.Max(1, (int)t.TotalMinutes)} นาที";
    }

    /// <summary>ราคาพร้อมหน่วย: เหรียญไม่ต้องบอก · เพชรบอก 💎</summary>
    public static string Price(long v, string currency) => currency == "gem" ? $"💎 {v:N0}" : $"{v:N0}";

    /// <summary>ถ้าวางขาย (เหรียญ): ยอดรวม ภาษีตลาด ได้รับเมื่อขายหมด และมัดจำตอนวาง · ตัวเลขประมาณ เกมคิดจริงตอนวาง</summary>
    public static (long Gross, long Tax, long Net, long Deposit) Sale(long price, long count, double taxPct, double depositPct = DepositPct)
    {
        long gross = Math.Max(0, price) * Math.Max(0, count), tax = (long)Math.Floor(gross * taxPct / 100), deposit = (long)Math.Floor(gross * depositPct / 100);
        return (gross, tax, gross - tax, deposit);
    }

    /// <summary>มัดจำตอนวางขาย (% ของยอดรวม คืนตามส่วนที่ขายได้) ตามกติกาของเกม</summary>
    public const double DepositPct = 2;

    /// <summary>ข้อความแถวตลาดกลาง (แถบซ้ายมือ): จำนวนชิ้นและรายการที่ตั้งขายอยู่ตอนนี้ + ยอดขายออกใน 7 วันล่าสุด</summary>
    public static (string Listings, string Sales, bool HasSales) ShelfActivity(MarketCard c, MarketPrice? hist, bool histReady) =>
        ($"ตอนนี้มีขาย {c.Count:N0} ชิ้น ({c.Listings:N0} รายการ)",
            !histReady ? "" : hist is { Sales: > 0 }
                ? $"ขายออกแล้ว {(hist.Pieces > 0 ? hist.Pieces : hist.Sales):N0} ชิ้น ({hist.Sales:N0} ครั้ง) · 7 วัน"
                : "7 วัน ยังขายไม่ออก",
            hist is { Sales: > 0 });

    /// <summary>ข้อความราคาต่ำสุด + สถิติตั้งขาย/ขายออก (7 วัน) สำหรับแถบซ้ายมือใน "วางขายของฉัน"</summary>
    public static (string AskTop, bool HasAsk, string Summary) HeldSummary(MarketAsk? ask, MarketPrice? hist, bool statsReady, string currency = "coin")
    {
        if (!statsReady && ask == null && hist == null)
            return ("กำลังอ่านราคา...", false, "กำลังอ่านราคาต่ำสุดและสถิติ 7 วัน...");
        var top = ask is { Cheapest: > 0 } ? "ถูกสุด " + Price(ask.Cheapest, currency) : "ไม่มีคนวางขาย";
        var listed = ask is { Listings: > 0 } ? $"ตอนนี้มีขาย {ask.Count:N0} ชิ้น ({ask.Listings:N0} รายการ)" : "ตอนนี้มีขาย 0 ชิ้น (0 รายการ)";
        var bought = hist is { Sales: > 0 }
            ? $"ขายออกแล้ว {(hist.Pieces > 0 ? hist.Pieces : hist.Sales):N0} ชิ้น ({hist.Sales:N0} ครั้ง · 7 วัน" + (hist.Median > 0 ? $" · กลาง {Price(hist.Median, currency)}" : "") + ")"
            : "7 วัน ยังขายไม่ออก";
        return (top, ask is { Cheapest: > 0 }, $"{listed} · {bought}");
    }
}

/// <summary>ของในกระเป๋าที่วางขายในตลาดกลางได้ (ชุดเดียวกับที่หน้าวางขายของเกมให้เลือก) · K = item / mat / pot / rune · Count = จำนวนจริงที่ขายได้ตอนอ่าน</summary>
public sealed record MarketHeld
{
    public string K { get; init; } = "";
    public string Id { get; init; } = "";
    /// <summary>เลขประจำชิ้นของอุปกรณ์หรือรูน · ของที่นับเป็นกอง = 0</summary>
    public long U { get; init; }
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    public long Count { get; init; }
    public int? Score { get; init; }
    public string? Band { get; init; }
    public int Stars { get; init; }
    public int Refine { get; init; }
    public string? Color { get; init; }
    public List<ItemOption> Options { get; init; } = [];
    /// <summary>อุปกรณ์ชิ้นนี้อยู่ในคลัง (แอปเบิกออกมาวางให้ตอนอยู่ร้าน)</summary>
    public bool InStore { get; init; }
    /// <summary>ของกอง: ในจำนวน Count อยู่ในคลังกี่ชิ้น</summary>
    public long StoreCount { get; init; }
    /// <summary>ผู้เล่นล็อกไว้ในเกม · ใส่คิวแล้วแอปปลดล็อกให้ก่อนวาง</summary>
    public bool Locked { get; init; }

    /// <summary>หมวดในหน้าวางขาย: item mat card look rune pot · การ์ดกับแว่น/แฟชั่นเกมนับเป็นวัสดุ (mat) แยกออกมาให้หาง่าย</summary>
    public string Group => K != "mat" ? K : Id.StartsWith("bl_card_", StringComparison.Ordinal) ? "card" : Id.StartsWith("fc_", StringComparison.Ordinal) ? "look" : "mat";

    /// <summary>ขายทีละชิ้น (อุปกรณ์ รูน) · นอกนั้นขายเป็นกองได้</summary>
    public bool Single => K is "item" or "rune";
    /// <summary>ชื่อของในตลาด (ชั้นเดียวกันกับ MarketCard.Key)</summary>
    public string Key => K + ":" + Id;
    /// <summary>ระบุของชิ้นนี้ในคิว: อุปกรณ์/รูนรายชิ้น · ของกองรายชนิด</summary>
    public string Ref => Single ? $"{K}:{Id}:{U}" : Key;
}

/// <summary>ของที่วางขายได้ทั้งหมดของตัวละครหนึ่ง ตอนที่อ่าน</summary>
public sealed record MarketHeldSnapshot(string Character, List<MarketHeld> Items, DateTimeOffset ReadUtc);

/// <summary>รายการที่เราวางขายในตลาดกลาง (หน้า ของฉัน ของเกม) · State: open = วางอยู่ · sold = ขายหมดแล้ว · อื่น ๆ ตามที่เกมส่งมา</summary>
public sealed record MyListing
{
    public string Id { get; init; } = "";
    public string K { get; init; } = "";
    public string ItemId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    /// <summary>ราคาต่อชิ้น (เหรียญ)</summary>
    public long Price { get; init; }
    /// <summary>เหลือกี่ชิ้น · CountStart = ตอนวางมีกี่ชิ้น · Sales = ขายไปกี่ชิ้น</summary>
    public int Count { get; init; }
    public int CountStart { get; init; }
    public int Sales { get; init; }
    public string State { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public DateTimeOffset Expires { get; init; }
    public double TaxPct { get; init; }
    public long Deposit { get; init; }
    public int? Score { get; init; }
    public string? Band { get; init; }
    public int Stars { get; init; }
    public int Refine { get; init; }
    public string? Color { get; init; }
    public List<ItemOption> Options { get; init; } = [];

    public string Key => K + ":" + ItemId;
    public bool Open => State == "open";
    public int Sold => Math.Max(Sales, Math.Max(0, CountStart - Count));
    /// <summary>เงินที่ได้จากชิ้นที่ขายไปแล้ว หลังหักภาษี</summary>
    public long Net => (long)Math.Round(Price * (double)Sold * (1 - (TaxPct / 100)));
    public string StateText => State switch
    {
        "open" => Sold > 0 ? $"วางอยู่ · ขายไป {Sold:N0}/{CountStart:N0}" : "วางอยู่",
        "sold" => "ขายหมดแล้ว",
        "expired" => "หมดเวลา",
        "cancelled" or "canceled" => "ถอนแล้ว",
        _ => State,
    };
}

public sealed record MyListingsSnapshot(string Character, List<MyListing> Items, DateTimeOffset ReadUtc)
{
    public IEnumerable<MyListing> OpenItems => Items.Where(i => i.Open);
    public long OpenValue => OpenItems.Sum(i => i.Price * i.Count);
    public long SoldNet => Items.Sum(i => i.Net);
}

/// <summary>ของหนึ่งรายการที่ตั้งไว้ให้วางขายในตลาดกลาง (วางให้ตอนไปซื้อขายที่ลุงโกโก้) · Price = ราคาต่อชิ้นเป็นเหรียญ</summary>
public sealed record MarketOrder(string Ref, string K, string Id, long U, string Name, string Character, long Price, long Count, DateTimeOffset AddedUtc)
{
    public bool Single => K is "item" or "rune";
    public string Key => K + ":" + Id;
    public long Total => Price * Count;
    public string Label => Single ? Name : $"{Name} ×{Count:N0}";

    public static MarketOrder Of(MarketHeld h, string character, long price, long count, DateTimeOffset now) =>
        new(h.Ref, h.K, h.Id, h.U, h.Name + (h.Refine > 0 ? $" +{h.Refine}" : ""), character, price, h.Single ? 1 : Math.Clamp(count, 1, Math.Max(1, h.Count)), now);
}

/// <summary>
/// ผลการวางขายรอบหนึ่ง · Listed = วางแล้ว (Ref → ข้อความ) · Gone = ไม่มีของแล้ว · Failed = วางไม่ได้ ต้องแก้ก่อน (ไม่ลองเองอีก)
/// Waiting = ยังวางไม่ได้ตอนนี้ (ชั้นเต็ม เกมไม่ตอบ) ลองใหม่รอบหน้า
/// </summary>
public sealed record MarketPostResult(IReadOnlyDictionary<string, string> Listed, IReadOnlyList<string> Gone, IReadOnlyDictionary<string, string> Failed, IReadOnlyDictionary<string, string> Waiting, long DepositTotal = 0)
{
    public string Text => (Listed.Count > 0 ? $"วางขายแล้ว {Listed.Count} รายการ" : "ยังไม่ได้วางขาย")
        + (Gone.Count > 0 ? $" · ไม่มีของแล้ว {Gone.Count} รายการ" : "")
        + (Failed.Count > 0 ? $" · วางไม่ได้ {Failed.Count} รายการ ({string.Join(", ", Failed.Values.Distinct())})" : "")
        + (Waiting.Count > 0 ? $" · รอรอบหน้า {Waiting.Count} รายการ ({string.Join(", ", Waiting.Values.Distinct())})" : "");
}

/// <summary>
/// คิววางขายในตลาดกลาง · ผู้ใช้ตั้งราคาและจำนวนไว้ก่อน engine วางให้ตอนไปซื้อขายที่ลุงโกโก้ (คนละเธรด) เก็บลงไฟล์ทุกครั้งที่เปลี่ยน
/// จำนวนไม่เกินของจริง: อ่านกระเป๋าใหม่แล้วของน้อยลง = ลดตาม · ไม่มีแล้ว = เอาออก
/// </summary>
public sealed class MarketQueue
{
    sealed record Data(List<MarketOrder> Orders, Dictionary<string, string> Notes);

    readonly object _gate = new();
    readonly string? _path;
    readonly Dictionary<string, MarketOrder> _orders = [];
    /// <summary>วางไม่ได้เพราะอะไร (ต้องแก้ก่อน ไม่ลองเองอีกจนกว่าจะกดลองใหม่หรือแก้ราคา)</summary>
    readonly Dictionary<string, string> _notes = [];
    /// <summary>รอบก่อนยังวางไม่ได้เพราะอะไร (ลองเองรอบหน้า)</summary>
    readonly Dictionary<string, string> _waits = [];
    string? _owner;

    public MarketQueue(string? path = null)
    {
        _path = path;
        if (path == null || !File.Exists(path)) return;
        try
        {
            if (System.Text.Json.JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is not { Orders: { } list } d) return;
            foreach (var o in list) _orders[o.Ref] = o;
            foreach (var n in d.Notes ?? []) if (_orders.ContainsKey(n.Key)) _notes[n.Key] = n.Value;
        }
        catch (System.Text.Json.JsonException) { }
    }

    /// <summary>มีการเปลี่ยน (อาจมาจากเธรดของ engine)</summary>
    public event Action? Changed;

    /// <summary>ตัวละครที่เล่นอยู่: เห็นและวางเฉพาะของตัวนี้ · null = ยังไม่รู้</summary>
    public string? Owner
    {
        get { lock (_gate) return _owner; }
        set { lock (_gate) { if (_owner == value) return; _owner = value; } Changed?.Invoke(); }
    }

    /// <summary>ผลรอบล่าสุด (ไว้โชว์)</summary>
    public string? LastText { get; private set; }
    public DateTimeOffset? LastUtc { get; private set; }

    bool Mine(MarketOrder o) => _owner == null || o.Character == _owner;

    public IReadOnlyList<MarketOrder> Orders { get { lock (_gate) return _orders.Values.Where(Mine).OrderBy(o => o.AddedUtc).ToList(); } }
    /// <summary>รายการที่ engine จะวางให้ (ไม่รวมที่ติดเหตุต้องแก้)</summary>
    public IReadOnlyList<MarketOrder> Ready { get { lock (_gate) return _orders.Values.Where(o => Mine(o) && !_notes.ContainsKey(o.Ref)).OrderBy(o => o.AddedUtc).ToList(); } }
    public bool Has(string r) { lock (_gate) return _orders.ContainsKey(r); }
    public MarketOrder? Get(string r) { lock (_gate) return _orders.GetValueOrDefault(r); }
    /// <summary>เหตุที่วางไม่ได้ · Stuck = ต้องแก้ก่อน (ไม่ลองเอง)</summary>
    public (string Text, bool Stuck)? NoteOf(string r)
    {
        lock (_gate) return _notes.TryGetValue(r, out var n) ? (n, true) : _waits.TryGetValue(r, out var w) ? (w, false) : null;
    }

    /// <summary>เพิ่มหรือแก้ราคา/จำนวน (ของเดิมในคิว = แทนที่ และลองวางใหม่)</summary>
    public void Put(MarketOrder o) => Edit(() => { _orders[o.Ref] = o; _notes.Remove(o.Ref); _waits.Remove(o.Ref); });
    public void Remove(IEnumerable<string> refs) => Edit(() => { foreach (var r in refs) { _orders.Remove(r); _notes.Remove(r); _waits.Remove(r); } });
    /// <summary>ลองวางรายการที่ติดเหตุอีกครั้ง</summary>
    public void Retry() => Edit(() => { foreach (var o in _orders.Values.Where(Mine)) _notes.Remove(o.Ref); });

    /// <summary>อ่านของจริงมาใหม่: ของตัวนี้ที่ไม่มีแล้วเอาออก จำนวนเกินของจริงลดลงให้เท่าของจริง · คืนจำนวนรายการที่เอาออก</summary>
    public int Sync(MarketHeldSnapshot held)
    {
        var have = held.Items.GroupBy(h => h.Ref).ToDictionary(g => g.Key, g => g.Sum(h => h.Count));
        int dropped = 0;
        var changed = false;
        lock (_gate)
        {
            foreach (var o in _orders.Values.Where(o => o.Character == held.Character).ToList())
            {
                var n = have.GetValueOrDefault(o.Ref);
                if (n <= 0) { _orders.Remove(o.Ref); _notes.Remove(o.Ref); _waits.Remove(o.Ref); dropped++; changed = true; }
                else if (!o.Single && o.Count > n) { _orders[o.Ref] = o with { Count = n }; changed = true; }
            }
        }
        if (changed) Edit(() => { });
        return dropped;
    }

    /// <summary>วางเสร็จรอบหนึ่ง: ที่วางแล้วหรือไม่มีแล้วเอาออก · วางไม่ได้ค้างไว้พร้อมเหตุ · ยังวางไม่ได้ตอนนี้ ลองรอบหน้า</summary>
    public void Apply(MarketPostResult r, DateTimeOffset now) => Edit(() =>
    {
        foreach (var x in r.Listed.Keys.Concat(r.Gone)) { _orders.Remove(x); _notes.Remove(x); _waits.Remove(x); }
        foreach (var (x, why) in r.Failed) if (_orders.ContainsKey(x)) { _notes[x] = why; _waits.Remove(x); }
        foreach (var (x, why) in r.Waiting) if (_orders.ContainsKey(x)) _waits[x] = why;
        LastText = r.Text;
        LastUtc = now;
    });

    void Edit(Action change)
    {
        lock (_gate)
        {
            change();
            if (_path != null) AtomicFile.WriteAllText(_path, System.Text.Json.JsonSerializer.Serialize(new Data([.. _orders.Values], new(_notes))));
        }
        Changed?.Invoke();
    }
}
