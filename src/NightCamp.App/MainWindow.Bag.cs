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
    const string MaterialSlot = "#mat", PickPlace = "pick";
    static string BagPath => Path.Combine(Root, "bag.json");
    static string SellListPath => Path.Combine(Root, "sell-list.json");

    sealed record BagFile(BagSnapshot Bag, Dictionary<string, MarketPrice> Market, DateTimeOffset? MarketUtc);

    readonly SellList _sellList = new(SellListPath);
    BagSnapshot? _bag;
    Dictionary<string, MarketPrice> _market = [];
    DateTimeOffset? _marketAt;
    bool _bagBusy, _bagUi, _bagDesc, _sellCancelled;
    string _bagWhere = "", _bagSlot = "";
    SellWhen _sellShown;

    /// <summary>หนึ่งแถวในรายการ (อุปกรณ์หรือวัตถุดิบ)</summary>
    public sealed class BagRow : INotifyPropertyChanged
    {
        public sealed record Opt(string Text, string Tier, Brush Brush);
        public sealed record Stat(string Label, string Value, string Range);
        public BagItem? Item { get; init; }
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
        public string Market { get; init; } = "";
        public string MarketSub { get; init; } = "";
        public string? MarketTip { get; init; }
        public string Advice { get; init; } = "";
        public Brush? AdviceBrush { get; init; }
        public string Blocked { get; init; } = "";
        public string? Why { get; init; }
        public bool CanPick => Item is { Blocked: null };
        public Visibility PickVisible => Item == null ? Visibility.Hidden : Visibility.Visible;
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

    /// <summary>
    /// ต่อเข้าเกมเพื่ออ่านข้อมูลอย่างเดียว: กำลังฟาร์มอยู่ใช้ช่องเดิม · แอปหยุดอยู่แต่หน้าต่างเกมยังเปิด ต่อชั่วคราวแล้วตัดออก
    /// คืน false = ยังไม่ได้เปิดเกม
    /// </summary>
    async Task<bool> WithGameAsync(Func<CdpGame, CancellationToken, Task> read)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        if (_cdp is { } live) { await read(new CdpGame(live, _settings), limit.Token); return true; }
        if (!await EdgeLauncher.IsUpAsync(_settings.CdpPort, limit.Token)) return false;
        await using var own = new ReconnectingCdp(_settings, ProfileDir);
        await read(new CdpGame(own, _settings), limit.Token);
        return true;
    }

    async Task ReadBagAsync()
    {
        if (_bagBusy) return;
        _bagBusy = true;
        BtnBagRead.IsEnabled = false;
        try
        {
            TxtBagState.Text = "กำลังอ่านของจากเกม...";
            if (!await WithGameAsync(ReadBagFromAsync))
                TxtBagState.Text = "ยังไม่ได้เปิดเกม · กด ▶ เริ่มฟาร์ม ให้เข้าเกมก่อน แล้วกดตรวจสอบของอีกครั้ง";
        }
        catch (Exception ex) { TxtBagState.Text = "อ่านของไม่สำเร็จ: " + ex.Message; }
        finally
        {
            _bagBusy = false;
            BtnBagRead.IsEnabled = true;
        }
    }

    async Task ReadBagFromAsync(CdpGame game, CancellationToken ct)
    {
        if (await game.ReadBagAsync(ct) is not { } bag)
        {
            TxtBagState.Text = "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดตรวจสอบของอีกครั้ง";
            return;
        }
        _bag = bag;
        _sellList.Sync(bag);
        ShowBag();
        TxtBagState.Text += " · กำลังถามราคาตลาดกลาง...";
        string? note = null;
        try
        {
            var market = await game.ReadMarketAsync(bag.Items.Select(i => i.MarketKey).Concat(bag.Materials.Select(m => m.MarketKey)), ct);
            if (market == null) note = "เกมไม่บอกราคาตลาดกลางตอนนี้";
            else { _market = market; _marketAt = DateTimeOffset.UtcNow; }
        }
        catch (Exception ex) when (ex is CdpException or OperationCanceledException or JsonException) { note = "ถามราคาตลาดกลางไม่สำเร็จ"; }
        ShowBag();
        if (note != null) TxtBagState.Text += " · " + note;
        try { AtomicFile.WriteAllText(BagPath, JsonSerializer.Serialize(new BagFile(bag, _market, _marketAt))); } catch (IOException) { }
    }

    // ---------- แสดงผล ----------

    void ShowBag()
    {
        if (_bag is { } b)
            TxtBagState.Text = $"{b.Character} · ตรวจล่าสุด {b.ReadUtc.ToLocalTime():d MMM HH:mm} · กระเป๋า {b.BagUsed}/{b.BagCap} ชิ้น · คลัง {b.StoreUsed}/{b.StoreCap} ชิ้น";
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
        var here = b.Items.Where(i => place.InPlace(i.InStore) && (_bagWhere != PickPlace || _sellList.Has(i.U))).ToList();
        int mats = _bagWhere == PickPlace ? 0 : b.Materials.Count(m => place.InPlace(m.InStore));
        var slots = here.GroupBy(i => (i.Slot, i.SlotName)).OrderByDescending(g => g.Key.Slot == "weapon").ThenByDescending(g => g.Count()).ToList();
        var weapons = here.Where(i => i.IsWeapon).GroupBy(i => (i.WType, i.WTypeName)).OrderByDescending(g => g.Count()).ToList();
        if (_bagSlot == MaterialSlot ? mats == 0 : _bagSlot != "" && slots.All(g => g.Key.Slot != _bagSlot)) _bagSlot = "";
        Chips(ChipBagWhere, "BagWhere", _bagWhere, [("", $"ทั้งหมด {b.Items.Count}"), ("bag", $"ในกระเป๋า {b.Items.Count(i => !i.InStore)}"), ("store", $"ในคลัง {b.Items.Count(i => i.InStore)}"),
            (PickPlace, $"ลิสต์ที่จะขาย {b.Items.Count(i => _sellList.Has(i.U))}")], v => _bagWhere = v);
        var kinds = slots.Select(g => (g.Key.Slot, $"{g.Key.SlotName} {g.Count()}")).Prepend(("", "ทุกชนิด"));
        Chips(ChipBagSlot, "BagSlot", _bagSlot, mats > 0 ? kinds.Append((MaterialSlot, $"วัตถุดิบ {mats}")) : kinds, v => _bagSlot = v);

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
        CbBagStars.Visibility = CbBagUsable.Visibility = CbBagHide.Visibility = _bagSlot == MaterialSlot ? Visibility.Collapsed : Visibility.Visible;
        Fill(CbBagWeapon, weapons.Select(g => (g.Key.WType ?? "", $"{g.Key.WTypeName} {g.Count()}")).Prepend(("", "ทุกอาวุธ")));
        Fill(CbBagElement, b.Items.Where(i => i.Element != null).GroupBy(i => (El: i.Element!, Name: i.ElementName ?? i.Element!)).OrderByDescending(g => g.Count())
            .Select(g => (g.Key.El, $"{g.Key.Name} {g.Count()}")).Prepend(("", "ทุกธาตุ")));
        Fill(CbBagStars, b.Items.Where(i => i.Stars > 0).GroupBy(i => i.Stars).OrderByDescending(g => g.Key)
            .Select(g => (g.Key.ToString(), $"{new string('★', g.Key)} {g.First().Band}")).Prepend(("", "ทุกระดับดาว")));
        (string, string)[] sorts = [("score", "คะแนนชิ้น"), ("price", "ราคาลุงโกโก้"), ("market", "ราคาตลาดกลาง"), ("level", "เลเวลที่ใส่ได้"), ("rarity", "ความหายาก"), ("element", "ธาตุ"), ("name", "ชื่อ")];
        Fill(CbBagSort, sorts.Concat(b.Items.SelectMany(i => i.Stats).Select(s => s.Label).Distinct().Order().Select(s => ("stat:" + s, "ค่า " + s)))
            .Concat(b.Items.SelectMany(i => i.Options).Select(o => o.Name).Distinct().Order().Select(s => ("opt:" + s, "ออป " + s))));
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
        if (_bagSlot == MaterialSlot)
        {
            var mats = b.Materials.Where(filter.Match);
            Func<BagMaterial, double> key = filter.Sort == "market" ? m => _market.GetValueOrDefault(m.MarketKey)?.Median ?? 0 : filter.Sort == "price" ? m => m.Price : m => m.Count;
            rows = (_bagDesc ? mats.OrderByDescending(key) : mats.OrderBy(key)).Select(Row).ToList();
        }
        else
            rows = filter.Apply(b.Items.Where(i => _bagWhere != PickPlace || _sellList.Has(i.U)), k => _market.GetValueOrDefault(k)).Select(Row).ToList();
        LstBag.ItemsSource = rows;
        TxtBagCount.Text = $"ของ {rows.Count} รายการ";
        TxtBagEmpty.Text = rows.Count > 0 ? "" : _bagWhere == PickPlace ? "ยังไม่ได้เลือกของขาย · ติ๊กหน้าชิ้นที่อยากขายในรายการ" : "ไม่มีของที่ตรงกับตัวกรอง";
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
            Item = i,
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
        return new BagRow
        {
            Name = x.Name, NameBrush = Ui("Ink"), Kind = x.Kind ?? "วัตถุดิบ", Where = x.InStore ? "คลัง" : "กระเป๋า",
            Stats = [new("มี", x.Count.ToString("N0"), "")],
            Price = x.Price > 0 ? x.Price.ToString("N0") : "ไม่รับ",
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

    void BagPick_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow { Item: { Blocked: null } i }) return;
        if (_sellList.Has(i.U)) _sellList.Remove([i.U]); else _sellList.Add([Pick(i)]);
    }

    void BagAll_Click(object sender, RoutedEventArgs e)
    {
        var can = ((List<BagRow>)LstBag.ItemsSource).Where(r => r.CanPick).Select(r => r.Item!).ToList();
        if (CbBagAll.IsChecked == true) _sellList.Add(can.Select(Pick)); else _sellList.Remove(can.Select(i => i.U));
    }

    void SellListChanged()
    {
        // สั่งขายไว้แล้วกลับเป็นยังไม่สั่ง = engine ขายเสร็จรอบหนึ่ง: อ่านของใหม่ให้ตรงกับในเกม
        bool done = _sellShown != SellWhen.NotYet && _sellList.When == SellWhen.NotYet && !_sellCancelled;
        _sellShown = _sellList.When;
        _sellCancelled = false;
        BuildBagFilters();
        if (_bagWhere == PickPlace) ShowBagRows();
        else
        {
            foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
                if (r.Item != null && r.Picked != _sellList.Has(r.Item.U)) r.Picked = !r.Picked;
            ShowBagAll();
        }
        ShowSellBar();
        if (done && _cdp != null) _ = ReadBagAsync();
    }

    void ShowSellBar()
    {
        var picks = _sellList.Picks;
        var when = _sellList.When;
        double tax = _bag?.MarketTax ?? 0;
        TxtSellSum.Text = picks.Count == 0 ? "ยังไม่ได้เลือกของขาย" : $"เลือกไว้ขาย {picks.Count} ชิ้น · ลุงโกโก้ให้ราว {picks.Sum(p => p.Price):N0} เหรียญ";
        long market = picks.Sum(p => ItemJudge.MarketNet(_market.GetValueOrDefault("item:" + p.Id), tax) ?? 0);
        TxtSellState.Text = when switch
        {
            SellWhen.Now when _runner?.Running != true => "จะไปขายให้ทันทีที่กด ▶ เริ่มฟาร์ม",
            SellWhen.Now when _runner.Paused => "แอปพักอยู่ · กด ▶ ทำต่อ แล้วจะไปขายให้",
            SellWhen.Now => "กำลังจะพาตัวละครไปขายให้ลุงโกโก้",
            SellWhen.NextTrip => "จะขายให้ตอนกลับแคมป์รอบหน้า",
            _ when picks.Count == 0 => "ติ๊กหน้าชิ้นที่อยากขาย แล้วเลือกว่าจะขายเมื่อไหร่",
            _ when market > picks.Sum(p => p.Price) * 5 => $"ถ้าตั้งขายเองในตลาดกลางอาจได้ราว {market:N0} (หักภาษีแล้ว)",
            _ => "ชิ้นที่อยู่ในคลัง แอปเบิกออกมาขายให้",
        };
        BtnSellNow.Visibility = BtnSellNext.Visibility = when == SellWhen.NotYet ? Visibility.Visible : Visibility.Collapsed;
        BtnSellCancel.Visibility = when == SellWhen.NotYet ? Visibility.Collapsed : Visibility.Visible;
        BtnSellNow.IsEnabled = BtnSellNext.IsEnabled = BtnSellClear.IsEnabled = picks.Count > 0;
    }

    void SellNow_Click(object sender, RoutedEventArgs e) => OrderSale(SellWhen.Now);
    void SellNext_Click(object sender, RoutedEventArgs e) => OrderSale(SellWhen.NextTrip);
    void SellCancel_Click(object sender, RoutedEventArgs e) { _sellCancelled = true; _sellList.Order(SellWhen.NotYet); }
    void SellClear_Click(object sender, RoutedEventArgs e) { _sellCancelled = true; _sellList.Clear(); }

    /// <summary>ขายแล้วเอาคืนไม่ได้: ให้ดูรายชื่อก่อนสั่งทุกครั้ง</summary>
    void OrderSale(SellWhen when)
    {
        var picks = _sellList.Picks;
        if (picks.Count == 0) return;
        double tax = _bag?.MarketTax ?? 0;
        var names = picks.Take(15).Select(p => $"• {p.Name}  {p.Price:N0}"
            + (_market.GetValueOrDefault("item:" + p.Id) is { Sales: >= ItemJudge.MinSales } m && ItemJudge.MarketNet(m, tax) is { } net && net >= Math.Max(1, p.Price) * 5 ? $"  (ตลาดกลางราว {net:N0})" : ""));
        var body = $"ขายให้ลุงโกโก้ {picks.Count} ชิ้น ได้ราว {picks.Sum(p => p.Price):N0} เหรียญ\n\n{string.Join("\n", names)}"
            + (picks.Count > 15 ? $"\nและอีก {picks.Count - 15} ชิ้น" : "") + "\n\nขายแล้วเอาคืนไม่ได้ ขายเลยไหม?";
        if (MessageBox.Show(this, body, when == SellWhen.Now ? "ขายตอนนี้" : "ขายรอบหน้าที่กลับแคมป์", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            _sellList.Order(when);
    }
}
