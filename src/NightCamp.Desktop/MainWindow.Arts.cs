using static NightCamp.Desktop.PlatformHelpers;
using Avalonia.LogicalTree;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Controls.Primitives;
using NightCamp.Cdp;
using NightCamp.Core;
using EventLog = NightCamp.Core.EventLog;

namespace NightCamp.Desktop;

/// <summary>หน้าสมุดวิชามอน: การ์ดประจำ การ์ดที่จะเก็บแต้ม และแต้มของวันนี้</summary>
public partial class MainWindow
{
    readonly string[] _artMain = ["", ""];
    readonly HashSet<string> _artSkip = [];
    string? _artSig;

    void LoadArts(AppSettings s)
    {
        CbArtOn.IsChecked = s.ArtRotateOn;
        CbArtBoss.IsChecked = s.ArtBossMain;
        (_artMain[0], _artMain[1]) = (s.ArtMain7, s.ArtMain8);
        _artSkip.Clear();
        _artSkip.UnionWith(s.ArtSkip);
        RenderArts();
    }

    void SaveArts(AppSettings s)
    {
        s.ArtRotateOn = CbArtOn.IsChecked == true;
        s.ArtBossMain = CbArtBoss.IsChecked == true;
        (s.ArtMain7, s.ArtMain8) = (_artMain[0], _artMain[1]);
        s.ArtSkip = [.. _artSkip];
    }

    /// <summary>บรรทัดสรุปบนหัวหน้า จากค่าที่ติ๊กอยู่ตอนนี้</summary>
    string ArtNav()
    {
        string Name(int i) => _artMain[i].Length == 0 ? "ยังไม่ได้เลือก" : DungeonState()?.Arts?.Cards.FirstOrDefault(c => c.Id == _artMain[i])?.Mon ?? "การ์ดที่ตัวละครนี้ไม่มี";
        return (CbArtOn.IsChecked == true ? "สลับการ์ดเก็บแต้มเปิดอยู่" : "สลับการ์ดเก็บแต้มปิดอยู่") + $" · การ์ดประจำ ปุ่ม 7: {Name(0)} · ปุ่ม 8: {Name(1)}";
    }

