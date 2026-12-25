using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "ตลาดกลาง": ดูชั้นของที่วางขาย และทุกรายการของชื่อเดียว (ราคา ผู้ขาย ออป ลงขายมากี่วัน) ผ่านแอป · ส่วนวางขายอยู่ใน MainWindow.MarketSell.cs</summary>
public partial class MainWindow
{
    const int MarketMaxPages = 10; // รายการของชื่อเดียว หน้าละ 20 = ดูได้ 200 รายการแรก (ถูกสุดก่อน)
    MarketShelf? _mkShelf;
    int _mkPage;
    bool _mkBusy, _mkDetailBusy, _mkShelfHistReady;
    string? _mkKey, _mkName, _mkKind;
    Dictionary<string, MarketPrice> _mkShelfHist = [];

    static string Tag(ComboBox cb, string fallback) => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    void MarketFind_Click(object sender, RoutedEventArgs e) => _ = LoadMarketShelfAsync(0);

    void MarketPage_Click(object sender, RoutedEventArgs e) =>
        _ = LoadMarketShelfAsync(Math.Max(0, _mkPage + int.Parse((string)((Button)sender).Tag)));

    /// <summary>เปลี่ยนชั้นหรือการเรียงหลังค้นไปแล้ว = ค้นใหม่ให้เลย</summary>
    void MarketFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_mkShelf != null) _ = LoadMarketShelfAsync(0);
    }

    void MarketSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; _ = LoadMarketShelfAsync(0); }
    }

    void MarketSearch_TextChanged(object sender, TextChangedEventArgs e) =>
        TxtMarketSearchHint.Visibility = TbMarketSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>ปุ่ม "ดูในตลาด" ในแถวของกระเป๋า: เปิดแท็บตลาดกลางที่รายการของชิ้นนั้น</summary>
    void BagMarket_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow row || string.IsNullOrEmpty(row.MarketKey)) return;
        TabMarket.IsSelected = true;
        _ = OpenMarketDetailAsync(row.MarketKey, row.Name, row.Kind);
    }

    async Task LoadMarketShelfAsync(int page)
    {
        if (_mkBusy) return;
        _mkBusy = true;
        BtnMarketFind.IsEnabled = BtnMarketPrev.IsEnabled = BtnMarketNext.IsEnabled = false;
        TxtMarketState.Text = "กำลังถามตลาดกลาง...";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            MarketShelf? got = null; string? err = null;
            bool up = await WithGameAsync(async (game, ct) =>
            {
                got = await game.ReadMarketShelfAsync(Tag(CbMarketShelf, "all"), TbMarketSearch.Text.Trim(), Tag(CbMarketSort, "new"), page, ct); err = game.MarketError;
                if (got != null)
                {
                    var keys = got.Cards.Select(c => c.Key).Distinct().ToList();
                    await LoadIconsAsync(game, keys, ct);
                    _mkShelfHist.Clear();
                    _mkShelfHistReady = false;
                    if (keys.Count > 0)
                    {
                        try
                        {
                            if (await game.ReadMarketAsync(keys, ct) is { } hist)
                            {
                                _mkShelfHist = hist;
                                _mkShelfHistReady = true;
                            }
                        }
                        catch (Exception ex) when (ex is CdpException or OperationCanceledException or System.Text.Json.JsonException) { }
                    }
                }
            }, limit.Token);
            if (!up) { TxtMarketState.Text = NoGame; return; }
            if (got == null) { TxtMarketState.Text = err != null ? $"เกมไม่ให้ดูตลาดตอนนี้: {err}" : "ตลาดกลางไม่ตอบ (เกมยังโหลดไม่เสร็จ หรือถามถี่เกินไป) · รอสักครู่แล้วกดค้นหาอีกครั้ง"; return; }
            _mkShelf = got;
            _mkPage = got.Page;
            ShowMarketShelf();
        }
        catch (Exception ex) { TxtMarketState.Text = "ถามตลาดกลางไม่สำเร็จ: " + ex.Message; }
        finally
        {
            _mkBusy = false;
            BtnMarketFind.IsEnabled = true;
            BtnMarketPrev.IsEnabled = _mkShelf != null && _mkPage > 0;
            BtnMarketNext.IsEnabled = _mkShelf != null && _mkPage + 1 < _mkShelf.Pages;
        }
    }

    void ShowMarketShelf()
    {
        PnlMarketCards.Children.Clear();
        if (_mkShelf is not { } sh) return;
        var now = DateTimeOffset.UtcNow;
        TxtMarketState.Text = sh.Total == 0
            ? "ไม่มีของที่ตรงกับที่ค้นวางขายอยู่"
            : $"เจอ {sh.Total:N0} ชื่อ · กดชื่อเพื่อดูทุกรายการ ราคา ผู้ขาย และลงขายมากี่วัน · อ่านเมื่อ {now.ToLocalTime():HH:mm}";
        TxtMarketPage.Text = sh.Total == 0 ? "" : $"หน้า {sh.Page + 1} / {sh.Pages}";
        foreach (var c in sh.Cards) PnlMarketCards.Children.Add(MarketCardRow(c, now));
    }

    FrameworkElement MarketCardRow(MarketCard c, DateTimeOffset now)
    {
        var hist = _mkShelfHist.GetValueOrDefault(c.Key);
        var act = MarketText.ShelfActivity(c, hist, _mkShelfHistReady);
        var icon = MkIcon(c.Key);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var title = MkText(c.Name, 14.5, "Ink", bold: true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        var sub = c.Kind + $" · ผู้ขาย {c.Sellers} คน" + (c.ScoreMax is { } sc ? $" · คะแนนสูงสุด {sc}" : "")
            + (hist is { Median: > 0 } ? $" · กลาง 7 วัน {MarketText.Price(hist.Median, c.Currency)}" : "")
            + (c.LastAt is { } at ? $" · ลงล่าสุด {MarketText.Span(now - at)}ที่แล้ว" : "");
        text.Children.Add(MkText(sub, 12.5, "Muted"));

        var price = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 168 };
        var pTop = MkText("ถูกสุด " + MarketText.Price(c.Cheapest, c.Currency), 14.5, "Ink", bold: true, right: true);
        pTop.TextWrapping = TextWrapping.NoWrap;
        var pSub = MkText(act.Listings, 12.5, "Muted", right: true);
        pSub.TextWrapping = TextWrapping.NoWrap;
        price.Children.Add(pTop);
        price.Children.Add(pSub);
        if (act.Sales.Length > 0)
        {
            var pSales = MkText(act.Sales, 12.5, act.HasSales ? "InfoText" : "Muted", right: true);
            pSales.TextWrapping = TextWrapping.NoWrap;
            price.Children.Add(pSales);
        }

        var row = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(icon, 0);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(price, 2);
        row.Children.Add(icon);
        row.Children.Add(text);
        row.Children.Add(price);

        var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6, 7, 10, 7), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), Focusable = true };
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        b.SetResourceReference(ForegroundProperty, "Ink");
        b.Template = FlatButton();
        System.Windows.Automation.AutomationProperties.SetName(b, $"{c.Name} ถูกสุด {c.Cheapest:N0}");
        b.Click += (_, _) => _ = OpenMarketDetailAsync(c.Key, c.Name, c.Kind);
        return b;
    }

    /// <summary>ปุ่มแบน: ไม่มีกรอบของปุ่ม · ชี้แล้วพื้นเปลี่ยนสี</summary>
    static ControlTemplate FlatButton()
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "B");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty)); // แถวเต็มความกว้าง: จำนวนชิดขวาเท่ากันทุกแถว
        bd.AppendChild(cp);
        t.VisualTree = bd;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("NavHover"), "B"));
        t.Triggers.Add(hover);
        return t;
    }

    async Task OpenMarketDetailAsync(string key, string name, string kind)
    {
        _mkKey = key; _mkName = name; _mkKind = kind;
        // ดูของชื่ออื่นที่ไม่ใช่ชิ้นที่กำลังตั้งขาย: ซ่อนฟอร์มตั้งขาย
        if (_mkSel?.Key != key) _mkSel = null;
        _mkLastList = null; _mkLastHist = null;
        ShowSellForm();
        if (_mkDetailBusy) return; // กำลังอ่านอยู่: อ่านจบแล้วจะอ่านชื่อล่าสุดที่กดต่อให้
        _mkDetailBusy = true;
        try
        {
            while (true)
            {
                var want = _mkKey;
                ShowMarketHead(name: _mkName!, kind: _mkKind!, list: null, hist: null, state: "กำลังอ่านทุกรายการที่วางขาย...");
                PnlMarketListings.Children.Clear();
                using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                MarketListings? got = null;
                MarketPrice? hist = null; string? err = null;
                bool up = await WithGameAsync(async (game, ct) =>
                {
                    got = await game.ReadMarketListingsAsync(want!, MarketMaxPages, ct); err = game.MarketError;
                    if (got == null) return; // เกมไม่ตอบ/ปฏิเสธ: ไม่ต้องถามราคา 7 วันต่อ
                    try { if (await game.ReadMarketAsync([want!], ct) is { } m) hist = m.GetValueOrDefault(want!); }
                    catch (Exception ex) when (ex is CdpException or System.Text.Json.JsonException) { }
                    await LoadIconsAsync(game, [want!], ct);
                }, limit.Token);
                if (_mkKey != want) continue; // ระหว่างอ่านกดชื่ออื่น: อ่านชื่อใหม่แทน
                if (!up) { ShowMarketHead(_mkName!, _mkKind!, null, null, NoGame); return; }
                if (got == null) { ShowMarketHead(_mkName!, _mkKind!, null, hist, err != null ? $"เกมไม่ให้ดูตลาดตอนนี้: {err}" : "ตลาดกลางไม่ตอบ · รอสักครู่แล้วกด ↻ อ่านใหม่"); return; }
                ShowMarketHead(_mkName!, _mkKind!, got, hist, null);
                ShowMarketListings(got);
                _mkLastList = got; _mkLastHist = hist;
                if (hist != null) { _mkShelfHist[want!] = hist; _mkHeldHist[want!] = hist; }
                _mkHeldAsks[want!] = new MarketAsk(got.Cheapest ?? 0, got.Total);
                ShowSellForm();
                return;
            }
        }
        catch (Exception ex) { ShowMarketHead(_mkName ?? "", _mkKind ?? "", null, null, "อ่านรายการไม่สำเร็จ: " + ex.Message); }
        finally { _mkDetailBusy = false; }
    }

    void ShowMarketHead(string name, string kind, MarketListings? list, MarketPrice? hist, string? state)
    {
        PnlMarketHead.Children.Clear();
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var reload = new Button { Content = "↻ อ่านใหม่", Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Top, IsEnabled = _mkKey != null };
        reload.SetResourceReference(StyleProperty, "Btn2");
        reload.Click += (_, _) => { if (_mkKey != null) _ = OpenMarketDetailAsync(_mkKey, _mkName ?? "", _mkKind ?? ""); };
        DockPanel.SetDock(reload, Dock.Right);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(MkText(name, 18, "Ink", bold: true));
        if (kind.Length > 0) names.Children.Add(MkText(kind, 13, "Muted"));
        title.Children.Add(reload);
        if (_mkKey != null) title.Children.Add(MkIcon(_mkKey));
        title.Children.Add(names);
        PnlMarketHead.Children.Add(title);
        if (state != null) PnlMarketHead.Children.Add(MkText(state, 13.5, "Muted", margin: new Thickness(0, 0, 0, 8)));
        if (list != null)
        {
            var cur = list.List.FirstOrDefault()?.Currency ?? "coin";
            string P(long? v) => v is { } x ? MarketText.Price(x, cur) : "–";
            var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            box.Children.Add(MkText(list.Total == 0 ? "ตอนนี้ไม่มีใครวางขาย"
                : $"วางขายอยู่ตอนนี้ {list.Total:N0} รายการ · เหลือขาย {list.Pieces:N0} ชิ้น"
                  + (list.StartPieces > list.Pieces ? $" (วางขายมา {list.StartPieces:N0} ชิ้น · ขายไปแล้ว {list.SoldInActive:N0} ชิ้น)" : "")
                  + $" · ผู้ขาย {list.Sellers} คน"
                  + (list.Complete ? "" : $" (อ่าน {list.List.Count} รายการที่ถูกสุด)"), 14, "Ink", bold: true));
            if (list.List.Count > 0)
                box.Children.Add(MkText($"ถูกสุด {P(list.Cheapest)}  ·  แพงสุด {P(list.Dearest)}{(list.Complete ? "" : " (ในที่อ่านมา)")}  ·  ราคากลางที่วางอยู่ {P(list.Median)}", 14, "Ink"));
            if (list.List.Count > 0 && list.List[0].TaxPct > 0 && list.Cheapest is long low && low > 1)
            {
                long under = low - 1, net = under - under * list.List[0].TaxPct / 100;
                box.Children.Add(MkText($"ถ้าจะวางขายให้ถูกสุด: ตั้ง {P(under)} หักภาษีตลาด {list.List[0].TaxPct}% ได้รับ ≈ {P(net)} ต่อชิ้น", 13, "InfoText"));
            }
            PnlMarketHead.Children.Add(box);
        }
        if (list != null || hist != null)
            PnlMarketHead.Children.Add(MkText(hist is { } h
                ? $"ซื้อขายจริง 7 วันล่าสุด: ขายออกแล้ว {(h.Pieces > 0 ? h.Pieces : h.Sales):N0} ชิ้น ({h.Sales:N0} ครั้ง) · ราคากลาง {h.Median:N0} · ต่ำสุด {h.Low:N0} · สูงสุด {h.High:N0} · ล่าสุด {h.Last:N0}"
                : "ซื้อขายจริง 7 วันล่าสุด: ยังไม่มีใครซื้อชิ้นนี้", 13, "Muted", margin: new Thickness(0, 0, 0, 8)));
        if (list?.SetInfo is { Count: > 0 } si)
        {
            var sb = new StackPanel();
            foreach (var line in si) sb.Children.Add(MkText("• " + line, 12.5, line.StartsWith("เซ็ต", StringComparison.Ordinal) ? "InfoText" : "Ink", bold: line.StartsWith("เซ็ต", StringComparison.Ordinal)));
            var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 10), Child = sb };
            card.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            PnlMarketHead.Children.Add(card);
        }
    }

    void ShowMarketListings(MarketListings list)
    {
        PnlMarketListings.Children.Clear();
        var now = DateTimeOffset.UtcNow;
        int i = 0;
        foreach (var l in list.List) PnlMarketListings.Children.Add(MarketListingRow(l, ++i, now));
    }

    FrameworkElement MarketListingRow(MarketListing l, int rank, DateTimeOffset now)
    {
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 140 };
        var rAge = MkText($"ลงขายมา {MarketText.Span(l.Age(now))}", 13, "Ink", right: true);
        rAge.TextWrapping = TextWrapping.NoWrap;
        var left = l.Left(now);
        var rLeft = MkText(left > TimeSpan.Zero ? $"หมดอายุอีก {MarketText.Span(left)}" : "หมดอายุแล้ว", 12.5, left < TimeSpan.FromDays(1) ? "DirtyText" : "Muted", right: true);
        rLeft.TextWrapping = TextWrapping.NoWrap;
        right.Children.Add(rAge);
        right.Children.Add(rLeft);

        var main = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var head = new WrapPanel();
        head.Children.Add(MkText($"{rank}.  ", 13, "Muted", margin: new Thickness(0, 3, 0, 0)));
        head.Children.Add(MkText(MarketText.Price(l.Price, l.Currency) + (l.CountStart > 1 || l.Count > 1 ? " /ชิ้น" : ""), 16, "Ink", bold: true));
        if (l.Count > 1 || l.CountStart > 1)
            head.Children.Add(MkText($"   เหลือ {l.Count:N0}" + (l.CountStart > l.Count ? $" จาก {l.CountStart:N0}" : "") + " ชิ้น", 13, "Muted", margin: new Thickness(0, 3, 0, 0)));
        if (l.Refine > 0) head.Children.Add(MkText($"   +{l.Refine}", 14, "InfoText", bold: true, margin: new Thickness(0, 1, 0, 0)));
        if (l.Score is { } sc) head.Children.Add(MkText($"   คะแนน {sc}" + (l.Band != null ? $" {l.Band}" : "") + (l.Stars > 0 ? " " + new string('★', l.Stars) : ""), 13, "Ink", margin: new Thickness(0, 3, 0, 0)));
        main.Children.Add(head);
        main.Children.Add(MkText((l.Mine ? "★ ของคุณ · " : "") + "ผู้ขาย " + l.Seller, 12.5, l.Mine ? "InfoText" : "Muted"));
        if (l.Stats.Count > 0)
            main.Children.Add(MkText(string.Join("   ", l.Stats.Select(s => $"{s.Label} {s.Value}" + (s.Range != null ? $" ({s.Range})" : ""))), 12.5, "Ink", margin: new Thickness(0, 2, 0, 0)));
        if (l.Options.Count > 0)
        {
            var opts = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            foreach (var o in l.Options)
            {
                var t = new TextBlock { Text = o.Text + (o.TierName != null ? $"  {o.TierName}" : ""), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                var bd = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 2, 5, 2), Child = t };
                if (TryBrush(o.Color) is { } br) { t.Foreground = br; bd.BorderBrush = br; }
                else { t.SetResourceReference(TextBlock.ForegroundProperty, "Ink"); bd.SetResourceReference(Border.BorderBrushProperty, "CardBorder"); }
                opts.Children.Add(bd);
            }
            main.Children.Add(opts);
        }
        var row = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(main, 0);
        Grid.SetColumn(right, 1);
        row.Children.Add(main);
        row.Children.Add(right);
        var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 8, 8, 8), Child = row };
        border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        if (l.Mine) border.SetResourceReference(Border.BackgroundProperty, "NavHover");
        return border;
    }

    static Brush? TryBrush(string? color)
    {
        if (string.IsNullOrEmpty(color)) return null;
        try { var b = (Brush)new BrushConverter().ConvertFromString(color)!; b.Freeze(); return b; }
        catch (FormatException) { return null; }
    }

    FrameworkElement MkIcon(string key)
    {
        var img = new Image { Source = IconOf(key), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var bd = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Child = img };
        bd.SetResourceReference(Border.BackgroundProperty, "GameTile"); // ภาพในเกมวาดมาบนพื้นเข้ม
        DockPanel.SetDock(bd, Dock.Left);
        return bd;
    }

    static TextBlock MkText(string text, double size, string brush, bool bold = false, bool right = false, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, Margin = margin ?? default };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
}
