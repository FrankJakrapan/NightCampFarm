using Avalonia;
using Avalonia.Controls;

namespace NightCamp.Desktop;

/// <summary>
/// วางของเป็นคอลัมน์ตามความกว้างที่มี: กว้างพอ = หลายคอลัมน์ แคบ = คอลัมน์เดียวเรียงบนลงล่าง
/// การ์ดอยู่คอลัมน์ที่กำหนดเสมอ (ไม่ย้ายไปมาตอนเปิดสวิตช์แล้วการ์ดสูงขึ้น)
/// </summary>
public sealed class ResponsiveColumns : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<ResponsiveColumns, double>(nameof(MinColumnWidth), 400d);
    public static readonly StyledProperty<int> MaxColumnsProperty = AvaloniaProperty.Register<ResponsiveColumns, int>(nameof(MaxColumns), 2);
    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<ResponsiveColumns, double>(nameof(Gap), 14d);
    public static readonly AttachedProperty<int> ColumnProperty = AvaloniaProperty.RegisterAttached<ResponsiveColumns, Control, int>("Column", -1);
    public static readonly AttachedProperty<bool> SpanAllProperty = AvaloniaProperty.RegisterAttached<ResponsiveColumns, Control, bool>("SpanAll", false);

    public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }
    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public static int GetColumn(Control o) => o.GetValue(ColumnProperty);
    public static void SetColumn(Control o, int value) => o.SetValue(ColumnProperty, value);
    public static bool GetSpanAll(Control o) => o.GetValue(SpanAllProperty);
    public static void SetSpanAll(Control o, bool value) => o.SetValue(SpanAllProperty, value);

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? MinColumnWidth : available.Width;
        double height = Layout(width, (child, rect) => child.Measure(new Size(rect.Width, double.PositiveInfinity)));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Layout(final.Width, (child, rect) => child.Arrange(rect));
        return final;
    }

    double Layout(double width, Action<Control, Rect> place)
    {
        int cols = Math.Clamp((int)((width + Gap) / (MinColumnWidth + Gap)), 1, Math.Max(1, MaxColumns));
        double colWidth = Math.Max(0, (width - Gap * (cols - 1)) / cols);
        var bottoms = new double[cols];
        int next = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) { place(child, default); continue; }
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
