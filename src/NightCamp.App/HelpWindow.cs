using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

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
            Content = steps == null ? text : Guide(steps, text),
        });
        panel.Children.Add(close);
        Content = panel;
    }

    /// <summary>คู่มือทีละขั้นพร้อมรูป แล้วตามด้วยรายละเอียด</summary>
    static StackPanel Guide(IReadOnlyList<GuideStep> steps, TextBlock detail)
    {
        var all = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        TextBlock Head(string t)
        {
            var h = new TextBlock { Text = t, FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            h.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            return h;
        }
        foreach (var s in steps)
        {
            all.Children.Add(Head(s.Title));
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            using (var png = ClearGuide.Picture(s.Image, ThemeManager.Current == "light")) { bmp.BeginInit(); bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bmp.StreamSource = png; bmp.EndInit(); }
            var pic = new Image { Source = bmp, Width = Math.Min(620, bmp.PixelWidth / 1.6), Stretch = Stretch.Uniform };
            var frame = new Border { Child = pic, Padding = new Thickness(10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
            frame.SetResourceReference(Border.BorderBrushProperty, "CardBorder"); frame.SetResourceReference(Border.BackgroundProperty, "CardBg");
            all.Children.Add(frame);
            var t = new TextBlock { Text = s.Text, TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 25, Margin = new Thickness(0, 0, 0, 26) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            all.Children.Add(t);
        }
        all.Children.Add(Head("รายละเอียด"));
        all.Children.Add(detail);
        return all;
    }
}
