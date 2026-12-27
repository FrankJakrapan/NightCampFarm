using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>Simple readable pop-up for the "?" buttons.</summary>
public sealed class HelpWindow : Window
{
    public HelpWindow(string title, string body, IReadOnlyList<GuideStep>? steps = null)
    {
        Title = title;
        Width = steps == null ? 620 : 720;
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
        panel.Children.Add(new ScrollViewer { MaxHeight = 540, Content = steps == null ? text : Guide(steps, text) });
        panel.Children.Add(close);
        Content = panel;
    }

    /// <summary>คู่มือทีละขั้นพร้อมรูป แล้วตามด้วยรายละเอียด</summary>
    static StackPanel Guide(IReadOnlyList<GuideStep> steps, TextBlock detail)
    {
        var all = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        TextBlock Head(string t)
        {
            var h = new TextBlock { Text = t, FontSize = 17, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 8) };
            h[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
            return h;
        }
        foreach (var s in steps)
        {
            all.Children.Add(Head(s.Title));
            using var png = ClearGuide.Picture(s.Image, ThemeManager.Current == "light");
            var bmp = new Avalonia.Media.Imaging.Bitmap(png);
            var pic = new Image { Source = bmp, Width = Math.Min(620, bmp.PixelSize.Width / 1.6), Stretch = Stretch.Uniform };
            var frame = new Border { Child = pic, Padding = new Thickness(10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
            frame[!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBorder"); frame[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("CardBg");
            all.Children.Add(frame);
            var t = new TextBlock { Text = s.Text, TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 25, Margin = new Thickness(0, 0, 0, 26) };
            t[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ink");
            all.Children.Add(t);
        }
        all.Children.Add(Head("รายละเอียด"));
        all.Children.Add(detail);
        return all;
    }
}
