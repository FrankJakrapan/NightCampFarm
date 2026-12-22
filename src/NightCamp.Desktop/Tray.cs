using System.Diagnostics;

namespace NightCamp.Desktop;

/// <summary>แจ้งเตือนเดสก์ท็อป: macOS ใช้ osascript, Linux ใช้ notify-send (ถ้ามี)</summary>
public sealed class Tray(Action open) : IDisposable
{
    public event Action? Shown;

    public void Notify(string title, string text, bool warn = true, string iconText = "Night Camp Farm")
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add("on run argv\ndisplay notification (item 2 of argv) with title (item 1 of argv)\nend run");
                psi.ArgumentList.Add(title);
                psi.ArgumentList.Add(text);
                var p = Process.Start(psi);
                p?.WaitForExit(2000);
                Shown?.Invoke();
                return;
            }
            var lpsi = new ProcessStartInfo("notify-send") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            lpsi.ArgumentList.Add("-a"); lpsi.ArgumentList.Add("Night Camp Farm");
            lpsi.ArgumentList.Add("-u"); lpsi.ArgumentList.Add(warn ? "normal" : "low");
            lpsi.ArgumentList.Add(title); lpsi.ArgumentList.Add(text);
            var lp = Process.Start(lpsi);
            lp?.WaitForExit(2000);
            Shown?.Invoke();
        }
        catch (Exception) { }
    }

    public void Dispose() { }
}
