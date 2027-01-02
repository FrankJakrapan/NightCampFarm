using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>การ์ดส่วนเสริม: วาดตามรายการที่ส่วนเสริมส่งมา แอปหลักไม่รู้ว่าแต่ละช่องทำอะไร</summary>
public partial class MainWindow
{
    readonly IExtras? _extras = Extras.Load(System.IO.Path.GetDirectoryName(StatePath)!);
    Dictionary<string, string> _extraValues = [];
    readonly Dictionary<string, TextBlock> _extraNotes = [];
    string _extraMsg = "";
    bool _extraBusy, _extraWired, _extraMsgInProfile;

    ExtraView ExtraNow() => new(ChipTag(ChipPartySync) switch { "leader" => PartySyncMode.Leader, "follower" => PartySyncMode.Follower, _ => PartySyncMode.Off }, _extraValues);

    void LoadExtras(AppSettings s)
    {
        if (_extras == null) return;
        _extraValues = new(s.Extras);
        if (!_extraWired)
        {
            _extraWired = true;
            foreach (var rb in new[] { RbPartyOff, RbPartyLeader, RbPartyFollower }) rb.Checked += (_, _) => RenderExtras();
        }
        RenderExtras();
    }

    void SaveExtras(AppSettings s)
    {
        if (_extras == null) return;
        // เปลี่ยนทั้งชุดทีเดียว: ส่วนเสริมอ่านค่านี้จากอีกเธรดอยู่
        s.Extras = _extraValues.Where(kv => Extras.IsSetting(kv.Key)).ToDictionary();
    }

    void SetExtra(ExtraRow r, string value)
    {
        _extraValues[r.Id] = value;
        if (r.Setting) MarkDirty();
    }

    void RenderExtras()
    {
        if (_extras == null) return;
        // ยังไม่ล็อกอิน = ซ่อนทั้งใบ ทางเข้าคือปุ่มโปรไฟล์
        CardExtras.Visibility = _extras.Profile.Name == null ? Visibility.Collapsed : Visibility.Visible;
        PnlExtras.Children.Clear();
        _extraNotes.Clear();
        DrawExtraRows(PnlExtras, _extras.Rows(ExtraNow()), false);
        RenderProfile();
    }

    void DrawExtraRows(Panel to, IReadOnlyList<ExtraRow> rows, bool profile)
    {
        foreach (var r in rows)
        {
            var label = new TextBlock { Text = r.Label, TextWrapping = TextWrapping.Wrap };
            var help = r.Help == null ? null : new TextBlock { Text = r.Help, TextWrapping = TextWrapping.Wrap, FontSize = 13, Style = (Style)FindResource("Label") };
            switch (r.Kind)
            {
                case ExtraKind.Note:
                    label.Margin = new Thickness(0, 0, 0, 10);
                    label.Style = (Style)FindResource("Label");
                    _extraNotes[r.Id] = label;
                    to.Children.Add(label);
                    break;
                case ExtraKind.Toggle:
                    var both = new StackPanel();
                    both.Children.Add(label);
                    if (help != null) both.Children.Add(help);
                    var cb = new CheckBox { Content = both, IsChecked = _extraValues.GetValueOrDefault(r.Id) == "1", IsEnabled = r.Enabled, Margin = new Thickness(0, 0, 0, 12), Style = (Style)FindResource("Switch") };
                    AutomationProperties.SetName(cb, r.Label);
                    cb.Click += (_, _) => { SetExtra(r, cb.IsChecked == true ? "1" : ""); RenderExtras(); };
                    to.Children.Add(cb);
                    break;
                case ExtraKind.Text or ExtraKind.Secret:
                    label.Style = (Style)FindResource("FLabel");
                    to.Children.Add(label);
                    Control box;
                    if (r.Kind == ExtraKind.Secret)
                    {
                        var pw = new PasswordBox { Password = _extraValues.GetValueOrDefault(r.Id, "") };
                        pw.PasswordChanged += (_, _) => SetExtra(r, pw.Password);
                        box = pw;
                    }
                    else
                    {
                        var tb = new TextBox { Text = _extraValues.GetValueOrDefault(r.Id, "") };
                        tb.TextChanged += (_, e) => { e.Handled = true; SetExtra(r, tb.Text); };
                        box = tb;
                    }
                    box.IsEnabled = r.Enabled; box.Margin = new Thickness(0, 0, 0, 12);
                    AutomationProperties.SetName(box, r.Label);
                    if (profile && r.Kind == ExtraKind.Secret) box.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && rows.FirstOrDefault(x => x.Kind == ExtraKind.Button) is { } go) { e.Handled = true; await ExtraClickAsync(go, true); } };
                    to.Children.Add(box);
                    if (help != null) { help.Margin = new Thickness(0, -8, 0, 12); to.Children.Add(help); }
                    break;
                case ExtraKind.Button:
                    var btn = new Button { Content = r.Label, IsEnabled = r.Enabled && !_extraBusy, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Style = (Style)FindResource("Btn2") };
                    btn.Click += async (_, _) => await ExtraClickAsync(r, profile);
                    to.Children.Add(btn);
                    if (help != null) { help.Margin = new Thickness(0, -6, 0, 12); to.Children.Add(help); }
                    break;
            }
        }
        if (_extraMsg.Length > 0 && profile == _extraMsgInProfile) to.Children.Add(new TextBlock { Text = _extraMsg, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>อัปเดตเฉพาะข้อความสถานะ ไม่วาดใหม่ทั้งการ์ด ช่องที่กำลังพิมพ์จะได้ไม่หลุด</summary>
    void RefreshExtraNotes()
    {
        if (_extras == null) return;
        if (!_extraBusy && Seen(_extras.Profile) != _profileSeen) { RenderExtras(); return; }
        if (!CardExtras.IsVisible) return;
        foreach (var r in _extras.Rows(ExtraNow()).Where(r => r.Kind == ExtraKind.Note))
            if (_extraNotes.TryGetValue(r.Id, out var t) && t.Text != r.Label) t.Text = r.Label;
    }

    async Task ExtraClickAsync(ExtraRow r, bool profile)
    {
        if (_extras == null || _extraBusy) return;
        _extraBusy = true;
        _extraMsg = "กำลังทำ..."; _extraMsgInProfile = profile;
        RenderExtras();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var got = await _extras.ClickAsync(r.Id, ExtraNow(), false, limit.Token);
            if (got.Confirm is { } ask)
                got = AppDialog.Show(this, ask, r.Label, MessageBoxButton.YesNo) == MessageBoxResult.Yes ? await _extras.ClickAsync(r.Id, ExtraNow(), true, limit.Token) : new();
            _extraMsg = got.Text ?? "";
            if (got.Copy is { } copy) try { Clipboard.SetText(copy); } catch (System.Runtime.InteropServices.ExternalException) { _extraMsg = "คัดลอกไม่ได้ ลองกดอีกครั้ง"; }
            if (got.Dirty) MarkDirty();
        }
        catch (Exception ex) { _extraMsg = "ทำไม่สำเร็จ: " + ex.Message; }
        finally { _extraBusy = false; RenderExtras(); }
    }
}
