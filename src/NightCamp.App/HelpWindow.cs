using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NightCamp.App;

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
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Leelawadee UI, Segoe UI");
        SetResourceReference(BackgroundProperty, "CardBg");
        var close = new Button
        {
            Content = "เข้าใจแล้ว", Padding = new Thickness(22, 8, 22, 8), HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0), IsDefault = true, IsCancel = true, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, BorderThickness = new Thickness(0),
        };
        close.SetResourceReference(BackgroundProperty, "Accent");
        close.SetResourceReference(ForegroundProperty, "AccentFg");
        close.Click += (_, _) => Close();
        var panel = new StackPanel { Margin = new Thickness(22) };
        var head = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        panel.Children.Add(head);
        var text = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 16, LineHeight = 27 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        panel.Children.Add(new ScrollViewer
        {
            MaxHeight = 540, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = text,
        });
        panel.Children.Add(close);
        Content = panel;
    }
}
