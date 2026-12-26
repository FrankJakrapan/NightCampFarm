using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>
/// แท็บ "ตลาดกลาง" โหมดวางขายของฉัน: เลือกของจากกระเป๋า ดูราคาที่คนอื่นตั้ง ตั้งราคาและจำนวน (ไม่เกินของจริง) ใส่คิวไว้
/// แอปวางขายให้ตอนตัวละครอยู่แคมป์ (ต้องยืนที่ร้านลุงโกโก้) หรือกดวางขายตอนนี้
/// </summary>
public partial class MainWindow
{
    static string MarketQueuePath => Path.Combine(Root, "market-queue.json");
    readonly MarketQueue _mkQueue = new(MarketQueuePath);
    MarketHeldSnapshot? _mkHeld;
    MyListingsSnapshot? _mkMine;
    bool _mkMineBusy;
    /// <summary>ของในกระเป๋าที่กำลังตั้งราคา (ฟอร์มด้านขวา)</summary>
    MarketHeld? _mkSel;
    MarketListings? _mkLastList;
    MarketPrice? _mkLastHist;
    Dictionary<string, MarketPrice> _mkHeldHist = [];
    Dictionary<string, MarketAsk> _mkHeldAsks = [];
    bool _mkHeldBusy, _mkHeldStatsReady, _mkPosting;
    DateTimeOffset? _mkPostShown;
    string? _mkPostSaid;
    TextBox? _mkPrice, _mkCount;
    TextBlock? _mkSum;

    void SetupMarketSell()
    {
        _mkQueue.Owner = _bag?.Character;
        _mkQueue.Changed += () => Dispatcher.UIThread.Post(MarketQueueChanged); // engine วางเสร็จแจ้งมาจากเธรดอื่น
        RbMarketBrowse.IsCheckedChanged += MarketMode_Checked;
        RbMarketSell.IsCheckedChanged += MarketMode_Checked;
        RbMarketMine.IsCheckedChanged += MarketMode_Checked;
        ShowMarketQueue();
    }

    void MarketMode_Checked(object sender, RoutedEventArgs e)
    {
        bool sell = RbMarketSell.IsChecked == true, mine = RbMarketMine.IsChecked == true;
        PnlMarketSell.IsVisible = sell;
        PnlMarketMine.IsVisible = mine;
        PnlMarketBrowse.IsVisible = !sell && !mine;
        if (sell && _mkHeld == null && !_mkHeldBusy) _ = ReadMarketHeldAsync();
        if (mine && _mkMine == null && !_mkMineBusy) _ = ReadMyListingsAsync();
    }

    void MkMineRead_Click(object sender, RoutedEventArgs e) => _ = ReadMyListingsAsync();
    void MkMineFilter_Changed(object sender, SelectionChangedEventArgs e) { if (IsInitialized) ShowMyListings(); }

