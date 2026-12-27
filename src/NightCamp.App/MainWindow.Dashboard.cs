using System.Windows;
using System.Windows.Controls;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>หน้าแดชบอร์ด: ค่าสดมาจากรอบตรวจ · ผลรอบนี้ กราฟ และเหตุการณ์ อ่านจาก log ทุกนาที</summary>
public partial class MainWindow
{
    DashboardRun? _dash;
    Engine? _dashEngine;
    int _dashAsk;

    void RefreshDashIfShown()
    {
        if (_mini is { IsVisible: true } || Tabs.SelectedItem == TabDash && WindowState != WindowState.Minimized) RefreshDash();
    }

    async void RefreshDash()
    {
        int ask = ++_dashAsk;
        var since = _settings.SummarySinceUtc;
        var tz = Tz();
        try
        {
            var got = await Task.Run(() => DashboardRun.FromDirectory(LogDir, tz, since));
            if (ask != _dashAsk) return;
            _dash = got;
        }
        catch (Exception) { if (ask != _dashAsk) return; } // อ่าน log ไม่ได้รอบนี้: คงของเดิมไว้ นาทีหน้าอ่านใหม่ (หน้าสรุปบอกสาเหตุ)
        RenderDash();
    }

    void DashChart_Click(object sender, RoutedEventArgs e) => RenderDashChart();

    /// <summary>ส่วนที่เปลี่ยนเมื่ออ่าน log ใหม่</summary>
    void RenderDash()
    {
        RenderDashChart();
        DashEvents.Children.Clear();
        foreach (var ev in _dash?.Events ?? [])
            DashEvents.Children.Add(DashLine(ev.Text, TimeZoneInfo.ConvertTime(ev.At, Tz()).ToString("HH:mm"), ev.Bad ? "BadText" : "Ink"));
        if (DashEvents.Children.Count == 0) DashEvents.Children.Add(Text("ยังไม่มีเหตุการณ์ในรอบนี้", "Muted"));
        ShowDashNumbers(_engine != null ? _lastSeen : null);
    }

