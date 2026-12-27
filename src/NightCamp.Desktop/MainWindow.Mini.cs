using Avalonia.LogicalTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>หน้าต่างเล็กลอยตอนแอปถูกบัง และแจ้งเตือนของ Windows เมื่อมีปัญหา</summary>
public partial class MainWindow
{
    readonly AlertWatch _alerts = new();
    Tray? _tray;
    MiniWindow? _mini;
    bool _miniClosed;        // กด ✕: ไม่โผล่อีกจนกว่าจะกลับมาเปิดแอปแล้วถูกบังใหม่
    int _coveredFor;         // ถูกบังติดกันกี่รอบตรวจ (กันโผล่แวบตอนสลับหน้าต่าง)
    Observation? _lastSeen;
    string _lastPlanText = "";
    DateTimeOffset _lastTickAt;
    string? _fault;

    void SetupMini()
    {
        bool was = _loadingUi;
        _loadingUi = true;
        try { CbMini.IsChecked = _settings.MiniWindowOn; CbAlerts.IsChecked = _settings.AlertsOn; }
        finally { _loadingUi = was; }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { CheckCovered(); CheckAlerts(); };
        Opened += (_, _) => timer.Start();
        Activated += (_, _) => { _miniClosed = false; _coveredFor = 0; HideMini(); };
        Closed += (_, _) => { timer.Stop(); _mini?.Close(); _tray?.Dispose(); };
    }

    void MiniSetting_Click(object sender, RoutedEventArgs e)
    {
        // มีผลทันที ไม่ต้องกดบันทึกการตั้งค่า
        _settings.MiniWindowOn = CbMini.IsChecked == true;
        _settings.AlertsOn = CbAlerts.IsChecked == true;
        _settings.Save(SettingsPath);
        if (!_settings.MiniWindowOn) HideMini();
    }

    void TryAlert_Click(object sender, RoutedEventArgs e) => Notify("ลองแจ้งเตือน", "เมื่อฟาร์มมีปัญหาจะเด้งแบบนี้ กดเพื่อเปิดแอป", warn: false);

    // ---------- หน้าต่างเล็ก ----------

    /// <summary>หน้าต่างหลักเห็นอยู่กี่ส่วน (0–1): บน Linux/แอปนี้ดูได้ว่าย่อหน้าต่างหรือไม่</summary>
    double VisiblePart() => WindowState == WindowState.Minimized || !IsVisible ? 0 : 1;

    void CheckCovered()
    {
        if (!_settings.MiniWindowOn || _closing) return;
        // กล่องถามของแอปเปิดอยู่: หน้าต่างหลักไม่ได้ถูกแอปอื่นบัง
        bool mine = WindowState != WindowState.Minimized && IsActive;
        double part = mine ? 1 : VisiblePart();
        bool shown = _mini is { IsVisible: true };
        // บังเกิน 70% ถึงโผล่ · เห็นกลับมาเกิน 60% ถึงหาย (ระหว่างนั้นคงเดิม ไม่กะพริบ)
        if (part > 0.6) { _coveredFor = 0; HideMini(); return; }
        if (part > 0.3 && !shown) { _coveredFor = 0; return; }
        if (++_coveredFor < 2 || _miniClosed) return;
        if (_mini == null)
        {
            _mini = new MiniWindow();
            _mini.OpenAsked += OpenApp;
            _mini.CloseAsked += () => { _miniClosed = true; HideMini(); };
            _mini.Moved += () => { _settings.MiniLeft = _mini.Position.X; _settings.MiniTop = _mini.Position.Y; _settings.Save(SettingsPath); };
        }
        _mini.Fill(MiniNow());
        if (shown) return;
        PlaceMini(_mini);
        _mini.Show();
        RefreshDash(); // ระหว่างที่ไม่ได้เปิดแดชบอร์ด เลขของรอบนี้อาจเก่า
    }

