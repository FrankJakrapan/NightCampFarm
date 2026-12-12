using System.Windows;
using System.Windows.Controls;

namespace NightCamp.App;

/// <summary>
/// วางของเป็นคอลัมน์ตามความกว้างที่มี: กว้างพอ = หลายคอลัมน์ แคบ = คอลัมน์เดียวเรียงบนลงล่าง
/// การ์ดอยู่คอลัมน์ที่กำหนดเสมอ (ไม่ย้ายไปมาตอนเปิดสวิตช์แล้วการ์ดสูงขึ้น)
/// </summary>
public sealed class ResponsiveColumns : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(
        nameof(MinColumnWidth), typeof(double), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(400d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(14d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    /// <summary>คอลัมน์ของชิ้นนี้ (ไม่กำหนด = เรียงซ้ายไปขวา)</summary>
    public static readonly DependencyProperty ColumnProperty = DependencyProperty.RegisterAttached(
        "Column", typeof(int), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    /// <summary>กว้างเต็มทุกคอลัมน์</summary>
    public static readonly DependencyProperty SpanAllProperty = DependencyProperty.RegisterAttached(
        "SpanAll", typeof(bool), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public static int GetColumn(DependencyObject o) => (int)o.GetValue(ColumnProperty);
    public static void SetColumn(DependencyObject o, int value) => o.SetValue(ColumnProperty, value);
    public static bool GetSpanAll(DependencyObject o) => (bool)o.GetValue(SpanAllProperty);
    public static void SetSpanAll(DependencyObject o, bool value) => o.SetValue(SpanAllProperty, value);

    protected override Size MeasureOverride(Size available)
    {
        // ไม่รู้ความกว้าง (อยู่ในกล่องที่เลื่อนแนวนอนได้) = คอลัมน์เดียว
        double width = double.IsInfinity(available.Width) ? MinColumnWidth : available.Width;
        double height = Layout(width, (child, rect) => child.Measure(new Size(rect.Width, double.PositiveInfinity)));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Layout(final.Width, (child, rect) => child.Arrange(rect));
        return final;
    }

    /// <summary>เดินทีละชิ้นตามลำดับ คืนความสูงรวม (ตอน measure ต้องเรียก place ก่อนอ่าน DesiredSize)</summary>
    double Layout(double width, Action<UIElement, Rect> place)
    {
        int cols = Math.Clamp((int)((width + Gap) / (MinColumnWidth + Gap)), 1, Math.Max(1, MaxColumns));
        double colWidth = Math.Max(0, (width - Gap * (cols - 1)) / cols);
        var bottoms = new double[cols];
        int next = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { place(child, default); continue; }
            if (GetSpanAll(child))
            {
                double y = bottoms.Max();
                place(child, new Rect(0, y, width, child.DesiredSize.Height));
                Array.Fill(bottoms, y + child.DesiredSize.Height);
                next = 0;
                continue;
            }
            int hint = GetColumn(child);
            int col = hint >= 0 ? Math.Min(hint, cols - 1) : next++ % cols;
            place(child, new Rect(col * (colWidth + Gap), bottoms[col], colWidth, child.DesiredSize.Height));
            bottoms[col] += child.DesiredSize.Height;
        }
        return bottoms.Max();
    }
}
