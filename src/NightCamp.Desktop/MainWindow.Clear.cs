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
        CbClearAskWay.SelectedIndex = r.AskPct > 0 ? 1 : 0;
        TbClearAskPct.Text = Math.Abs(r.AskPct).ToString();
        CbClearAskBase.SelectedIndex = Math.Clamp(r.AskBase, 0, 2);
        TbClearBest.Text = r.KeepBest.ToString();
        CbClearBestPer.SelectedIndex = r.BestPerKind ? 1 : 0;
        CbClearBestUsable.IsChecked = r.BestUsableOnly;
        TbClearOptRows.Text = r.OptRows.ToString();
        CbClearOptTier.SelectedIndex = Math.Clamp(r.OptTier, 0, 3);
        CbClearLuck.SelectedIndex = Array.IndexOf(ClearRules.LuckWords, r.Luck) + 1;
        TbClearScore.Text = r.MinScore.ToString();
        CbClearBook.IsChecked = r.BookFirst;
        CbClearAcc.IsChecked = r.KeepAcc;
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
            AskBase = Math.Max(0, CbClearAskBase.SelectedIndex),
            AskPct = CbClearAskWay.SelectedIndex == 1 ? (int)Math.Min(900, Num(TbClearAskPct, Math.Abs(r.AskPct))) : -(int)Math.Min(90, Num(TbClearAskPct, Math.Abs(r.AskPct))),
            KeepBest = (int)Math.Min(999, Num(TbClearBest, r.KeepBest)), BestPerKind = CbClearBestPer.SelectedIndex == 1, BestUsableOnly = CbClearBestUsable.IsChecked == true,
            OptRows = (int)Math.Min(9, Num(TbClearOptRows, r.OptRows)), OptTier = Math.Max(0, CbClearOptTier.SelectedIndex),
            Luck = CbClearLuck.SelectedIndex > 0 ? ClearRules.LuckWords[CbClearLuck.SelectedIndex - 1] : "",
            MinScore = (int)Math.Min(100, Num(TbClearScore, r.MinScore)), BookFirst = CbClearBook.IsChecked == true, KeepAcc = CbClearAcc.IsChecked == true,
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
        TxtClearEmpty.Text = _bag == null ? "ยังไม่ได้ตรวจของ · เข้าเกมแล้วกด \"ตรวจกระเป๋า\"\nอยากรวมของในคลังให้กด \"ตรวจคลัง\"\n\nใช้ครั้งแรก กด \"📖 วิธีใช้\" ด้านบน มีภาพประกอบทีละขั้น"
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
            Price = $"ลุงโกโก้ {i.Price:N0}\nตลาด " + (x.Market is { } m ? m.ToString("N0") : "ไม่มีราคา")
                + (x.To == ClearTo.Market ? $"\nวางขาย {AskFor(x).Price:N0}" + (AskFor(x).Low ? " ⚠" : "") : ""),
            To = x.To switch { ClearTo.Keep => x.Keep!, ClearTo.Book => "ใส่สมุดก่อน", ClearTo.Market => "รอขายตลาดกลาง", _ => "ขายลุงโกโก้" },
            ToBrush = Ui(x.To switch { ClearTo.Keep => "Muted", ClearTo.Book => "InfoText", ClearTo.Market => "GoodText", _ => "BadText" }),
        };
    }

    /// <summary>ราคาที่จะวางขายชิ้นนี้ตาม % ที่ตั้ง</summary>
    (long Price, bool Low) AskFor(ClearRow x) =>
        ClearPlan.AskOf(_settings.ClearRules, _market.GetValueOrDefault(x.Item.MarketKey), _asks.GetValueOrDefault(x.Item.MarketKey), x.Item.Price) ?? (x.Market ?? Math.Max(1, x.Item.Price), false);

    /// <summary>บอกในหน้าถามยืนยันว่าราคามาจากไหน และเตือนชิ้นที่ราคาหลุด</summary>
    string AskNote(IEnumerable<ClearRow> market)
    {
        var r = _settings.ClearRules;
        int low = market.Count(x => AskFor(x).Low);
        return (r.AskPct == 0 ? "เท่ากับ" : r.AskPct < 0 ? $"ถูกกว่า {-r.AskPct}% จาก" : $"แพงกว่า {r.AskPct}% จาก")
            + (r.AskBase switch { 1 => "ราคาที่ขายได้ล่าสุด", 2 => "ราคากลาง 7 วัน", _ => "ราคาถูกสุดที่วางขายอยู่" })
            + (low > 0 ? $"\n⚠ {low} ชิ้นถูกกว่าครึ่งของราคากลาง 7 วัน ดูก่อนวาง" : "");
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
        BtnClearAdd.IsEnabled = picked.Count > 0 && !_clearing;
        BtnClearStart.Content = picked.Count == 0 ? "▶ เริ่มเคลียร์" : $"▶ เริ่มเคลียร์ {picked.Count} ชิ้น";
        ShowClearRun();
    }

    /// <summary>กำลังเคลียร์อยู่จากปุ่มเริ่มของแท็บนี้ (ไม่ใช่ engine)</summary>
    bool _clearing, _clearStop;
    string? _clearNote;

    void ShowClearRun()
    {
        BtnClearStart.IsEnabled = !_clearing && !_bagBusy && _errand == null && _sellList.When != SellWhen.Now;
        BtnClearStart.IsVisible = !_clearing;
        BtnClearStop.IsVisible = _clearing;
        BtnClearStop.IsEnabled = !_clearStop;
        TxtClearRun.Text = _clearNote ?? (_sellList.When == SellWhen.Now ? "กำลังขายของที่สั่งไว้ · รอให้เสร็จก่อนแล้วค่อยเริ่มเคลียร์" : "");
        TxtClearRun.IsVisible = TxtClearRun.Text.Length > 0;
    }

    void ClearSay(string? note) { _clearNote = note; ShowClearRun(); }

    /// <summary>
    /// เริ่มเคลียร์เลยโดยไม่ต้องเริ่มฟาร์ม: ตรวจของในเกมใหม่ ถามยืนยัน ใส่สมุดและขายลุงโกโก้ แล้ววางขายตลาดกลาง
    /// กำลังฟาร์มอยู่ = engine พาไปทำแล้วกลับมาฟาร์มต่อ
    /// </summary>
    async void ClearStart_Click(object? sender, RoutedEventArgs e)
    {
        if (_clearing || _bagBusy || _errand != null || _sellList.When == SellWhen.Now) return;
        (_clearing, _clearStop) = (true, false);
        try { await ClearNowAsync(); }
        catch (Exception ex) { _clearNote = "เคลียร์ไม่สำเร็จ: " + ex.Message; }
        finally
        {
            (_clearing, _clearStop) = (false, false);
            RenderClear();
            ShowClearRun();
        }
    }

    async Task ClearNowAsync()
    {
        const string Stopped = "หยุดแล้ว · ชิ้นที่ยังไม่ได้เคลียร์กลับมาอยู่ในรายการ";
        ClearSay("กำลังตรวจของในเกม...");
        var before = _bag;
        _asksAt = default; // ราคาวางขายต้องเป็นของตอนนี้ ไม่ใช้ที่ถามไว้ก่อนหน้า
        await ReadBagAsync();
        if (_clearStop || _closing) { _clearNote = "หยุดแล้ว · ยังไม่ได้ขายอะไร"; return; }
        if (_bag is not { } bag || ReferenceEquals(before, bag)) { _clearNote = TxtBagState.Text; return; }
        Tabs.SelectedItem = TabClear; // รายการคิดใหม่เฉพาะตอนแท็บนี้เปิดอยู่
        RenderClear();
        var picked = ClearPicked;
        if (picked.Count == 0) { _clearNote = "ตรวจแล้ว ไม่มีของที่ต้องเคลียร์ตามกฎนี้"; return; }
        if (!AskClear(picked)) { _clearNote = "ยังไม่ได้เคลียร์"; return; }
        if (QueueClear(bag, picked) is not { } q) { _clearNote = "ของในเกมเปลี่ยนไประหว่างถาม · กดเริ่มอีกครั้ง"; return; }
        var (us, refs) = q;
        if (us.Count + refs.Count == 0) { _clearNote = "ของในเกมเปลี่ยนไประหว่างถาม · กดเริ่มอีกครั้ง"; return; }
        if (us.Count > 0) _sellList.Order(SellWhen.Now, us);
        if (Farming)
        {
            if (refs.Count > 0) _engine!.RequestMarketNow();
            _clearNote = "สั่งแล้ว · แอปพากลับแคมป์ไปเคลียร์ แล้วกลับไปฟาร์มต่อ";
            return;
        }
        List<string> said = [];
        if (us.Count > 0)
        {
            ClearSay("กำลังใส่สมุดและขายให้ลุงโกโก้...");
            bool whole = await SellNowAsync();
            if (!whole) _clearStop = true;
            if (_sellNote is { } s) said.Add(s);
            _sellList.Remove(us); // ที่ยังขายไม่ออกกลับไปอยู่ในรายการเคลียร์ ไม่ค้างในลิสต์ขาย
        }
        if (_clearStop || _closing) { _mkQueue.Remove(refs); _clearNote = Stopped; return; }
        if (refs.Count > 0)
        {
            ClearSay("กำลังวางขายในตลาดกลาง...");
            await PostMarketAsync(refs);
            if (_clearStop)
            {
                _mkQueue.Remove(refs);
                if (!_closing) await ReadBagAsync(); // บางชิ้นอาจวางไปแล้ว
                _clearNote = Stopped;
                return;
            }
            int left = refs.Count(_mkQueue.Has);
            said.Add($"วางขายตลาดกลาง {refs.Count - left} ชิ้น" + (left > 0 ? $" · ค้างในคิว {left} ชิ้น ดูเหตุผลในแท็บตลาดกลาง" : ""));
            if (_mkPostSaid is { } m) said.Add(m);
            if (!_closing) await ReadBagAsync();
        }
        _clearNote = "เคลียร์จบแล้ว · " + string.Join(" · ", said);
    }

    /// <summary>ขายและใส่สมุดแล้วเอาคืนไม่ได้: ให้ดูรายชื่อก่อนทุกครั้ง</summary>
    bool AskClear(List<ClearRow> picked)
    {
        string Part(ClearTo to, string head, Func<ClearRow, string> price)
        {
            var rows = picked.Where(x => x.To == to).OrderByDescending(x => to == ClearTo.Market && AskFor(x).Low).ToList(); // ราคาหลุดขึ้นก่อนให้เห็น
            return rows.Count == 0 ? "" : $"{head} {rows.Count} ชิ้น\n" + string.Join("\n", rows.Take(8).Select(x => $"• {x.Item.Name}{(x.Item.Refine > 0 ? $" +{x.Item.Refine}" : "")}{price(x)}"))
                + (rows.Count > 8 ? $"\nและอีก {rows.Count - 8} ชิ้น" : "") + "\n\n";
        }
        var body = Part(ClearTo.Sell, $"ขายลุงโกโก้ (ราว {picked.Where(x => x.To == ClearTo.Sell).Sum(x => x.Item.Price):N0} เหรียญ)", x => $"  {x.Item.Price:N0}")
            + Part(ClearTo.Book, "ใส่สมุดสะสม ใส่ไม่ได้ค่อยขาย", _ => "")
            + Part(ClearTo.Market, $"วางขายตลาดกลาง {AskNote(picked.Where(x => x.To == ClearTo.Market))}\nเสียมัดจำตอนวาง ·", x => $"  {AskFor(x).Price:N0}{(AskFor(x).Low ? " ⚠" : "")}")
            + "ตัวละครจะกลับแคมป์แล้วเดินไปหาลุงโกโก้" + (Farming ? " เสร็จแล้วกลับไปฟาร์มต่อ" : " เสร็จแล้วยืนอยู่ที่แคมป์ ไม่เริ่มฟาร์ม")
            + "\n\nขายหรือใส่สมุดแล้วเอาคืนไม่ได้ เริ่มเลยไหม?";
        return AppDialog.Show(this, body, "เริ่มเคลียร์ของ", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    void ClearStop_Click(object? sender, RoutedEventArgs e)
    {
        _clearStop = true;
        ClearSay("กำลังหยุด...");
        if (_errand != null) SellCancel_Click(BtnClearStop, e);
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
        var market = picked.Where(x => x.To == ClearTo.Market).OrderByDescending(x => AskFor(x).Low).ToList();
        var shop = picked.Where(x => x.To != ClearTo.Market).ToList();
        int book = shop.Count(x => x.To == ClearTo.Book);
        var body = (shop.Count > 0 ? $"เข้ารายการขายลุงโกโก้ {shop.Count} ชิ้น" + (book > 0 ? $"\nในนี้ {book} ชิ้นใส่สมุดสะสมก่อน (ชิ้นที่ใส่จะหายไป) ใส่ไม่ได้ค่อยขาย" : "") + "\nยังไม่ขายจนกว่าจะกดขายในหน้ากระเป๋าและคลัง\n\n" : "")
            + (market.Count > 0 ? $"เข้าคิววางขายตลาดกลาง {market.Count} ชิ้น ราคา{AskNote(market)}\n" + string.Join("\n", market.Take(10).Select(x => $"• {x.Item.Name}  {AskFor(x).Price:N0}{(AskFor(x).Low ? " ⚠" : "")}"))
                + (market.Count > 10 ? $"\nและอีก {market.Count - 10} ชิ้น" : "") + "\nแอปวางขายให้ตอนไปซื้อขายที่ลุงโกโก้ และเสียมัดจำตอนวาง · แก้ราคาหรือเอาออกได้ในแท็บตลาดกลาง\n\n" : "") + "เพิ่มเลยไหม?";
        if (AppDialog.Show(this, body, "เคลียร์ของ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (QueueClear(bag, picked) is not { } q) return;
        if (q.Sell.Count > 0) ShowSellPicks(); else RenderClear();
    }

    /// <summary>ใส่ลิสต์ขายและคิวตลาดกลาง · ระหว่างที่ถาม ของอาจเปลี่ยนไปแล้ว: เอาเฉพาะชิ้นที่ยังอยู่และยังแตะได้ · null = เปลี่ยนตัวละครไปแล้ว</summary>
    (List<long> Sell, List<string> Market)? QueueClear(BagSnapshot bag, List<ClearRow> picked)
    {
        if (_bag is not { } now || now.Character != bag.Character) return null;
        var ok = now.Items.Where(i => i.Blocked == null && ClearHeld(i) == null).Select(i => i.U).ToHashSet();
        var orders = picked.Where(x => x.To == ClearTo.Market && ok.Contains(x.Item.U)).Select(x => new MarketOrder($"item:{x.Item.Id}:{x.Item.U}", "item", x.Item.Id, x.Item.U, x.Item.Name + (x.Item.Refine > 0 ? $" +{x.Item.Refine}" : ""), now.Character, AskFor(x).Price, 1, DateTimeOffset.UtcNow)).ToList();
        foreach (var o in orders) _mkQueue.Put(o);
        var sell = picked.Where(x => x.To != ClearTo.Market && ok.Contains(x.Item.U)).Select(x => Pick(x.Item) with { Book = x.To == ClearTo.Book }).ToList();
        _sellList.Add(sell);
        return ([.. sell.Select(p => p.U)], [.. orders.Select(o => o.Ref)]);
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
