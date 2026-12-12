using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NightCamp.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // ช่องพิมพ์ของธีม Fluent มีปุ่ม ✕ ล้างข้อความโผล่ตอนกดเข้าช่อง: ช่องตัวเลขแคบ ๆ โดนปุ่มบังจนไม่เห็นตัวเลข · ปิดทุกช่อง
        // (ทำตอนช่องโหลด และตอนกดเข้าช่อง เผื่อเปลี่ยนธีมแล้วช่องได้หน้าตาใหม่)
        EventManager.RegisterClassHandler(typeof(TextBox), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => HideClearButton((TextBox)s)));
        EventManager.RegisterClassHandler(typeof(TextBox), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, _) => HideClearButton((TextBox)s)));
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

    static void HideClearButton(TextBox t)
    {
        t.ApplyTemplate();
        if (t.Template?.FindName("DeleteButton", t) is UIElement b && b.Visibility != Visibility.Collapsed) b.Visibility = Visibility.Collapsed;
    }

    async Task PlayAsync()
    {
        var err = await PlayLauncher.RunAsync();
        if (err != null)
            AppDialog.Show(null, "เปิดเกมไม่สำเร็จ: " + err, "Night Camp", MessageBoxButton.OK, MessageBoxImage.Warning);
        Shutdown();
    }
}
