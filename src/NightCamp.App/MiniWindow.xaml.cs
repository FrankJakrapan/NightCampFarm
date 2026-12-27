using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shapes;

namespace NightCamp.App;

/// <summary>ข้อมูลบนหน้าต่างเล็ก · Dot = ชื่อสีในธีม · Level null = ยังไม่ได้อ่านเกม · Job = ความคืบหน้างานที่ทำอยู่ 0–100 (null = ไม่มี)</summary>
public sealed record MiniInfo(string Head, string Dot, int? Level, double? Exp, double? ExpPerHour,
    long? Gold, double? GoldPerHour, double? KillsPerHour, int? Bosses, int? Deaths, string Note, bool Problem, double? Job);

/// <summary>หน้าต่างเล็กลอยอยู่บนสุด โผล่ตอนหน้าต่างหลักถูกแอปอื่นบังหรือย่ออยู่ · ไม่แย่งโฟกัสจากแอปที่ใช้อยู่</summary>
public partial class MiniWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr h, int i, int v);
    const int ExStyle = -20, ExNoActivate = 0x08000000, ExToolWindow = 0x80;

    public event Action? OpenAsked, CloseAsked, Moved;

    public MiniWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, ExStyle, GetWindowLong(h, ExStyle) | ExNoActivate | ExToolWindow);
        };
    }

    public void Fill(MiniInfo i)
    {
        TxtHead.Text = i.Head;
        Dot.SetResourceReference(Shape.FillProperty, i.Dot);
        Live.Visibility = i.Level == null ? Visibility.Collapsed : Visibility.Visible;
        TxtExp.Text = $"เลเวล {i.Level} · EXP {(i.Exp is { } x ? $"{x:0.00}%" : "–")}";
        TxtRate.Text = i.ExpPerHour is { } r ? $"{r:+0.0;-0.0;0.0}%/ชม." : "";
        PbExp.Value = i.Exp ?? 0;
        TxtGold.Text = i.Gold?.ToString("#,0") ?? "–";
        TxtGoldRate.Text = i.GoldPerHour is { } g ? $"{g:+#,0;-#,0;0}/ชม." : "";
        TxtKills.Text = i.KillsPerHour?.ToString("#,0") ?? "–";
        TxtBosses.Text = i.Bosses is { } n ? $"{n:#,0} ตัว" : "–";
        TxtDeaths.Text = i.Deaths is { } d ? $"{d:#,0} ครั้ง" : "–";
        TxtDeaths.SetResourceReference(TextBlock.ForegroundProperty, i.Deaths > 0 ? "BadText" : "Ink");
        TxtNote.Text = i.Note;
        TxtNote.Visibility = i.Note == "" ? Visibility.Collapsed : Visibility.Visible;
        TxtNote.SetResourceReference(TextBlock.ForegroundProperty, i.Problem ? "BadText" : "Muted");
        PbJob.Visibility = i.Job == null ? Visibility.Collapsed : Visibility.Visible;
        PbJob.Value = i.Job ?? 0;
    }

    void Card_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { OpenAsked?.Invoke(); return; }
        var (l, t) = (Left, Top);
        try { DragMove(); } catch (InvalidOperationException) { return; } // ปล่อยเมาส์ไปก่อนแล้ว
        if (l != Left || t != Top) Moved?.Invoke();
    }

    void Open_Click(object sender, RoutedEventArgs e) => OpenAsked?.Invoke();
    void Close_Click(object sender, RoutedEventArgs e) => CloseAsked?.Invoke();
}