    /// <summary>ที่เดิมที่เคยลากไว้ (ถ้ายังอยู่ในจอ) หรือมุมขวาบน</summary>
    void PlaceMini(Window m)
    {
        var screen = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
        var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1280, 800);
        int width = (int)m.Width;
        if (_settings is { MiniLeft: { } l, MiniTop: { } t } && l >= area.X - 8 && l + width <= area.Right + 8 && t >= area.Y - 8 && t + 120 <= area.Bottom + 8)
        {
            m.Position = new PixelPoint((int)l, (int)t);
            return;
        }
        int x = area.Right - width - 20;
        int y = Math.Min(area.Y + 64 + OlderInstances() * 250, Math.Max(area.Y, area.Bottom - 250));
        m.Position = new PixelPoint(x, y);
    }

    void HideMini() { if (_mini is { IsVisible: true }) _mini.Hide(); }

    void OpenApp()
    {
        HideMini();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false; // ขึ้นหน้าสุดแม้ Windows ไม่ยอมให้แย่งโฟกัส
    }

    MiniInfo MiniNow()
    {
        var o = _lastSeen;
        bool running = _runner?.Running == true, selling = SaleBar.IsVisible, testing = _engine is { AnyTestRunning: true };
        string? problem = running && TxtStuck.Text is { Length: > 0 } stuck ? stuck : null;
        bool blocked = running && o?.Screen is GameScreen.Blocked or GameScreen.Unknown or GameScreen.Login;
        string head = !running ? _errand != null ? "กำลังทำงานที่สั่ง" : "ไม่ได้ฟาร์มอยู่" : o == null ? TxtRun.Text : DashHeadline.Text;
        string note = problem ?? (selling ? TxtSale.Text : testing ? (_engine!.MoneyTestRunning ? TxtMoneyNow.Text : TxtExpNow.Text) : running ? "" : _errand != null ? _errandText ?? "" : "เปิดแอปแล้วกดเริ่มฟาร์มเพื่อเริ่ม");
        double? job = selling && _sale is { Started: true } sale ? sale.Percent
            : testing && (_engine!.State.TestMeasureSinceUtc != null || _engine.State.TestBankMin > 0) ? Math.Clamp(_engine.State.TestMeasuredMinutes(DateTimeOffset.UtcNow) / _settings.ExpTestMinutes * 100, 0, 100) : null;
        var run = _dash?.Summary; // บอสและตายนับของรอบนี้ เลขเดียวกับแดชบอร์ด
        string dot = problem != null || blocked ? "Danger" : !running ? "Neutral" : _runner!.Paused ? "Warn" : "GoodText";
        return new(Named(head), dot, running ? o?.Level : null, o?.ExpPercent, _engine?.Economy.ExpPerHour(TimeSpan.FromHours(1)),
            o?.Gold, _engine?.Economy.GoldPerHour(TimeSpan.FromHours(1)), _engine?.Economy.KillsPerHour(TimeSpan.FromHours(1)) ?? run?.KillsPerHour, run?.BossKillTotal, run?.Deaths, note, problem != null, job);
    }

    // ---------- แจ้งเตือน ----------

    void Notify(string title, string text, bool warn = true)
    {
        try { (_tray ??= new Tray(OpenApp)).Notify(Named(title), text, warn, Named("Night Camp Farm")); }
        catch (Exception ex) { _log?.Write("alert_fail", new { title, detail = ex.Message }); }
    }

    void CheckAlerts()
    {
        if (!_settings.AlertsOn || _engine is not { } en || _runner is not { Running: true, Paused: false } || _closing) { _alerts.Reset(); return; }
        // กำลังขายของหรือตรวจคลัง: รอบตรวจหยุดรออยู่ตามปกติ ไม่ใช่ค้าง
        if (_sale != null || _errand != null) _lastTickAt = DateTimeOffset.UtcNow;
        if (_alerts.Check(new AlertInput(_lastSeen, en.State, _settings.AutoLogin, _lastTickAt, _fault), DateTimeOffset.UtcNow) is not { } a) return;
        _log?.Write("alert", new { key = a.Key, title = a.Title, text = a.Text });
        Notify(a.Title, a.Text);
    }
}