using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "กระเป๋าและคลัง": ของทุกชิ้นพร้อมคะแนน ออป ราคาลุงโกโก้และตลาดกลาง กรอง เรียง แล้วเลือกเข้าลิสต์ขาย</summary>
public partial class MainWindow
{
    const string MaterialSlot = "#", RuneGroup = "rune", PickPlace = "pick";
    static string BagPath => Path.Combine(Root, "bag.json");
    static string SellListPath => Path.Combine(Root, "sell-list.json");

    sealed record BagFile(BagSnapshot Bag, Dictionary<string, MarketPrice> Market, DateTimeOffset? MarketUtc, Dictionary<string, MarketAsk>? Asks = null);

    readonly SellList _sellList = new(SellListPath);
    string? _sellOwner;
    BagSnapshot? _bag;
    Dictionary<string, MarketPrice> _market = [];
    /// <summary>ราคาถูกสุดที่วางขายอยู่ตอนตรวจ · ถามแล้วเมื่อไม่นานนี้ไม่ถามซ้ำ (ขายเสร็จแต่ละรอบอ่านกระเป๋าใหม่)</summary>
    Dictionary<string, MarketAsk> _asks = [];
    DateTime _asksAt;
    DateTimeOffset? _marketAt;
    bool _bagBusy, _bagUi, _bagDesc, _sellCancelled, _storeWait, _closing;
    CancellationTokenSource? _errand;
    string _errandText = "";
    string? _sellNote, _saleSaid;
    SaleTally? _sale;
    bool _errandSale, _saleStopping;
    string _bagWhere = "", _bagSlot = "";
    SellWhen _sellShown;
    /// <summary>หมวดของที่ไม่ใช่อุปกรณ์ที่เลือกดูอยู่ (ขยะ ของมีค่า ฯลฯ) · null = ดูอุปกรณ์</summary>
    string? MaterialGroup => _bagSlot.StartsWith(MaterialSlot, StringComparison.Ordinal) ? _bagSlot[MaterialSlot.Length..] : null;

    /// <summary>หนึ่งแถวในรายการ (อุปกรณ์หรือวัตถุดิบ)</summary>
    public sealed class BagRow : INotifyPropertyChanged
    {
        public sealed record Opt(string Text, string Tier, Brush Brush);
        public sealed record Stat(string Label, string Value, string Range);
        public long U { get; init; }
        /// <summary>ใส่ลิสต์ขายได้ · null = ขายไม่ได้</summary>
        public SellPick? Sell { get; set; }
        ImageSource? _icon;
        public ImageSource? Icon { get => _icon; set { _icon = value; PropertyChanged?.Invoke(this, new(nameof(Icon))); } }
        public string MarketKey { get; init; } = "";
        /// <summary>ชื่อที่ไม่รวมขั้นตีบวก ใช้จัดกลุ่ม</summary>
        public string BaseName { get; init; } = "";
        /// <summary>อยู่ในกลุ่มชื่อเดียวกันที่มีหลายชิ้น (โหมดจัดกลุ่ม) · แถวแรกของกลุ่มมีหัวกลุ่ม</summary>
        public bool Grouped { get; set; }
        public string GroupHead { get; set; } = "";
        public string GroupKey { get; set; } = "";
        public string GroupPickNote { get; set; } = "";
        public string GroupPickText => GroupPicked == true ? "เลิกเลือกทั้งกลุ่ม" : "เลือกทั้งกลุ่ม";
        public bool GroupCanPick { get; set; }
        public bool? GroupPicked { get; set; } = false;
        public void NotifyGroup()
        {
            PropertyChanged?.Invoke(this, new(nameof(GroupPicked)));
            PropertyChanged?.Invoke(this, new(nameof(GroupCanPick)));
            PropertyChanged?.Invoke(this, new(nameof(GroupPickNote)));
            PropertyChanged?.Invoke(this, new(nameof(GroupPickText)));
        }
        public string Name { get; init; } = "";
        public Brush? NameBrush { get; init; }
        public string Kind { get; init; } = "";
        public string SetSummary { get; init; } = "";
        public bool HasSet => SetSummary.Length > 0;
        public string Where { get; init; } = "";
        public string Score { get; init; } = "";
        public Brush? ScoreBrush { get; init; }
        public string Stars { get; init; } = "";
        public string Band { get; init; } = "";
        public string Luck { get; init; } = "";
        public List<Stat> Stats { get; init; } = [];
        public List<Opt> Options { get; init; } = [];
        /// <summary>หัวคอลัมน์ออปของแถว เช่น "ออป 1/4" · ไม่มีช่องออป = ""</summary>
        public string OptCount { get; init; } = "";
        /// <summary>ชิ้นต้นทาง (อุปกรณ์ / วัสดุ) ไว้เปิดหน้ารายละเอียด</summary>
        public BagItem? Item { get; set; }
        public BagMaterial? Mat { get; set; }
        public BagRune? Rune { get; set; }
        public string Price { get; init; } = "";
        public string PriceSub { get; init; } = "";
        public string Ask { get; init; } = "";
        public string Market { get; init; } = "";
        public string MarketSub { get; init; } = "";
        public string? MarketTip { get; init; }
        public string Advice { get; set; } = "";
        public Brush? AdviceBrush { get; set; }
        public string Blocked { get; set; } = "";
        public string? Why { get; set; }
        public bool CanPick => (Sell != null || CanLock) && !Sold;
        /// <summary>เพิ่งขายออกไป: แถวยังอยู่ที่เดิม (กำลังเลื่อนดูอยู่จะได้ไม่กระโดด) จนกว่าจะเปลี่ยนตัวกรองหรือตรวจใหม่</summary>
        public bool Sold { get; private set; }
        public void MarkSold(bool booked)
        {
            (Sold, _picked, Blocked) = (true, false, booked ? "✓ ใส่สมุดแล้ว" : "✓ ขายแล้ว");
            PropertyChanged?.Invoke(this, new(null));
        }
        public string PickName => "เลือก " + Name;
        /// <summary>ปุ่ม 📌 ในแถว: เพิ่ม/เอาออกจากลิสต์ของที่เก็บไว้ (ทั้งชนิด ทุกชิ้นที่เป็นของชนิดเดียวกัน)</summary>
        public bool CanKeep { get; init; }
        public bool KeepOn { get; set; }
        /// <summary>ปุ่ม 🔒 ล็อกในแถว: ล็อก/ปลดล็อกในเกม (เฉพาะชิ้นสำหรับอุปกรณ์, ทั้งชนิดสำหรับวัสดุ) ทั้งในกระเป๋าและคลัง</summary>
        public bool CanLock { get; init; }
        public bool LockOn { get; set; }
        /// <summary>กด 📌 หรือ 🔒 แล้ว: เอาค่าจากแถวที่คิดใหม่มาใส่แถวเดิม (รายการไม่กระโดดกลับไปบนสุด)</summary>
        public void TakeKeep(BagRow from)
        {
            (Item, Mat, Sell, KeepOn, LockOn, Blocked, Advice, AdviceBrush, Why, _picked) =
                (from.Item, from.Mat, from.Sell, from.KeepOn, from.LockOn, from.Blocked, from.Advice, from.AdviceBrush, from.Why, from.Picked);
            PropertyChanged?.Invoke(this, new(null));
        }
        public string KeepText => KeepOn ? "📌 เก็บไว้แล้ว" : "📌 ไม่ขาย";
        public string KeepTip => KeepOn
            ? "อยู่ในลิสต์ของที่เก็บไว้: แอปไม่ขายของชนิดนี้เลย (ทั้งตอนกลับแคมป์และตอนเลือกขายเอง) · กดเพื่อเอาออกจากลิสต์"
            : "ไม่ขายของชนิดนี้: เพิ่มเข้าลิสต์ของที่เก็บไว้ (ทุกชิ้นที่เป็นของชนิดเดียวกัน) แอปจะไม่ขายเลยไม่ว่ากฎอื่นจะว่าอย่างไร";
        /// <summary>ปุ่ม 📦 ในแถว: เลือกฝากเข้าคลัง (เฉพาะของในกระเป๋า) · ของที่ล็อกก็ฝากได้</summary>
        public bool CanPut { get; init; }
        bool _putOn;
        public bool PutOn { get => _putOn; set { _putOn = value; PropertyChanged?.Invoke(this, new(nameof(PutOn))); PropertyChanged?.Invoke(this, new(nameof(PutText))); } }
        public string PutText => PutOn ? "✓ จะฝากเข้าคลัง" : "📦 ฝาก";
        public string LockText => LockOn ? "🔓 ปลดล็อก" : "🔒 ล็อก";
        public string LockTip => LockOn
            ? "ปลดล็อกในเกม: กดเพื่อปลดล็อกชิ้นนี้ในเกม (ทั้งในกระเป๋าและคลัง)"
            : Item != null
                ? "ล็อกในเกม (เฉพาะชิ้นนี้): ป้องกันขาย ทิ้ง หรือแลกเปลี่ยน ทั้งในกระเป๋าและคลัง แม้จะอยู่ในหมวดที่ตั้งขายไว้"
                : "ล็อกในเกม (ชนิดนี้): ป้องกันขายหรือทิ้งในเกม ทั้งในกระเป๋าและคลัง";
        public bool CanSell => Sell != null && !Sold;
        public string SellText => Picked ? "✓ อยู่ในรายการขาย" : "🛒 เพิ่มเข้ารายการขาย";
        bool _picked;
        public bool Picked { get => _picked; set { _picked = value; PropertyChanged?.Invoke(this, new(nameof(Picked))); PropertyChanged?.Invoke(this, new(nameof(SellText))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    void SetupBag()
    {
        LoadBag(BagPath);
        _sellList.Owner = _sellOwner = _bag?.Character;
        if (_bag != null && _bag.Character != _charShown) _charShown = null; // ของคนละตัวกับสถานะล่าสุด: เริ่มฟาร์มแล้วค่อยจัดใหม่
        _sellShown = _sellList.When;
        _sellList.Changed += () => Dispatcher.BeginInvoke(SellListChanged); // engine ขายเสร็จแจ้งมาจากเธรดอื่น
        ThemeManager.Changed += ShowBagRows; // สีชื่อกับออปปรับตามพื้นหลังของธีม
        ThemeManager.Changed += RenderWear;
        ThemeManager.Changed += RenderClear;
        Closed += (_, _) => { ThemeManager.Changed -= ShowBagRows; ThemeManager.Changed -= RenderWear; ThemeManager.Changed -= RenderClear; };
        ShowBag();
    }

    // ---------- อ่านจากเกม ----------

    async void BagRead_Click(object sender, RoutedEventArgs e) => await ReadBagAsync();

    /// <summary>กำลังฟาร์มอยู่จริง (ไม่ได้พัก): งานที่ต้องเดินไปหาลุงโกโก้ให้ engine ทำ จะได้กลับไปฟาร์มต่อถูก</summary>
    bool Farming => _runner is { Running: true, Paused: false };

    /// <summary>ตัวคุมเกมที่บอกความคืบหน้าการขายมาที่หน้าจอ และขายเฉพาะชิ้นที่ยังสั่งขายอยู่</summary>
    CdpGame NewGame(ICdp cdp) => new(cdp, _settings) { SellProgress = p => Dispatcher.BeginInvoke(() => SaleStep(p)), StillOrdered = _sellList.IsOrdered };

    /// <summary>
    /// ต่อเข้าเกม: กำลังฟาร์มอยู่ใช้ช่องเดิม · แอปหยุดอยู่แต่หน้าต่างเกมยังเปิด ต่อชั่วคราวแล้วตัดออก
    /// คืน false = ยังไม่ได้เปิดเกม
    /// </summary>
    async Task<bool> WithGameAsync(Func<CdpGame, CancellationToken, Task> work, CancellationToken ct)
    {
        if (_cdp is { } live) { await work(NewGame(live), ct); return true; }
        // พอร์ตว่างหรือเป็นเกมของแอปอีกชุด = ชุดนี้ยังไม่ได้เปิดเกม
        if (await EdgeLauncher.OwnerAsync(_settings.CdpPort, ProfileDir, ct) is PortOwner.Free or PortOwner.Other) return false;
        await using var own = new ReconnectingCdp(_settings, ProfileDir);
        await work(NewGame(own), ct);
        return true;
    }

    const string NoGame = "ยังไม่ได้เปิดเกม · เปิดเกมและเข้าเล่นก่อน แล้วกดอีกครั้ง";

    async Task ReadBagAsync()
    {
        if (_bagBusy) return;
        BagBusy(true);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4)); // เผื่อรอ engine ทำขั้นที่ค้างอยู่ให้จบ
            TxtBagState.Text = Farming ? "กำลังเปิดกระเป๋าในเกม (รอแอปทำขั้นที่ค้างอยู่ให้จบก่อน)..." : "กำลังเปิดกระเป๋าในเกม...";
            if (!await WithGameAsync(ReadBagFromAsync, limit.Token)) TxtBagState.Text = NoGame;
        }
        catch (Exception ex) { TxtBagState.Text = "อ่านของไม่สำเร็จ: " + ex.Message; }
        finally { BagBusy(false); }
    }

