using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>แท็บเคลียร์ของ: ตั้งกฎว่าเก็บอะไร ที่เหลือแยกไปลิสต์ขายลุงโกโก้ (ใส่สมุดสะสมก่อน) และคิวรอขายตลาดกลาง</summary>
public partial class MainWindow
{
    /// <summary>หนึ่งแถวในรายการที่จะเคลียร์</summary>
    public sealed class ClearLine : INotifyPropertyChanged
    {
        public required ClearRow Row { get; init; }
        public Avalonia.Media.IImage? Icon { get; init; }
        public string Name { get; init; } = "";
        public IBrush? NameBrush { get; init; }
        public string Kind { get; init; } = "";
        public string Info { get; init; } = "";
        public string Price { get; init; } = "";
        public string To { get; init; } = "";
        public IBrush? ToBrush { get; init; }
        public bool CanPick => Row.To != ClearTo.Keep;
        public string PickName => "เคลียร์ " + Name;
        bool _picked;
        public bool Picked { get => _picked; set { _picked = value; PropertyChanged?.Invoke(this, new(nameof(Picked))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>true = กำลังเติมค่าลงช่องเอง ไม่ใช่ผู้ใช้แก้</summary>
    bool _clearUi = true;
    string _clearView = "";
    /// <summary>ชิ้นที่ผู้ใช้ติ๊กออกเอง ไม่เคลียร์รอบนี้</summary>
    readonly HashSet<long> _clearSkip = [];
    List<ClearRow> _clearPlan = [];

    /// <summary>เปิดแท็บ: เอากฎที่บันทึกไว้มาใส่ช่อง แล้วคิดรายการใหม่</summary>
    void OpenClear()
    {
        var r = _settings.ClearRules;
        _clearUi = true;
        TbClearMarket.Text = r.MarketBelow.ToString();
        CbClearUnpriced.IsChecked = r.SellUnpriced;
        TbClearBest.Text = r.KeepBest.ToString();
        CbClearBestPer.SelectedIndex = r.BestPerKind ? 1 : 0;
        CbClearBestUsable.IsChecked = r.BestUsableOnly;
        TbClearOptRows.Text = r.OptRows.ToString();
        CbClearOptTier.SelectedIndex = Math.Clamp(r.OptTier, 0, 3);
        CbClearLuck.SelectedIndex = Array.IndexOf(ClearRules.LuckWords, r.Luck) + 1;
        TbClearScore.Text = r.MinScore.ToString();
        CbClearBook.IsChecked = r.BookFirst;
        _clearUi = false;
        RenderClear();
    }

    void ClearRule_Click(object sender, RoutedEventArgs e) => SaveClearRules();
    void ClearRule_Text(object sender, TextChangedEventArgs e) => SaveClearRules();
    void ClearRule_Select(object sender, SelectionChangedEventArgs e) => SaveClearRules();

    /// <summary>แก้กฎแล้วบันทึกทันที · ช่องไหนยังไม่ใช่ตัวเลข ใช้ค่าเดิมของช่องนั้น</summary>
    void SaveClearRules()
    {
        if (_clearUi) return;
        var r = _settings.ClearRules;
        static long Num(TextBox tb, long old) => (tb.Text ?? "").Replace(",", "").Trim() is var s && s == "" ? 0 : long.TryParse(s, out var n) && n >= 0 ? n : old;
        SetClearRules(r with
        {
            MarketBelow = Num(TbClearMarket, r.MarketBelow), SellUnpriced = CbClearUnpriced.IsChecked == true,
            KeepBest = (int)Math.Min(999, Num(TbClearBest, r.KeepBest)), BestPerKind = CbClearBestPer.SelectedIndex == 1, BestUsableOnly = CbClearBestUsable.IsChecked == true,
            OptRows = (int)Math.Min(9, Num(TbClearOptRows, r.OptRows)), OptTier = Math.Max(0, CbClearOptTier.SelectedIndex),
            Luck = CbClearLuck.SelectedIndex > 0 ? ClearRules.LuckWords[CbClearLuck.SelectedIndex - 1] : "",
            MinScore = (int)Math.Min(100, Num(TbClearScore, r.MinScore)), BookFirst = CbClearBook.IsChecked == true,
        });
    }

    void SetClearRules(ClearRules r)
    {
        _settings.ClearRules = r;
        _settings.Save(SettingsPath);
        RenderClear();
    }

    /// <summary>เหตุที่ห้ามแตะจากนอกกฎ</summary>
    string? ClearHeld(BagItem i) => KeptGear(i.Id) ? "📌 อยู่ในลิสต์ของที่เก็บไว้"
        : _sellList.Has(i.U) ? "อยู่ในรายการขายแล้ว"
        : _mkQueue.Orders.Any(o => o.K == "item" && o.U == i.U) ? "อยู่ในคิววางขายแล้ว"
        : _put.Contains(i.U) ? "เลือกฝากเข้าคลังไว้" : null;

    void RenderClear()
    {
        if (!TabClear.IsSelected || _clearUi) return;
        var r = _settings.ClearRules;
        TxtClearState.Text = _bag is not { } b ? "" : $"{b.Character} · ตรวจล่าสุด {b.ReadUtc.ToLocalTime():d MMM HH:mm} · อุปกรณ์ในกระเป๋าและคลัง {b.Unworn.Count()} ชิ้น";
        bool noPrice = r.MarketBelow > 0 && _marketAt == null;
        _clearPlan = _bag is not { } bag || noPrice ? [] : ClearPlan.Make(bag, r, i => ClearPlan.PriceOf(_market.GetValueOrDefault(i.MarketKey), _asks.GetValueOrDefault(i.MarketKey)), ClearHeld);
        TxtClearEmpty.Text = _bag == null ? "ยังไม่ได้ตรวจของ · เข้าเกมแล้วกด \"ตรวจกระเป๋า\"\nอยากรวมของในคลังให้กด \"ตรวจคลัง\""
            : noPrice ? "ยังไม่มีราคาตลาดกลาง · กด \"ตรวจกระเป๋า\" อีกครั้ง\nหรือใส่ราคาตลาดเป็น 0 ถ้าไม่ต้องการดูราคา" : !r.Any ? "ปิดทุกกฎอยู่ ของทุกชิ้นจะถูกขายหมด แอปจึงไม่คัดให้\nเปิดกฎอย่างน้อยหนึ่งข้อ" : "";
        ClearChoices(PnlClearWeapons, _bag?.Unworn.Where(i => i.WType != null).Select(i => (i.WType!, i.WTypeName ?? i.WType!)) ?? [], r.KeepWeapons,
            id => AppSettings.WeaponTypes.FirstOrDefault(w => w.Id == id).Name ?? id, v => _settings.ClearRules with { KeepWeapons = v });
        ClearChoices(PnlClearElements, _bag?.Unworn.Where(i => i.Element != null).Select(i => (i.Element!, i.ElementName ?? i.Element!)) ?? [], r.KeepElements,
            id => id, v => _settings.ClearRules with { KeepElements = v });
        ClearChoices(PnlClearSets, _bag?.Unworn.SelectMany(ClearPlan.SetsOf).Select(s => (s, s)) ?? [], r.KeepSets, id => id, v => _settings.ClearRules with { KeepSets = v });
        ShowClearRows();
    }

    /// <summary>ช่องติ๊กของที่อยากเก็บ: เฉพาะที่มีของอยู่จริง และที่เลือกไว้แล้ว</summary>
    void ClearChoices(WrapPanel panel, IEnumerable<(string Id, string Name)> have, List<string> chosen, Func<string, string> nameOf, Func<List<string>, ClearRules> with)
    {
        panel.Children.Clear();
        var groups = have.GroupBy(x => x.Id).Select(g => (Id: g.Key, g.First().Name, N: g.Count())).ToList();
        foreach (var c in groups.Concat(chosen.Where(c => groups.All(g => g.Id != c)).Select(c => (Id: c, Name: nameOf(c), N: 0))).OrderByDescending(x => x.N))
        {
            var cb = new CheckBox { Content = $"{c.Name} {c.N}", IsChecked = chosen.Contains(c.Id), Margin = new Thickness(0, 0, 16, 6), VerticalAlignment = VerticalAlignment.Center };
            cb.Click += (_, _) => SetClearRules(with(cb.IsChecked == true ? [.. chosen, c.Id] : [.. chosen.Where(x => x != c.Id)]));
            panel.Children.Add(cb);
        }
        if (panel.Children.Count == 0) panel.Children.Add(Text("ยังไม่มีให้เลือก · ตรวจกระเป๋าก่อน", "Muted", 13));
    }

    void ShowClearRows()
    {
        PnlClearView.Children.Clear();
        int N(ClearTo t) => _clearPlan.Count(x => x.To == t);
        foreach (var (tag, text) in new[] { ("", $"จะเคลียร์ {_clearPlan.Count - N(ClearTo.Keep)}"), ("Sell", $"ขายลุงโกโก้ {N(ClearTo.Sell)}"), ("Book", $"ใส่สมุดก่อน {N(ClearTo.Book)}"),
            ("Market", $"รอขายตลาดกลาง {N(ClearTo.Market)}"), ("Keep", $"เก็บไว้ {N(ClearTo.Keep)}") })
        {
            var chip = new RadioButton { GroupName = "ClearView", Content = text, Classes = { "chipbtn" }, IsChecked = tag == _clearView };
            chip.Click += (_, _) => { _clearView = tag; ShowClearRows(); };
            PnlClearView.Children.Add(chip);
        }
        LstClear.ItemsSource = _clearPlan.Where(x => _clearView == "" ? x.To != ClearTo.Keep : x.To.ToString() == _clearView)
            .OrderBy(x => x.Item.Name, StringComparer.CurrentCulture).ThenByDescending(x => x.Item.Score ?? -1).Select(Line).ToList();
        if (_clearPlan.Count > 0) TxtClearEmpty.Text = (LstClear.ItemsSource as List<ClearLine>)!.Count > 0 ? "" : _clearView == "" ? "ไม่มีของที่ต้องเคลียร์ตามกฎนี้\nดูเหตุผลของแต่ละชิ้นได้ที่ \"เก็บไว้\"" : "ไม่มีของในกลุ่มนี้";
        ShowClearSum();
    }

    ClearLine Line(ClearRow x)
    {
        var i = x.Item;
        return new ClearLine
        {
            Row = x, Icon = IconOf(i.MarketKey), Picked = x.To != ClearTo.Keep && !_clearSkip.Contains(i.U),
            Name = i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""), NameBrush = GameColor(i.RarityColor, "Ink"),
            Kind = string.Join(" · ", new[] { i.WTypeName ?? i.SlotName, i.ElementName, i.RarityName, i.Level > 0 ? $"Lv {i.Level}" : null, i.InStore ? "คลัง" : "กระเป๋า" }.Where(s => !string.IsNullOrEmpty(s))),
            Info = string.Join(" · ", new[] { i.Score is { } s ? $"คะแนน {s}" : "ไม่มีคะแนน", i.Luck is { } l ? "โชค " + l : null }.Where(s => s != null))
                + (i.Options.Count > 0 ? "\n" + string.Join(" · ", i.Options.Select(o => o.Text + (o.TierName is { } t ? $" ({t})" : ""))) : ""),
            Price = $"ลุงโกโก้ {i.Price:N0}\nตลาด " + (x.Market is { } m ? m.ToString("N0") : "ไม่มีราคา"),
            To = x.To switch { ClearTo.Keep => x.Keep!, ClearTo.Book => "ใส่สมุดก่อน", ClearTo.Market => "รอขายตลาดกลาง", _ => "ขายลุงโกโก้" },
            ToBrush = Ui(x.To switch { ClearTo.Keep => "Muted", ClearTo.Book => "InfoText", ClearTo.Market => "GoodText", _ => "BadText" }),
        };
    }

    List<ClearRow> ClearPicked => [.. _clearPlan.Where(x => x.To != ClearTo.Keep && !_clearSkip.Contains(x.Item.U))];

    void ShowClearSum()
    {
        var lines = (LstClear.ItemsSource as List<ClearLine>)?.Where(l => l.CanPick).ToList() ?? [];
        CbClearAll.IsEnabled = lines.Count > 0;
        CbClearAll.IsChecked = lines.Count > 0 && lines.All(l => l.Picked);
        var picked = ClearPicked;
        int shop = picked.Count(x => x.To == ClearTo.Sell), book = picked.Count(x => x.To == ClearTo.Book), market = picked.Count(x => x.To == ClearTo.Market);
        TxtClearSum.Text = picked.Count == 0 ? "ไม่มีของที่จะเคลียร์" : $"ขายลุงโกโก้ {shop} ชิ้น (ราว {picked.Where(x => x.To == ClearTo.Sell).Sum(x => x.Item.Price):N0} เหรียญ) · ใส่สมุดก่อน {book} ชิ้น · รอขายตลาดกลาง {market} ชิ้น";
        BtnClearAdd.Content = picked.Count == 0 ? "เคลียร์ของ" : $"เคลียร์ของ {picked.Count} ชิ้น";
        BtnClearAdd.IsEnabled = picked.Count > 0;
    }

    void TickClear(ClearLine l, bool on)
    {
        if (!l.CanPick) return;
        if (on) _clearSkip.Remove(l.Row.Item.U); else _clearSkip.Add(l.Row.Item.U);
        l.Picked = on;
    }

    /// <summary>กดตรงไหนของแถวก็ติ๊กได้</summary>
    void ClearRow_Tapped(object? sender, TappedEventArgs e)
    {
        for (var at = e.Source as Visual; at != null && at != LstClear; at = at.GetVisualParent())
            if (at is Button) return; // CheckBox ก็เป็น Button
            else if (at is ListBoxItem row) { ClearPick_Click(row, e); return; }
    }

    void ClearPick_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ClearLine l) return;
        TickClear(l, !l.Picked);
        ShowClearSum();
    }