    /// <summary>อ่านรายการที่เราวางขายไว้ในตลาดกลาง (หน้า ของฉัน ของเกม) · อ่านได้ทุกที่ ยกเว้นในดันเจี้ยนรายวัน</summary>
    async Task ReadMyListingsAsync()
    {
        if (_mkMineBusy) return;
        _mkMineBusy = true;
        BtnMkMineRead.IsEnabled = false;
        TxtMkMineState.Text = "กำลังอ่านรายการที่วางขาย...";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            (MyListingsSnapshot? snap, string? why) got = default;
            bool up = await WithGameAsync(async (game, ct) =>
            {
                got = await game.ReadMyListingsAsync(ct);
                if (got.snap != null) await LoadIconsAsync(game, [.. got.snap.Items.Select(i => i.Key).Distinct()], ct);
            }, limit.Token);
            if (!up) { TxtMkMineState.Text = NoGame; return; }
            if (got.why != null) { TxtMkMineState.Text = $"เกมไม่ให้ดูตลาดตอนนี้: {got.why}"; return; }
            if (got.snap == null) { TxtMkMineState.Text = "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอ่านอีกครั้ง"; return; }
            _mkMine = got.snap;
            ShowMyListings();
        }
        catch (Exception ex) { TxtMkMineState.Text = "อ่านรายการไม่สำเร็จ: " + ex.Message; }
        finally { _mkMineBusy = false; BtnMkMineRead.IsEnabled = true; }
    }

    void ShowMyListings()
    {
        PnlMkMine.Children.Clear();
        if (_mkMine is not { } m) return;
        var state = Tag(CbMkMineState, "");
        var rows = m.Items.Where(i => state == "" || (state == "open" ? i.Open : !i.Open)).OrderByDescending(i => i.Open).ThenByDescending(i => i.At).ToList();
        int open = m.OpenItems.Count(), sold = m.Items.Count(i => i.Sold > 0);
        TxtMkMineState.Text = $"{m.Character} · วางอยู่ {open} รายการ รวม {m.OpenValue:N0} · ขายแล้ว {sold} รายการ ได้ {m.SoldNet:N0} หลังหักภาษี · อ่านเมื่อ {m.ReadUtc.ToLocalTime():HH:mm}"
            + " · กดรายการเพื่อดูราคาของชิ้นนั้นในตลาด";
        foreach (var i in rows) PnlMkMine.Children.Add(MineRow(i));
        if (rows.Count == 0) PnlMkMine.Children.Add(MkText(m.Items.Count == 0 ? "ยังไม่มีของที่วางขาย" : "ไม่มีรายการที่ตรงกับตัวกรอง", 13, "Muted", margin: new Thickness(0, 6, 0, 0)));
    }

    Control MineRow(MyListing i)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = MkText(i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""), 14.5, "Ink", bold: true);
        if (TryBrush(i.Color) is { } nb && i.K == "item") name.Foreground = nb;
        text.Children.Add(name);
        var sub = new[] { i.Kind, i.Score is { } sc ? $"คะแนน {sc}" + (i.Band != null ? $" {i.Band}" : "") : null,
            i.Options.Count > 0 ? string.Join(" · ", i.Options.Select(o => o.Text)) : null, $"วางเมื่อ {i.At.ToLocalTime():d MMM HH:mm}" }.Where(s => !string.IsNullOrEmpty(s));
        text.Children.Add(MkText(string.Join(" · ", sub), 12.5, "Muted"));
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        right.Children.Add(MkText($"ชิ้นละ {i.Price:N0}" + (i.CountStart > 1 ? $" × {i.CountStart:N0}" : ""), 14, "Ink", bold: true, right: true));
        right.Children.Add(MkText(i.StateText, 12.5, i.Open ? "InfoText" : i.Sold > 0 ? "GoodText" : "Muted", right: true));
        if (i.Sold > 0) right.Children.Add(MkText($"ได้ {i.Net:N0} หลังหักภาษี {i.TaxPct:0.#}%", 12, "Muted", right: true));
        else if (i.Open) right.Children.Add(MkText($"หมดเวลา {i.Expires.ToLocalTime():d MMM HH:mm}", 12, "Muted", right: true));
        DockPanel.SetDock(right, Dock.Right);
        var b = new Border { Child = new DockPanel { Children = { right, MkIcon(i.Key), text } }, Padding = new Thickness(6, 7, 6, 7), Cursor = new Cursor(StandardCursorType.Hand),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), Focusable = true };
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        b.PointerEntered += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "NavHover");
        b.PointerExited += (_, _) => b.Background = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(b, $"ดูราคาในตลาด {i.Name}");
        b.Tapped += (_, _) => _ = OpenMarketDetailAsync(i.Key, i.Name, i.Kind);
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _ = OpenMarketDetailAsync(i.Key, i.Name, i.Kind); } };
        return b;
    }

    void MkHeldRead_Click(object sender, RoutedEventArgs e) => _ = ReadMarketHeldAsync();
    void MkHeldFilter_Changed(object sender, SelectionChangedEventArgs e) { if (IsInitialized) ShowMarketHeld(); }
    void MkHeldSearch_Changed(object sender, TextChangedEventArgs e)
    {
        TxtMkHeldHint.IsVisible = string.IsNullOrEmpty(TbMkHeldSearch.Text);
        if (IsInitialized) ShowMarketHeld();
    }

    /// <summary>อ่านของที่วางขายได้ในกระเป๋า (อ่านได้ทุกที่ ไม่ต้องเดินไปไหน) · จำนวนในคิวที่เกินของจริงลดลงให้เท่าของจริง</summary>
    async Task ReadMarketHeldAsync()
    {
        if (_mkHeldBusy) return;
        _mkHeldBusy = true;
        BtnMkHeldRead.IsEnabled = false;
        TxtMkHeldState.Text = "กำลังอ่านของในกระเป๋า...";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            MarketHeldSnapshot? got = null;
            bool up = await WithGameAsync(async (game, ct) =>
            {
                got = await game.ReadMarketHeldAsync(ct);
                if (got != null) await LoadIconsAsync(game, [.. got.Items.Select(h => h.Key).Distinct()], ct);
            }, limit.Token);
            if (!up) { TxtMkHeldState.Text = NoGame; return; }
            if (got == null) { TxtMkHeldState.Text = "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอ่านอีกครั้ง"; return; }
            _mkHeld = got;
            BtnMkHeldRead.Content = "↻ อ่านกระเป๋าใหม่"; // อ่านแล้วครั้งหนึ่ง: ปุ่มนี้คือปุ่มรีเฟรช
            _mkQueue.Owner = got.Character;
            int gone = _mkQueue.Sync(got);
            if (_mkSel != null) _mkSel = got.Items.FirstOrDefault(h => h.Ref == _mkSel.Ref);
            _mkHeldHist.Clear();
            _mkHeldAsks.Clear();
            _mkHeldStatsReady = got.Items.Count == 0;
            ShowMarketHeld();
            if (gone > 0) TxtMkHeldState.Text += $" · เอาออกจากคิว {gone} รายการ (ไม่มีของแล้ว)";
            ShowSellForm();
            var keys = got.Items.Select(h => h.Key).Distinct().ToList();
            if (keys.Count > 0)
            {
                TxtMkHeldState.Text = $"{got.Character} · ของที่วางขายได้ {got.Items.Count} รายการ · กำลังอ่านราคาต่ำสุดและสถิติตลาด...";
                using var statsLimit = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                await WithGameAsync(async (game, ct) =>
                {
                    try
                    {
                        if (await game.ReadMarketAsync(keys, ct) is { } hist) _mkHeldHist = hist;
                        if (await game.ReadAsksAsync(keys, ct) is { } asks) _mkHeldAsks = asks;
                    }
                    catch (Exception ex) when (ex is CdpException or OperationCanceledException or System.Text.Json.JsonException) { }
                }, statsLimit.Token);
                _mkHeldStatsReady = true;
                ShowMarketHeld();
                if (gone > 0) TxtMkHeldState.Text += $" · เอาออกจากคิว {gone} รายการ (ไม่มีของแล้ว)";
            }
        }
        catch (Exception ex) { TxtMkHeldState.Text = "อ่านของไม่สำเร็จ: " + ex.Message; }
        finally { _mkHeldBusy = false; BtnMkHeldRead.IsEnabled = true; }
    }

    IEnumerable<MarketHeld> HeldShown()
    {
        if (_mkHeld is not { } h) return [];
        var kind = Tag(CbMkHeldKind, "");
        var words = (TbMkHeldSearch.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return h.Items.Where(i => (kind == "" || i.Group == kind) && words.All(w => i.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || i.Kind.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(i => i.Group switch { "item" => 0, "rune" => 1, "card" => 2, "look" => 3, "mat" => 4, _ => 5 }).ThenBy(i => i.InStore).ThenBy(i => i.Name, StringComparer.CurrentCulture).ThenByDescending(i => i.Score ?? -1);
    }

    void ShowMarketHeld()
    {
        PnlMkHeld.Children.Clear();
        if (_mkHeld is not { } h) return;
        var rows = HeldShown().ToList();
        TxtMkHeldState.Text = $"{h.Character} · ของที่วางขายได้ {h.Items.Count} รายการ · อ่านเมื่อ {h.ReadUtc.ToLocalTime():HH:mm}"
            + " · รวมของในคลัง (แอปเบิกออกมาวางให้) และของที่ล็อกไว้ (แอปปลดล็อกให้ตอนวาง) · ไม่รวมของที่ใส่อยู่และของผูกตัว";
        foreach (var i in rows) PnlMkHeld.Children.Add(HeldRow(i));
        if (rows.Count == 0) PnlMkHeld.Children.Add(MkText(h.Items.Count == 0 ? "ไม่มีของที่วางขายได้ในกระเป๋า" : "ไม่มีของที่ตรงกับที่ค้น", 13, "Muted", margin: new Thickness(0, 6, 0, 0)));
    }

    Control HeldRow(MarketHeld i)
    {
        var mk = MarketText.HeldSummary(_mkHeldAsks.GetValueOrDefault(i.Key), _mkHeldHist.GetValueOrDefault(i.Key), _mkHeldStatsReady);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = MkText(i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""), 15.5, "Ink", bold: true);
        if (TryBrush(i.Color) is { } nb && i.K == "item") name.Foreground = nb;
        name.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(name);
        var sub = new[] { i.Kind, i.Score is { } sc ? $"คะแนน {sc}" + (i.Band != null ? $" {i.Band}" : "") + (i.Stars > 0 ? " " + new string('★', i.Stars) : "") : null,
            i.Options.Count > 0 ? string.Join(" · ", i.Options.Select(o => o.Text)) : null }.Where(s => !string.IsNullOrEmpty(s));
        var subText = MkText(string.Join(" · ", sub), 13.5, "Muted");
        subText.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(subText);
        var mkText = MkText(mk.Summary, 12.5, "Muted");
        mkText.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(mkText);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0), MinWidth = 136 };
        var pAsk = MkText(mk.AskTop, mk.HasAsk ? 14 : 12.5, mk.HasAsk ? "InfoText" : "Muted", bold: mk.HasAsk, right: true);
        pAsk.TextWrapping = TextWrapping.NoWrap;
        right.Children.Add(pAsk);
        right.Children.Add(MkText(i.Single ? "1 ชิ้น" : $"มี {i.Count:N0}", 14.5, "Ink", bold: true, right: true));
        var where = i.Single ? (i.InStore ? "ในคลัง" : null) : i.StoreCount <= 0 ? null : i.StoreCount >= i.Count ? "ในคลัง" : $"คลัง {i.StoreCount:N0}";
        if (where != null) right.Children.Add(MkText(where, 13, "Muted", right: true));
        if (i.Locked) right.Children.Add(MkText("🔒 ล็อกอยู่", 13, "Muted", right: true));
        if (_mkQueue.Get(i.Ref) is { } q) right.Children.Add(MkText($"ในคิว ชิ้นละ {q.Price:N0}", 13, "InfoText", right: true));
        DockPanel.SetDock(right, Dock.Right);
        bool sel = _mkSel?.Ref == i.Ref;
        var b = new Border { Child = new DockPanel { Children = { right, MkIcon(i.Key), text } }, Padding = new Thickness(6, 7, 6, 7), Cursor = new Cursor(StandardCursorType.Hand),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), Focusable = true };
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        if (sel) b.SetResourceReference(Border.BackgroundProperty, "NavHover");
        b.PointerEntered += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "NavHover");
        b.PointerExited += (_, _) => { if (!sel) b.Background = Brushes.Transparent; };
        Avalonia.Automation.AutomationProperties.SetName(b, $"ตั้งขาย {i.Name} {mk.AskTop}");
        b.Tapped += (_, _) => SelectHeld(i);
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; SelectHeld(i); } };
        return b;
    }

    void SelectHeld(MarketHeld i)
    {
        _mkSel = i;
        ShowMarketHeld();
        ShowSellForm();
        _ = OpenMarketDetailAsync(i.Key, i.Name, i.Kind);
    }

    /// <summary>ภาษีตลาดของตัวละครนี้ (สายฟรี/Premium คิดไม่เท่ากัน) · ยังไม่รู้ใช้อัตราสายฟรี</summary>
    double MarketTaxPct => _bag is { MarketTax: > 0 } b ? b.MarketTax : 15;

    /// <summary>ราคาถูกสุดของคนอื่น (ไม่นับที่เราวางเอง)</summary>
    long? OthersCheapest => _mkLastList?.List.Where(l => !l.Mine && l.Currency == "coin" && l.Count > 0).Select(l => (long?)l.Price).Min();

    /// <summary>ฟอร์มตั้งราคาและจำนวนของชิ้นที่เลือก (อยู่เหนือรายการในตลาด)</summary>
    void ShowSellForm()
    {
        PnlMkSellForm.Children.Clear();
        _mkPrice = _mkCount = null; _mkSum = null;
        if (_mkSel is not { } h || _mkKey != h.Key) { BoxMkSellForm.IsVisible = false; return; }
        BoxMkSellForm.IsVisible = true;
        var queued = _mkQueue.Get(h.Ref);
        PnlMkSellForm.Children.Add(MkText(queued != null ? "แก้ราคาในคิววางขาย" : "ตั้งขายชิ้นนี้", 15, "Ink", bold: true));
        PnlMkSellForm.Children.Add(MkText(h.Single
            ? $"ชิ้นนี้ในกระเป๋า" + (h.Score is { } sc ? $" · คะแนน {sc} {h.Band}" : "") + (h.Options.Count > 0 ? " · " + string.Join(" · ", h.Options.Select(o => o.Text)) : "")
            : $"มีในกระเป๋า {h.Count:N0} ชิ้น (วางได้ไม่เกินนี้)", 12.5, "Muted", margin: new Thickness(0, 0, 0, 6)));

        var row = new WrapPanel();
        row.Children.Add(MkText("ราคาต่อชิ้น", 13, "Ink", margin: new Thickness(0, 6, 6, 0)));
        _mkPrice = new TextBox { Width = 130, Text = queued?.Price.ToString() ?? "", Margin = new Thickness(0, 0, 12, 6) };
        Avalonia.Automation.AutomationProperties.SetName(_mkPrice, "ราคาต่อชิ้น");
        _mkPrice.TextChanged += (_, _) => ShowSellSum();
        row.Children.Add(_mkPrice);
        if (!h.Single)
        {
            row.Children.Add(MkText("จำนวน", 13, "Ink", margin: new Thickness(0, 6, 6, 0)));
            _mkCount = new TextBox { Width = 80, Text = (queued?.Count ?? h.Count).ToString(), Margin = new Thickness(0, 0, 6, 6) };
            Avalonia.Automation.AutomationProperties.SetName(_mkCount, "จำนวนที่จะวางขาย");
            _mkCount.TextChanged += (_, _) => ShowSellSum();
            row.Children.Add(_mkCount);
            var all = SmallBtn($"ทั้งหมด {h.Count:N0}", () => _mkCount.Text = h.Count.ToString());
            row.Children.Add(all);
        }
        PnlMkSellForm.Children.Add(row);

        var hints = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        if (OthersCheapest is long low && low > 1) hints.Children.Add(SmallBtn($"ถูกกว่าคนอื่น 1 ({low - 1:N0})", () => _mkPrice!.Text = (low - 1).ToString()));
        if (_mkLastHist is { Median: > 0 } hist) hints.Children.Add(SmallBtn($"ราคากลาง 7 วัน ({hist.Median:N0})", () => _mkPrice!.Text = hist.Median.ToString()));
        if (_mkLastList == null) hints.Children.Add(MkText("กำลังอ่านราคาในตลาด...", 12.5, "Muted", margin: new Thickness(0, 4, 0, 0)));
        else if (hints.Children.Count == 0) hints.Children.Add(MkText("ตอนนี้ไม่มีคนอื่นวางขาย และยังไม่มีราคาซื้อขาย 7 วัน · ตั้งราคาเอง", 12.5, "Muted", margin: new Thickness(0, 4, 0, 0)));
        PnlMkSellForm.Children.Add(hints);

        _mkSum = MkText("", 13, "Ink", margin: new Thickness(0, 2, 0, 6));
        PnlMkSellForm.Children.Add(_mkSum);
        var buttons = new WrapPanel();
        var add = new Button { Content = queued != null ? "💾 บันทึกราคาใหม่" : "＋ ใส่คิววางขาย", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        add.AddClass("btn");
        add.SetResourceReference(BackgroundProperty, "Accent");
        add.Click += (_, _) => QueueSel();
        buttons.Children.Add(add);
        if (queued != null) buttons.Children.Add(SmallBtn("เอาออกจากคิว", () => _mkQueue.Remove([h.Ref])));
        PnlMkSellForm.Children.Add(buttons);
        ShowSellSum();
    }

    Button SmallBtn(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        b.AddClass("btn2");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>อ่านราคาและจำนวนจากฟอร์ม · จำนวนไม่เกินของจริง · null = ยังกรอกไม่ถูก (Why บอกเหตุ)</summary>
    (long Price, long Count)? SellInput(out string why)
    {
        why = "";
        if (_mkSel is not { } h || _mkPrice == null) return null;
        if (!long.TryParse((_mkPrice.Text ?? "").Replace(",", "").Trim(), out var price) || price <= 0) { why = "ใส่ราคาต่อชิ้นเป็นตัวเลขเต็ม"; return null; }
        long count = 1;
        if (!h.Single)
        {
            if (!long.TryParse((_mkCount?.Text ?? "").Replace(",", "").Trim(), out count) || count <= 0) { why = "ใส่จำนวนอย่างน้อย 1"; return null; }
            if (count > h.Count) { why = $"มีจริงแค่ {h.Count:N0} ชิ้น"; return null; }
        }
        return (price, count);
    }

    void ShowSellSum()
    {
        if (_mkSum == null) return;
        if (SellInput(out var why) is not { } v) { _mkSum.Text = why; _mkSum.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); return; }
        var s = MarketText.Sale(v.Price, v.Count, MarketTaxPct);
        var cmp = OthersCheapest is long low ? v.Price < low ? " · ถูกกว่าทุกคนในตลาด" : v.Price == low ? " · เท่าราคาถูกสุดตอนนี้" : $" · แพงกว่าถูกสุด ({low:N0})" : "";
        _mkSum.Text = $"รวม {s.Gross:N0} · ภาษีตลาด {MarketTaxPct:0.#}% ≈ {s.Tax:N0} · ขายหมดได้ ≈ {s.Net:N0} · มัดจำตอนวาง ≈ {s.Deposit:N0}{cmp}";
        _mkSum.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
    }

    void QueueSel()
    {
        if (_mkSel is not { } h || _mkHeld is not { } held) return;
        if (SellInput(out var why) is not { } v) { AppDialog.Show(this, why, "ตั้งขาย", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var s = MarketText.Sale(v.Price, v.Count, MarketTaxPct);
        var o = MarketOrder.Of(h, held.Character, v.Price, v.Count, DateTimeOffset.UtcNow);
        var body = $"{o.Label}\nชิ้นละ {v.Price:N0} เหรียญ · รวม {s.Gross:N0}\nภาษีตลาด ≈ {s.Tax:N0} · ขายหมดได้ ≈ {s.Net:N0} (ส่งทางจดหมาย)\nมัดจำตอนวาง ≈ {s.Deposit:N0} คืนตามส่วนที่ขายได้ · ถอนหรือหมดเวลา มัดจำส่วนที่เหลือไม่คืน"
            + "\n\nแอปจะวางขายให้ตอนตัวละครอยู่แคมป์ (ยืนที่ร้านลุงโกโก้) วางได้ 7 วัน · ตัวเลขจริงเกมคิดตอนวาง"
            + (OthersCheapest is long low && v.Price > low * 3 ? $"\n\nราคานี้แพงกว่าถูกสุดในตลาด ({low:N0}) หลายเท่า ตรวจอีกครั้ง" : "")
            + "\n\nใส่คิววางขายไหม?";
        if (AppDialog.Show(this, body, "ใส่คิววางขาย", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _mkQueue.Put(o);
    }

    void MarketQueueChanged()
    {
        // engine วางเสร็จรอบหนึ่ง: ของในกระเป๋าเปลี่ยน อ่านใหม่ให้ตรง
        bool posted = _mkQueue.LastUtc != _mkPostShown;
        _mkPostShown = _mkQueue.LastUtc;
        ShowMarketQueue();
        RenderClear();
        if (_mkHeld != null) ShowMarketHeld();
        if (_mkSel != null) ShowSellForm();
        if (posted && _mkHeld != null && !_mkPosting && _cdp != null) _ = ReadMarketHeldAsync();
    }

    void ShowMarketQueue()
    {
        PnlMkQueue.Children.Clear();
        var orders = _mkQueue.Orders;
        TxtMkQueueHead.Text = orders.Count == 0 ? "คิววางขาย" : $"คิววางขาย {orders.Count} รายการ · รวม {orders.Sum(o => o.Total):N0}";
        bool now = _engine?.MarketNowPending == true && Farming;
        TxtMkQueueState.Text = _mkPosting ? _errandText + "..." : now ? "กำลังจะพาตัวละครไปวางขาย แล้วกลับไปฟาร์มต่อ"
            : _mkPostSaid ?? (_mkQueue.LastText is { } t && _mkQueue.LastUtc is { } at ? $"{at.ToLocalTime():HH:mm} {t}"
            : orders.Count == 0 ? "ยังไม่มีของในคิว · เลือกของด้านบนแล้วตั้งราคา" : "วางให้เองตอนตัวละครอยู่แคมป์ (ยืนที่ร้านลุงโกโก้) · กดวางขายตอนนี้ได้");
        foreach (var o in orders) PnlMkQueue.Children.Add(QueueRow(o));
        BtnMkPostNow.IsEnabled = _mkQueue.Ready.Count > 0 && !_mkPosting && !now;
        BtnMkRetry.IsVisible = orders.Any(o => _mkQueue.NoteOf(o.Ref) is { Stuck: true });
    }

    Control QueueRow(MarketOrder o)
    {
        var x = new Button { Content = "✕", Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        x.AddClass("btn2");
        ToolTip.SetTip(x, "เอาออกจากคิว");
        Avalonia.Automation.AutomationProperties.SetName(x, "เอาออกจากคิว " + o.Name);
        x.Click += (_, _) => _mkQueue.Remove([o.Ref]);
        DockPanel.SetDock(x, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(MkText(o.Label, 13.5, "Ink", bold: true));
        text.Children.Add(MkText($"ชิ้นละ {o.Price:N0} · รวม {o.Total:N0}", 12.5, "Muted"));
        if (_mkQueue.NoteOf(o.Ref) is { } n) text.Children.Add(MkText((n.Stuck ? "วางไม่ได้: " : "รอบก่อน: ") + n.Text, 12.5, n.Stuck ? "BadText" : "DirtyText"));
        var icon = MkIcon(o.Key);
        icon.Width = icon.Height = 32;
        var row = new DockPanel { Children = { x, icon, text }, Margin = new Thickness(0, 3, 0, 3), Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent };
        text.Tapped += (_, _) => { if (_mkHeld?.Items.FirstOrDefault(h => h.Ref == o.Ref) is { } h) SelectHeld(h); };
        return row;
    }

    void MkRetry_Click(object sender, RoutedEventArgs e) { _mkPostSaid = null; _mkQueue.Retry(); }

    /// <summary>วางขายตอนนี้: กำลังฟาร์ม = engine พาไปแล้วกลับมาฟาร์มต่อ · ไม่ได้ฟาร์ม = แอปพาไปวางเอง แล้วยืนอยู่ที่แคมป์</summary>
    async void MkPostNow_Click(object sender, RoutedEventArgs e)
    {
        var orders = _mkQueue.Ready;
        if (orders.Count == 0 || _mkPosting) return;
        var body = $"วางขายในตลาดกลาง {orders.Count} รายการ\n\n" + string.Join("\n", orders.Take(12).Select(o => $"• {o.Label}  ชิ้นละ {o.Price:N0}"))
            + (orders.Count > 12 ? $"\nและอีก {orders.Count - 12} รายการ" : "")
            + "\n\nตัวละครจะกลับแคมป์แล้วเดินไปร้านลุงโกโก้" + (Farming ? " วางเสร็จแล้วกลับไปฟาร์มต่อ" : " วางเสร็จแล้วยืนอยู่ที่แคมป์") + "\n\nวางขายเลยไหม?";
        if (AppDialog.Show(this, body, "วางขายตอนนี้", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _mkPostSaid = null;
        if (Farming) { _engine!.RequestMarketNow(); ShowMarketQueue(); return; }
        await PostMarketAsync();
    }

    /// <summary>พาตัวละครไปวางขายเองตอนไม่ได้ฟาร์ม · only = เฉพาะรายการเหล่านี้ในคิว</summary>
    async Task PostMarketAsync(IReadOnlyCollection<string>? only = null)
    {
        _mkPostSaid = null;
        _mkPosting = true;
        ShowMarketQueue();
        try
        {
            _mkPostSaid = await ErrandAsync("กำลังพาตัวละครไปวางขายในตลาดกลาง", async (game, ct) =>
            {
                using var log = new EventLog(LogDir, _clock, _settings.Log, "market");
                log.Written += line => Dispatcher.UIThread.Post(() => AddLogLine(line));
                var cmd = new MarketPostCmd(_settings.CampMap, [.. _mkQueue.Ready.Where(o => only?.Contains(o.Ref) != false)]);
                log.Write("action", new { step = "market-post", action = cmd.Title });
                var r = await game.ExecuteAsync(cmd, ct);
                if (r.MarketPost is { } mp)
                {
                    _mkQueue.Apply(mp, DateTimeOffset.UtcNow);
                    log.Write("market_post", new { listed = mp.Listed.Count, gone = mp.Gone.Count, failed = mp.Failed.Values.Distinct(), waiting = mp.Waiting.Values.Distinct() });
                }
                log.Write("result", new { step = "market-post", result = r.Ok ? "ok" : "fail", detail = r.Detail });
                return r.Ok ? null : "วางขายไม่สำเร็จ: " + Why(r);
            });
        }
        finally { _mkPosting = false; }
        ShowMarketQueue();
        if (_mkHeld != null) await ReadMarketHeldAsync();
    }
}
