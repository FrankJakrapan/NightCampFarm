using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NightCamp.App;

/// <summary>
/// กล่องข้อความ/ถามยืนยันธีมเดียวกับแอป (แทน MessageBox ของ Windows) · เรียกแบบเดียวกับ MessageBox.Show
/// ปุ่มหลัก (ตกลง/ใช่) สีทองอยู่ขวาสุด · Enter = ปุ่มหลัก (หรือปุ่มที่ส่งมาใน enter สำหรับเรื่องที่ย้อนกลับไม่ได้) · Esc / ✕ = ไม่ / ยกเลิก
/// </summary>
public partial class AppDialog : Window
{
    MessageBoxResult _result;

    AppDialog() => InitializeComponent();

    public static MessageBoxResult Show(Window? owner, string message, string title,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult enter = MessageBoxResult.None)
    {
        var d = new AppDialog { Title = title };
        if (owner is { IsLoaded: true }) d.Owner = owner;
        else { d.WindowStartupLocation = WindowStartupLocation.CenterScreen; d.ShowInTaskbar = true; }
        d.TxtTitle.Text = title;
        d.TxtBody.Text = message;

        var kind = icon != MessageBoxImage.None ? icon : buttons == MessageBoxButton.OK ? MessageBoxImage.Information : MessageBoxImage.Question;
        var (glyph, bg, fg) = kind switch
        {
            MessageBoxImage.Error => ("✕", "Danger", "HeaderInk"),
            MessageBoxImage.Warning => ("!", "Warn", "HeaderInk"),
            MessageBoxImage.Question => ("?", "Accent", "AccentFg"),
            _ => ("i", "InfoText", "WindowBg"),
        };
        d.Glyph.Text = glyph;
        d.Badge.SetResourceReference(Border.BackgroundProperty, bg);
        d.Glyph.SetResourceReference(TextBlock.ForegroundProperty, fg);

        (string Text, MessageBoxResult R)[] list = buttons switch
        {
            MessageBoxButton.OKCancel => [("ยกเลิก", MessageBoxResult.Cancel), ("ตกลง", MessageBoxResult.OK)],
            MessageBoxButton.YesNo => [("ไม่", MessageBoxResult.No), ("ใช่", MessageBoxResult.Yes)],
            MessageBoxButton.YesNoCancel => [("ยกเลิก", MessageBoxResult.Cancel), ("ไม่", MessageBoxResult.No), ("ใช่", MessageBoxResult.Yes)],
            _ => [("ตกลง", MessageBoxResult.OK)],
        };
        var cancel = buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel,
        };
        d._result = cancel; // ปิดด้วย ✕ / Alt+F4 = ไม่ / ยกเลิก
        Button? primary = null;
        foreach (var (text, r) in list)
        {
            bool main = r is MessageBoxResult.OK or MessageBoxResult.Yes;
            var b = new Button { Content = text, Style = (Style)d.FindResource("DlgBtn"), IsDefault = enter == MessageBoxResult.None ? main : r == enter, IsCancel = r == cancel };
            b.SetResourceReference(BackgroundProperty, main ? "Accent" : "SecondaryBtnBg");
            b.SetResourceReference(ForegroundProperty, main ? "AccentFg" : "SecondaryBtnFg");
            b.Click += (_, _) => { d._result = r; d.Close(); };
            d.PnlButtons.Children.Add(b);
            if (b.IsDefault) primary = b;
        }
        d.Loaded += (_, _) => (primary ?? d.PnlButtons.Children.OfType<Button>().LastOrDefault())?.Focus();

        if (kind == MessageBoxImage.Warning) SystemSounds.Exclamation.Play();
        else if (kind == MessageBoxImage.Error) SystemSounds.Hand.Play();
        d.ShowDialog();
        return d._result;
    }

    void Head_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
