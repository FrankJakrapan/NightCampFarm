using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;

namespace NightCamp.Desktop;

public enum MessageBoxButton { OK, OKCancel, YesNo, YesNoCancel }
public enum MessageBoxImage { None, Information, Warning, Question, Error }
public enum MessageBoxResult { None, OK, Cancel, Yes, No }

public static class UiExtensions
{
    sealed class EmptyServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
    static readonly EmptyServices Services = new();

    public static void SetResourceReference<T>(this StyledElement o, AvaloniaProperty<T> prop, string key) =>
        o.Bind(prop, Dynamic(key));

    public static IBinding Dynamic(string key) =>
        (IBinding)new DynamicResourceExtension(key).ProvideValue(Services);

    public static void AddClass(this Control c, string cls) => c.Classes.Add(cls);
}

public static class ResourceHelpers
{
    public static object FindResource(this StyledElement o, object key) =>
        o.TryGetResource(key, null, out var v) && v != null ? v : throw new KeyNotFoundException("Resource not found: " + key);

    public static Control? FindNamed(this StyledElement root, string name) =>
        root.GetLogicalDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
}

public static class PlatformHelpers
{
    public static void OpenFolder(string dir)
    {
        try
        {
            var psi = OperatingSystem.IsWindows()
                ? new System.Diagnostics.ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }
                : OperatingSystem.IsMacOS()
                    ? new System.Diagnostics.ProcessStartInfo("open", dir) { UseShellExecute = false }
                    : new System.Diagnostics.ProcessStartInfo("xdg-open", dir) { UseShellExecute = false };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception) { }
    }
}
