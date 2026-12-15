using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;

namespace NightCamp.Desktop;

/// <summary>สลับธีมสว่าง/มืดทั้งแอป และจำไว้ใน data/ui.json (แยกจาก settings.json ของระบบฟาร์ม)</summary>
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
        return "dark";
    }

    static bool IsOurs(IResourceProvider d) =>
        d is ResourceInclude ri && ri.Source?.ToString().Contains("NightCamp.Desktop/Themes/", StringComparison.OrdinalIgnoreCase) == true;

    public static void Apply(string theme, bool save)
    {
        theme = theme == "light" ? "light" : "dark";
        var app = Application.Current;
        if (app != null)
        {
            app.RequestedThemeVariant = theme == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
            var merged = app.Resources.MergedDictionaries;
            foreach (var old in merged.Where(IsOurs).ToList()) merged.Remove(old);
            merged.Add(new ResourceInclude((Uri?)null)
            {
                Source = new Uri($"avares://NightCamp.Desktop/Themes/{(theme == "light" ? "Light" : "Dark")}.axaml"),
            });
        }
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
