using System.Diagnostics;

namespace NightCamp.Desktop;

/// <summary>แจ้งเตือนเดสก์ท็อป: Linux ใช้ notify-send (ถ้ามี), Windows ใช้ WinForms ของแอป WPF เดิม</summary>
public sealed class Tray(Action open) : IDisposable
{
    public event Action? Shown;

    public void Notify(string title, string text, bool warn = true, string iconText = "Night Camp Farm")
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            var psi = new ProcessStartInfo("notify-send") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            psi.ArgumentList.Add("-a"); psi.ArgumentList.Add("Night Camp Farm");
            psi.ArgumentList.Add("-u"); psi.ArgumentList.Add(warn ? "normal" : "low");
            psi.ArgumentList.Add(title); psi.ArgumentList.Add(text);
            var p = Process.Start(psi);
            p?.WaitForExit(2000);
            Shown?.Invoke();
        }
        catch (Exception) { }
    }

    public void Dispose() { }
}