    void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        bool on = CbClearAll.IsChecked == true;
        foreach (var l in LstClear.ItemsSource as List<ClearLine> ?? []) TickClear(l, on);
        ShowClearSum();
    }

    void ClearAdd_Click(object sender, RoutedEventArgs e)
    {
        var picked = ClearPicked;
        if (_bag is not { } bag || picked.Count == 0) return;
        var market = picked.Where(x => x.To == ClearTo.Market).ToList();
        var shop = picked.Where(x => x.To != ClearTo.Market).ToList();
        int book = shop.Count(x => x.To == ClearTo.Book);
        var body = (shop.Count > 0 ? $"เข้ารายการขายลุงโกโก้ {shop.Count} ชิ้น" + (book > 0 ? $"\nในนี้ {book} ชิ้นใส่สมุดสะสมก่อน (ชิ้นที่ใส่จะหายไป) ใส่ไม่ได้ค่อยขาย" : "") + "\nยังไม่ขายจนกว่าจะกดขายในหน้ากระเป๋าและคลัง\n\n" : "")
            + (market.Count > 0 ? $"เข้าคิววางขายตลาดกลาง {market.Count} ชิ้น ตั้งราคาตามราคาตลาด:\n" + string.Join("\n", market.Take(10).Select(x => $"• {x.Item.Name}  {x.Market:N0}"))
                + (market.Count > 10 ? $"\nและอีก {market.Count - 10} ชิ้น" : "") + "\nแอปวางขายให้เองตอนตัวละครอยู่แคมป์ และเสียมัดจำตอนวาง · แก้ราคาหรือเอาออกได้ในแท็บตลาดกลาง\n\n" : "") + "เพิ่มเลยไหม?";
        if (AppDialog.Show(this, body, "เคลียร์ของ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        // ระหว่างที่ถาม ของอาจเปลี่ยนไปแล้ว: เอาเฉพาะชิ้นที่ยังอยู่และยังแตะได้
        if (_bag is not { } now || now.Character != bag.Character) return;
        var ok = now.Items.Where(i => i.Blocked == null && ClearHeld(i) == null).Select(i => i.U).ToHashSet();
        foreach (var x in market.Where(x => ok.Contains(x.Item.U)))
            _mkQueue.Put(new MarketOrder($"item:{x.Item.Id}:{x.Item.U}", "item", x.Item.Id, x.Item.U, x.Item.Name + (x.Item.Refine > 0 ? $" +{x.Item.Refine}" : ""), now.Character, x.Market!.Value, 1, DateTimeOffset.UtcNow));
        var sell = shop.Where(x => ok.Contains(x.Item.U)).Select(x => Pick(x.Item) with { Book = x.To == ClearTo.Book }).ToList();
        _sellList.Add(sell);
        if (sell.Count > 0) ShowSellPicks(); else RenderClear();
    }

    /// <summary>เปิดหน้ากระเป๋าและคลังที่ลิสต์ที่จะขาย โดยไม่มีตัวกรองอื่นค้าง</summary>
    void ShowSellPicks()
    {
        (_bagWhere, _bagSlot) = (PickPlace, "");
        TbBagSearch.Text = "";
        CbBagUsable.IsChecked = CbBagNotOurs.IsChecked = CbBagHide.IsChecked = false;
        CbBagWear.SelectedIndex = CbBagWeapon.SelectedIndex = CbBagElement.SelectedIndex = CbBagStars.SelectedIndex = -1;
        Tabs.SelectedItem = TabBag;
        BuildBagFilters();
        ShowBagRows();
    }
}
