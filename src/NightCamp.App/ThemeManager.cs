using System.IO;
using System.Text.Json;
using System.Windows;

namespace NightCamp.App;

/// <summary>สลับธีมสว่าง/มืดทั้งแอป และจำไว้ใน data\ui.json (แยกจาก settings.json ของระบบฟาร์ม)</summary>
public static class ThemeManager
{
    static readonly string UiPath = Path.Combine(AppContext.BaseDirectory, "data", "ui.json");
    public static string Current { get; private set; } = "dark";
    public static event Action? Changed;

    sealed class UiPrefs { public string Theme { get; set; } = "dark"; }

    public static string LoadSaved()
    {
        try
        {
            if (File.Exists(UiPath) && JsonSerializer.Deserialize<UiPrefs>(File.ReadAllText(UiPath)) is { } p)
                return p.Theme == "light" ? "light" : "dark";
        }
        catch (Exception) { }
        return "dark"; // ยังไม่เคยเลือก = มืด
    }

    static bool IsOurs(ResourceDictionary d) =>
        d.Source?.OriginalString is { } src && !src.Contains("Fluent", StringComparison.OrdinalIgnoreCase)
        && (src.EndsWith("/Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase) || src.EndsWith("/Themes/Light.xaml", StringComparison.OrdinalIgnoreCase));

    public static void Apply(string theme, bool save)
    {
        theme = theme == "light" ? "light" : "dark";
        var app = Application.Current;
#pragma warning disable WPF0001 // Fluent ThemeMode: ทำให้ Dropdown กรอบโฟกัส และ scrollbar เปลี่ยนตามธีม
        app.ThemeMode = theme == "light" ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{(theme == "light" ? "Light" : "Dark")}.xaml") };
        var merged = app.Resources.MergedDictionaries;
        // เอาเฉพาะชุดสีของแอปออก (ชุด Fluent ของ WPF ก็อยู่ใต้ /Themes/ เหมือนกัน ห้ามลบ)
        foreach (var old in merged.Where(IsOurs).ToList()) merged.Remove(old);
        merged.Add(dict);
        Current = theme;
        if (save)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UiPath)!);
                File.WriteAllText(UiPath, JsonSerializer.Serialize(new UiPrefs { Theme = theme }));
            }
            catch (IOException) { }
        }
        Changed?.Invoke();
    }
}
