using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>ช่อง "ค้นหาการตั้งค่า" บนแถบบน (Ctrl+F): รายชื่อช่องอ่านจากหน้าจอจริง เพิ่มค่าใหม่แล้วค้นเจอเอง</summary>
public partial class MainWindow
{
    List<(SettingEntry Entry, FrameworkElement Target)>? _findAll;

    List<(SettingEntry Entry, FrameworkElement Target)> FindAll()
    {
        if (_findAll != null) return _findAll;
        List<(SettingEntry, FrameworkElement)> all = [];
        foreach (var pan in SettingsContent.Children.OfType<FrameworkElement>())
            if (LstNav.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == pan.Name) is { } nav)
                Collect(pan, "ตั้งค่า › " + Bare(nav.GetValue(System.Windows.Automation.AutomationProperties.NameProperty) as string), "", all);
        foreach (var (page, tab) in new (FrameworkElement, TabItem)[] { (BossContent, TabBoss), (DungeonContent, TabDungeon), (ArtsContent, TabArts), (SeasonContent, TabSeason), (ExpContent, TabExp), (MoneyContent, TabMoney) })
            Collect(page, (string)tab.Header, "", all);
        return _findAll = [.. all.DistinctBy(x => (x.Item1.Name, x.Item1.Path))];
    }

    /// <summary>ตัดรูปหรือเลขข้อนำหน้าออก เหลือแต่ชื่อ</summary>
    static string Bare(string? s) => Regex.Replace(s ?? "", @"^(\d+\s{2,}|[^\p{L}\p{N}(]+)", "").Trim();

    void Collect(DependencyObject at, string path, string card, List<(SettingEntry, FrameworkElement)> into)
    {
        var kids = LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>().ToList();
        // หัวการ์ดเป็นคำค้นของทุกช่องในการ์ดนั้น
        if (kids.OfType<TextBlock>().FirstOrDefault(t => t.Style == (Style)FindResource("CardTitle")) is { } title) card = title.Text;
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
                case TextBlock { Name: "" } t when t.Style == (Style)FindResource("CardTitle"):
                    into.Add((new(Bare(t.Text), path), t));
                    break;
                case TextBlock { Name: "" } t when t.Style == (Style)FindResource("FLabel"):
                    into.Add((new(Bare(t.Text), path, string.Join(" ", kids.OfType<TextBlock>().Where(o => o != t).Select(o => o.Text).Append(card))), t));
                    break;
                default:
                    Collect(c, path, card, into);
                    break;
            }
    }

    static List<string> Words(ContentControl c) => c.Content switch
    {
        string s => [s],
        TextBlock t => [t.Text],
        Panel p => [.. p.Children.OfType<TextBlock>().Select(t => t.Text)],
        _ => [],
    };

    void Find_Changed(object sender, TextChangedEventArgs e)
    {
        var all = FindAll();
        var hits = SettingFinder.Find([.. all.Select(a => a.Entry)], TbFind.Text);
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
        TxtFindNone.Visibility = hits.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        PopFind.IsOpen = TbFind.Text.Trim().Length > 0;

        TextBlock Text(string text, string color, double size, bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
    }

    void Find_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when LstFind.Items.Count > 0: LstFind.SelectedIndex = Math.Min(LstFind.SelectedIndex + 1, LstFind.Items.Count - 1); break;
            case Key.Up when LstFind.Items.Count > 0: LstFind.SelectedIndex = Math.Max(LstFind.SelectedIndex - 1, 0); break;
            case Key.Enter when LstFind.SelectedItem is ListBoxItem { Tag: FrameworkElement t }: GoFound(t); break;
            case Key.Escape: TbFind.Clear(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Find_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject) is { } hit && ItemsControl.ContainerFromElement(LstFind, hit) is ListBoxItem { Tag: FrameworkElement t }) GoFound(t);
    }

    /// <summary>เปิดหน้า หมวด และแท็บที่ช่องนั้นอยู่ เลื่อนไปหา แล้วไฮไลต์การ์ดให้เห็นครู่หนึ่ง</summary>
    void GoFound(FrameworkElement target)
    {
        TbFind.Clear();
        OpenPathTo(target);
        if (Tabs.SelectedItem == TabArts) ShowArtView(false); // ช่องตั้งค่าของหน้านี้อยู่มุมมองแรกทั้งหมด
        Dispatcher.BeginInvoke(() =>
        {
            if (target is CheckBox) target.Focus();
            target.BringIntoView(new Rect(0, -50, Math.Max(1, target.ActualWidth), target.ActualHeight + 150));
            for (DependencyObject? up = target; up != null; up = LogicalTreeHelper.GetParent(up))
                if (up is Border card && (card.Style == (Style)FindResource("SetCard") || card.Style == (Style)FindResource("Card")))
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