    void BagBusy(bool busy)
    {
        _bagBusy = busy;
        BtnBagRead.IsEnabled = BtnStoreRead.IsEnabled = BtnLockAll.IsEnabled = BtnUnlockAll.IsEnabled = !busy;
        ShowLockPicked();
        ShowPutBar();
        ShowClearRun();
    }

    async Task ReadBagFromAsync(CdpGame game, CancellationToken ct)
    {
        var (bag, note) = _runner is { Running: true } r ? await r.BetweenTicksAsync(() => game.ReadBagAsync(ct), ct) : await game.ReadBagAsync(ct);
        if (bag == null) TxtBagState.Text = "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดตรวจอีกครั้ง";
        else await TakeBagAsync(game, bag, note, ct);
    }

    /// <summary>ได้รายการของใหม่มาแล้ว: แสดง ถามราคาตลาดกลาง แล้วเก็บลงไฟล์</summary>
    async Task TakeBagAsync(CdpGame game, BagSnapshot bag, string? note, CancellationToken ct)
    {
        _bag = bag;
        _sellList.Owner = bag.Character;
        if (_charShown != bag.Character) _charShown = null; // ตรวจของอีกตัวตอนแอปหยุด: เริ่มฟาร์มแล้วหน้าจอตามตัวที่เล่นจริง
        _sellList.Sync(bag);
        ShowBag();
        var state = TxtBagState.Text;
        TxtBagState.Text = state + " · กำลังถามราคาตลาดกลาง...";
        var keys = bag.Unworn.Select(i => i.MarketKey).Concat(bag.Materials.Select(m => m.MarketKey)).Concat(bag.Runes.Select(r => r.MarketKey)).Distinct().ToList();
        await LoadIconsAsync(game, [.. keys.Union(bag.Items.Select(i => i.MarketKey))], ct); // ที่สวมอยู่ก็ต้องมีรูป (แท็บสวมใส่)
        RenderWear();
        try
        {
            var market = await game.ReadMarketAsync(keys, ct);
            if (market == null) note ??= "เกมไม่บอกราคาตลาดกลางตอนนี้";
            else { _market = market; _marketAt = DateTimeOffset.UtcNow; }
            ShowBagRows();
            TxtBagState.Text = state + " · กำลังดูราคาต่ำสุดที่วางขายอยู่...";
            if (DateTime.UtcNow - _asksAt > TimeSpan.FromMinutes(10)) { _asks = []; _asksAt = DateTime.UtcNow; }
            var want = keys.Where(k => !_asks.ContainsKey(k)).ToList();
            var asks = await game.ReadAsksAsync(want, ct) ?? [];
            foreach (var (k, a) in asks) _asks[k] = a;
            if (asks.Count < want.Count) note ??= $"ดูราคาต่ำสุดไม่ได้ {want.Count - asks.Count} ชนิด";
        }
        catch (Exception ex) when (ex is CdpException or OperationCanceledException or JsonException) { note ??= "ถามราคาตลาดกลางไม่สำเร็จ"; }
        ShowBag();
        if (note != null) TxtBagState.Text += " · " + note;
        SaveBag();
    }

    // ---------- รูปของ ----------

    static string IconDir => Path.Combine(Root, "icons");
    readonly Dictionary<string, ImageSource> _icons = [];

    /// <summary>รูปที่เก็บไว้ในเครื่องแล้ว · null = ยังไม่มี (ได้ตอนตรวจกระเป๋ารอบหน้า)</summary>
    ImageSource? IconOf(string key)
    {
        if (_icons.TryGetValue(key, out var known)) return known;
        var path = IconPath(key);
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return _icons[key] = img;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException) { return null; }
    }

    /// <summary>รหัสของมาจากเกม: ใช้เป็นชื่อไฟล์ได้เฉพาะตัวอักษร ตัวเลข _ และ - เท่านั้น</summary>
    static string? IconPath(string key)
    {
        var name = key.Replace(':', '-');
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? Path.Combine(IconDir, name + ".png") : null;
    }

    /// <summary>ดึงรูปที่ยังไม่มีจากเกมมาเก็บไว้ · ไม่ได้รูปก็ใช้งานอย่างอื่นได้ตามปกติ</summary>
    async Task LoadIconsAsync(CdpGame game, IReadOnlyList<string> keys, CancellationToken ct)
    {
        var miss = keys.Where(k => IconPath(k) is { } p && !File.Exists(p)).ToList();
        if (miss.Count == 0) return;
        try
        {
            var got = await game.ReadIconsAsync(miss, ct);
            Directory.CreateDirectory(IconDir);
            foreach (var (k, png) in got) await File.WriteAllBytesAsync(IconPath(k)!, png, ct);
            foreach (var r in LstBag.ItemsSource as List<BagRow> ?? []) r.Icon ??= IconOf(r.MarketKey);
        }
        catch (Exception ex) when (ex is CdpException or IOException or JsonException or FormatException or UnauthorizedAccessException) { }
    }

    // ---------- ล็อก / ปลดล็อกทั้งหมด ----------

    void LockAll_Click(object sender, RoutedEventArgs e) => _ = LockAllAsync(true);
    void UnlockAll_Click(object sender, RoutedEventArgs e) => _ = LockAllAsync(false);

