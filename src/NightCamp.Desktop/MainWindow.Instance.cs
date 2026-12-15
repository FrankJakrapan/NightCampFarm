using System.Diagnostics;
using System.IO;

namespace NightCamp.Desktop;

/// <summary>เปิดแอปหลายชุดพร้อมกัน (โฟลเดอร์ละไอดี): ชื่อของชุด และคีย์ลัดหยุด</summary>
public partial class MainWindow
{
    /// <summary>ชื่อเริ่มต้นที่ตัวติดตั้งวางไว้ให้ชุดที่สอง (instance.txt ข้างตัวแอป)</summary>
    internal static string InstalledName()
    {
        try
        {
            var name = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "instance.txt")).FirstOrDefault()?.Trim() ?? "";
            return name.Length <= 24 ? name : name[..24];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>"ชื่อชุด · ข้อความ" · ไม่ได้ตั้งชื่อไว้ = ข้อความเดิม</summary>
    string Named(string text) => _settings.InstanceName is { Length: > 0 } n ? $"{n} · {text}" : text;

    /// <summary>ชื่อชุดที่หัวหน้าต่าง (ขึ้นที่แถบงานด้วย) และแถบบนของแอป · เลขเวอร์ชันตั้งที่ Directory.Build.props</summary>
    void ShowInstanceName()
    {
        var ver = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        Title = Named(ver == null ? "Night Camp Farm" : $"Night Camp Farm {ver.ToString(3)}");
        TxtInstance.Text = _settings.InstanceName;
        InstanceTag.IsVisible = _settings.InstanceName is { Length: > 0 };
    }

    /// <summary>แอปชุดอื่นที่เปิดอยู่ก่อนชุดนี้มีกี่ชุด</summary>
    static int OlderInstances()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            int n = 0;
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
                using (p)
                    try { if (p.Id != me.Id && (p.StartTime, p.Id).CompareTo((me.StartTime, me.Id)) < 0) n++; }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return n;
        }
        catch (Exception) { return 0; }
    }

    void RegisterStopHotkey()
    {
        // Global hotkey is only wired up on Windows; Linux users use the Stop button / Ctrl+C in CLI.
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var top = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (top != IntPtr.Zero && RegisterHotKeyWin(top, HotkeyId, ModCtrl | ModAlt, VkS)) _hasHotkey = true;
            else AddLogLine("คีย์ลัด Ctrl+Alt+S ใช้ไม่ได้ในระบบนี้ · ใช้ปุ่ม ■ หยุด แทน");
        }
        catch (Exception) { }
    }

    const int HotkeyId = 0x4E43;
    const uint ModAlt = 0x1, ModCtrl = 0x2, VkS = 0x53;
    bool _hasHotkey;
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "RegisterHotKey")] static extern bool RegisterHotKeyWin(IntPtr hWnd, int id, uint mods, uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "UnregisterHotKey")] static extern bool UnregisterHotKeyWin(IntPtr hWnd, int id);
}
