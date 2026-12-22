using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แถบ "มีเวอร์ชันใหม่": เช็กจาก GitHub Releases · กดอัปเดต = โหลดตัวติดตั้ง ตรวจไฟล์ ปิดทุกชุดที่ลงคู่กัน ลงทับ แล้วเปิดกลับมา (ไม่อัปเดตเองถ้าไม่กด)</summary>
public partial class MainWindow
{
    static string UpdateDir => Path.Combine(Root, "update"); // ไม่ใช่ค่าคงที่: Root อยู่อีกไฟล์ อาจยังไม่ถูกตั้งตอนนั้น
    static readonly uint CloseForUpdateMsg = RegisterWindowMessage("NightCampFarm.CloseForUpdate");

    readonly HttpClient _updHttp = Updates.NewClient();
    /// <summary>ที่ที่ตัวติดตั้งลงไว้ · null = ก๊อปไฟล์มาเอง กดแล้วพาไปหน้าดาวน์โหลดแทน</summary>
    readonly string? _installDir = Updates.InstallDir(AppContext.BaseDirectory);
    ReleaseInfo? _newRelease;
    CancellationTokenSource? _download;
    bool _updating;

    static Version AppVersion => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);

    void SetupUpdates()
    {
        var ver = AppVersion.ToString(3);
        TxtVersion.Text = $"ใช้อยู่: {ver}";
        BtnVersion.Content = $"v{ver}";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        timer.Tick += async (_, _) => await CheckUpdateAsync(asked: false);
        Loaded += async (_, _) =>
        {
            timer.Start();
            if (Environment.GetCommandLineArgs().Contains("--updated")) SayUpdate($"✔ อัปเดตเป็นเวอร์ชัน {AppVersion.ToString(3)} แล้ว");
            await Task.Delay(TimeSpan.FromSeconds(4)); // ตัวติดตั้งที่เพิ่งเปิดแอปกลับมาอาจยังไม่ปิดตัว
            DeleteDownloads();
            if (!_closing) await CheckUpdateAsync(asked: false);
        };
        Closed += (_, _) => { timer.Stop(); _download?.Cancel(); };
    }

    static void DeleteDownloads()
    {
        try { if (Directory.Exists(UpdateDir)) Directory.Delete(UpdateDir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>asked = กดเช็กเอง: บอกผลทุกกรณี · เช็กเองเบื้องหลัง: เงียบถ้าเน็ตไม่ได้หรือไม่มีของใหม่</summary>
    async Task CheckUpdateAsync(bool asked)
    {
        if (_updating) return;
        var ver = AppVersion.ToString(3);
        if (asked) BtnVersion.IsEnabled = false;
        try
        {
            if (asked)
            {
                TxtUpdateCheck.Text = "กำลังเช็ก...";
                BtnVersion.Content = $"v{ver} · กำลังเช็ก...";
            }
            var rel = await Updates.LatestAsync(_updHttp, CancellationToken.None);
            if (_updating) return;
            bool newer = rel != null && Updates.IsNewer(rel.Version, AppVersion);
            TxtUpdateCheck.Text = newer ? $"มีเวอร์ชัน {rel!.Version} ให้อัปเดต ดูที่แถบบนสุด" : $"เป็นเวอร์ชันล่าสุดแล้ว (เช็กเมื่อ {DateTime.Now:HH:mm} น.)";
            BtnVersion.Content = newer ? $"v{ver} · มี v{rel!.Version} ⬆" : $"v{ver} ✓";
            BtnVersion.ToolTip = TxtUpdateCheck.Text;
            if (!newer || (!asked && rel!.Version == _newRelease?.Version)) return; // กดไว้ทีหลังแล้ว ไม่เด้งซ้ำจนกว่าจะเปิดแอปใหม่
            _newRelease = rel;
            OfferUpdate();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (asked)
            {
                TxtUpdateCheck.Text = "เช็กไม่ได้ ลองเช็กอินเทอร์เน็ตแล้วกดใหม่";
                BtnVersion.Content = $"v{ver} !";
                BtnVersion.ToolTip = TxtUpdateCheck.Text;
            }
        }
        finally
        {
            if (asked) BtnVersion.IsEnabled = true;
        }
    }

    void OfferUpdate()
    {
        var r = _newRelease!;
        SayUpdate($"⬆ มีเวอร์ชัน {r.Version}" + (r.Topic.Length > 0 ? " · " + r.Topic : ""));
        BtnUpdNotes.Visibility = BtnUpdGo.Visibility = Visibility.Visible;
        BtnUpdGo.Content = _installDir != null && r.CanInstall ? "อัปเดต" : "ไปหน้าดาวน์โหลด";
        BtnUpdLater.Content = "ไว้ทีหลัง";
    }

    void SayUpdate(string text)
    {
        TxtUpdate.Text = text;
        TxtUpdate.ToolTip = text;
        BtnUpdNotes.Visibility = BtnUpdGo.Visibility = Visibility.Collapsed;
        BtnUpdLater.Content = "ปิด";
        BtnUpdLater.Visibility = Visibility.Visible;
        UpdateBar.Visibility = Visibility.Visible;
    }

    async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync(asked: true);

    void UpdateNotes_Click(object sender, RoutedEventArgs e)
    {
        if (_newRelease is not { } r) return;
        var notes = r.Notes.Replace("### ", "").Replace("**", "");
        new HelpWindow($"มีอะไรใหม่ใน {r.Version}", notes.Length > 0 ? notes : r.Topic) { Owner = this }.ShowDialog();
    }

    void UpdateLater_Click(object sender, RoutedEventArgs e)
    {
        if (_download != null) { _download.Cancel(); return; }
        UpdateBar.Visibility = Visibility.Collapsed;
    }

    async void UpdateGo_Click(object sender, RoutedEventArgs e)
    {
        if (_updating || _newRelease is not { } rel) return;
        if (_installDir == null || !rel.CanInstall)
        {
            try { Process.Start(new ProcessStartInfo(rel.PageUrl) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { SayUpdate("เปิดเบราว์เซอร์ไม่ได้ · โหลดเองที่ " + rel.PageUrl); }
            return;
        }
        var warn = new List<string>();
        if (_runner?.Running == true || _errand != null) warn.Add("- หยุดฟาร์มและงานที่ทำอยู่ (เปิดกลับมาแล้วต้องกดเริ่มฟาร์มเอง)");
        if (CopiesInstalledHere().Count > 0) warn.Add("- แอปอีกชุดที่เปิดอยู่จะหยุดและปิดด้วย แล้วเปิดกลับมาให้");
        if (_dirty) warn.Add("- การตั้งค่าที่ยังไม่ได้กดบันทึกจะหาย");
        if (warn.Count > 0 && AppDialog.Show(this, $"อัปเดตเป็น {rel.Version} เลยไหม\n\nตอนอัปเดต:\n" + string.Join('\n', warn), "อัปเดตแอป", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (_updating || _closing) return;

        _updating = true;
        _download = new CancellationTokenSource();
        try
        {
            SayUpdate($"กำลังโหลดเวอร์ชัน {rel.Version}...");
            BtnUpdLater.Content = "ยกเลิก";
            int shown = -1;
            var progress = new Progress<int>(p => { if (_download != null) TxtUpdate.Text = $"กำลังโหลดเวอร์ชัน {rel.Version} · {p}% จาก {rel.Size / 1048576} MB"; });
            var setup = await Task.Run(() => Updates.DownloadAsync(_updHttp, rel, UpdateDir, p =>
            {
                if ((int)p != shown) ((IProgress<int>)progress).Report(shown = (int)p);
            }, _download.Token));
            _download = null;
            if (_closing) return;
            await InstallAsync(setup);
        }
        catch (OperationCanceledException) { if (!_closing) OfferUpdate(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            OfferUpdate();
            TxtUpdate.Text = "อัปเดตไม่สำเร็จ: " + (ex is HttpRequestException ? "โหลดไฟล์ไม่ได้ ลองเช็กอินเทอร์เน็ต" : ex.Message);
            TxtUpdate.ToolTip = TxtUpdate.Text;
            BtnUpdGo.Content = "ลองใหม่";
        }
        finally { _download = null; _updating = false; }
    }

    /// <summary>ปิดทุกชุดให้เรียบร้อยก่อน (หยุดฟาร์ม ปล่อยปุ่มในเกม) ค่อยเปิดตัวติดตั้ง · ปิดไม่ได้ = ไม่อัปเดต</summary>
    async Task InstallAsync(string setup)
    {
        BtnUpdLater.Visibility = Visibility.Collapsed;
        TxtUpdate.Text = "กำลังปิดแอปเพื่ออัปเดต...";
        var others = CopiesInstalledHere();
        bool second = !string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), _installDir, StringComparison.OrdinalIgnoreCase);
        PostMessage(Broadcast, CloseForUpdateMsg, InstallKey(_installDir!), new IntPtr(Environment.ProcessId));
        await StopErrandAsync();
        await StopAsync("อัปเดตแอป");
        for (int i = 0; i < 80 && CopiesInstalledHere().Count > 0; i++) await Task.Delay(500);
        if (CopiesInstalledHere().Count > 0) throw new IOException("แอปอีกชุดยังไม่ปิด ปิดเองแล้วลองใหม่");

        var start = new ProcessStartInfo(setup) { UseShellExecute = false };
        foreach (var a in Updates.SetupArgs(_installDir!, openMain: !second || others.Contains(_installDir!), openSecond: second || others.Contains(Path.Combine(_installDir!, Updates.SecondDir))))
            start.ArgumentList.Add(a);
        Process.Start(start)?.Dispose();
        Close();
    }

    /// <summary>โฟลเดอร์ของแอปชุดอื่นที่เปิดอยู่และลงจากตัวติดตั้งเดียวกัน (ชุดที่ก๊อปไปโฟลเดอร์อื่นไม่นับ)</summary>
    HashSet<string> CopiesInstalledHere()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            using (p)
                try
                {
                    if (p.Id != me.Id && Path.GetDirectoryName(p.MainModule?.FileName) is { } dir && _installDir != null
                        && string.Equals(Updates.InstallDir(dir), _installDir, StringComparison.OrdinalIgnoreCase)) found.Add(dir);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return found;
    }

    /// <summary>ข้อความส่งถึงทุกหน้าต่าง: เลขนี้บอกว่าหมายถึงชุดที่ลงไว้ที่ไหน</summary>
    static IntPtr InstallKey(string dir) => new(BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(dir.ToUpperInvariant()))) & int.MaxValue);

    /// <summary>อีกชุดกำลังอัปเดต: หยุดฟาร์มแล้วปิดตัวเอง (Closing หยุดงานให้ก่อน)</summary>
    void CloseForUpdate(IntPtr key, IntPtr from)
    {
        if (_installDir == null || key != InstallKey(_installDir) || from.ToInt64() == Environment.ProcessId || _closing) return;
        Close();
    }
}
