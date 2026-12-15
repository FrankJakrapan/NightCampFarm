using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace NightCamp.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (args.Contains("--play", StringComparer.OrdinalIgnoreCase))
            {
                // ไอคอน "เล่น Night Camp": เปิดเบราว์เซอร์เกมของแอป (ไม่เปิดหน้าต่างแอป)
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () =>
                {
                    var err = await PlayLauncher.RunAsync();
                    if (err != null)
                        AppDialog.Show(null, "เปิดเกมไม่สำเร็จ: " + err, "Night Camp", MessageBoxButton.OK, MessageBoxImage.Warning);
                    desktop.Shutdown();
                });
                base.OnFrameworkInitializationCompleted();
                return;
            }
            ThemeManager.Apply(ThemeManager.LoadSaved(), save: false);
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
