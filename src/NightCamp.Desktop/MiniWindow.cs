using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NightCamp.Desktop;

/// <summary>ข้อมูลบนหน้าต่างเล็ก · Dot = ชื่อสีในธีม · Level null = ยังไม่ได้อ่านเกม · Job = ความคืบหน้างานที่ทำอยู่ 0–100 (null = ไม่มี)</summary>
public sealed record MiniInfo(string Head, string Dot, int? Level, double? Exp, double? ExpPerHour,
    long? Gold, double? GoldPerHour, double? KillsPerHour, int? Bosses, int? Deaths, string Note, bool Problem, double? Job);

/// <summary>หน้าต่างเล็กลอยอยู่บนสุด โผล่ตอนหน้าต่างหลักถูกบังหรือย่ออยู่</summary>
public sealed class MiniWindow : Window
{
    public event Action? OpenAsked, CloseAsked, Moved;
    readonly Ellipse _dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _head = new() { FontWeight = FontWeight.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel _live = new() { Spacing = 2 };
    readonly TextBlock _rate = new() { FontSize = 12 }, _exp = new() { TextWrapping = TextWrapping.NoWrap };
    readonly ProgressBar _pbExp = new() { Height = 4, MinHeight = 4, Minimum = 0, Maximum = 100 };
    readonly TextBlock _gold = new() { FontWeight = FontWeight.SemiBold }, _goldRate = new() { VerticalAlignment = VerticalAlignment.Center },
        _kills = new() { FontWeight = FontWeight.SemiBold }, _bosses = new() { FontWeight = FontWeight.SemiBold }, _deaths = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock _note = new() { FontSize = 12, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 32, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ProgressBar _pbJob = new() { Height = 4, MinHeight = 4, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 6, 0, 0) };

    public MiniWindow()
    {
        Title = "Night Camp Farm (หน้าต่างเล็ก)";
        Width = 236;
        SizeToContent = SizeToContent.Height;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontSize = 12;
        this[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        Label(_rate); Label(_goldRate); Label(_note);

        Button IconBtn(string tag, string tip, Action click)
        {
            var b = new Button { Content = tag, Width = 22, Height = 22, MinHeight = 0, FontSize = 11, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        var close = IconBtn("✕", "ซ่อน (กลับมาอีกเมื่อแอปถูกบังครั้งหน้า)", () => CloseAsked?.Invoke());
        var open = IconBtn("↗", "เปิดแอป", () => OpenAsked?.Invoke());
        var top = new DockPanel();
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(open, Dock.Right);
        top.Children.Add(close); top.Children.Add(open); top.Children.Add(_dot); top.Children.Add(_head);
        var rateRow = new DockPanel(); DockPanel.SetDock(_rate, Dock.Right); rateRow.Children.Add(_rate); rateRow.Children.Add(_exp);
        var coin = new TextBlock { Text = "เหรียญ", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        Label(coin);
        var goldRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) }; DockPanel.SetDock(_goldRate, Dock.Right); goldRow.Children.Add(_goldRate); goldRow.Children.Add(coin); goldRow.Children.Add(_gold);
        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, 0, 0) };
        stats.Children.Add(Stat("มอน/ชม.", _kills)); stats.Children.Add(Stat("ฆ่าบอส", _bosses)); stats.Children.Add(Stat("ตาย", _deaths));
        _live.Children.Add(rateRow); _live.Children.Add(_pbExp); _live.Children.Add(goldRow); _live.Children.Add(stats);
        var panel = new StackPanel { Margin = new Thickness(0, 2, 4, 0) };
        panel.Children.Add(_live); panel.Children.Add(_note); panel.Children.Add(_pbJob);
        var stack = new StackPanel(); stack.Children.Add(top); stack.Children.Add(panel);
        var card = new Border { Child = stack, Padding = new Thickness(10, 5, 6, 8), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10) };
        ToolTip.SetTip(card, "ลากเพื่อย้าย · ดับเบิลคลิกเพื่อเปิดแอป");
        card[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBg");
        card[!BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBorder");
        card.PointerPressed += (_, e) =>
        {
            if (e.ClickCount == 2) { OpenAsked?.Invoke(); return; }
            var (l, t) = (Position.X, Position.Y);
            try { BeginMoveDrag(e); } catch { return; }
            if (l != Position.X || t != Position.Y) Moved?.Invoke();
        };
        Content = card;
    }

    static void Label(TextBlock t, double size = 11)
    {
        t.FontSize = size;
        t[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Muted");
    }

    static StackPanel Stat(string label, TextBlock value)
    {
        var s = new StackPanel();
        var name = new TextBlock { Text = label };
        Label(name);
        s.Children.Add(name);
        s.Children.Add(value);
        return s;
    }

    public void Fill(MiniInfo i)
    {
        _head.Text = i.Head;
        _dot[!Shape.FillProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(i.Dot);
        _live.IsVisible = i.Level != null;
        _exp.Text = $"เลเวล {i.Level} · EXP {(i.Exp is { } x ? $"{x:0.00}%" : "–")}";
        _rate.Text = i.ExpPerHour is { } r ? $"{r:+0.0;-0.0;0.0}%/ชม." : "";
        _pbExp.Value = i.Exp ?? 0;
        _gold.Text = i.Gold?.ToString("#,0") ?? "–";
        _goldRate.Text = i.GoldPerHour is { } g ? $"{g:+#,0;-#,0;0}/ชม." : "";
        _kills.Text = i.KillsPerHour?.ToString("#,0") ?? "–";
        _bosses.Text = i.Bosses is { } n ? $"{n:#,0} ตัว" : "–";
        _deaths.Text = i.Deaths is { } d ? $"{d:#,0} ครั้ง" : "–";
        _deaths[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(i.Deaths > 0 ? "BadText" : "Ink");
        _note.Text = i.Note;
        _note.IsVisible = i.Note != "";
        _note[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(i.Problem ? "BadText" : "Muted");
        _pbJob.IsVisible = i.Job != null;
        _pbJob.Value = i.Job ?? 0;
    }
}
