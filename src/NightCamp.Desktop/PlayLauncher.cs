using System.IO;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>
/// เปิดหน้าต่างเบราว์เซอร์เกมของแอป (โปรไฟล์ + พอร์ตเดียวกับที่แอปใช้ฟาร์ม) ให้ผู้ใช้เล่นเอง
/// เปิดอยู่แล้ว = ดึงแท็บเกมขึ้นมาหน้าสุด ไม่เปิดซ้ำ · กดเริ่มฟาร์มทีหลังแอปเกาะหน้าต่างนี้ต่อเลย
/// </summary>
static class PlayLauncher
{
    public static async Task<string?> RunAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        try
        {
            Directory.CreateDirectory(MainWindow.Root);
            var s = AppSettings.Load(MainWindow.SettingsPath);
            if (!File.Exists(MainWindow.SettingsPath))
            {
                s.CdpPort = EdgeLauncher.PickFreePort(MainWindow.PortSeed());
                s.InstanceName = MainWindow.InstalledName();
                s.EdgePath = MainWindow.DefaultBrowserPath();
                s.Save(MainWindow.SettingsPath);
                File.WriteAllText(MainWindow.FirstRunMarker, "");
            }
            else if (await EdgeLauncher.EnsureOwnPortAsync(s, MainWindow.ResolveProfileDir(s), MainWindow.PortSeed(), ct))
                s.Save(MainWindow.SettingsPath);
            if (!File.Exists(s.EdgePath)) s.EdgePath = MainWindow.DefaultBrowserPath();
            await EdgeLauncher.EnsureStartedAsync(s.EdgePath, s.CdpPort, MainWindow.ResolveProfileDir(s), s.GameUrl, s.BrowserGpu, ct);
            var tab = await EdgeLauncher.FindGameTabAsync(s.CdpPort, s.GameUrl, ct);
            await EdgeLauncher.ActivateAsync(s.CdpPort, tab, ct);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
