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
        if (ArtSig() == _artSig || CbArtMain7.IsDropDownOpen || CbArtMain8.IsDropDownOpen) return;
        RenderArts();
        UpdateNavSummaries();
    }

    string ArtSig() => DungeonState() is { Arts: { } a } st
        ? $"{a.Day}|{a.Open}|{string.Join(",", a.Slots)}|{string.Join(",", a.Cards.Select(c => $"{c.Id}{c.Points}/{c.Used}{c.Passive}"))}|{string.Join(",", st.ArtStalled)}|{DateTimeOffset.UtcNow.AddHours(7):yyyyMMdd}" : "";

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
        }
        finally { _loadingUi = was; }
    }

    Border ArtRowView(ArtRow r)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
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
        Cell(1, $"{r.Card.Mon} · {r.Card.Name}" + (r.Slot is { } s ? $" (ปุ่ม {s})" : ""), "Ink", r.Slot != null);
        Cell(2, r.Level, "Muted");
        Cell(3, r.Today, r.Done ? "GoodText" : "Ink");
        Cell(4, r.Status, r.Slot != null ? "Ember" : r.Done ? "GoodText" : "Muted");
        var bg = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6), Child = row };
        if (r.Card.Does.Length > 0) ToolTip.SetTip(bg, r.Card.Does);
        if (r.Slot != null) bg.SetResourceReference(Border.BackgroundProperty, "InputBg");
        return bg;
    }
}
