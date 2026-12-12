using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "กระเป๋าและคลัง": ของทุกชิ้นพร้อมคะแนน ออป ราคาลุงโกโก้และตลาดกลาง กรอง เรียง แล้วเลือกเข้าลิสต์ขาย</summary>
public partial class MainWindow
{
    const string MaterialSlot = "#", PickPlace = "pick";
    static string BagPath => Path.Combine(Root, "bag.json");
    static string SellListPath => Path.Combine(Root, "sell-list.json");

    sealed record BagFile(BagSnapshot Bag, Dictionary<string, MarketPrice> Market, DateTimeOffset? MarketUtc);

    readonly SellList _sellList = new(SellListPath);
    BagSnapshot? _bag;
    Dictionary<string, MarketPrice> _market = [];
    DateTimeOffset? _marketAt;
    bool _bagBusy, _bagUi, _bagDesc, _sellCancelled, _storeWait, _closing;
    CancellationTokenSource? _errand;
    string _errandText = "";
    string? _sellNote;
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
        public SellPick? Sell { get; init; }
        public string Name { get; init; } = "";
        public Brush? NameBrush { get; init; }
        public string Kind { get; init; } = "";
        public string Where { get; init; } = "";
        public string Score { get; init; } = "";
        public Brush? ScoreBrush { get; init; }
        public string Stars { get; init; } = "";
        public string Band { get; init; } = "";
        public string Luck { get; init; } = "";
        public List<Stat> Stats { get; init; } = [];
        public List<Opt> Options { get; init; } = [];
        public string Price { get; init; } = "";
        public string PriceSub { get; init; } = "";
        public string Market { get; init; } = "";
        public string MarketSub { get; init; } = "";
        public string? MarketTip { get; init; }
        public string Advice { get; init; } = "";
        public Brush? AdviceBrush { get; init; }
        public string Blocked { get; init; } = "";
        public string? Why { get; init; }
        public bool CanPick => Sell != null;
        public string PickName => "เลือกขาย " + Name;
        bool _picked;
        public bool Picked { get => _picked; set { _picked = value; PropertyChanged?.Invoke(this, new(nameof(Picked))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    void SetupBag()
    {
        try
        {
            if (File.Exists(BagPath) && JsonSerializer.Deserialize<BagFile>(File.ReadAllText(BagPath)) is { Bag: { } b } f) { _bag = b; _market = f.Market ?? []; _marketAt = f.MarketUtc; }
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        _sellShown = _sellList.When;
        _sellList.Changed += () => Dispatcher.BeginInvoke(SellListChanged); // engine ขายเสร็จแจ้งมาจากเธรดอื่น
        ThemeManager.Changed += ShowBagRows; // สีชื่อกับออปปรับตามพื้นหลังของธีม
        Closed += (_, _) => ThemeManager.Changed -= ShowBagRows;
        ShowBag();
    }

    // ---------- อ่านจากเกม ----------

    async void BagRead_Click(object sender, RoutedEventArgs e) => await ReadBagAsync();

    /// <summary>กำลังฟาร์มอยู่จริง (ไม่ได้พัก): งานที่ต้องเดินไปหาลุงโกโก้ให้ engine ทำ จะได้กลับไปฟาร์มต่อถูก</summary>
    bool Farming => _runner is { Running: true, Paused: false };

    /// <summary>
    /// ต่อเข้าเกม: กำลังฟาร์มอยู่ใช้ช่องเดิม · แอปหยุดอยู่แต่หน้าต่างเกมยังเปิด ต่อชั่วคราวแล้วตัดออก
    /// คืน false = ยังไม่ได้เปิดเกม
    /// </summary>
    async Task<bool> WithGameAsync(Func<CdpGame, CancellationToken, Task> work, CancellationToken ct)
    {
        if (_cdp is { } live) { await work(new CdpGame(live, _settings), ct); return true; }
        if (!await EdgeLauncher.IsUpAsync(_settings.CdpPort, ct)) return false;
        await using var own = new ReconnectingCdp(_settings, ProfileDir);
        await work(new CdpGame(own, _settings), ct);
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
        BtnBagRead.IsEnabled = BtnStoreRead.IsEnabled = !busy;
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
        _sellList.Sync(bag);
        ShowBag();
        TxtBagState.Text += " · กำลังถามราคาตลาดกลาง...";
        try
        {
            var market = await game.ReadMarketAsync(bag.Items.Select(i => i.MarketKey).Concat(bag.Materials.Select(m => m.MarketKey)), ct);
            if (market == null) note ??= "เกมไม่บอกราคาตลาดกลางตอนนี้";
            else { _market = market; _marketAt = DateTimeOffset.UtcNow; }
        }
        catch (Exception ex) when (ex is CdpException or OperationCanceledException or JsonException) { note ??= "ถามราคาตลาดกลางไม่สำเร็จ"; }
        ShowBag();
        if (note != null) TxtBagState.Text += " · " + note;
        try { AtomicFile.WriteAllText(BagPath, JsonSerializer.Serialize(new BagFile(bag, _market, _marketAt))); } catch (IOException) { }
    }

    // ---------- งานที่ต้องเดินไปหาลุงโกโก้ ----------

    /// <summary>ตรวจคลัง: ไปยืนข้างลุงโกโก้ เปิดหน้าคลัง แล้วอ่าน · กำลังฟาร์มอยู่ = engine พาไปแล้วกลับมาฟาร์มต่อ</summary>
    async void StoreRead_Click(object sender, RoutedEventArgs e)
    {
        if (_bagBusy) return;
        if (Farming)
        {
            BagBusy(true);
            _storeWait = true;
            TxtBagState.Text = "กำลังพาตัวละครไปหาลุงโกโก้เพื่อตรวจคลัง เสร็จแล้วจะกลับไปฟาร์มต่อ...";
            _engine!.RequestStoreCheck();
            ShowSellBar();
            return;
        }
        var said = await ErrandAsync("กำลังพาตัวละครไปหาลุงโกโก้เพื่อตรวจคลัง", async (game, ct) =>
        {
            TxtBagState.Text = "กำลังพาตัวละครไปหาลุงโกโก้เพื่อตรวจคลัง...";
            var r = await game.ExecuteAsync(new CheckStoreCmd(_settings.CampMap), ct);
            if (r.Bag is not { } bag) return "ตรวจคลังไม่สำเร็จ: " + Why(r);
            await TakeBagAsync(game, bag, null, ct);
            return null;
        });
        if (said != null) TxtBagState.Text = said;
    }

    static string? Why(CommandResult r) => r.Detail == FailCodes.NoGold ? "เงินไม่พอค่าวาร์ปกลับแคมป์ · เดินกลับแคมป์เองแล้วกดอีกครั้ง" : r.Detail;

    /// <summary>engine ตรวจคลังเสร็จระหว่างฟาร์ม</summary>
    async void StoreChecked(CommandResult r)
    {
        if (!_storeWait) return;
        _storeWait = false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            if (r.Bag is { } bag) await WithGameAsync((game, ct) => TakeBagAsync(game, bag, null, ct), limit.Token);
            else TxtBagState.Text = "ตรวจคลังไม่สำเร็จ: " + Why(r);
        }
        catch (Exception ex) { TxtBagState.Text = "ตรวจคลังไม่สำเร็จ: " + ex.Message; }
        finally { BagBusy(false); ShowSellBar(); }
    }

    /// <summary>ขายทันทีโดยไม่เกี่ยวกับการฟาร์ม: วาร์ปกลับแคมป์ เดินไปหาลุงโกโก้ เปิดร้าน แล้วขาย</summary>
    async Task SellNowAsync()
    {
        _sellNote = null;
        bool stopped = false;
        var said = await ErrandAsync("กำลังพาตัวละครไปขายให้ลุงโกโก้", async (game, ct) =>
        {
            using var log = new EventLog(LogDir, _clock, _settings.Log, "sell");
            log.Written += line => Dispatcher.BeginInvoke(() => AddLogLine(line));
            var cmd = new SellPicksCmd(_settings.CampMap, _sellList.Picks);
            log.Write("action", new { step = "sell-picks", action = cmd.Title });
            try
            {
                var r = await game.ExecuteAsync(cmd, ct);
                if (r.PickSale is { } sale) Engine.NoteSale(log, _sellList, sale);
                log.Write("result", new { step = "sell-picks", result = r.Ok ? "ok" : "fail", detail = r.Detail });
                if (r.PickSale != null) await ReadBagFromAsync(game, ct);
                return r.Ok ? r.Detail : "ขายไม่สำเร็จ: " + Why(r);
            }
            catch (OperationCanceledException) { stopped = true; log.Write("action_cancelled", new { step = "sell-picks" }); throw; }
        });
        // หยุดกลางคัน: บางชิ้นอาจขายไปแล้ว อ่านกระเป๋าใหม่ให้ลิสต์ตรงกับของที่เหลือจริง
        if (stopped && !_closing) await ReadBagAsync();
        _sellNote = said;
        ShowSellBar();
    }

    /// <summary>งานที่แอปกดในเกมเองตอนไม่ได้ฟาร์ม (หยุดหรือพักอยู่) · ระหว่างนี้ปุ่มเริ่มกับปุ่มทำต่อกดไม่ได้ จะได้ไม่กดแย่งกัน · คืนข้อความบอกผล</summary>
    async Task<string?> ErrandAsync(string doing, Func<CdpGame, CancellationToken, Task<string?>> work)
    {
        if (_errand != null || _bagBusy) return null;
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
        if (_sellList.When == SellWhen.Now) { _sellCancelled = true; _sellList.Order(SellWhen.NotYet); }
    }

    // ---------- แสดงผล ----------

    void ShowBag()
    {
        if (_bag is { } b)
            TxtBagState.Text = $"{b.Character} · ตรวจล่าสุด {b.ReadUtc.ToLocalTime():d MMM HH:mm} · กระเป๋า {b.Unworn.Count(i => !i.InStore)}/{b.BagCap} ชิ้น · คลัง {b.StoreUsed}/{b.StoreCap} ชิ้น"
                + (b.Items.Count(i => i.Worn) is > 0 and var worn ? $" · ไม่รวมที่สวมอยู่ {worn} ชิ้น" : "");
        PnlBagFilter.Visibility = BagHead.Visibility = BoxBagWhere.Visibility = _bag == null ? Visibility.Collapsed : Visibility.Visible;
        BuildBagFilters();
        ShowBagRows();
        ShowSellBar();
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
        var slots = here.GroupBy(i => (i.Slot, i.SlotName)).OrderByDescending(g => g.Key.Slot == "weapon").ThenByDescending(g => g.Count()).ToList();
        var weapons = here.Where(i => i.IsWeapon).GroupBy(i => (i.WType, i.WTypeName)).OrderByDescending(g => g.Count()).ToList();
        if (MaterialGroup != null ? mats.All(g => g.Tag != _bagSlot) : _bagSlot != "" && slots.All(g => g.Key.Slot != _bagSlot)) _bagSlot = "";
        int Total(BagFilter.Place p) { var f = new BagFilter { Where = p }; return b.Unworn.Count(i => f.InPlace(i.InStore)) + b.Materials.Count(m => f.InPlace(m.InStore)); }
        Chips(ChipBagWhere, "BagWhere", _bagWhere, [("", $"ทั้งหมด {Total(BagFilter.Place.All)}"), ("bag", $"ในกระเป๋า {Total(BagFilter.Place.Bag)}"), ("store", $"ในคลัง {Total(BagFilter.Place.Store)}"),
            (PickPlace, $"ลิสต์ที่จะขาย {b.Unworn.Count(i => _sellList.Has(i.U)) + b.Materials.Count(m => _sellList.Has(m.U))}")], v => _bagWhere = v);
        Chips(ChipBagSlot, "BagSlot", _bagSlot, slots.Select(g => (g.Key.Slot, $"{g.Key.SlotName} {g.Count()}")).Prepend(("", _bagWhere == PickPlace ? "ทั้งหมด" : $"อุปกรณ์ทั้งหมด {here.Count}")), v => _bagSlot = v);
        Chips(ChipBagMat, "BagSlot", _bagSlot, mats.Select(g => (g.Tag, $"{g.Name} {g.N}")), v => _bagSlot = v);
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
        CbBagStars.Visibility = CbBagUsable.Visibility = CbBagHide.Visibility = MaterialGroup != null ? Visibility.Collapsed : Visibility.Visible;
        Fill(CbBagWeapon, weapons.Select(g => (g.Key.WType ?? "", $"{g.Key.WTypeName} {g.Count()}")).Prepend(("", "ทุกอาวุธ")));
        Fill(CbBagElement, b.Unworn.Where(i => i.Element != null).GroupBy(i => (El: i.Element!, Name: i.ElementName ?? i.Element!)).OrderByDescending(g => g.Count())
            .Select(g => (g.Key.El, $"{g.Key.Name} {g.Count()}")).Prepend(("", "ทุกธาตุ")));
        Fill(CbBagStars, b.Unworn.Where(i => i.Stars > 0).GroupBy(i => i.Stars).OrderByDescending(g => g.Key)
            .Select(g => (g.Key.ToString(), $"{new string('★', g.Key)} {g.First().Band}")).Prepend(("", "ทุกระดับดาว")));
        if (MaterialGroup != null) Fill(CbBagSort, [("count", "จำนวน"), ("price", "ราคาลุงโกโก้"), ("market", "ราคาตลาดกลาง"), ("name", "ชื่อ")]);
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
            Where = BagPlace, Slot = _bagSlot, WType = Tag(CbBagWeapon), Element = Tag(CbBagElement), Stars = int.TryParse(Tag(CbBagStars), out var st) ? st : 0,
            Text = TbBagSearch.Text, UsableOnly = CbBagUsable.IsChecked == true, HideBlocked = CbBagHide.IsChecked == true, Sort = Tag(CbBagSort), Descending = _bagDesc,
        };
        List<BagRow> rows;
        if (MaterialGroup is { } group)
        {
            var mats = b.Materials.Where(m => m.Group == group && (_bagWhere != PickPlace || _sellList.Has(m.U))).Where(filter.Match).OrderBy(m => m.Name, StringComparer.CurrentCulture);
            Func<BagMaterial, double> key = filter.Sort == "market" ? m => _market.GetValueOrDefault(m.MarketKey)?.Median ?? 0 : filter.Sort == "price" ? m => m.Price : m => m.Count;
            if (filter.Sort == "market") mats = mats.OrderBy(m => !_market.ContainsKey(m.MarketKey)); // ยังไม่มีราคา ไว้ท้ายเสมอ
            rows = (filter.Sort == "market" && mats is IOrderedEnumerable<BagMaterial> known ? _bagDesc ? known.ThenByDescending(key) : known.ThenBy(key) : filter.Sort == "name" ? _bagDesc ? mats.Reverse() : mats : _bagDesc ? mats.OrderByDescending(key) : mats.OrderBy(key)).Select(Row).ToList();
        }
        else
            rows = filter.Apply(b.Unworn.Where(i => _bagWhere != PickPlace || _sellList.Has(i.U)), k => _market.GetValueOrDefault(k)).Select(Row)
                .Concat(_bagWhere == PickPlace && _bagSlot == "" ? b.Materials.Where(m => _sellList.Has(m.U)).Where(filter.Match).Select(Row) : []).ToList();
        LstBag.ItemsSource = rows;
        TxtBagCount.Text = $"ของ {rows.Count} รายการ";
        TxtBagEmpty.Text = rows.Count > 0 ? "" : _bagWhere == PickPlace ? "ยังไม่ได้เลือกของขาย · ติ๊กหน้าชิ้นที่อยากขายในรายการ" : b.Unworn.Any(i => filter.InPlace(i.InStore)) ? "ไม่มีของที่ตรงกับตัวกรอง" : "ตรงนี้ไม่มีอุปกรณ์ที่ไม่ได้สวมอยู่";
        ShowBagAll();
    }

    void ShowBagAll()
    {
        var can = (LstBag.ItemsSource as List<BagRow>)?.Where(r => r.CanPick).ToList() ?? [];
        CbBagAll.IsEnabled = can.Count > 0;
        CbBagAll.IsChecked = can.Count > 0 && can.All(r => r.Picked);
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
        return new BagRow
        {
            U = i.U, Sell = i.Blocked == null ? Pick(i) : null,
            Name = i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""),
            NameBrush = GameColor(i.RarityColor, "Ink"),
            Kind = string.Join(" · ", new[] { i.WTypeName ?? i.SlotName, i.ElementName, i.RarityName, i.Level > 0 ? $"Lv {i.Level}" : null, i.Usable ? null : "อาชีพเราใส่ไม่ได้" }.Where(x => !string.IsNullOrEmpty(x))),
            Where = i.InStore ? "คลัง" : "กระเป๋า",
            Score = i.Score?.ToString() ?? "–",
            ScoreBrush = Ui(i.Score is not { } sc ? "Muted" : sc >= ItemJudge.KeepScore ? "GoodText" : sc < ItemJudge.SellScore ? "BadText" : "Ink"),
            Stars = i.Stars > 0 ? new string('★', i.Stars) + new string('☆', Math.Max(0, 5 - i.Stars)) : "",
            Band = i.Band ?? "ไม่มีคะแนน",
            Stats = i.Stats.Select(s => new BagRow.Stat(s.Label, s.Value, s.Range is { } r ? $" ({r})" : "")).ToList(),
            Luck = i.Luck is { } l ? "โชค " + l : "",
            Options = i.Options.Select(o => new BagRow.Opt(o.Text, o.TierName ?? "", GameColor(o.Color, "Ink"))).ToList(),
            Price = i.NoSale ? "–" : i.Price.ToString("N0"),
            Market = m == null ? "–" : m.Median.ToString("N0"),
            MarketSub = MarketSub(m),
            MarketTip = MarketTip(m, tax),
            Advice = locked ? i.Blocked! : text,
            AdviceBrush = Ui(locked ? "Muted" : advice switch { ItemAdvice.Keep => "GoodText", ItemAdvice.Sell => "BadText", ItemAdvice.Market => "InfoText", _ => "Ink" }),
            Blocked = locked ? "" : i.Kept ? "🔒 ล็อกอยู่" : _sellList.NoteOf(i.U) ?? "",
            Why = i.Kept ? why + "\nล็อกอยู่ในเกม ปลดล็อกในเกมก่อนถึงจะเลือกขายได้" : why,
            Picked = _sellList.Has(i.U),
        };
    }

    BagRow Row(BagMaterial x)
    {
        var m = _market.GetValueOrDefault(x.MarketKey);
        var net = ItemJudge.MarketNet(m, _bag!.MarketTax) ?? 0;
        bool better = m is { Sales: >= ItemJudge.MinSales } && x.CanSell && net >= Math.Max(1, x.Price) * 5;
        return new BagRow
        {
            U = x.U, Sell = x.CanSell && x.Count > 0 ? Pick(x) : null, Picked = _sellList.Has(x.U),
            Name = x.Name, NameBrush = Ui("Ink"), Kind = x.Kind ?? BagMaterial.Groups.FirstOrDefault(g => g.Key == x.Group).Name ?? "วัสดุ", Where = x.InStore ? "คลัง" : "กระเป๋า",
            Stats = [new("มี", x.Count.ToString("N0"), "")],
            Price = x.Price > 0 ? x.Price.ToString("N0") : "ไม่รับ",
            PriceSub = x.CanSell && x.Count > 1 ? $"รวม {x.Quote:N0}" : "",
            Advice = better ? "น่าลงตลาด" : "", AdviceBrush = Ui("InfoText"),
            Blocked = x.Locked ? "🔒 ล็อกอยู่" : _sellList.NoteOf(x.U) ?? "",
            Why = x.Locked ? "เกมล็อกของชนิดนี้ไว้ ปลดล็อกในเกมก่อนถึงจะเลือกขายได้" : better ? $"ขายเองในตลาดกลางเหลือชิ้นละราว {net:N0} หลังหักภาษี" : null,
            Market = m == null ? "–" : m.Median.ToString("N0"),
            MarketSub = MarketSub(m),
            MarketTip = MarketTip(m, _bag!.MarketTax),
        };
    }

    string MarketSub(MarketPrice? m) => m != null ? $"ขาย {m.Sales:N0} ครั้ง" : _marketAt == null ? "" : "ยังไม่มีซื้อขาย";

    static string? MarketTip(MarketPrice? m, double tax) => m == null ? null :
        $"ผู้เล่นซื้อขายกันช่วง 7 วันล่าสุด (รวมทุกคะแนนและทุกออป)\nราคากลาง {m.Median:N0} · ต่ำสุด {m.Low:N0} · สูงสุด {m.High:N0} · ล่าสุด {m.Last:N0}\nขายที่ราคากลาง หักภาษี {tax:0.#}% เหลือ {ItemJudge.MarketNet(m, tax):N0}";

    void BagFilter_Changed(object sender, SelectionChangedEventArgs e) { if (!_bagUi && IsInitialized) ShowBagRows(); }
    void BagFilter_Click(object sender, RoutedEventArgs e) => ShowBagRows();
    void BagSearch_Changed(object sender, TextChangedEventArgs e) { if (IsInitialized) ShowBagRows(); }
    void BagDir_Click(object sender, RoutedEventArgs e) { _bagDesc = !_bagDesc; ShowBagRows(); }

    // ---------- ลิสต์ที่จะขาย ----------

    SellPick Pick(BagItem i) => new(i.U, i.Id, i.Name, _bag!.Character, i.Price);
    SellPick Pick(BagMaterial m) => new(m.U, m.Id, m.Name, _bag!.Character, m.Quote, m.Count, true, m.InStore);
    long? MarketNet(SellPick p) => _market.GetValueOrDefault(p.MarketKey) is { Sales: >= ItemJudge.MinSales } m ? ItemJudge.MarketNet(m, _bag?.MarketTax ?? 0) * p.Count : null;

    void BagPick_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow { Sell: { } p }) return;
        if (_sellList.Has(p.U)) _sellList.Remove([p.U]); else _sellList.Add([p]);
    }

    void BagAll_Click(object sender, RoutedEventArgs e)
    {
        var can = ((List<BagRow>)LstBag.ItemsSource).Where(r => r.CanPick).Select(r => r.Sell!).ToList();
        if (CbBagAll.IsChecked == true) _sellList.Add(can); else _sellList.Remove(can.Select(i => i.U));
    }

    void SellListChanged()
    {
        // สั่งขายไว้แล้วกลับเป็นยังไม่สั่ง = engine ขายเสร็จรอบหนึ่ง: อ่านของใหม่ให้ตรงกับในเกม
        bool done = _sellShown != SellWhen.NotYet && _sellList.When == SellWhen.NotYet && !_sellCancelled;
        _sellShown = _sellList.When;
        _sellCancelled = false;
        if (_errand == null) _sellNote = null;
        BuildBagFilters();
        if (_bagWhere == PickPlace) ShowBagRows();
        else
        {
            foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
                if (r.Picked != _sellList.Has(r.U)) r.Picked = !r.Picked;
            ShowBagAll();
        }
        ShowSellBar();
        if (done && _cdp != null) _ = ReadBagAsync();
    }

    void ShowSellBar()
    {
        var picks = _sellList.Picks;
        var when = _sellList.When;
        TxtSellSum.Text = picks.Count == 0 ? "ยังไม่ได้เลือกของขาย" : $"เลือกไว้ขาย {picks.Count} รายการ · ลุงโกโก้ให้ราว {picks.Sum(p => p.Price):N0} เหรียญ";
        long market = picks.Sum(p => MarketNet(p) ?? p.Price);
        TxtSellState.Text = _errand != null ? _errandText + "..." : _sellNote ?? when switch
        {
            SellWhen.Now when _runner?.Paused == true => "แอปพักอยู่ · กด ▶ ทำต่อ แล้วจะไปขายให้",
            SellWhen.Now => "กำลังจะพาตัวละครไปขายให้ลุงโกโก้",
            SellWhen.NextTrip => "จะขายให้ตอนกลับแคมป์รอบหน้า",
            _ when picks.Count == 0 => "ติ๊กหน้าชิ้นที่อยากขาย แล้วเลือกว่าจะขายเมื่อไหร่",
            _ when market > picks.Sum(p => p.Price) * 5 => $"ถ้าตั้งขายเองในตลาดกลางอาจได้ราว {market:N0} (หักภาษีแล้ว)",
            _ => "ของที่อยู่ในคลัง แอปเบิกออกมาขายให้",
        };
        bool idle = when == SellWhen.NotYet && _errand == null && !_storeWait;
        BtnSellNow.Visibility = BtnSellNext.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        BtnSellCancel.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        BtnSellCancel.Content = _errand != null ? "หยุด" : _storeWait ? "ไม่ตรวจคลังแล้ว" : "ยกเลิกการขาย";
        BtnSellNow.IsEnabled = BtnSellNext.IsEnabled = picks.Count > 0;
        BtnSellClear.IsEnabled = LstBag.IsEnabled = CbBagAll.IsEnabled = _errand == null;
        BtnSellClear.IsEnabled &= picks.Count > 0;
        if (_errand == null) ShowBagAll();
    }

    void SellNow_Click(object sender, RoutedEventArgs e) => OrderSale(SellWhen.Now);
    void SellNext_Click(object sender, RoutedEventArgs e) => OrderSale(SellWhen.NextTrip);
    void SellCancel_Click(object sender, RoutedEventArgs e)
    {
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
    void SellClear_Click(object sender, RoutedEventArgs e) { _sellCancelled = true; _sellList.Clear(); }

    /// <summary>ขายแล้วเอาคืนไม่ได้: ให้ดูรายชื่อก่อนสั่งทุกครั้ง</summary>
    void OrderSale(SellWhen when)
    {
        var picks = _sellList.Picks;
        if (picks.Count == 0) return;
        var names = picks.Take(15).Select(p => $"• {p.Label}  {p.Price:N0}"
            + (MarketNet(p) is { } net && net >= Math.Max(1, p.Price) * 5 ? $"  (ตลาดกลางราว {net:N0})" : ""));
        var body = $"ขายให้ลุงโกโก้ {picks.Count} รายการ ได้ราว {picks.Sum(p => p.Price):N0} เหรียญ\n\n{string.Join("\n", names)}"
            + (picks.Count > 15 ? $"\nและอีก {picks.Count - 15} รายการ" : "") 
            + (when != SellWhen.Now ? "" : "\n\nตัวละครจะวาร์ปกลับแคมป์แล้วเดินไปหาลุงโกโก้ทันที" + (Farming ? " ขายเสร็จแล้วกลับไปฟาร์มต่อ" : " ขายเสร็จแล้วยืนอยู่ที่แคมป์"))
            + "\n\nขายแล้วเอาคืนไม่ได้ ขายเลยไหม?";
        if (AppDialog.Show(this, body, when == SellWhen.Now ? "ขายตอนนี้" : "ขายรอบหน้าที่กลับแคมป์", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (when == SellWhen.Now && !Farming) _ = SellNowAsync();
        else _sellList.Order(when);
    }
}
