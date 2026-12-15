using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NightCamp.Desktop;

/// <summary>Simple readable pop-up for the "?" buttons.</summary>
public sealed class HelpWindow : Window
{
    public HelpWindow(string title, string body)
    {
        Title = title;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        FontSize = 15;
        this[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBg");
        var close = new Button
        {
            Content = "เข้าใจแล้ว", Padding = new Thickness(22, 8, 22, 8), HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0), FontWeight = FontWeight.SemiBold,
        };
        close[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Accent");
        close[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("AccentFg");
        close.Click += (_, _) => Close();
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 0 };
        var head = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 12) };
        head[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        panel.Children.Add(head);
        var text = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 16, LineHeight = 27 };
        text[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
        panel.Children.Add(new ScrollViewer { MaxHeight = 540, Content = text });
        panel.Children.Add(close);
        Content = panel;
    }
}