    async Task LockAllAsync(bool on)
    {
        if (_bagBusy) return;
        int picked = on ? _sellList.Picks.Count(p => !p.Material) : 0;
        var body = on
            ? "ล็อกอุปกรณ์ทุกชิ้นในกระเป๋าและคลัง ชิ้นที่ล็อกจะขาย ทิ้ง หรือแลกเปลี่ยนไม่ได้จนกว่าจะปลดล็อก"
              + (picked > 0 ? $"\n\nอุปกรณ์ในลิสต์ที่จะขาย {picked} ชิ้นจะถูกเอาออกจากลิสต์ด้วย" : "")
            : "ปลดล็อกอุปกรณ์ทุกชิ้นในกระเป๋าและคลัง รวมชิ้นที่ล็อกเก็บไว้เอง\n\nตอนฟาร์ม ถ้าเปิดขายอุปกรณ์อัตโนมัติไว้ ชิ้นที่ปลดล็อกอาจถูกขายตามเงื่อนไขที่ตั้งไว้";
        body += "\n\nไม่เกี่ยวกับของที่สวมอยู่และชุดที่ตั้งไว้สลับ · แอปจำไม่ได้ว่าเดิมชิ้นไหนล็อกหรือไม่ล็อก ย้อนกลับให้ไม่ได้\n\nทำเลยไหม?";
        if (AppDialog.Show(this, body, on ? "ล็อกอุปกรณ์ทั้งหมด" : "ปลดล็อกอุปกรณ์ทั้งหมด", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || _bagBusy) return;
        BagBusy(true);
        string word = on ? "ล็อก" : "ปลดล็อก";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            TxtBagState.Text = $"กำลัง{word}อุปกรณ์ทั้งหมด...";
            bool up = await WithGameAsync(async (game, ct) =>
            {
                var r = _runner is { Running: true } run ? await run.BetweenTicksAsync(() => game.LockAllAsync(on, ct), ct) : await game.LockAllAsync(on, ct);
                if (r is not { } n) { TxtBagState.Text = $"{word}ไม่ได้ · เข้าเกมให้เรียบร้อยแล้วกดอีกครั้ง"; return; }
                await ReadBagFromAsync(game, ct);
                TxtBagState.Text = (n.Done + n.Left == 0 ? $"ทุกชิ้น{word}อยู่แล้ว" : $"{word}แล้ว {n.Done} ชิ้น") + (n.Left > 0 ? $" · ไม่สำเร็จ {n.Left} ชิ้น กดอีกครั้งได้" : "") + " · " + TxtBagState.Text;
            }, limit.Token);
            if (!up) TxtBagState.Text = NoGame;
        }
        catch (Exception ex) { TxtBagState.Text = $"{word}ไม่สำเร็จ: {ex.Message}"; }
        finally { BagBusy(false); }
    }

    // ---------- งานที่ต้องเดินไปหาลุงโกโก้ ----------

    /// <summary>ตรวจคลัง: ไปยืนข้างลุงโกโก้ เปิดหน้าคลัง แล้วอ่าน · กำลังฟาร์มอยู่ = engine พาไปแล้วกลับมาฟาร์มต่อ</summary>
    async void StoreRead_Click(object sender, RoutedEventArgs e)
    {
        if (_bagBusy) return;
        await StoreTripAsync(null);
    }

    static string? Why(CommandResult r) => r.Detail == FailCodes.NoGold ? "เงินไม่พอค่าวาร์ปกลับแคมป์ · เดินกลับแคมป์เองแล้วกดอีกครั้ง" : r.Detail;

