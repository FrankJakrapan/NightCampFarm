using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NightCamp.Desktop;

/// <summary>กล่องข้อความ/ถามยืนยันธีมเดียวกับแอป (แทน MessageBox ของ Windows)</summary>
public sealed class AppDialog : Window
{
    MessageBoxResult _result;
    readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 440, Margin = new Thickness(0, 0, 12, 0) };
    readonly TextBlock _glyph = new() { FontWeight = FontWeight.Bold, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _badge = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    readonly TextBlock _body = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 500, MinWidth = 330, FontSize = 15.5, LineHeight = 25 };
    readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 14, 22, 20), Spacing = 10 };

    AppDialog()
    {
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        this.SetResourceReference(Window.BackgroundProperty, "CardBg");
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = 15;
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TitleInk");
        _body.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        _body[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        _glyph[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        _badge.Child = _glyph;
        var title = new Border { Padding = new Thickness(16, 10, 10, 10) };
        title[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("HeaderBg");
        var close = new Button { Content = "✕", Width = 32, Height = 32, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        close.Click += (_, _) => Close();
        var headDock = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        headDock.Children.Add(close);
        headDock.Children.Add(_badge);
        headDock.Children.Add(_title);
        title.Child = headDock;
        title.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { try { BeginMoveDrag(e); } catch { } }
        };

        var scroll = new ScrollViewer { Content = _body, MaxHeight = 470, Margin = new Thickness(22, 18, 14, 4) };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(title, 0); Grid.SetRow(scroll, 1); Grid.SetRow(_buttons, 2);
        grid.Children.Add(title); grid.Children.Add(scroll); grid.Children.Add(_buttons);

        var border = new Border
        {
            Margin = new Thickness(18),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(14),
            Child = grid,
        };
        border[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBg");
        border[!BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBorder");
        Content = border;
    }

    public static MessageBoxResult Show(Window? owner, string message, string title,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult enter = MessageBoxResult.None)
    {
        var d = new AppDialog { Title = title };
        if (owner is not { IsVisible: true }) { d.WindowStartupLocation = WindowStartupLocation.CenterScreen; d.ShowInTaskbar = true; }
        d._title.Text = title;
        d._body.Text = message;

        var kind = icon != MessageBoxImage.None ? icon : buttons == MessageBoxButton.OK ? MessageBoxImage.Information : MessageBoxImage.Question;
        var (glyph, bg, fg) = kind switch
        {
            MessageBoxImage.Error => ("✕", "Danger", "HeaderInk"),
            MessageBoxImage.Warning => ("!", "Warn", "HeaderInk"),
            MessageBoxImage.Question => ("?", "Accent", "AccentFg"),
            _ => ("i", "InfoText", "WindowBg"),
        };
        d._glyph.Text = glyph;
        d._badge[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(bg);
        d._glyph[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(fg);

        (string Text, MessageBoxResult R)[] list = buttons switch
        {
            MessageBoxButton.OKCancel => [("ยกเลิก", MessageBoxResult.Cancel), ("ตกลง", MessageBoxResult.OK)],
            MessageBoxButton.YesNo => [("ไม่", MessageBoxResult.No), ("ใช่", MessageBoxResult.Yes)],
            MessageBoxButton.YesNoCancel => [("ยกเลิก", MessageBoxResult.Cancel), ("ไม่", MessageBoxResult.No), ("ใช่", MessageBoxResult.Yes)],
            _ => [("ตกลง", MessageBoxResult.OK)],
        };
        var cancel = buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel,
        };
        d._result = cancel;
        Button? primary = null;
        foreach (var (text, r) in list)
        {
            bool main = r is MessageBoxResult.OK or MessageBoxResult.Yes;
            var b = new Button { Content = text, MinWidth = 96, Padding = new Thickness(20, 8, 20, 8), FontWeight = FontWeight.SemiBold };
            b[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(main ? "Accent" : "SecondaryBtnBg");
            b[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(main ? "AccentFg" : "SecondaryBtnFg");
            b.Click += (_, _) => { d._result = r; d.Close(); };
            if (enter == MessageBoxResult.None ? main : r == enter) primary = b;
            d._buttons.Children.Add(b);
        }
        d.Opened += (_, _) => (primary ?? d._buttons.Children.OfType<Button>().LastOrDefault())?.Focus();
        d.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { d._result = cancel; d.Close(); }
            else if (e.Key == Key.Enter && primary != null) { d._result = list.First(x => ReferenceEquals(d._buttons.Children.OfType<Button>().FirstOrDefault(b => b.Content as string == x.Text), primary)).R; d.Close(); }
        };
        if (owner is { IsVisible: true }) d.Show(owner); else d.Show();
        while (d.IsVisible) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        return d._result;
    }
}
