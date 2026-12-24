using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บสวมใส่: ของที่ใส่อยู่ทุกช่อง และชิ้นในกระเป๋า/คลังที่เกมคิดว่าดีกว่า (ดูอย่างเดียว ไม่เปลี่ยนของให้)</summary>
public partial class MainWindow
{
    void RenderWear()
    {
        PnlWear.Children.Clear();
        var rows = _bag is { } b ? WearAdvice.Rows(b) : [];
        BoxWearEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtWearState.Text = _bag == null ? "" : $"{_bag.Character} · ตรวจล่าสุด {_bag.ReadUtc.ToLocalTime():d MMM HH:mm}";
        if (rows.Count == 0) { TxtWearSum.Text = ""; return; }
        int better = rows.Count(r => r.Better.Count > 0);
        TxtWearSum.Text = better > 0 ? $"มีของดีกว่าให้เปลี่ยน {better} ช่อง" : "ที่ใส่อยู่ดีที่สุดแล้วในกระเป๋าและคลัง";
        foreach (var r in rows.OrderByDescending(r => r.Better.Count > 0)) PnlWear.Children.Add(WearCard(r));
    }

    Border WearCard(WearRow r)
    {
        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(Text(r.SlotName, "Muted", 13));
        if (r.Worn is { } w)
        {
            left.Children.Add(WearItem(w));
            if (w.Durability is { } d) left.Children.Add(Text($"ความทน {d}%" + (d <= 20 ? " · ควรซ่อม" : ""), d <= 20 ? "BadText" : "Muted", 13));
        }
        else left.Children.Add(Text(r.Name ?? "ยังไม่ได้ใส่อะไร", r.Name == null ? "Muted" : "Ink", 15));

        var right = new StackPanel();
        right.Children.Add(Text(r.Better.Count > 0 ? "มีชิ้นที่ดีกว่า" : "ไม่มีชิ้นที่ดีกว่า", r.Better.Count > 0 ? "GoodText" : "Muted", 13, weight: r.Better.Count > 0 ? FontWeights.SemiBold : null));
        foreach (var i in r.Better)
        {
            right.Children.Add(WearItem(i));
            var c = i.Compare!;
            right.Children.Add(Text($"พลังรวม {Signed(c.Power)} · โจมตี {Signed(c.Off)} · ทน {Signed(c.Def)} · อยู่ใน{(i.InStore ? "คลัง" : "กระเป๋า")}", "GoodText", 13));
            if (c.DropsShield) right.Children.Add(Text("อาวุธสองมือ ต้องถอดโล่", "DirtyText", 13));
        }
        Grid.SetColumn(right, 1);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(left);
        grid.Children.Add(right);
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(18, 12, 18, 14), Child = grid };
    }

    static string Signed(double v) => (v > 0 ? "+" : "") + v.ToString("0.#") + "%";

    DockPanel WearItem(BagItem i)
    {
        var pic = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top, Child = new Image { Source = IconOf(i.MarketKey), Stretch = Stretch.Uniform } };
        pic.SetResourceReference(Border.BackgroundProperty, "HeaderBg");
        DockPanel.SetDock(pic, Dock.Left);
        var name = Text(i.Name + (i.Refine > 0 ? $" +{i.Refine}" : ""), "Ink", 15, weight: FontWeights.SemiBold);
        name.Foreground = GameColor(i.RarityColor, "Ink");
        var info = new StackPanel();
        info.Children.Add(name);
        info.Children.Add(Text(string.Join(" · ", new[] { i.WTypeName, i.ElementName, i.RarityName, i.Level > 0 ? $"Lv {i.Level}" : null, i.Score is { } s ? $"คะแนน {s} {i.Band}".TrimEnd() : null }.Where(x => !string.IsNullOrEmpty(x))), "Muted", 13));
        if (i.Stats.Count > 0) info.Children.Add(Text(string.Join("  ", i.Stats.Select(x => $"{x.Label} {x.Value}")), "Ink", 13.5));
        if (i.Options.Count > 0) info.Children.Add(Text($"ออป {i.OptCount}: ".Replace(" :", ":") + string.Join(" · ", i.Options.Select(o => o.Text)), "InfoText", 13));
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
        row.Children.Add(pic);
        row.Children.Add(info);
        return row;
    }
}
