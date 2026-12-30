using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>ยอดใช้งาน Cloudflare วันนี้เทียบกับลิมิตแผนฟรี · อ่านใหม่เองทุก 5 นาทีระหว่างเปิดหน้าต่าง</summary>
public sealed class CloudUsageWindow : Window
{
    readonly string _path;
    readonly TextBlock _say = Line("", "Muted", 13);
    readonly StackPanel _rows = new() { Margin = new Thickness(0, 0, 14, 0) }, _setup = new() { Margin = new Thickness(0, 6, 0, 12) };
    readonly TextBox _id = new() { Margin = new Thickness(0, 4, 0, 10) };
    readonly PasswordBox _token = new() { Margin = new Thickness(0, 4, 0, 10) };
    readonly Button _again = Btn("อ่านใหม่"), _edit = Btn("เปลี่ยนบัญชี");
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(5) };
    CloudAccount? _account;
    bool _busy;

    public CloudUsageWindow(string path)
    {
        _path = path;
        _account = CloudAccount.Load(path);
        Title = "การใช้งาน Cloudflare";
        Width = 600; Height = 640; MinWidth = 440; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Leelawadee UI, Segoe UI");
        SetResourceReference(BackgroundProperty, "CardBg");
        _again.Click += async (_, _) => await LoadAsync();
        _edit.Click += (_, _) => ShowSetup(!_setup.IsVisible);
        var side = new StackPanel { Orientation = Orientation.Horizontal };
        side.Children.Add(_edit); side.Children.Add(_again);
        DockPanel.SetDock(side, Dock.Right);
        var bar = new DockPanel();
        bar.Children.Add(side);
        bar.Children.Add(Line("การใช้งาน Cloudflare วันนี้", "Ink", 20, true));

        System.Windows.Automation.AutomationProperties.SetName(_id, "Account ID");
        System.Windows.Automation.AutomationProperties.SetName(_token, "API token");
        var save = Btn("บันทึกและอ่าน"); save.Margin = new Thickness(0, 0, 8, 0);
        save.Click += async (_, _) => await SaveAsync();
        var forget = Btn("ลบ token ออกจากเครื่อง");
        forget.Click += (_, _) => { CloudAccount.Forget(_path); _account = null; _id.Text = ""; _token.Password = ""; _rows.Children.Clear(); ShowSetup(true); _say.Text = "ลบแล้ว · ถ้าไม่ใช้อีกให้ลบ token ในหน้า Cloudflare ด้วย"; };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(save); buttons.Children.Add(forget);
        _setup.Children.Add(Line("ตั้งครั้งแรกครั้งเดียว: ในหน้า Cloudflare ไปที่ Account API tokens › Create Token › Custom token แล้วให้สิทธิ์เดียวคือ Account · Account Analytics · Read", "Muted", 13));
        _setup.Children.Add(Line("Account ID (32 ตัว อยู่ในหน้า Workers & Pages)", "Ink", 13.5)); _setup.Children.Add(_id);
        _setup.Children.Add(Line("API token (เก็บในเครื่องนี้ ส่งไปที่ Cloudflare เท่านั้น)", "Ink", 13.5)); _setup.Children.Add(_token);
        _setup.Children.Add(buttons);

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(bar); head.Children.Add(_say); head.Children.Add(_setup);
        DockPanel.SetDock(head, Dock.Top);
        var all = new DockPanel { Margin = new Thickness(22) };
        all.Children.Add(head);
        all.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows });
        Content = all;
        ShowSetup(_account == null);
        _timer.Tick += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => { _timer.Start(); await LoadAsync(); };
        Closed += (_, _) => _timer.Stop();
    }

    void ShowSetup(bool on)
    {
        _setup.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) _id.Text = _account?.AccountId ?? _id.Text;
        _again.IsEnabled = _account != null;
    }

    async Task SaveAsync()
    {
        var typed = (_token.Password ?? "").Trim();
        var a = new CloudAccount((_id.Text ?? "").Trim().ToLowerInvariant(), typed.Length > 0 ? typed : _account?.Token ?? "");
        if (!a.Valid) { _say.Text = "Account ID ต้องเป็นตัวอักษร a-f กับตัวเลขรวม 32 ตัว และต้องใส่ API token"; return; }
        if (!a.Save(_path)) { _say.Text = "บันทึกลงเครื่องไม่ได้"; return; }
        _account = a; _token.Password = "";
        ShowSetup(false);
        await LoadAsync();
    }

    async Task LoadAsync()
    {
        if (_busy || _account is not { } a) return;
        _busy = true; _again.IsEnabled = false; _say.Text = "กำลังอ่านจาก Cloudflare...";
        try { Show(await CloudUsage.ReadAsync(a, DateTimeOffset.UtcNow, CancellationToken.None)); }
        finally { _busy = false; _again.IsEnabled = _account != null; }
    }

    public void Show(CloudUsageRead r)
    {
        if (r.Error != null) { _say.Text = r.Error; return; }
        var left = r.ResetsUtc - r.AtUtc;
        _say.Text = $"ยอดของทั้งบัญชี อาจช้ากว่าจริงไม่กี่นาที · อ่านเมื่อ {r.AtUtc.ToLocalTime():HH:mm} · เริ่มนับใหม่ {r.ResetsUtc.ToLocalTime():HH:mm} (อีก {(int)left.TotalHours} ชม. {left.Minutes} นาที)";
        _rows.Children.Clear();
        foreach (var u in r.Uses)
        {
            var color = u.Used == null ? "Muted" : u.Share >= 0.9 ? "BadText" : u.Share >= 0.7 ? "DirtyText" : "GoodText";
            var pct = Line(u.Used == null ? "อ่านไม่ได้" : $"{u.Share * 100:0.#}%", color, 15, true);
            DockPanel.SetDock(pct, Dock.Right);
            var top = new DockPanel(); top.Children.Add(pct); top.Children.Add(Line(u.Name, "Ink", 15, true));
            var fill = new Border { CornerRadius = new CornerRadius(4) }; fill.SetResourceReference(Border.BackgroundProperty, color);
            var track = new Border { CornerRadius = new CornerRadius(4) }; track.SetResourceReference(Border.BackgroundProperty, "SegBg");
            var meter = new Grid { Height = 8, Margin = new Thickness(0, 6, 0, 6) };
            meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(u.Share, GridUnitType.Star) });
            meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - u.Share, GridUnitType.Star) });
            Grid.SetColumnSpan(track, 2); meter.Children.Add(track); meter.Children.Add(fill);
            var one = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            one.Children.Add(top); one.Children.Add(meter);
            one.Children.Add(Line(u.Used is { } n ? $"ใช้ไป {n:N0} · เหลือ {u.Left:N0} จาก {u.Limit:N0} {u.Unit}" : $"Cloudflare ไม่ให้ค่านี้ · ลิมิต {u.Limit:N0} {u.Unit} ต่อวัน", "Muted", 13));
            _rows.Children.Add(one);
        }
        _rows.Children.Add(Line("เทียบกับลิมิตแผนฟรีต่อวัน · ถึงลิมิตแล้วห้องปาร์ตี้จะหยุดตอบจนกว่าจะเริ่มนับใหม่ ลูกตี้ฟาร์มแมปล่าสุดต่อ · แผนเสียเงินมีลิมิตต่างจากนี้", "Muted", 12.5));
    }

    static Button Btn(string text) => new() { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };

    static TextBlock Line(string text, string color, double size, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }
}