    /// <summary>engine ตรวจคลังเสร็จระหว่างฟาร์ม</summary>
    async void StoreChecked(CommandResult r)
    {
        if (!_storeWait) return;
        _storeWait = false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            if (r.Bag is { } bag) await WithGameAsync((game, ct) => StoreDoneAsync(game, bag, r.Deposit, ct), limit.Token);
            else { TxtBagState.Text = StoreFailed(r); if (_putTrip) _putNote = TxtBagState.Text; }
        }
        catch (Exception ex) { TxtBagState.Text = "ตรวจคลังไม่สำเร็จ: " + ex.Message; }
        finally { BagBusy(false); ShowSellBar(); }
    }

    /// <summary>
    /// ขายทันทีโดยไม่เกี่ยวกับการฟาร์ม: วาร์ปกลับแคมป์ เดินไปหาลุงโกโก้ เปิดร้าน แล้วขายของที่สั่งไว้
    /// ระหว่างขายผู้ใช้สั่งชิ้นที่เลือกเพิ่มได้ · จบรอบแล้วยังมีที่สั่งค้างอยู่ = ขายต่อเลย · คืน false = ผู้ใช้กดหยุด
    /// </summary>
    async Task<bool> SellNowAsync()
    {
        _sellNote = null;
        _errandSale = true;
        bool stopped = false, halted = false;
        string? trouble = null;
        var said = await ErrandAsync("กำลังพาตัวละครไปขายให้ลุงโกโก้", async (game, ct) =>
        {
            using var log = new EventLog(LogDir, _clock, _settings.Log, "sell");
            log.Written += line => Dispatcher.BeginInvoke(() => AddLogLine(line));
            string? last = null;
            bool sold = false;
            try
            {
                while (_sellList.Ordered is { Count: > 0 } picks)
                {
                    var cmd = new SellPicksCmd(_settings.CampMap, picks);
                    log.Write("action", new { step = "sell-picks", action = cmd.Title });
                    var r = await game.ExecuteAsync(cmd, ct);
                    if (r.PickSale is { } sale) { Engine.NoteSale(log, _sellList, sale); sold = true; }
                    log.Write("result", new { step = "sell-picks", result = r.Ok ? "ok" : "fail", detail = r.Detail });
                    last = r.Ok ? r.Detail : "ขายไม่สำเร็จ: " + Why(r);
                    if (!r.Ok || r.PickSale == null || picks.Any(p => _sellList.IsOrdered(p.U))) { trouble = last; break; }
                }
            }
            catch (OperationCanceledException) { stopped = true; log.Write("action_cancelled", new { step = "sell-picks" }); throw; }
            halted = _saleStopping; // กดหยุดกลางรอบ: จบชิ้นที่ค้างแล้วออก ไม่ใช่ขายครบ
            EndSale();
            if (sold)
            {
                _errandText = "ขายเสร็จแล้ว กำลังตรวจกระเป๋าใหม่";
                ShowSellBar();
                await ReadBagFromAsync(game, ct);
            }
            return last;
        });
        EndSale();
        if (trouble != null && !stopped && !_closing && _settings.AlertsOn) Notify("ขายของไม่ครบ", trouble);
        // หยุดกลางคัน: บางชิ้นอาจขายไปแล้ว อ่านกระเป๋าใหม่ให้ลิสต์ตรงกับของที่เหลือจริง
        if (stopped && !_closing) await ReadBagAsync();
        _sellNote = said;
        ShowSellBar();
        return !stopped && !halted;
    }

    // ---------- หลอดความคืบหน้าบนแถบบนสุด ----------

    /// <summary>มีข่าวจากงานขาย (ทั้งที่กดขายเอง และที่ engine ขายให้ระหว่างฟาร์ม)</summary>
    void SaleStep(SellProgress p)
    {
        if (p.End)
        {
            // ที่กดขายเองมีลูปของตัวเองคอยจบให้ · ตอนฟาร์ม: ผู้ใช้สั่งเพิ่มไว้ engine จะขายต่อ หลอดจึงอยู่ต่อ
            if (!_errandSale && _sale?.Waiting.Any() != true) HideSale();
            return;
        }
        _saleSaid = null;
        (_sale ??= new()).Apply(p);
        if (p is { Done: { } d } && (p.Sold || p.Booked) && _bag is { } b)
        {
            _bag = b with { Items = [.. b.Items.Where(i => i.U != d.U)], Materials = [.. b.Materials.Where(m => m.U != d.U)] };
            (LstBag.ItemsSource as List<BagRow>)?.FirstOrDefault(r => r.U == d.U)?.MarkSold(p.Booked);
            ShowBagAll();
        }
        ShowSellBar();
    }

    /// <summary>จบงานขายที่กดเอง: ที่ยังไม่ได้ขายไม่ค้างสั่งไว้</summary>
    void EndSale()
    {
        _errandSale = false;
        if (_sellList.When != SellWhen.NotYet) { _sellCancelled = true; _sellList.Order(SellWhen.NotYet); }
        HideSale();
    }

    /// <summary>ขายจบรอบ (ครบ หยุด หรือไม่สำเร็จ): ค้างผลไว้บนหลอดครู่หนึ่งแล้วซ่อน</summary>
    async void HideSale()
    {
        var sale = _sale;
        _sale = null;
        _saleStopping = false;
        if (sale is not { Started: true }) { ShowSaleBar(); return; }
        var said = _saleSaid = $"ขายแล้ว {sale.Sold} จาก {sale.Total} รายการ · ลุงโกโก้ให้ราว {sale.Gold:N0} เหรียญ" + (sale.Booked > 0 ? $" · ใส่สมุดสะสม {sale.Booked} ชิ้น" : "");
        ShowSaleBar();
        await Task.Delay(8000);
        if (ReferenceEquals(_saleSaid, said)) { _saleSaid = null; ShowSaleBar(); }
    }

    void ShowSaleBar()
    {
        bool going = _sale is { Started: true }, coming = _errandSale || (_sellList.When == SellWhen.Now && Farming);
        SaleBar.Visibility = going || coming || _saleSaid != null ? Visibility.Visible : Visibility.Collapsed;
        PbSale.IsIndeterminate = !going && coming;
        PbSale.Value = going ? _sale!.Percent : 100;
        TxtSale.Text = _saleStopping ? "กำลังหยุดขาย..." : going ? $"กำลังขายให้ลุงโกโก้ {_sale!.Done}/{_sale.Total}" + (_sale.Now != "" ? " · " + _sale.Now : "") : coming ? "กำลังพาตัวละครไปขายให้ลุงโกโก้..." : _saleSaid ?? "";
        TxtSalePct.Text = going ? $"{_sale!.Percent:0}% · ได้ราว {_sale.Gold:N0} เหรียญ" : "";
    }

    /// <summary>งานที่แอปกดในเกมเองตอนไม่ได้ฟาร์ม (หยุดหรือพักอยู่) · ระหว่างนี้ปุ่มเริ่มกับปุ่มทำต่อกดไม่ได้ จะได้ไม่กดแย่งกัน · คืนข้อความบอกผล</summary>
    async Task<string?> ErrandAsync(string doing, Func<CdpGame, CancellationToken, Task<string?>> work)
    {
        if (_errand != null || _bagBusy) return "แอปกำลังทำอย่างอื่นอยู่ · รอให้เสร็จแล้วกดอีกครั้ง";
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        _errand = cts;
        _errandText = doing;
        BagBusy(true);
        BtnStart.IsEnabled = BtnPause.IsEnabled = false;
        ShowSellBar();
        string? said = null;
        try
        {
            bool up = await WithGameAsync(async (game, ct) =>
            {
                var o = await game.ObserveAsync(ct);
                said = o.Screen == GameScreen.Blocked ? $"กดในเกมไม่ได้: {o.BlockReason} · แก้แล้วกดอีกครั้ง"
                    : o.Screen != GameScreen.InGame ? "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอีกครั้ง"
                    : o.IsDead ? "ตัวละครหมดแรงอยู่ · กลับค่ายก่อนแล้วกดอีกครั้ง" : await work(game, ct);
            }, cts.Token);
            if (!up) said = NoGame;
        }
        catch (OperationCanceledException) { said = "หยุดกลางคันแล้ว"; }
        catch (Exception ex) { said = "ไม่สำเร็จ: " + ex.Message; }
        finally
        {
            _errand = null;
            BagBusy(false);
            BtnStart.IsEnabled = _runner?.Running != true;
            BtnPause.IsEnabled = _runner?.Running == true;
            ShowSellBar();
        }
        return said;
    }

    /// <summary>หยุดงานที่แอปกดเองอยู่ และรอให้ปล่อยปุ่มในเกมก่อน</summary>
    async Task StopErrandAsync()
    {
        _errand?.Cancel();
        for (int i = 0; i < 100 && _errand != null; i++) await Task.Delay(50);
    }

    /// <summary>กดหยุดฟาร์ม: งานที่ฝาก engine ไว้ยกเลิกไปด้วย (กดขายใหม่ได้เลยโดยไม่ต้องเริ่มฟาร์ม)</summary>
    void BagFarmStopped()
    {
        if (_storeWait) { _storeWait = false; BagBusy(false); TxtBagState.Text = "หยุดก่อนตรวจคลังเสร็จ · กดตรวจอีกครั้งได้"; }
        if (_sellList.When == SellWhen.Now || _sale != null) EndSale();
    }

    // ---------- แสดงผล ----------

    void ShowBag()
    {
        if (_bag is { } b)
            TxtBagState.Text = $"{b.Character} · ตรวจล่าสุด {b.ReadUtc.ToLocalTime():d MMM HH:mm} · กระเป๋า {b.Unworn.Count(i => !i.InStore)}/{b.BagCap} ชิ้น · คลัง {b.StoreUsed}/{b.StoreCap} ชิ้น"
                + (b.Runes.Count > 0 ? $" · รูน {b.Runes.Count} เม็ด" : "")
                + (b.Items.Count(i => i.Worn) is > 0 and var worn ? $" · ไม่รวมที่สวมอยู่ {worn} ชิ้น" : "");
        PnlBagTools.Visibility = BagHead.Visibility = _bag == null ? Visibility.Collapsed : Visibility.Visible;
        PrunePut();
        BuildBagFilters();
        ShowBagRows();
        ShowSellBar();
        ShowPutBar();
        RenderWear();
        RenderClear();
    }

    /// <summary>ตัวกรองขึ้นเฉพาะชนิดที่มีของอยู่จริง พร้อมจำนวน · อ่านใหม่แล้วยังคงตัวที่เลือกไว้</summary>
    void BuildBagFilters()
    {
        if (_bag is not { } b) return;
        _bagUi = true;
        void Chips(WrapPanel panel, string group, string current, IEnumerable<(string Tag, string Text)> items, Action<string> pick)
        {
            panel.Children.Clear();
            foreach (var (tag, text) in items)
            {
                var chip = new RadioButton { GroupName = group, Tag = tag, Content = text, Style = (Style)FindResource("ChipBtn"), IsChecked = tag == current };
                chip.Checked += (_, _) => { if (_bagUi) return; pick(tag); BuildBagFilters(); ShowBagRows(); };
                panel.Children.Add(chip);
            }
        }
        var place = new BagFilter { Where = BagPlace };
        var here = b.Unworn.Where(i => place.InPlace(i.InStore) && (_bagWhere != PickPlace || _sellList.Has(i.U))).ToList();
        var mats = BagMaterial.Groups.Select(g => (Tag: MaterialSlot + g.Key, g.Name, N: b.Materials.Count(m => m.Group == g.Key && place.InPlace(m.InStore) && (_bagWhere != PickPlace || _sellList.Has(m.U))))).Where(g => g.N > 0).ToList();
        if (_bagWhere != PickPlace && b.Runes.Count > 0) mats.Add((MaterialSlot + RuneGroup, "รูน", b.Runes.Count));
        // หมวดใหญ่: อาวุธ / อุปกรณ์สวมใส่ (เสื้อ กางเกง หมวก ประดับ ...) · ชนิดย่อยของสวมใส่เลือกในช่องข้างล่าง
        int nWeapon = here.Count(i => i.IsWeapon), nWear = here.Count - nWeapon;
        var wears = here.Where(i => !i.IsWeapon).GroupBy(i => (i.Slot, i.SlotName)).OrderByDescending(g => g.Count()).ToList();
        var slots = new List<(string Tag, string Text)>();
        if (nWeapon > 0) slots.Add(("weapon", $"อาวุธ {nWeapon}"));
        if (nWear > 0) slots.Add((BagFilter.Wear, $"อุปกรณ์สวมใส่ {nWear}"));
        var weapons = here.Where(i => i.IsWeapon).GroupBy(i => (i.WType, i.WTypeName)).OrderByDescending(g => g.Count()).ToList();
        if (MaterialGroup != null ? mats.All(g => g.Tag != _bagSlot) : _bagSlot != "" && slots.All(g => g.Tag != _bagSlot)) _bagSlot = "";
        int Total(BagFilter.Place p) { var f = new BagFilter { Where = p }; return b.Unworn.Count(i => f.InPlace(i.InStore)) + b.Materials.Count(m => f.InPlace(m.InStore)) + (p == BagFilter.Place.Store ? 0 : b.Runes.Count); }
        Chips(ChipBagWhere, "BagWhere", _bagWhere, [("", $"ทั้งหมด {Total(BagFilter.Place.All)}"), ("bag", $"ในกระเป๋า {Total(BagFilter.Place.Bag)}"), ("store", $"ในคลัง {Total(BagFilter.Place.Store)}"),
            (PickPlace, $"ลิสต์ที่จะขาย {b.Unworn.Count(i => _sellList.Has(i.U)) + b.Materials.Count(m => _sellList.Has(m.U))}")], v => _bagWhere = v);
        Chips(ChipBagSlot, "BagSlot", _bagSlot, slots.Prepend(("", _bagWhere == PickPlace ? "ทั้งหมด" : $"อุปกรณ์ทั้งหมด {here.Count}")), v => _bagSlot = v);
        Chips(ChipBagMat, "BagSlot", _bagSlot, mats.Select(g => (g.Tag, $"{g.Name} {g.N}")), v => { _bagSlot = v; if (v == MaterialSlot + RuneGroup && _bagWhere == "store") _bagWhere = ""; });
        BoxBagMat.Visibility = mats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        static void Fill(ComboBox cb, IEnumerable<(string Tag, string Text)> items)
        {
            var old = (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            cb.Items.Clear();
            foreach (var (tag, text) in items) cb.Items.Add(new ComboBoxItem { Tag = tag, Content = text });
            cb.SelectedItem = cb.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == old) ?? cb.Items[0];
        }
        // เลือกชนิดอื่นที่ไม่ใช่อาวุธ: ประเภทอาวุธกับธาตุไม่เกี่ยว ซ่อนและเลิกกรอง
        bool anyWeapon = _bagSlot is "" or "weapon";
        CbBagWeapon.Visibility = CbBagElement.Visibility = anyWeapon && weapons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!anyWeapon) { CbBagWeapon.SelectedIndex = CbBagElement.SelectedIndex = -1; }
        CbBagStars.Visibility = CbBagUsable.Visibility = CbBagNotOurs.Visibility = CbBagHide.Visibility = MaterialGroup != null ? Visibility.Collapsed : Visibility.Visible;
        CbBagWear.Visibility = _bagSlot == BagFilter.Wear ? Visibility.Visible : Visibility.Collapsed;
        Fill(CbBagWear, wears.Select(g => (g.Key.Slot, $"{g.Key.SlotName} {g.Count()}")).Prepend(("", "สวมใส่ทุกชนิด")));
        Fill(CbBagWeapon, weapons.Select(g => (g.Key.WType ?? "", $"{g.Key.WTypeName} {g.Count()}")).Prepend(("", "ทุกอาวุธ")));
        Fill(CbBagElement, b.Unworn.Where(i => i.Element != null).GroupBy(i => (El: i.Element!, Name: i.ElementName ?? i.Element!)).OrderByDescending(g => g.Count())
            .Select(g => (g.Key.El, $"{g.Key.Name} {g.Count()}")).Prepend(("", "ทุกธาตุ")));
        Fill(CbBagStars, b.Unworn.Where(i => i.Stars > 0).GroupBy(i => i.Stars).OrderByDescending(g => g.Key)
            .Select(g => (g.Key.ToString(), $"{new string('★', g.Key)} {g.First().Band}")).Prepend(("", "ทุกระดับดาว")));
        if (MaterialGroup == RuneGroup) Fill(CbBagSort, [("tier", "ขั้น (I–III)"), ("ask", "ราคาต่ำสุดในตลาด"), ("market", "ราคากลางในตลาด"), ("name", "ชื่อ")]);
        else if (MaterialGroup != null) Fill(CbBagSort, [("count", "จำนวน"), ("price", "ราคาลุงโกโก้"), ("market", "ราคาตลาดกลาง"), ("name", "ชื่อ")]);
        (string, string)[] sorts = [("score", "คะแนนชิ้น"), ("price", "ราคาลุงโกโก้"), ("market", "ราคาตลาดกลาง"), ("level", "เลเวลที่ใส่ได้"), ("rarity", "ความหายาก"), ("element", "ธาตุ"), ("name", "ชื่อ")];
        if (MaterialGroup == null) Fill(CbBagSort, sorts.Concat(b.Unworn.SelectMany(i => i.Stats).Select(s => s.Label).Distinct().Order().Select(s => ("stat:" + s, "ค่า " + s)))
            .Concat(b.Unworn.SelectMany(i => i.Options).Select(o => o.Name).Distinct().Order().Select(s => ("opt:" + s, "ออป " + s))));
        _bagUi = false;
    }

    BagFilter.Place BagPlace => _bagWhere switch { "bag" => BagFilter.Place.Bag, "store" => BagFilter.Place.Store, _ => BagFilter.Place.All };

    void ShowBagRows()
    {
        static string Tag(ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        TxtBagSearchHint.Visibility = TbBagSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnBagDir.Content = _bagDesc ? "มาก → น้อย" : "น้อย → มาก";
        if (_bag is not { } b) { TxtBagEmpty.Text = "ยังไม่ได้ตรวจสอบของ"; return; }
        var filter = new BagFilter
        {
            Where = BagPlace, Slot = _bagSlot == BagFilter.Wear && Tag(CbBagWear) is { Length: > 0 } wear ? wear : _bagSlot, WType = Tag(CbBagWeapon), Element = Tag(CbBagElement), Stars = int.TryParse(Tag(CbBagStars), out var st) ? st : 0,
            Text = TbBagSearch.Text, UsableOnly = CbBagUsable.IsChecked == true, HideUsable = CbBagNotOurs.IsChecked == true, HideBlocked = CbBagHide.IsChecked == true, Sort = Tag(CbBagSort), Descending = _bagDesc,
        };
        List<BagRow> rows;
        if (MaterialGroup is { } group)
        {
            if (group == RuneGroup)
            {
                var runes = b.Runes.Where(filter.Match);
                IOrderedEnumerable<BagRune> ord = filter.Sort switch
                {
                    "ask" => (_bagDesc
                        ? runes.OrderBy(r => _asks.GetValueOrDefault(r.MarketKey) is not { Cheapest: > 0 }).ThenByDescending(r => _asks.GetValueOrDefault(r.MarketKey)?.Cheapest ?? 0)
                        : runes.OrderBy(r => _asks.GetValueOrDefault(r.MarketKey) is not { Cheapest: > 0 }).ThenBy(r => _asks.GetValueOrDefault(r.MarketKey)?.Cheapest ?? 0)),
                    "market" => (_bagDesc
                        ? runes.OrderBy(r => !_market.ContainsKey(r.MarketKey)).ThenByDescending(r => _market.GetValueOrDefault(r.MarketKey)?.Median ?? 0)
                        : runes.OrderBy(r => !_market.ContainsKey(r.MarketKey)).ThenBy(r => _market.GetValueOrDefault(r.MarketKey)?.Median ?? 0)),
                    "name" => _bagDesc ? runes.OrderByDescending(r => r.Name, StringComparer.CurrentCulture) : runes.OrderBy(r => r.Name, StringComparer.CurrentCulture),
                    _ => _bagDesc ? runes.OrderByDescending(r => r.Tier) : runes.OrderBy(r => r.Tier),
                };
                rows = ord.ThenBy(r => r.Name, StringComparer.CurrentCulture).Select(Row).ToList();
            }
            else
            {
                var mats = b.Materials.Where(m => m.Group == group && (_bagWhere != PickPlace || _sellList.Has(m.U))).Where(filter.Match).OrderBy(m => m.Name, StringComparer.CurrentCulture);
                Func<BagMaterial, double> key = filter.Sort == "market" ? m => _market.GetValueOrDefault(m.MarketKey)?.Median ?? 0 : filter.Sort == "price" ? m => m.Price : m => m.Count;
                if (filter.Sort == "market") mats = mats.OrderBy(m => !_market.ContainsKey(m.MarketKey)); // ยังไม่มีราคา ไว้ท้ายเสมอ
                rows = (filter.Sort == "market" && mats is IOrderedEnumerable<BagMaterial> known ? _bagDesc ? known.ThenByDescending(key) : known.ThenBy(key) : filter.Sort == "name" ? _bagDesc ? mats.Reverse() : mats : _bagDesc ? mats.OrderByDescending(key) : mats.OrderBy(key)).Select(Row).ToList();
            }
        }
        else
            rows = filter.Apply(b.Unworn.Where(i => _bagWhere != PickPlace || _sellList.Has(i.U)), k => _market.GetValueOrDefault(k)).Select(Row)
                .Concat(_bagWhere == PickPlace && _bagSlot == "" ? b.Materials.Where(m => _sellList.Has(m.U)).Where(filter.Match).Select(Row) : []).ToList();
        if (CbBagGroup.IsChecked == true)
        {
            var groups = BagFilter.ByName(rows, r => r.BaseName);
            foreach (var g in groups.Where(g => g.Count > 1))
            {
                g[0].GroupHead = $"{g[0].BaseName} · {g.Count} {(MaterialGroup == null ? "ชิ้น" : MaterialGroup == RuneGroup ? "เม็ด" : "กอง")}";
                foreach (var r in g) { r.Grouped = true; r.GroupKey = r.BaseName; }
            }
            rows = groups.SelectMany(g => g).ToList();
        }
        LstBag.ItemsSource = rows;
        TxtBagCount.Text = $"ของ {rows.Count} รายการ";
        TxtBagEmpty.Text = rows.Count > 0 ? "" : _bagWhere == PickPlace ? "ยังไม่ได้เลือกของขาย · ติ๊กหน้าชิ้นที่อยากขายในรายการ" : b.Unworn.Any(i => filter.InPlace(i.InStore)) ? "ไม่มีของที่ตรงกับตัวกรอง" : "ตรงนี้ไม่มีอุปกรณ์ที่ไม่ได้สวมอยู่";
        RefreshGroupChecks();
        ShowBagAll();
    }

    void RefreshGroupChecks()
    {
        if (LstBag.ItemsSource is not List<BagRow> rows || rows.Count == 0) return;
        foreach (var head in rows.Where(r => r.GroupHead.Length > 0))
        {
            var pickable = rows.Where(r => r.GroupKey == head.GroupKey && r.CanPick).ToList();
            int picked = pickable.Count(r => r.Picked);
            head.GroupCanPick = pickable.Count > 0;
            head.GroupPicked = pickable.Count == 0 ? false : picked == pickable.Count ? true : picked > 0 ? null : false;
            head.GroupPickNote = pickable.Count == 0
                ? " · เลือกขายไม่ได้"
                : picked > 0 ? $" · เลือกขายอยู่ {picked}/{pickable.Count} ชิ้น" : $" · เลือกขายได้ {pickable.Count} ชิ้น";
            head.NotifyGroup();
        }
    }

    void ShowBagAll()
    {
        var can = (LstBag.ItemsSource as List<BagRow>)?.Where(r => r.CanPick).ToList() ?? [];
        CbBagAll.IsEnabled = can.Count > 0;
        CbBagAll.IsChecked = can.Count > 0 && can.All(r => r.Picked);
        ShowLockPicked();
    }

    Brush Ui(string key) => (Brush)FindResource(key);

    /// <summary>สีจากเกมออกแบบมาสำหรับพื้นของเกม: ปรับให้อ่านออกบนพื้นของธีมที่ใช้อยู่</summary>
    Brush GameColor(string? color, string fallback)
    {
        try
        {
            if (string.IsNullOrEmpty(color) || ColorConverter.ConvertFromString(color) is not Color c) return Ui(fallback);
            bool light = ThemeManager.Current == "light";
            for (int i = 0; i < 12; i++)
            {
                double lum = (0.2126 * Math.Pow(c.R / 255.0, 2.2)) + (0.7152 * Math.Pow(c.G / 255.0, 2.2)) + (0.0722 * Math.Pow(c.B / 255.0, 2.2));
                if (light ? lum <= 0.17 : lum >= 0.3) break;
                byte Mix(byte v) => (byte)(light ? v * 0.85 : v + ((255 - v) * 0.18));
                c = Color.FromRgb(Mix(c.R), Mix(c.G), Mix(c.B));
            }
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            return brush;
        }
        catch (FormatException) { return Ui(fallback); }
    }

    BagRow Row(BagItem i)
    {
        var m = _market.GetValueOrDefault(i.MarketKey);
        double tax = _bag!.MarketTax;
        var (advice, text, why) = ItemJudge.Judge(i, m, tax);
        bool locked = i.Worn || i.InSet || i.NoSale;
        bool keep = KeptGear(i.Id);
        return new BagRow
        {
            U = i.U, MarketKey = i.MarketKey, BaseName = i.Name, Icon = IconOf(i.MarketKey), Sell = CanSell(i) ? Pick(i) : null,
            CanKeep = i.Id.Length > 0 && !i.NoSale, KeepOn = keep,
            CanLock = CanLock(i), LockOn = i.Kept, CanPut = DepositPick.Can(i), PutOn = _put.Contains(i.U),
            Name = i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""),
            NameBrush = GameColor(i.RarityColor, "Ink"),
            Kind = string.Join(" · ", new[] { i.WTypeName ?? i.SlotName, i.ElementName, i.RarityName, i.Level > 0 ? $"Lv {i.Level}" : null, i.Usable ? null : "อาชีพเราใส่ไม่ได้" }.Where(x => !string.IsNullOrEmpty(x))),
            SetSummary = string.Join(" · ", i.SetInfo.Where(s => !s.StartsWith("ชิ้นในเซ็ต:", StringComparison.Ordinal))),
            Where = i.InStore ? "คลัง" : "กระเป๋า",
            Score = i.Score?.ToString() ?? "–",
            ScoreBrush = Ui(i.Score is not { } sc ? "Muted" : sc >= ItemJudge.KeepScore ? "GoodText" : sc < ItemJudge.SellScore ? "BadText" : "Ink"),
            Stars = i.Stars > 0 ? new string('★', i.Stars) + new string('☆', Math.Max(0, 5 - i.Stars)) : "",
            Band = i.Band ?? "ไม่มีคะแนน",
            Stats = i.Stats.Select(s => new BagRow.Stat(s.Label, s.Value, s.Range is { } r ? $" ({r})" : "")).ToList(),
            Luck = i.Luck is { } l ? "โชค " + l : "",
            Options = i.Options.Select(o => new BagRow.Opt(o.Text, o.TierName ?? "", GameColor(o.Color, "Ink"))).ToList(),
            OptCount = i.OptCount.Length > 0 ? "ออป " + i.OptCount : "", Item = i,
            Price = i.NoSale ? "–" : i.Price.ToString("N0"),
            Market = m == null ? "–" : m.Median.ToString("N0"),
            Ask = AskText(i.MarketKey),
            MarketSub = MarketSub(m),
            MarketTip = MarketTip(i.MarketKey, m, tax),
            Advice = locked ? i.Blocked! : keep ? "📌 เก็บไว้ ไม่ขาย" : text,
            AdviceBrush = Ui(locked ? "Muted" : keep ? "GoodText" : advice switch { ItemAdvice.Keep => "GoodText", ItemAdvice.Sell => "BadText", ItemAdvice.Market => "InfoText", _ => "Ink" }),
            Blocked = locked ? "" : i.Kept ? "🔒 ล็อกอยู่" : _sellList.NoteOf(i.U) ?? "",
            Why = (i.Kept ? why + "\nล็อกอยู่ในเกม ปลดล็อกในเกมก่อนถึงจะเลือกขายได้" : why) + (keep ? KeptNote : ""),
            Picked = Ticked(i.U, CanSell(i)),
        };
    }

    /// <summary>ปุ่ม "รายละเอียด ›" ในแถวของกระเป๋า: ค่าทุกอย่างของชิ้นนั้น รวมออปทุกแถวและช่องออปที่ยังว่าง</summary>
    void BagDetail_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow row) return;
        AppDialog.Show(this, BagDetail(row), row.Name, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    static string BagDetail(BagRow r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(r.Kind);
        if (r.Item is { } i)
        {
            sb.AppendLine($"อยู่ที่{r.Where}" + (i.Blocked is { } bl ? $" · {bl}" : ""));
            sb.AppendLine();
            sb.AppendLine($"คะแนนชิ้น {r.Score} {r.Stars} {r.Band}".TrimEnd() + (r.Luck.Length > 0 ? $" · {r.Luck}" : ""));
            if (i.Stats.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("ค่าสถานะ (ช่วงที่สุ่มได้)");
                foreach (var s in i.Stats) sb.AppendLine($"• {s.Label} {s.Value}" + (s.Range is { } rg ? $" ({rg})" : ""));
            }
            sb.AppendLine();
            sb.AppendLine(i.OptMax > 0 ? $"ออป {i.Options.Count}/{i.OptMax}" : "ออป");
            foreach (var o in i.Options) sb.AppendLine($"• {o.Text}" + (o.TierName is { } t ? $" ({t})" : ""));
            if (i.OptMax > i.Options.Count) sb.AppendLine($"• ยังว่าง {i.OptMax - i.Options.Count} ช่อง");
            if (i.OptMax == 0 && i.Options.Count == 0) sb.AppendLine("• ชิ้นนี้ไม่มีช่องออป");
            if (i.SetInfo.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("ชุดเซ็ต");
                foreach (var line in i.SetInfo) sb.AppendLine("• " + line);
            }
        }
        else if (r.Mat is { } x)
        {
            sb.AppendLine($"อยู่ที่{r.Where} · มี {x.Count:N0} ชิ้น" + (x.Locked ? " · 🔒 ล็อกอยู่" : ""));
            if (x.Detail.Count > 0)
            {
                sb.AppendLine();
                foreach (var d in x.Detail) sb.AppendLine("• " + d);
            }
        }
        else if (r.Rune is { } rn)
        {
            sb.AppendLine($"อยู่ที่{r.Where}" + (rn.Tier > 0 ? $" · ขั้น {rn.Tier}" : ""));
            if (rn.RollText.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("• " + rn.RollText);
            }
        }
        sb.AppendLine();
        sb.AppendLine($"ลุงโกโก้รับซื้อ {r.Price}" + (r.PriceSub.Length > 0 ? $" ({r.PriceSub})" : ""));
        sb.AppendLine($"ตลาดกลาง: ถูกสุดที่วางอยู่ {r.Ask} · ราคากลางที่ซื้อขายจริง {r.Market}" + (r.MarketSub.Length > 0 ? $" ({r.MarketSub})" : ""));
        if (r.Advice.Length > 0 || r.Why is { Length: > 0 })
        {
            sb.AppendLine();
            if (r.Advice.Length > 0) sb.AppendLine($"ประเมิน: {r.Advice}");
            if (r.Why is { Length: > 0 } why) sb.AppendLine(why);
        }
        return sb.ToString().TrimEnd();
    }

    BagRow Row(BagMaterial x)
    {
        var m = _market.GetValueOrDefault(x.MarketKey);
        var net = ItemJudge.MarketNet(m, _bag!.MarketTax) ?? 0;
        bool better = m is { Sales: >= ItemJudge.MinSales } && x.CanSell && net >= Math.Max(1, x.Price) * 5;
        bool keep = KeptMat(x.Id);
        bool isCard = x.Id.StartsWith("bl_card_", StringComparison.Ordinal);
        var cardOpts = isCard
            ? x.Detail.Where(d => d.StartsWith("สกิล:", StringComparison.Ordinal)
                || d.StartsWith("พาสซีฟ:", StringComparison.Ordinal)
                || d.StartsWith("ติดตัว:", StringComparison.Ordinal))
              .Select(d => d.StartsWith("สกิล:", StringComparison.Ordinal)
                  ? new BagRow.Opt("กดใช้ · " + d["สกิล:".Length..].Trim(), "", Ui("Accent"))
                  : d.StartsWith("พาสซีฟ:", StringComparison.Ordinal)
                      ? new BagRow.Opt("พาสซีฟ · " + d["พาสซีฟ:".Length..].Trim(), "", Ui("InfoText"))
                      : new BagRow.Opt("ติดตัว · " + d["ติดตัว:".Length..].Trim(), "", Ui("GoodText")))
              .ToList()
            : [];
        return new BagRow
        {
            U = x.U, MarketKey = x.MarketKey, BaseName = x.Name, Icon = IconOf(x.MarketKey), Sell = CanSell(x) ? Pick(x) : null,
            CanKeep = x.Id.Length > 0 && x.CanSell, KeepOn = keep, Picked = Ticked(x.U, CanSell(x)), Mat = x,
            CanLock = CanLock(x), LockOn = x.Locked, CanPut = DepositPick.Can(x), PutOn = _put.Contains(x.U),
            Name = x.Name, NameBrush = Ui("Ink"), Kind = x.Kind ?? BagMaterial.Groups.FirstOrDefault(g => g.Key == x.Group).Name ?? "วัสดุ",
            SetSummary = string.Join(" · ", x.Detail.Where(d => d.StartsWith("เซ็ต", StringComparison.Ordinal))), Where = x.InStore ? "คลัง" : "กระเป๋า",
            Stats = [new("มี", x.Count.ToString("N0"), "")],
            Options = cardOpts,
            OptCount = isCard && cardOpts.Count > 0 ? "สกิลการ์ด" : "",
            Price = x.Price > 0 ? x.Price.ToString("N0") : "ไม่รับ",
            PriceSub = x.CanSell && x.Count > 1 ? $"รวม {x.Quote:N0}" : "",
            Advice = keep ? "📌 เก็บไว้ ไม่ขาย" : better ? "น่าลงตลาด" : "", AdviceBrush = Ui(keep ? "GoodText" : "InfoText"),
            Blocked = x.Locked ? "🔒 ล็อกอยู่" : _sellList.NoteOf(x.U) ?? "",
            Why = (x.Locked ? "เกมล็อกของชนิดนี้ไว้ ปลดล็อกในเกมก่อนถึงจะเลือกขายได้" : better ? $"ขายเองในตลาดกลางเหลือชิ้นละราว {net:N0} หลังหักภาษี" : null) + (keep ? KeptNote : ""),
            Market = m == null ? "–" : m.Median.ToString("N0"),
            Ask = AskText(x.MarketKey),
            MarketSub = MarketSub(m),
            MarketTip = MarketTip(x.MarketKey, m, _bag!.MarketTax),
        };
    }

    BagRow Row(BagRune x)
    {
        var m = _market.GetValueOrDefault(x.MarketKey);
        return new BagRow
        {
            U = x.U, MarketKey = x.MarketKey, BaseName = x.Name, Icon = IconOf(x.MarketKey), Rune = x,
            Name = x.Name, NameBrush = Ui(x.Tier >= 3 ? "DirtyText" : x.Tier == 2 ? "InfoText" : "Ink"),
            Kind = string.Join(" · ", new[] { string.IsNullOrEmpty(x.Kind) ? "รูน" : x.Kind, x.Tier > 0 ? $"ขั้น {x.Tier}" : null }.Where(s => !string.IsNullOrEmpty(s))),
            Where = "กระเป๋ารูน",
            Score = x.Tier switch { 1 => "I", 2 => "II", 3 => "III", > 0 => x.Tier.ToString(), _ => "" },
            ScoreBrush = Ui(x.Tier >= 3 ? "DirtyText" : x.Tier == 2 ? "InfoText" : "Ink"),
            Band = x.Tier > 0 ? $"ขั้น {x.Tier}" : "",
            Stats = string.IsNullOrEmpty(x.RollText) ? [] : [new(x.RollText, "", "")],
            Price = "–",
            Ask = AskText(x.MarketKey),
            Market = m == null ? "–" : m.Median.ToString("N0"),
            MarketSub = MarketSub(m),
            MarketTip = MarketTip(x.MarketKey, m, _bag!.MarketTax),
            Advice = m is { Sales: >= ItemJudge.MinSales } ? "มีราคาตลาด" : "",
            AdviceBrush = Ui("InfoText"),
            Blocked = "เฉพาะตลาดกลาง",
            Why = "รูนไม่ขายให้ลุงโกโก้ · ใช้หลอมขั้นถัดไป หรือตั้งขายในแท็บ ตลาดกลาง → วางขายของฉัน",
        };
    }

    string MarketSub(MarketPrice? m) => m != null ? $"ขาย {(m.Pieces > 0 ? m.Pieces : m.Sales):N0} ชิ้น ({m.Sales:N0} ครั้ง)" : _marketAt == null ? "" : "ยังไม่มีซื้อขาย";

    string AskText(string key) => _asks.GetValueOrDefault(key) is not { } a ? "–" : a.Cheapest > 0 ? a.Cheapest.ToString("N0") : "ไม่มีวางขาย";

    string? MarketTip(string key, MarketPrice? m, double tax)
    {
        var ask = _asks.GetValueOrDefault(key) is { Cheapest: > 0 } a ? $"ตอนนี้วางขายอยู่ {(a.Count > 0 ? $"{a.Count:N0} ชิ้น " : "")}({a.Listings:N0} รายการ) ถูกสุดชิ้นละ {a.Cheapest:N0} (ทุกคะแนนและทุกออป รวมของที่เราวางเอง)" : null;
        var paid = PaidTip(m, tax);
        return ask == null ? paid : paid == null ? ask : ask + "\n\n" + paid;
    }

    static string? PaidTip(MarketPrice? m, double tax) => m == null ? null :
        $"ผู้เล่นซื้อขายกันช่วง 7 วันล่าสุด (รวมทุกคะแนนและทุกออป): ขายออกแล้ว {(m.Pieces > 0 ? m.Pieces : m.Sales):N0} ชิ้น ({m.Sales:N0} ครั้ง)\nราคากลาง {m.Median:N0} · ต่ำสุด {m.Low:N0} · สูงสุด {m.High:N0} · ล่าสุด {m.Last:N0}\nขายที่ราคากลาง หักภาษี {tax:0.#}% เหลือ {ItemJudge.MarketNet(m, tax):N0}";

    void BagFilter_Changed(object sender, SelectionChangedEventArgs e) { if (!_bagUi && IsInitialized) ShowBagRows(); }
    void BagFilter_Click(object sender, RoutedEventArgs e)
    {
        // "อาชีพเราใส่ได้" กับ "ซ่อนของอาชีพเรา" ตรงข้ามกัน: ติ๊กอันหนึ่ง อีกอันเลิกเอง
        if (sender == CbBagUsable && CbBagUsable.IsChecked == true) CbBagNotOurs.IsChecked = false;
        if (sender == CbBagNotOurs && CbBagNotOurs.IsChecked == true) CbBagUsable.IsChecked = false;
        ShowBagRows();
    }
    void BagSearch_Changed(object sender, TextChangedEventArgs e) { if (IsInitialized) ShowBagRows(); }
    void BagDir_Click(object sender, RoutedEventArgs e) { _bagDesc = !_bagDesc; ShowBagRows(); }

    // ---------- ลิสต์ที่จะขาย ----------

    SellPick Pick(BagItem i) => new(i.U, i.Id, i.Name, _bag!.Character, i.Price);
    SellPick Pick(BagMaterial m) => new(m.U, m.Id, m.Name, _bag!.Character, m.Quote, m.Count, true, m.InStore);
    long? MarketNet(SellPick p) => _market.GetValueOrDefault(p.MarketKey) is { Sales: >= ItemJudge.MinSales } m ? ItemJudge.MarketNet(m, _bag?.MarketTax ?? 0) * p.Count : null;

    void BagPick_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow { CanPick: true } row) return;
        if (row.Sell is { } p) { if (_sellList.Has(p.U)) Unpick([p.U]); else _sellList.Add([p]); return; }
        // ล็อกหรือเก็บไว้: ขายไม่ได้ แต่ติ๊กไว้ล็อก/ปลดล็อกได้
        if (!_pick.Remove(row.U)) _pick.Add(row.U);
        row.Picked = _pick.Contains(row.U);
        RefreshGroupChecks();
        ShowSellBar();
    }

    /// <summary>กดโดนปุ่มหรือช่องติ๊กในแถว: ปุ่มทำงานของมันเอง · ตัวหนังสือที่เป็น Run ไม่ใช่ Visual ต้องไล่ด้วย LogicalTree</summary>
    static bool InButton(object source, object row, Action<FrameworkElement>? each = null)
    {
        for (var cur = source as DependencyObject; cur != null && cur != row; cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return true;
            if (cur is FrameworkElement fe) each?.Invoke(fe);
        }
        return false;
    }

    void BagRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        bool head = false;
        if (InButton(e.OriginalSource, sender, fe => head |= fe.Name == "Head")) return;
        if (head) BagGroupPick_Click(sender, e); else BagPick_Click(sender, e);
    }

    void BagAll_Click(object sender, RoutedEventArgs e)
    {
        var rows = ((List<BagRow>)LstBag.ItemsSource).Where(r => r.CanPick).ToList();
        bool on = CbBagAll.IsChecked == true;
        foreach (var r in rows.Where(r => r.Sell == null))
        {
            if (on) _pick.Add(r.U); else _pick.Remove(r.U);
            r.Picked = on;
        }
        var can = rows.Where(r => r.Sell != null).Select(r => r.Sell!).ToList();
        if (on) _sellList.Add(can); else Unpick(can.Select(i => i.U).ToList());
        RefreshGroupChecks();
        ShowSellBar();
    }

    void BagGroupPick_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow { GroupKey: { Length: > 0 } gk }) return;
        if (LstBag.ItemsSource is not List<BagRow> rows) return;
        var can = rows.Where(r => r.GroupKey == gk && r.CanPick).ToList();
        if (can.Count == 0) return;
        bool on = !can.All(r => r.Picked);
        foreach (var r in can.Where(r => r.Sell == null))
        {
            if (on) _pick.Add(r.U); else _pick.Remove(r.U);
            r.Picked = on;
        }
        var sell = can.Where(r => r.Sell != null).Select(r => r.Sell!).ToList();
        if (sell.Count > 0)
        {
            if (on) _sellList.Add(sell);
            else Unpick(sell.Select(i => i.U).ToList());
        }
        RefreshGroupChecks();
        ShowSellBar();
    }

    /// <summary>ติ๊กออกระหว่างขาย = ชิ้นนั้นไม่ขายแล้ว หลอดจึงนับน้อยลงตาม</summary>
    void Unpick(IReadOnlyList<long> us)
    {
        _sale?.Drop(us);
        _sellList.Remove(us);
    }

    void SellListChanged()
    {
        // สั่งขายไว้แล้วกลับเป็นยังไม่สั่ง = engine ขายเสร็จรอบหนึ่ง: อ่านของใหม่ให้ตรงกับในเกม
        // (เปลี่ยนตัวละครก็กลับเป็นยังไม่สั่ง แต่ไม่ได้ขายเสร็จ)
        bool other = _sellOwner != _sellList.Owner;
        _sellOwner = _sellList.Owner;
        bool done = !other && _sellShown != SellWhen.NotYet && _sellList.When == SellWhen.NotYet && !_sellCancelled;
        _sellShown = _sellList.When;
        _sellCancelled = false;
        if (_errand == null) _sellNote = null;
        SyncPutRows();
        if (done && _sale != null) HideSale();
        BuildBagFilters();
        if (_bagWhere == PickPlace) ShowBagRows();
        else
        {
            foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
                if (!r.Sold && r.Picked != Ticked(r.U, r.Sell != null)) r.Picked = !r.Picked;
            RefreshGroupChecks();
            ShowBagAll();
        }
        ShowSellBar();
        RenderClear();
        if (done && _cdp != null) _ = ReadBagAsync();
    }

    void ShowSellBar()
    {
        var picks = _sellList.Picks.Where(p => _sale?.IsSold(p.U) != true).ToList();
        var when = _sellList.When;
        // เลือกเพิ่มหลังสั่งขายไปแล้ว: ยังไม่ขายจนกว่าจะกดยืนยัน (ไม่นับชิ้นที่รอบนี้ขายไม่ออก)
        int extra = Extra.Count;
        TxtSellSum.Text = picks.Count == 0 ? _pick.Count > 0 ? "ไม่มีของที่จะขาย" : "ยังไม่ได้เลือกของ" : $"เลือกไว้ขาย {picks.Count} รายการ · ลุงโกโก้ให้ราว {picks.Where(p => !p.Book).Sum(p => p.Price):N0} เหรียญ" + (picks.Count(p => p.Book) is > 0 and var bk ? $" · ใส่สมุดก่อน {bk}" : "");
        if (_pick.Count > 0) TxtSellSum.Text += $" · ติ๊กของที่ล็อกหรือเก็บไว้ {_pick.Count} รายการ (ไม่ถูกขาย)";
        long market = picks.Sum(p => MarketNet(p) ?? p.Price);
        TxtSellState.Text = extra > 0 ? $"เลือกเพิ่มอีก {extra} รายการ ยังไม่ได้สั่งขาย · กดปุ่มขายที่เพิ่มด้วย ถ้าจะขายต่อในรอบเดียวกัน" : _errand != null ? _errandText + "..." : _sellNote ?? when switch
        {
            SellWhen.Now when _runner?.Paused == true => "แอปพักอยู่ · กด ▶ ทำต่อ แล้วจะไปขายให้",
            SellWhen.Now => "กำลังจะพาตัวละครไปขายให้ลุงโกโก้",
            SellWhen.NextTrip => "จะขายให้ตอนกลับแคมป์รอบหน้า",
            _ when picks.Count == 0 && _pick.Count > 0 => "ของที่ล็อกหรือเก็บไว้ ขายไม่ได้ แต่ฝากหรือปลดล็อกได้",
            _ when picks.Count == 0 => "กดที่แถวเพื่อเลือก แล้วสั่งขาย ฝาก หรือล็อกทีเดียวหลายชิ้นได้",
            _ when market > picks.Sum(p => p.Price) * 5 => $"ถ้าตั้งขายเองในตลาดกลางอาจได้ราว {market:N0} (หักภาษีแล้ว)",
            _ => "ของที่อยู่ในคลัง แอปเบิกออกมาขายให้",
        };
        bool idle = when == SellWhen.NotYet && _errand == null && !_storeWait;
        BtnSellNext.Visibility = idle && picks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnSellNow.Visibility = (idle || extra > 0) && picks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnSellNow.Content = extra > 0 ? $"ขายที่เพิ่มด้วย {extra} รายการ" : "ขายให้ลุงโกโก้ตอนนี้";
        BtnSellCancel.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        BtnSellCancel.Content = _errand != null ? "หยุด" : _storeWait ? _putTrip ? "ไม่ฝากแล้ว" : "ไม่ตรวจคลังแล้ว" : "ยกเลิกการขาย";
        BtnSellNow.IsEnabled = BtnSellNext.IsEnabled = picks.Count > 0;
        BtnSellCancel.IsEnabled = !_saleStopping;
        BtnSellClear.Visibility = idle && (picks.Count > 0 || _pick.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        ShowBagAll();
        ShowSaleBar();
    }

    /// <summary>ชิ้นที่เลือกเพิ่มหลังสั่งขายไปแล้ว และยังไม่ได้กดยืนยัน</summary>
    List<SellPick> Extra => _sellList.When == SellWhen.NotYet ? [] : _sellList.Picks.Where(p => !_sellList.IsOrdered(p.U) && _sellList.NoteOf(p.U) == null).ToList();

    void SellNow_Click(object sender, RoutedEventArgs e) => OrderSale(_sellList.When == SellWhen.NotYet ? SellWhen.Now : _sellList.When);
    void SellNext_Click(object sender, RoutedEventArgs e) => OrderSale(SellWhen.NextTrip);
    void SellCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_sale is { Started: true })
        {
            // ถึงร้านและขายอยู่: จบชิ้นที่กดค้าง ปิดร้าน ฝากของที่เบิกมาคืน แล้วบันทึกผล ไม่ตัดกลางคัน
            _saleStopping = true;
            _sale.Drop(_sale.Waiting.ToList());
            _sellCancelled = true;
            _sellList.Order(SellWhen.NotYet);
            return;
        }
        if (_errand != null) { _errand.Cancel(); return; }
        if (_storeWait)
        {
            _storeWait = false;
            _engine?.RequestStoreCheck(false);
            BagBusy(false);
            ShowBag();
            return;
        }
        _sellCancelled = true;
        _sellList.Order(SellWhen.NotYet);
    }
    void SellClear_Click(object sender, RoutedEventArgs e) { _sellCancelled = true; _pick.Clear(); _sellList.Clear(); SellListChanged(); }

    /// <summary>ขายแล้วเอาคืนไม่ได้: ให้ดูรายชื่อก่อนสั่งทุกครั้ง</summary>
    void OrderSale(SellWhen when)
    {
        bool more = _sellList.When != SellWhen.NotYet;
        var picks = more ? Extra : _sellList.Picks;
        if (picks.Count == 0) return;
        var names = picks.Take(15).Select(p => $"• {p.Label}  {(p.Book ? "ใส่สมุดก่อน" : p.Price.ToString("N0"))}"
            + (MarketNet(p) is { } net && net >= Math.Max(1, p.Price) * 5 ? $"  (ตลาดกลางราว {net:N0})" : ""));
        int booked = picks.Count(p => p.Book);
        var body = $"ขายให้ลุงโกโก้ {picks.Count - booked} รายการ ได้ราว {picks.Where(p => !p.Book).Sum(p => p.Price):N0} เหรียญ" + (booked > 0 ? $"\nใส่สมุดสะสม {booked} ชิ้น (ชิ้นที่ใส่จะหายไป) ถ้าใส่ไม่ได้จะขายแทน" : "") + $"\n\n{string.Join("\n", names)}"
            + (picks.Count > 15 ? $"\nและอีก {picks.Count - 15} รายการ" : "") 
            + (more ? "\n\nขายต่อจากของที่สั่งไว้แล้วในรอบเดียวกัน" : when != SellWhen.Now ? "" : "\n\nตัวละครจะวาร์ปกลับแคมป์แล้วเดินไปหาลุงโกโก้ทันที" + (Farming ? " ขายเสร็จแล้วกลับไปฟาร์มต่อ" : " ขายเสร็จแล้วยืนอยู่ที่แคมป์"))
            + "\n\nขายแล้วเอาคืนไม่ได้ ขายเลยไหม?";
        if (AppDialog.Show(this, body, when == SellWhen.Now ? "ขายตอนนี้" : "ขายรอบหน้าที่กลับแคมป์", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        // ระหว่างที่ถามอยู่ รอบเดิมอาจขายจบไปแล้ว: สั่งเป็นรอบใหม่แบบเดิม
        bool running = _errandSale && !_saleStopping && _sellList.When != SellWhen.NotYet;
        if (_errand != null && !running) { _sellNote = null; TxtSellState.Text = "รอบก่อนเพิ่งจบ · รอแอปตรวจกระเป๋าเสร็จแล้วกดขายอีกครั้ง"; return; }
        _sellList.Order(when);
        _sale?.Add(_sellList.Ordered);
        if (when == SellWhen.Now && !Farming && !running) _ = SellNowAsync();
    }
}
