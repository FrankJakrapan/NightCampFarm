using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>อันดับล่าบอสของเกม 100 คนแรก กรองตามสายอาชีพได้</summary>
public sealed class RankWindow : Window
{
    readonly Func<TextBlock, string, Task<BossRank?>> _read;
    readonly TextBlock _say = Line("", "Muted", 13), _mine = Line("", "Ink", 15, true);
    readonly ComboBox _job = new() { Width = 170, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _rows = new() { Margin = new Thickness(0, 0, 14, 0) };
    IReadOnlyList<RuneKind> _jobs = [];
    bool _busy;

    public RankWindow(Func<TextBlock, string, Task<BossRank?>> read)
    {
        _read = read;
        Title = "อันดับล่าบอส";
        Width = 620; Height = 700; MinWidth = 460; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = 15;
        this.SetResourceReference(BackgroundProperty, "CardBg");
        var again = new Button { Content = "อ่านใหม่", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
        again.Click += async (_, _) => await LoadAsync();
        _job.Items.Add("ทุกอาชีพ");
        _job.SelectedIndex = 0;
        Avalonia.Automation.AutomationProperties.SetName(_job, "สายอาชีพ");
        _job.SelectionChanged += async (_, _) => await LoadAsync();
        var side = new StackPanel { Orientation = Orientation.Horizontal };
        side.Children.Add(_job); side.Children.Add(again);
        DockPanel.SetDock(side, Dock.Right);
        var bar = new DockPanel();
        bar.Children.Add(side);
        bar.Children.Add(Line("👑 อันดับล่าบอส", "Ink", 20, true));
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(bar); head.Children.Add(_mine); head.Children.Add(_say);
        DockPanel.SetDock(head, Dock.Top);
        var all = new DockPanel { Margin = new Thickness(22) };
        all.Children.Add(head);
        all.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows });
        Content = all;
        Loaded += async (_, _) => await LoadAsync();
    }

    async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true; _job.IsEnabled = false;
        try
        {
            var job = _job.SelectedIndex > 0 && _job.SelectedIndex <= _jobs.Count ? _jobs[_job.SelectedIndex - 1].Id : "all";
            if (await _read(_say, job) is { } r) Show(r);
        }
        finally { _busy = false; _job.IsEnabled = true; }
    }

    public void Show(BossRank r)
    {
        if (_jobs.Count == 0) { _jobs = r.Jobs; foreach (var j in r.Jobs) _job.Items.Add(j.Name); }
        _mine.Text = r.MyBoss is { } n ? (r.MyPlace is { } p ? $"อันดับของเรา {p:N0} · " : "") + $"ล้มบอส {n:N0} ตัว" : "ตัวเรายังไม่มีอันดับในรายการนี้";
        _say.Text = $"ฤดูกาล {r.Season} · เหลือ {r.DaysLeft:N0} วัน · อ่านล่าสุด {r.AtUtc.ToLocalTime():HH:mm}";
        _rows.Children.Clear();
        if (r.Rows.Count == 0) _rows.Children.Add(Line("ยังไม่มีใครในรายการนี้", "Muted", 14));
        foreach (var x in r.Rows)
        {
            var g = new Grid();
            foreach (var w in new[] { new GridLength(52), new GridLength(1, GridUnitType.Star), new GridLength(100) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var name = new StackPanel();
            name.Children.Add(Line(x.Name + (x.Me ? " (เรา)" : ""), x.Me ? "Accent" : "Ink", 14.5, true));
            name.Children.Add(Line(string.Join(" · ", new[] { x.Job, $"Lv {x.Level}", x.Guild }.Where(s => s.Length > 0)), "Muted", 12.5));
            var boss = Line($"{x.Boss:N0} ตัว", "Ink", 14.5, true);
            boss.TextAlignment = TextAlignment.Right; boss.VerticalAlignment = VerticalAlignment.Center;
            var place = Line(x.Place.ToString(), x.Place <= 3 ? "Accent" : "Muted", x.Place <= 3 ? 18 : 15, true);
            place.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1); Grid.SetColumn(boss, 2);
            g.Children.Add(place); g.Children.Add(name); g.Children.Add(boss);
            var row = new Border { Child = g, Padding = new Thickness(0, 7, 0, 7), BorderThickness = new Thickness(0, 0, 0, 1) };
            row.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            _rows.Children.Add(row);
        }
    }

    static TextBlock Line(string text, string color, double size, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }
}