    /// <summary>ตัวเลขและแถวที่ขยับตามค่าสด (o = null: ไม่ได้ฟาร์มอยู่ โชว์ผลของรอบล่าสุด)</summary>
    void ShowDashNumbers(Observation? o)
    {
        var hour = TimeSpan.FromHours(1);
        var tz = Tz();
        var now = DateTimeOffset.UtcNow;
        var en = _engine;
        var eco = en?.Economy;
        var n = _dash?.Summary;
        double hrs = n is { Start: { } st, End: { } end } ? (end - st).TotalHours : 0;
        string Signed(double v, string f) => v.ToString($"+{f};-{f};0");

        // ไม่ได้ฟาร์มอยู่: บอกว่าเลขข้างล่างเป็นของรอบไหน (ฟาร์มอยู่ การ์ดบนสุดบอกแล้ว)
        BoxDashOld.Visibility = en == null ? Visibility.Visible : Visibility.Collapsed;
        TxtDashRunFrom.Text = n?.Start is { } from ? $"เริ่ม {TimeZoneInfo.ConvertTime(from, tz):d/M HH:mm} · ฟาร์มจริง {Dur(n.FarmTotal)}" : "กด ▶ เริ่มฟาร์ม แล้วผลจะขึ้นที่นี่";

        double? exp = eco?.ExpPerHour(hour)
            ?? (hrs >= 1.0 / 6 && n is { First: { } a, Last: { } b } ? ((b.lv - a.lv) * 100 + b.exp - a.exp) / hrs : null);
        DashExpRate.Text = o?.ExpMax == true ? "MAX" : exp is { } x ? Signed(x, "0.0") + "%" : "–";
        DashExpNote.Text = o?.ExpMax == true ? "เลเวลเต็มแล้ว"
            : o != null && eco != null && Dashboard.HoursToLevel(o, eco) is { } lvIn ? $"อัปเลเวลใน {Dashboard.About(lvIn)}"
            : exp == null ? "รอข้อมูล" : "ของเลเวลปัจจุบัน";

        DashGold.Text = n?.GoldGained is { } gain ? Signed(gain, "#,0") : "–";
        double? goldRate = eco?.GoldPerHour(hour) ?? (hrs >= 1.0 / 6 && n?.GoldGained is { } g1 ? g1 / hrs : null);
        DashGoldNote.Text = (goldRate is { } gr ? $"{Signed(gr, "#,0")} ต่อชั่วโมง" : "ต่อชั่วโมง: รอข้อมูล")
            + ((o?.Gold ?? n?.LastGold) is { } have ? $"\nในตัว {have:N0}" : "");

        DashKills.Text = n?.Kills?.ToString("#,0") ?? "–";
        DashKillsNote.Text = ((eco?.KillsPerHour(hour) ?? n?.KillsPerHour) is { } kh ? $"{kh:#,0} ตัวต่อชั่วโมง" : "ต่อชั่วโมง: รอข้อมูล")
            + $"\nบอส {n?.BossKillTotal ?? 0:N0} ตัว";

        DashDeaths.Text = n == null ? "–" : $"{n.Deaths:N0}";
        DashDeaths.SetResourceReference(TextBlock.ForegroundProperty, n?.Deaths > 0 ? "BadText" : "Ink");
        DashDeathsNote.Text = n?.DeathNotes is { Count: > 0 } dn
            ? $"ล่าสุด: {dn[^1].Killer ?? "ไม่รู้ว่าตัวอะไร"} {TimeZoneInfo.ConvertTime(dn[^1].At, tz):HH:mm}" : "ยังไม่ตายเลย";

        DashRows(DashWatch, Dashboard.Watch(o, _settings, eco));
        var bosses = en?.State.BossList ?? _bosses;
        DashRows(DashQueue, Dashboard.Queue(o, _settings, eco, bosses, en?.State, en?.CurrentBoss?.Key, now, tz));

        var set = o != null && en?.CurrentBoss is { } cb ? Dashboard.SetInUse(en.State.WeaponSets, cb) : null;
        DashSetBox.Visibility = set != null ? Visibility.Visible : Visibility.Collapsed;
        if (set == null) return;
        DashSetText.Text = "⚔ " + set.Label;
        DashSetNote.Text = set.Value;
        DashSetNote.SetResourceReference(TextBlock.ForegroundProperty, LevelBrush(set.Level));
    }

    static string LevelBrush(DashLevel l) => l switch { DashLevel.Good => "GoodText", DashLevel.Soon => "WarnBoxText", DashLevel.Bad => "BadText", _ => "Muted" };

    static void DashRows(StackPanel host, IReadOnlyList<DashRow> rows)
    {
        host.Children.Clear();
        foreach (var r in rows) host.Children.Add(DashLine(r.Label, r.Value, "Ink", r.Level));
    }

    /// <summary>หนึ่งแถว: ชื่อซ้าย ค่าขวา · มีระดับ = ค่าอยู่ในป้ายสี</summary>
    static Border DashLine(string label, string value, string brush, DashLevel level = DashLevel.Plain)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Text(label, brush);
        left.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left);
        var right = Text(value, LevelBrush(level), 13, weight: level == DashLevel.Plain ? null : FontWeights.SemiBold);
        var pill = new Border { Child = right, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (level != DashLevel.Plain)
        {
            pill.Padding = new Thickness(8, 2, 8, 2);
            pill.CornerRadius = new CornerRadius(8);
            pill.SetResourceReference(Border.BackgroundProperty, level == DashLevel.Soon ? "WarnBoxBg" : "InputBg");
        }
        Grid.SetColumn(pill, 1);
        g.Children.Add(pill);
        var row = new Border { Child = g, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7) };
        row.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return row;
    }

    void RenderDashChart()
    {
        const double Tall = 104;
        bool gold = RbDashGold.IsChecked == true;
        DashChart.Children.Clear();
        var hours = _dash?.Hours ?? [];
        TxtDashChartEmpty.Visibility = hours.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (hours.Count == 0) return;
        DashChart.Columns = hours.Count;
        double top = Math.Max(1e-9, hours.Max(h => Math.Abs(gold ? h.Gold : h.Exp)));
        for (int i = 0; i < hours.Count; i++)
        {
            double v = gold ? hours[i].Gold : hours[i].Exp;
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3, 0, 3, 0) };
            var val = Text(gold ? ShortMoney(v) : $"{v:0.0}%", v < 0 ? "BadText" : "Ink", 13, data: true, weight: FontWeights.SemiBold);
            var bar = new Border { Height = Math.Max(2, Tall * Math.Abs(v) / top), MaxWidth = 44, CornerRadius = new CornerRadius(4, 4, 0, 0), Margin = new Thickness(0, 4, 0, 4) };
            bar.SetResourceReference(Border.BackgroundProperty, v < 0 ? "BadText" : "Ember");
            var at = Text(hours[i].Start.ToString("HH:00"), "Muted", 13, data: true);
            val.HorizontalAlignment = at.HorizontalAlignment = HorizontalAlignment.Center;
            val.TextWrapping = at.TextWrapping = TextWrapping.NoWrap;
            col.Children.Add(val);
            col.Children.Add(bar);
            col.Children.Add(at);
            col.ToolTip = gold ? $"{hours[i].Start:HH:00} · เงินสุทธิ {v:+#,0;-#,0;0}" : $"{hours[i].Start:HH:00} · EXP {v:+0.00;-0.00;0}% ของเลเวล";
            DashChart.Children.Add(col);
        }
    }

    static string ShortMoney(double v) => Math.Abs(v) >= 1_000_000 ? $"{v / 1_000_000:0.0}M" : Math.Abs(v) >= 1000 ? $"{v / 1000:0}K" : $"{v:0}";
}
