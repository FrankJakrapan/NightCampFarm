using Forms = System.Windows.Forms;

namespace NightCamp.App;

/// <summary>แจ้งเตือนของ Windows (มุมขวาล่าง และในศูนย์การแจ้งเตือน) ผ่านไอคอนข้างนาฬิกา · กดแล้วเปิดแอป</summary>
public sealed class Tray(Action open) : IDisposable
{
    Forms.NotifyIcon? _icon;
    public event Action? Shown;

    public void Notify(string title, string text, bool warn = true, string iconText = "Night Camp Farm")
    {
        if (_icon == null)
        {
            _icon = new Forms.NotifyIcon { Icon = AppIcon(), Visible = true };
            _icon.BalloonTipClicked += (_, _) => open();
            _icon.MouseClick += (_, _) => open();
            _icon.BalloonTipShown += (_, _) => Shown?.Invoke();
        }
        _icon.Text = Cut(iconText, 60);
        // Windows รับหัวข้อไม่เกิน 63 และข้อความไม่เกิน 255 ตัวอักษร
        _icon.ShowBalloonTip(10000, Cut(title, 60), Cut(text, 240), warn ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    static System.Drawing.Icon AppIcon()
    {
        using var s = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/NightCamp.App;component/app.ico")).Stream;
        return new System.Drawing.Icon(s);
    }

    public void Dispose()
    {
        if (_icon is { } i) { i.Visible = false; i.Dispose(); }
        _icon = null;
    }
}
