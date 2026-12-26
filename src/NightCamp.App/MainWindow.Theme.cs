using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>หมวด "สีแอป" ในหน้าตั้งค่า: ปรับ 2 สีหลักของแอป (สีพื้นหลัง + สีเน้น) ได้อิสระ พร้อมคู่สีแนะนำและตัวเลือกสีเต็มรูปแบบ</summary>
public partial class MainWindow
{
    bool _themeUiSyncing;

    void SetupThemeUi()
    {
        BuildThemeSwatches();
        ThemeManager.Changed += SyncThemePanel;
        Closed += (_, _) => ThemeManager.Changed -= SyncThemePanel;
        SyncThemePanel();
    }

    void BuildThemeSwatches()
    {
        WrapThemePresets.Children.Clear();
        foreach (var preset in ThemePalette.Presets)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            dots.Children.Add(ColorDot(preset.BaseHex, 14));
            dots.Children.Add(ColorDot(preset.AccentHex, 14, new Thickness(-4, 0, 0, 0)));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(dots);
            row.Children.Add(new TextBlock { Text = preset.Name, VerticalAlignment = VerticalAlignment.Center });

            var btn = new Button
            {
                Content = row,
                Style = (Style)FindResource("Btn2"),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 8),
                ToolTip = $"พื้นหลัง {preset.BaseHex} · สีเน้น {preset.AccentHex}",
            };
            var p = preset;
            btn.Click += (_, _) => ThemeManager.ApplyCustom(p.BaseHex, p.AccentHex, save: true);
            WrapThemePresets.Children.Add(btn);
        }

        FillSwatches(WrapBaseSwatches, ThemePalette.BaseSwatches, hex => ThemeManager.ApplyCustom(hex, ThemeManager.AccentHex, save: true));
        FillSwatches(WrapAccentSwatches, ThemePalette.AccentSwatches, hex => ThemeManager.ApplyCustom(ThemeManager.BaseHex, hex, save: true));
    }

    void FillSwatches(Panel panel, IReadOnlyList<(string Name, string Hex)> swatches, Action<string> pick)
    {
        panel.Children.Clear();
        foreach (var (name, hex) in swatches)
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(ColorDot(hex, 15, new Thickness(0, 0, 6, 0)));
            chip.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var btn = new Button
            {
                Content = chip,
                Style = (Style)FindResource("Btn2"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = hex,
            };
            var h = hex;
            btn.Click += (_, _) => pick(h);
            panel.Children.Add(btn);
        }
    }

    static Border ColorDot(string hex, double size, Thickness? margin = null)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = new SolidColorBrush(c),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            BorderThickness = new Thickness(1.2),
            Margin = margin ?? default,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    void SyncThemePanel()
    {
        _themeUiSyncing = true;
        try
        {
            if (ThemePalette.TryParseHex(ThemeManager.BaseHex, out var b))
            {
                PreviewBaseColor.Background = new SolidColorBrush(Color.FromRgb(b.R, b.G, b.B));
                if (TbBaseColor.Text != ThemeManager.BaseHex) TbBaseColor.Text = ThemeManager.BaseHex;
            }
            if (ThemePalette.TryParseHex(ThemeManager.AccentHex, out var a))
            {
                PreviewAccentColor.Background = new SolidColorBrush(Color.FromRgb(a.R, a.G, a.B));
                if (TbAccentColor.Text != ThemeManager.AccentHex) TbAccentColor.Text = ThemeManager.AccentHex;
            }
            TxtThemeModeNow.Text = ThemeManager.IsCustom
                ? $"กำลังใช้ธีมปรับเอง ({(ThemeManager.Current == "light" ? "โทนสว่าง" : "โทนมืด")}) · พื้นหลัง {ThemeManager.BaseHex} + สีเน้น {ThemeManager.AccentHex}"
                : ThemeManager.Current == "light"
                    ? $"กำลังใช้โทนสว่างเริ่มต้น · พื้นหลัง {ThemeManager.BaseHex} + สีเน้น {ThemeManager.AccentHex}"
                    : $"กำลังใช้โทนมืดเริ่มต้น · พื้นหลัง {ThemeManager.BaseHex} + สีเน้น {ThemeManager.AccentHex}";
            if (NavTheme != null)
                NavTheme.Text = $"{ThemeManager.BaseHex} + {ThemeManager.AccentHex}";
        }
        finally
        {
            _themeUiSyncing = false;
        }
    }

    void BaseColorText_Changed(object sender, TextChangedEventArgs e)
    {
        if (_themeUiSyncing || !ThemePalette.TryParseHex(TbBaseColor.Text, out var rgb)) return;
        ThemeManager.ApplyCustom(rgb.Hex, ThemeManager.AccentHex, save: true);
    }

    void AccentColorText_Changed(object sender, TextChangedEventArgs e)
    {
        if (_themeUiSyncing || !ThemePalette.TryParseHex(TbAccentColor.Text, out var rgb)) return;
        ThemeManager.ApplyCustom(ThemeManager.BaseHex, rgb.Hex, save: true);
    }

    void PickBaseColor_Click(object sender, RoutedEventArgs e)
    {
        if (OpenSystemColorPicker(ThemeManager.BaseHex) is { } hex)
            ThemeManager.ApplyCustom(hex, ThemeManager.AccentHex, save: true);
    }

    void PickAccentColor_Click(object sender, RoutedEventArgs e)
    {
        if (OpenSystemColorPicker(ThemeManager.AccentHex) is { } hex)
            ThemeManager.ApplyCustom(ThemeManager.BaseHex, hex, save: true);
    }

    void SwapThemeColors_Click(object sender, RoutedEventArgs e) =>
        ThemeManager.ApplyCustom(ThemeManager.AccentHex, ThemeManager.BaseHex, save: true);

    void ResetDarkTheme_Click(object sender, RoutedEventArgs e) => ThemeManager.Apply("dark", save: true);
    void ResetLightTheme_Click(object sender, RoutedEventArgs e) => ThemeManager.Apply("light", save: true);

    static string? OpenSystemColorPicker(string currentHex)
    {
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true };
        if (ThemePalette.TryParseHex(currentHex, out var c))
            dlg.Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK
            ? $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}"
            : null;
    }
}
