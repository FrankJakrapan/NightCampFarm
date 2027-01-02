using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>โปรไฟล์: ปุ่มบนเมนูหลักกับกล่องเข้าสู่ระบบ ดูสิทธิ์ และออกจากระบบ</summary>
public partial class MainWindow
{
    bool _navCompact;
    string _profileSeen = "";

    static string Initial(string? name) => name is { Length: > 0 } ? name[..1].ToUpperInvariant() : "👤";

    Border Avatar(string? name, double size)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = new TextBlock { Text = Initial(name), FontSize = size * 0.45, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        b.SetResourceReference(Border.BackgroundProperty, "NavSelectedBg");
        ((TextBlock)b.Child).SetResourceReference(TextBlock.ForegroundProperty, "NavSelectedFg");
        return b;
    }

    static TextBlock ProfileLine(string text, string ink, double size, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return t;
    }

    /// <summary>ปุ่มบนเมนู: แคบ = เหลือแต่วงกลม</summary>
    void DrawProfileButton()
    {
        if (_extras == null) return;
        var p = _extras.Profile;
        BtnProfile.Visibility = Visibility.Visible;
        var face = Avatar(p.Name, 30);
        var tip = p.Name == null ? "เข้าสู่ระบบ" : $"โปรไฟล์ {p.Name}";
        BtnProfile.ToolTip = tip; AutomationProperties.SetName(BtnProfile, tip);
        if (_navCompact) { BtnProfile.Content = face; return; }
        var name = ProfileLine(p.Name ?? "โปรไฟล์", "Ink", 14, true);
        name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(name);
        text.Children.Add(ProfileLine(p.Name == null ? "เข้าสู่ระบบ" : p.Ok ? "เข้าสู่ระบบแล้ว" : "ต้องตรวจสอบ", p.Name != null && !p.Ok ? "DirtyText" : "Muted", 12.5));
        var row = new DockPanel { Width = 164 };
        DockPanel.SetDock(face, Dock.Left);
        row.Children.Add(face); row.Children.Add(text);
        BtnProfile.Content = row;
    }

    void RenderProfile()
    {
        if (_extras == null) return;
        var p = _extras.Profile;
        _profileSeen = Seen(p);
        DrawProfileButton();
        if (!BoxProfile.IsVisible) return;
        PnlProfile.Children.Clear();
        var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(ProfileLine(p.Name ?? "เข้าสู่ระบบ", "Ink", 19, true));
        var under = p.Status.Length > 0 ? p.Status : p.Name == null ? "ใช้บัญชีที่ได้รับจากผู้ดูแล ทำครั้งเดียวต่อเครื่อง" : "";
        if (under.Length > 0) who.Children.Add(ProfileLine(under, p.Name == null || p.Ok ? "Muted" : "DirtyText", 13.5));
        var face = Avatar(p.Name, 54);
        DockPanel.SetDock(face, Dock.Left);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        head.Children.Add(face); head.Children.Add(who);
        PnlProfile.Children.Add(head);
        if (p.Name != null && p.Ok)
        {
            PnlProfile.Children.Add(ProfileLine("สิทธิ์ของบัญชีนี้", "Ink", 14.5, true));
            var rights = new StackPanel { Margin = new Thickness(0, 6, 0, 16) };
            foreach (var r in p.Rights) rights.Children.Add(ProfileLine("✓ " + r, "GoodText", 14.5));
            rights.Children.Add(ProfileLine(p.Rights.Count == 0 ? "ยังไม่ได้รับสิทธิ์ ติดต่อผู้ดูแล" : "เปิดใช้ได้ที่ ตั้งค่า › แมป › ส่วนเสริม", "Muted", 13));
            PnlProfile.Children.Add(rights);
        }
        DrawExtraRows(PnlProfile, _extras.ProfileRows(ExtraNow()), true);
    }

    static string Seen(ExtraProfile p) => $"{p.Name}|{p.Ok}|{p.Status}|{string.Join(',', p.Rights)}";

    void Profile_Click(object sender, RoutedEventArgs e)
    {
        _extraMsg = ""; _extraMsgInProfile = true;
        BoxProfile.Visibility = Visibility.Visible;
        RenderExtras();
        PnlProfile.Children.OfType<TextBox>().FirstOrDefault()?.Focus();
    }

    void CloseProfile()
    {
        // รหัสผ่านที่พิมพ์ค้างไว้ไม่อยู่ต่อหลังปิดกล่อง
        foreach (var r in _extras!.ProfileRows(ExtraNow()).Where(r => r.Kind == ExtraKind.Secret)) _extraValues.Remove(r.Id);
        _extraMsg = ""; _extraMsgInProfile = false;
        BoxProfile.Visibility = Visibility.Collapsed;
        BtnProfile.Focus();
    }

    void ProfileClose_Click(object sender, RoutedEventArgs e) => CloseProfile();
    void ProfileBack_Down(object sender, MouseButtonEventArgs e) { if (e.OriginalSource == BoxProfile) CloseProfile(); }
    void Profile_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; CloseProfile(); } }
}
