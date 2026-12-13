using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NightCamp.App;

/// <summary>เปิดแอปหลายชุดพร้อมกัน (โฟลเดอร์ละไอดี): ชื่อของชุด และคีย์ลัดหยุดที่หยุดทุกชุด</summary>
public partial class MainWindow
{
    const int HotkeyId = 0x4E43;
    const uint ModAlt = 0x1, ModCtrl = 0x2, VkS = 0x53;
    static readonly IntPtr Broadcast = 0xffff;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static readonly uint StopAllMsg = RegisterWindowMessage("NightCampFarm.StopAll");
    bool _hasHotkey;

    /// <summary>ชื่อเริ่มต้นที่ตัวติดตั้งวางไว้ให้ชุดที่สอง (instance.txt ข้างตัวแอป) · ใช้ตอนสร้างการตั้งค่าครั้งแรกเท่านั้น</summary>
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
        InstanceTag.Visibility = _settings.InstanceName is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>แอปชุดอื่นที่เปิดอยู่ก่อนชุดนี้มีกี่ชุด</summary>
    static int OlderInstances()
    {
        using var me = Process.GetCurrentProcess();
        int n = 0;
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            using (p)
                try { if (p.Id != me.Id && (p.StartTime, p.Id).CompareTo((me.StartTime, me.Id)) < 0) n++; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return n;
    }

    void RegisterStopHotkey()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (!TryHotkey() && OlderInstances() == 0)
            AddLogLine("คีย์ลัด Ctrl+Alt+S มีโปรแกรมอื่นใช้อยู่ ใช้ปุ่ม ■ หยุด แทน");
        HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == 0x0312 && wParam.ToInt32() == HotkeyId)
            {
                // Windows ให้คีย์ลัดกับแอปได้ชุดเดียว: ชุดที่ได้ไปบอกทุกชุดให้หยุดด้วย
                handled = true;
                PostMessage(Broadcast, StopAllMsg, h, IntPtr.Zero);
                _ = StopAsync("คีย์ลัดหยุดทันที");
            }
            else if (StopAllMsg != 0 && (uint)msg == StopAllMsg && wParam != h) _ = StopAsync("คีย์ลัดหยุดทันที");
            else if (CloseForUpdateMsg != 0 && (uint)msg == CloseForUpdateMsg) Dispatcher.BeginInvoke(() => CloseForUpdate(wParam, lParam));
            return IntPtr.Zero;
        });
        Closed += (_, _) => { if (_hasHotkey) UnregisterHotKey(h, HotkeyId); };
    }

    /// <summary>ชุดที่ถือคีย์ลัดปิดไปแล้ว ชุดที่เหลือรับต่อ (ลองซ้ำเรื่อย ๆ จนได้)</summary>
    bool TryHotkey()
    {
        if (!_hasHotkey && new WindowInteropHelper(this).Handle is var h && h != IntPtr.Zero) _hasHotkey = RegisterHotKey(h, HotkeyId, ModCtrl | ModAlt, VkS);
        return _hasHotkey;
    }
}
