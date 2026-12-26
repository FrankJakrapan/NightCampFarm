using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>สลับธีมสว่าง/มืด และปรับธีม 2 สีทั้งแอป พร้อมจำไว้ใน data\ui.json (แยกจาก settings.json ของระบบฟาร์ม)</summary>
public static class ThemeManager
{
    static readonly string UiPath = Path.Combine(AppContext.BaseDirectory, "data", "ui.json");
    const string CustomDictTag = "NightCampCustomTheme";

    public static string Current { get; private set; } = "dark";
    public static string BaseHex { get; private set; } = ThemePalette.DefaultDarkBase;
    public static string AccentHex { get; private set; } = ThemePalette.DefaultDarkAccent;
    public static bool IsCustom { get; private set; }
    public static event Action? Changed;

    sealed class UiPrefs
    {
        public string Theme { get; set; } = "dark";
        public string? BaseColor { get; set; }
        public string? AccentColor { get; set; }
    }

    public static (string Theme, string BaseHex, string AccentHex) LoadSavedSpec()
    {
        try
        {
            if (File.Exists(UiPath) && JsonSerializer.Deserialize<UiPrefs>(File.ReadAllText(UiPath)) is { } p)
            {
                if (p.Theme == "custom" && ThemePalette.TryParseHex(p.BaseColor, out var b) && ThemePalette.TryParseHex(p.AccentColor, out var a))
                    return ("custom", b.Hex, a.Hex);
                return p.Theme == "light"
                    ? ("light", ThemePalette.DefaultLightBase, ThemePalette.DefaultLightAccent)
                    : ("dark", ThemePalette.DefaultDarkBase, ThemePalette.DefaultDarkAccent);
            }
        }
        catch (Exception) { }
        return ("dark", ThemePalette.DefaultDarkBase, ThemePalette.DefaultDarkAccent);
    }

    public static string LoadSaved() => LoadSavedSpec().Theme == "light" ? "light" : "dark";

    public static void ApplySaved()
    {
        var (theme, baseHex, accentHex) = LoadSavedSpec();
        if (theme == "custom") ApplyCustom(baseHex, accentHex, save: false);
        else Apply(theme, save: false);
    }

    static bool IsOurs(ResourceDictionary d) =>
        d.Contains(CustomDictTag)
        || (d.Source?.OriginalString is { } src && !src.Contains("Fluent", StringComparison.OrdinalIgnoreCase)
            && (src.EndsWith("/Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase) || src.EndsWith("/Themes/Light.xaml", StringComparison.OrdinalIgnoreCase)));

    public static void Apply(string theme, bool save)
    {
        bool light = theme == "light";
        ApplyInternal(
            light ? "light" : "dark",
            light ? ThemePalette.DefaultLightBase : ThemePalette.DefaultDarkBase,
            light ? ThemePalette.DefaultLightAccent : ThemePalette.DefaultDarkAccent,
            custom: false,
            save: save);
    }

    public static void ApplyCustom(string baseHex, string accentHex, bool save)
    {
        string b = ThemePalette.NormalizeHex(baseHex, BaseHex);
        string a = ThemePalette.NormalizeHex(accentHex, AccentHex);
        bool isDefaultDark = b == ThemePalette.DefaultDarkBase && a == ThemePalette.DefaultDarkAccent;
        bool isDefaultLight = b == ThemePalette.DefaultLightBase && a == ThemePalette.DefaultLightAccent;
        if (isDefaultDark) Apply("dark", save);
        else if (isDefaultLight) Apply("light", save);
        else ApplyInternal("custom", b, a, custom: true, save: save);
    }

    static void ApplyInternal(string modeTag, string baseHex, string accentHex, bool custom, bool save)
    {
        bool light = ThemePalette.TryParseHex(baseHex, out var bRgb) ? ThemePalette.IsLight(bRgb) : modeTag == "light";
        var app = Application.Current;
#pragma warning disable WPF0001 // Fluent ThemeMode: ทำให้ Dropdown กรอบโฟกัส และ scrollbar เปลี่ยนตามธีม
        app.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        var merged = app.Resources.MergedDictionaries;
        foreach (var old in merged.Where(IsOurs).ToList()) merged.Remove(old);
        // โหลดชุดสีหลักของธีมสว่าง/มืดเป็นฐานก่อน แล้วทับเฉพาะจุดที่คำนวณจาก 2 สี
        merged.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{(light ? "Light" : "Dark")}.xaml") });

        if (custom)
        {
            var ov = new ResourceDictionary { [CustomDictTag] = true };
            foreach (var (key, hex) in ThemePalette.Build(baseHex, accentHex))
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                brush.Freeze();
                ov[key] = brush;
            }
            merged.Add(ov);
        }

        Current = light ? "light" : "dark";
        BaseHex = baseHex;
        AccentHex = accentHex;
        IsCustom = custom;

        if (save)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UiPath)!);
                File.WriteAllText(UiPath, JsonSerializer.Serialize(new UiPrefs
                {
                    Theme = custom ? "custom" : Current,
                    BaseColor = baseHex,
                    AccentColor = accentHex,
                }));
            }
            catch (IOException) { }
        }
        Changed?.Invoke();
    }
}
