using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NightCamp.Desktop;

/// <summary>ข้อมูลบนหน้าต่างเล็ก · Dot = ชื่อสีในธีม · Level null = ยังไม่ได้อ่านเกม · Job = ความคืบหน้างานที่ทำอยู่ 0–100 (null = ไม่มี)</summary>
public sealed record MiniInfo(string Head, string Dot, int? Level, double? Exp, double? ExpPerHour, int? Hp, int? HpMax,
    long? Gold, int? Red, int? Blue, string Note, bool Problem, double? Job);

/// <summary>หน้าต่างเล็กลอยอยู่บนสุด โผล่ตอนหน้าต่างหลักถูกบังหรือย่ออยู่</summary>
public sealed class MiniWindow : Window
{
    public event Action? OpenAsked, CloseAsked, Moved;
    readonly Ellipse _dot = new() { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _head = new() { FontWeight = FontWeight.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel _live = new() { Spacing = 2 };
    readonly TextBlock _rate = new() { FontSize = 12 }, _exp = new() { TextWrapping = TextWrapping.NoWrap };
    readonly ProgressBar _pbExp = new() { Height = 6, Minimum = 0, Maximum = 100 };
    readonly TextBlock _hp = new() { FontSize = 12 };
    readonly ProgressBar _pbHp = new() { Height = 6, Minimum = 0, Maximum = 100 };
    readonly TextBlock _gold = new() { FontWeight = FontWeight.SemiBold }, _red = new() { FontWeight = FontWeight.SemiBold }, _blue = new() { FontWeight = FontWeight.SemiBold };
    readonly TextBlock _note = new() { FontSize = 12, Margin = new Thickness(0, 9, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 36, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ProgressBar _pbJob = new() { Height = 6, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 6, 0, 0) };

    public MiniWindow()
    {
        Title = "Night Camp Farm (หน้าต่างเล็ก)";
        Width = 304;
        SizeToContent = SizeToContent.Height;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontSize = 13;
        this[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        Label(_rate); Label(_hp); Label(_note);
        Label(_gold, 12); Label(_red, 12); Label(_blue, 12);

        Button IconBtn(string tag, string tip, Action click)
        {
            var b = new Button { Content = tag, Width = 28, Height = 28, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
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
        var hpRow = new DockPanel(); DockPanel.SetDock(_hp, Dock.Right); hpRow.Children.Add(_hp); hpRow.Children.Add(new TextBlock { Text = "HP" });
        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 9, 0, 0) };
        stats.Children.Add(Stat("เหรียญ", _gold)); stats.Children.Add(Stat("ยาแดง", _red)); stats.Children.Add(Stat("ยาฟ้า", _blue));
        _live.Children.Add(rateRow); _live.Children.Add(_pbExp); _live.Children.Add(hpRow); _live.Children.Add(_pbHp); _live.Children.Add(stats);
        var panel = new StackPanel { Margin = new Thickness(0, 4, 4, 0) };
        panel.Children.Add(_live); panel.Children.Add(_note); panel.Children.Add(_pbJob);
        var stack = new StackPanel(); stack.Children.Add(top); stack.Children.Add(panel);
        var card = new Border { Child = stack, Padding = new Thickness(12, 8, 8, 12), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(12) };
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

    static void Label(TextBlock t, double size = 12)
    {
        t.FontSize = size;
        t[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Muted");
    }

    static StackPanel Stat(string label, TextBlock value)
    {
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = label, FontSize = 12 });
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
        _hp.Text = i.Hp is { } hp && i.HpMax is { } hm ? $"{hp:#,0} / {hm:#,0}" : "–";
        _pbHp.Value = i.Hp is { } h && i.HpMax is > 0 ? 100.0 * h / i.HpMax.Value : 0;
        _gold.Text = i.Gold?.ToString("#,0") ?? "–";
        _red.Text = i.Red?.ToString("#,0") ?? "–";
        _blue.Text = i.Blue?.ToString("#,0") ?? "–";
        _note.Text = i.Note;
        _note.IsVisible = i.Note != "";
        _note[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(i.Problem ? "BadText" : "Muted");
        _pbJob.IsVisible = i.Job != null;
        _pbJob.Value = i.Job ?? 0;
    }
}