    void ArtRefresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_engine == null) { AppDialog.Show(this, "แอปอ่านสมุดวิชามอนจากเกม: กด ▶ เริ่มฟาร์ม ก่อน (การ์ดจะขึ้นเองภายในไม่กี่วินาที)", "สมุดวิชามอน"); return; }
        _engine.RequestArtRefresh();
        TxtArtHead.Text = "จะอ่านสมุดจากเกมในรอบถัดไป (ไม่กี่วินาที)…";
        _artSig = null;
    }

    void ArtMain_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: string id } } cb) return;
        int i = cb == CbArtMain7 ? 0 : 1;
        _artMain[i] = id;
        // ใบเดียวกันอยู่สองปุ่มไม่ได้: ย้ายมาปุ่มที่เพิ่งเลือก
        if (id.Length > 0 && _artMain[1 - i] == id) _artMain[1 - i] = "";
        MarkDirty();
        RenderArts();
        UpdateNavSummaries();
    }

    void ArtPick_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string id } cb) return;
        if (cb.IsChecked == true) _artSkip.Remove(id); else _artSkip.Add(id);
        MarkDirty();
        RenderArts();
    }

    /// <summary>เรียกทุกรอบตรวจ: วาดใหม่เฉพาะตอนข้อมูลเปลี่ยน</summary>
    void RenderArtsIfChanged()
    {
        _ = LoadArtIconsAsync();
        if (ArtSig() == _artSig || CbArtMain7.IsDropDownOpen || CbArtMain8.IsDropDownOpen) return;
        RenderArts();
        UpdateNavSummaries();
    }

    bool _artIconBusy;
    DateTime _artIconAt;

    /// <summary>ดึงรูปการ์ดที่ยังไม่มีในเครื่องจากเกม · ไม่ได้ก็ลองใหม่ทุก 1 นาที</summary>
    async Task LoadArtIconsAsync()
    {
        if (_artIconBusy || DateTime.UtcNow - _artIconAt < TimeSpan.FromMinutes(1)) return;
        var miss = (DungeonState()?.Arts?.Cards ?? []).Concat((ArtOwnedNow().Cards ?? []).Select(c => c.Card)).Select(c => c.IconKey).Distinct().Where(k => IconPath(k) is { } p && !System.IO.File.Exists(p)).ToList();
        if (miss.Count == 0) return;
        _artIconBusy = true;
        _artIconAt = DateTime.UtcNow;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await WithGameAsync((game, ct) => LoadIconsAsync(game, miss, ct), limit.Token);
            _artSig = null; // วาดใหม่รอบถัดไปให้รูปขึ้น
        }
        catch (Exception) { /* ไม่มีรูปก็ใช้หน้านี้ได้ตามปกติ */ }
        finally { _artIconBusy = false; }
    }

    string ArtSig() => DungeonState() is { Arts: { } a } st
        ? $"{a.Day}|{a.Open}|{string.Join(",", a.Slots)}|{string.Join(",", a.Cards.Select(c => $"{c.Id}{c.Points}/{c.Used}{c.Passive}{c.Cd}{c.Passives?.Count}"))}|{string.Join(",", st.ArtStalled)}|{DateTimeOffset.UtcNow.AddHours(7):yyyyMMdd}|{string.Join(",", (a.Owned ?? []).Select(c => $"{c.Card.Id}{c.Bag}/{c.Store}"))}" : "";

    void FillArtMain(ComboBox cb, int i, IEnumerable<ArtCard> cards)
    {
        cb.Items.Clear();
        cb.Items.Add(new ComboBoxItem { Tag = "", Content = "ไม่ได้ตั้ง (ใช้ใบที่ใส่อยู่)" });
        foreach (var c in cards) cb.Items.Add(new ComboBoxItem { Tag = c.Id, Content = $"{c.Mon} · {c.Name} · Lv {c.Level}" });
        if (_artMain[i].Length > 0 && !cb.Items.OfType<ComboBoxItem>().Any(x => (string)x.Tag! == _artMain[i]))
            cb.Items.Add(new ComboBoxItem { Tag = _artMain[i], Content = "การ์ดที่ตัวละครนี้ไม่มี" });
        cb.SelectedItem = cb.Items.OfType<ComboBoxItem>().First(x => (string)x.Tag! == _artMain[i]);
    }

    void RenderArts()
    {
        _artSig = ArtSig();
        var st = DungeonState();
        bool was = _loadingUi;
        _loadingUi = true;
        try
        {
            var usable = (st?.Arts?.Cards ?? []).Where(c => !c.Passive).OrderByDescending(c => c.Points).ThenBy(c => c.Mon, StringComparer.Ordinal).ToList();
            FillArtMain(CbArtMain7, 0, usable);
            FillArtMain(CbArtMain8, 1, usable);
            TxtArtSlot8.IsVisible = st?.Arts is { Open: < 2 };
            LstArts.Children.Clear();
            var (head, rows) = ArtToday.Of(st, _artMain, _artSkip, DateTimeOffset.UtcNow);
            TxtArtHead.Text = head;
            foreach (var r in rows) LstArts.Children.Add(ArtRowView(r));
            RenderArtOwned();
        }
        finally { _loadingUi = was; }
    }

    Border ArtRowView(ArtRow r)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var w in new[] { 1.6, 1.0, 0.6, 1.1 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        void Cell(int col, string text, string color, bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            if (bold) t.FontWeight = FontWeight.SemiBold;
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            Grid.SetColumn(t, col);
            row.Children.Add(t);
        }
        if (r.CanPick)
        {
            var cb = new CheckBox { Tag = r.Card.Id, IsChecked = r.Picked, Margin = new Thickness(0), MinHeight = 0, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(cb, "ติ๊ก = เก็บแต้มใบนี้ทุกวัน");
            Avalonia.Automation.AutomationProperties.SetName(cb, "เก็บแต้ม " + r.Card.Mon);
            cb.Click += ArtPick_Click;
            row.Children.Add(cb);
        }
        else Cell(0, r.Done ? "✓" : "★", r.Done ? "GoodText" : "Ember", true);
        var pic = ArtPic(r.Card);
        Grid.SetColumn(pic, 1);
        Grid.SetRowSpan(pic, 2);
        row.Children.Add(pic);
        Cell(2, $"{r.Card.Mon} · {r.Card.Name}" + (r.Slot is { } s ? $" (ปุ่ม {s})" : ""), "Ink", r.Slot != null);
        Cell(3, r.Level, "Muted");
        Cell(4, r.Today, r.Done ? "GoodText" : "Ink");
        Cell(5, r.Status, r.Slot != null ? "Ember" : r.Done ? "GoodText" : "Muted");
        var info = ArtInfo(r.Card);
        Grid.SetRow(info, 1);
        Grid.SetColumn(info, 2);
        Grid.SetColumnSpan(info, 4);
        row.Children.Add(info);
        var bg = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(8, 8, 8, 8), Child = row };
        if (r.Slot != null) bg.SetResourceReference(Border.BackgroundProperty, "InputBg");
        return bg;
    }

    Border ArtPic(ArtCard c)
    {
        var pic = new Border { Width = 68, Height = 68, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        if (IconOf(c.IconKey) is { } img) pic.Child = new Image { Source = img, Stretch = Avalonia.Media.Stretch.Uniform };
        else
        {
            pic.SetResourceReference(Border.BackgroundProperty, "InputBg");
            pic.Child = new TextBlock { Text = "🎴", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        return pic;
    }

    /// <summary>ความสามารถของการ์ด: ท่ากดใช้ ผลเสริม และพาสซีฟ</summary>
    StackPanel ArtInfo(ArtCard c)
    {
        var info = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        void Line(string label, string text, string color)
        {
            if (text.Length == 0) return;
            var line = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var a = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold };
            a.SetResourceReference(TextBlock.ForegroundProperty, color);
            var b = new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            b.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            Grid.SetColumn(b, 1);
            line.Children.Add(a);
            line.Children.Add(b);
            info.Children.Add(line);
        }
        Line("กดใช้", c.PressText, "Ember");
        Line("ผลเสริม", c.PerkText, "Muted");
        foreach (var p in c.Passives ?? []) Line(p.Kind, p.Text, "InfoText");
        return info;
    }

    // ---------- การ์ดในตัวและคลัง ----------

    ArtBook? _artRead;
    DateTimeOffset _artReadUtc;
    ArtShow _artShow;

    /// <summary>ที่อ่านล่าสุด: กดอ่านเองในหน้านี้ หรือ engine อ่านให้ระหว่างฟาร์ม</summary>
    (IReadOnlyList<ArtOwned>? Cards, DateTimeOffset At) ArtOwnedNow()
    {
        var st = DungeonState();
        var at = st?.ArtsUtc ?? default;
        return _artRead is { } r && _artReadUtc >= at ? (r.Owned, _artReadUtc) : (st?.Arts?.Owned, at);
    }

    void ArtView_Click(object? sender, RoutedEventArgs e) => ShowArtView(RbArtOwned.IsChecked == true);

    void ShowArtView(bool owned)
    {
        RbArtOwned.IsChecked = owned;
        RbArtBook.IsChecked = !owned;
        PanArtBook.IsVisible = !owned;
        PanArtOwned.IsVisible = owned;
        if (owned) RenderArtOwned();
    }

    void ArtFind_Changed(object? sender, TextChangedEventArgs e) { if (LstArtOwned != null) RenderArtOwned(); }

    async void ArtOwnedRead_Click(object? sender, RoutedEventArgs e)
    {
        var got = await AskGameAsync(TxtArtOwnedState, "กำลังอ่านการ์ดจากเกม...", async (game, ct) =>
        {
            var b = await game.ReadArtBookAsync(ct);
            if (b?.Owned is { } own) await LoadIconsAsync(game, [.. own.Select(c => c.Card.IconKey)], ct);
            return b;
        });
        if (got == null) return;
        (_artRead, _artReadUtc) = (got, DateTimeOffset.UtcNow);
        RenderArtOwned();
    }

    void RenderArtOwned()
    {
        LstArtOwned.Children.Clear();
        PnlArtShow.Children.Clear();
        var (cards, at) = ArtOwnedNow();
        RbArtOwned.Content = cards == null ? "การ์ดในตัวและคลัง" : $"การ์ดในตัวและคลัง ({cards.Sum(c => c.Total):N0})";
        if (cards == null)
        {
            TxtArtOwnedHead.Text = "ยังไม่ได้อ่านการ์ด";
            LstArtOwned.Children.Add(Text("เข้าเกมแล้วกด \"อ่านจากเกม\" จะเห็นการ์ดทุกใบในตัวและคลัง พร้อมความสามารถ", "Muted", 14));
            return;
        }
        TxtArtOwnedHead.Text = cards.Count == 0 ? "ไม่มีการ์ดในตัวและคลัง" : $"มี {cards.Sum(c => c.Total):N0} ใบ · {cards.Count:N0} แบบ";
        TxtArtOwnedState.Text = $"อ่านล่าสุด {at.ToLocalTime():HH:mm}";
        if (cards.Count == 0) return;
        foreach (var (show, name) in new[] { (ArtShow.All, "ทั้งหมด"), (ArtShow.Bag, "ในตัว"), (ArtShow.Store, "ในคลัง"), (ArtShow.New, "ยังไม่ได้เรียน") })
        {
            var chip = new RadioButton { Content = $"{name} ({cards.Count(c => ArtShelf.In(c, show)):N0})", GroupName = "ArtShow", IsChecked = show == _artShow, Classes = { "chipbtn" } };
            chip.Click += (_, _) => { _artShow = show; RenderArtOwned(); };
            PnlArtShow.Children.Add(chip);
        }
        var rows = ArtShelf.Find(cards, _artShow, TbArtFind.Text);
        if (rows.Count == 0) LstArtOwned.Children.Add(Text("ไม่มีการ์ดที่ตรงกับที่ค้นหา", "Muted", 14));
        foreach (var c in rows)
        {
            var body = Lines(($"{c.Card.Mon} · {c.Card.Name}", "Ink", 15), ($"ธาตุ{c.Card.Element}" + (c.Boss ? " · การ์ดบอส" : "") + $" · {c.Status}", "Muted", 13));
            body.Children.Add(ArtInfo(c.Card));
            var pic = ArtPic(c.Card);
            pic.Margin = new Thickness(0, 2, 12, 2);
            DockPanel.SetDock(pic, Dock.Left);
            var left = new DockPanel();
            left.Children.Add(pic);
            left.Children.Add(body);
            LstArtOwned.Children.Add(LineRow(left, Text(c.Where, "Ink", 14, weight: FontWeight.SemiBold)));
        }
    }
}
