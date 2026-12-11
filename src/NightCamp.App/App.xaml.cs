using System.Windows;

namespace NightCamp.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // ไอคอน "เล่น Night Camp": เปิดเบราว์เซอร์เกมของแอป (ไม่เปิดหน้าต่างแอป)
        if (e.Args.Contains("--play", StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            base.OnStartup(e);
            _ = PlayAsync();
            return;
        }
        ThemeManager.Apply(ThemeManager.LoadSaved(), save: false);
        base.OnStartup(e);
        new MainWindow().Show();
    }

    async Task PlayAsync()
    {
        var err = await PlayLauncher.RunAsync();
        if (err != null)
            MessageBox.Show("เปิดเกมไม่สำเร็จ: " + err, "Night Camp", MessageBoxButton.OK, MessageBoxImage.Warning);
        Shutdown();
    }
}
