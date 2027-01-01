using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>ช่อง "ค้นหาการตั้งค่า" บนแถบบน (Ctrl+F): รายชื่อช่องอ่านจากหน้าจอจริง เพิ่มค่าใหม่แล้วค้นเจอเอง</summary>
public partial class MainWindow
{
    List<(SettingEntry Entry, Control Target)>? _findAll;

    void SetupFind()
    {
        // ดักก่อน TextBox จะได้ใช้ลูกศรกับ Enter เลือกผลค้นหาได้
        TbFind.AddHandler(KeyDownEvent, Find_KeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            bool mod = e.KeyModifiers == KeyModifiers.Control || (OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta);
            if (e.Key != Key.F || !mod) return;
            e.Handled = true;
            TbFind.Focus();
            TbFind.SelectAll();
        }, RoutingStrategies.Tunnel);
    }

    List<(SettingEntry Entry, Control Target)> FindAll()
    {
        if (_findAll != null) return _findAll;
        List<(SettingEntry, Control)> all = [];
        foreach (var pan in SettingsContent.Children.OfType<Control>())
            if (LstNav.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == pan.Name) is { } nav)
                Collect(pan, "ตั้งค่า › " + Bare(nav.GetValue(AutomationProperties.NameProperty) as string), "", all);
        foreach (var (page, tab) in new (Control, TabItem)[] { (BossContent, TabBoss), (DungeonContent, TabDungeon), (ArtsContent, TabArts), (SeasonContent, TabSeason), (ExpContent, TabExp), (MoneyContent, TabMoney) })
            Collect(page, (string)tab.Header, "", all);
        return _findAll = [.. all.DistinctBy(x => (x.Item1.Name, x.Item1.Path))];
    }

    /// <summary>ตัดรูปหรือเลขข้อนำหน้าออก เหลือแต่ชื่อ</summary>
    static string Bare(string? s) => Regex.Replace(s ?? "", @"^(\d+\s{2,}|[^\p{L}\p{N}(]+)", "").Trim();

    void Collect(ILogical at, string path, string card, List<(SettingEntry, Control)> into)
    {
        var kids = at.GetLogicalChildren().ToList();
        // หัวการ์ดเป็นคำค้นของทุกช่องในการ์ดนั้น
        if (kids.OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("cardtitle")) is { } title) card = title.Text ?? "";
        foreach (var c in kids)
            switch (c)
            {
                case TabItem { Header: string head } tab:
                    into.Add((new(head, path), tab));
                    Collect(tab, $"{path} › {head}", "", into);
                    break;
                // รายชื่อแมปให้ติ๊ก: ไม่ใช่การตั้งค่า
                case Panel p when p == ExpMapList || p == MoneyMapList || p == LstArts:
                    break;
                case CheckBox cb when cb == CbPartyBoss: // ยังไม่เปิดให้ใช้
                    break;
                case CheckBox cb:
                    var words = Words(cb);
                    if (words.Count > 0) into.Add((new(Bare(words[0]), path, string.Join(" ", words.Skip(1).Append(card))), cb));
                    break;
                case TextBlock { Name: null or "" } t when t.Classes.Contains("cardtitle"):
                    into.Add((new(Bare(t.Text), path), t));
                    break;
                case TextBlock { Name: null or "" } t when t.Classes.Contains("flabel"):
                    into.Add((new(Bare(t.Text), path, string.Join(" ", kids.OfType<TextBlock>().Where(o => o != t).Select(o => o.Text ?? "").Append(card))), t));
                    break;
                default:
                    Collect(c, path, card, into);
                    break;
            }
    }

    static List<string> Words(ContentControl c) => c.Content switch
    {
        string s => [s],
        TextBlock t => [t.Text ?? ""],
        Panel p => [.. p.Children.OfType<TextBlock>().Select(t => t.Text ?? "")],
        _ => [],
    };

    void Find_Changed(object? sender, TextChangedEventArgs e)
    {
        var all = FindAll();
        var hits = SettingFinder.Find([.. all.Select(a => a.Entry)], TbFind.Text ?? "");
        LstFind.Items.Clear();
        foreach (var i in hits)
        {
            var (entry, target) = all[i];
            var row = new StackPanel();
            row.Children.Add(Text(entry.Name, "Ink", 14.5, true));
            row.Children.Add(Text(entry.Path, "Muted", 12.5));
            LstFind.Items.Add(new ListBoxItem { Content = row, Tag = target });
        }
        LstFind.SelectedIndex = hits.Count > 0 ? 0 : -1;
        TxtFindNone.IsVisible = hits.Count == 0;
        PopFind.IsOpen = (TbFind.Text ?? "").Trim().Length > 0;

        TextBlock Text(string text, string color, double size, bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
    }

    void Find_KeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when LstFind.Items.Count > 0: LstFind.SelectedIndex = Math.Min(LstFind.SelectedIndex + 1, LstFind.Items.Count - 1); break;
            case Key.Up when LstFind.Items.Count > 0: LstFind.SelectedIndex = Math.Max(LstFind.SelectedIndex - 1, 0); break;
            case Key.Enter when LstFind.SelectedItem is ListBoxItem { Tag: Control t }: GoFound(t); break;
            case Key.Escape: TbFind.Clear(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Find_Click(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { Tag: Control t }) GoFound(t);
    }

    /// <summary>เปิดหน้า หมวด และแท็บที่ช่องนั้นอยู่ เลื่อนไปหา แล้วไฮไลต์การ์ดให้เห็นครู่หนึ่ง</summary>
    void GoFound(Control target)
    {
        TbFind.Clear();
        OpenPathTo(target);
        if (Tabs.SelectedItem == TabArts) ShowArtView(false); // ช่องตั้งค่าของหน้านี้อยู่มุมมองแรกทั้งหมด
        Dispatcher.UIThread.Post(() =>
        {
            if (target is CheckBox) target.Focus();
            target.BringIntoView(new Rect(0, -50, Math.Max(1, target.Bounds.Width), target.Bounds.Height + 150));
            for (ILogical? up = target; up != null; up = up.LogicalParent)
                if (up is Border card && (card.Classes.Contains("setcard") || card.Classes.Contains("card")))
                {
                    card.SetResourceReference(Border.BackgroundProperty, "NavSelectedBg");
                    card.SetResourceReference(Border.BorderBrushProperty, "Accent");
                    var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
                    t.Tick += (_, _) => { t.Stop(); card.ClearValue(Border.BackgroundProperty); card.ClearValue(Border.BorderBrushProperty); };
                    t.Start();
                    break;
                }
        }, DispatcherPriority.ContextIdle);
    }
}
