using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ DPS: ช่องเซฟผล 1–10 ไว้เทียบชุดของ · กดดูแล้วทั้งหน้าโชว์ผลของช่องนั้นแทนค่าที่กำลังนับ</summary>
public partial class MainWindow
{
    List<DpsSet> _dpsSets = [];
    /// <summary>ช่องที่กำลังดู · null = ดูค่าที่กำลังนับ</summary>
    int? _dpsView;
    string? _dpsSetSig;

    static string DpsSetsPath => DpsSets.PathNextTo(StatePath!);

    /// <summary>วาดช่องเซฟใหม่เมื่อไฟล์เปลี่ยน (เซฟ ลบ หรือเปลี่ยนตัวละคร) หรือเริ่มมีดาเมจให้เซฟ</summary>
    void RenderDpsSets(bool canSave)
    {
        var stamp = File.Exists(DpsSetsPath) ? File.GetLastWriteTimeUtc(DpsSetsPath).Ticks : 0;
        var file = $"{stamp}";
        if (_dpsSetSig?.Split('|')[0] != file)
        {
            _dpsSets = DpsSets.Load(DpsSetsPath);
            if (_dpsSets.All(x => x.Slot != _dpsView)) _dpsView = null;
        }
        var sig = $"{file}|{_dpsView}|{canSave}";
        if (sig == _dpsSetSig) return;
        _dpsSetSig = sig;
        BtnDpsLive.Visibility = _dpsView != null ? Visibility.Visible : Visibility.Collapsed;
        PnlDpsSets.Children.Clear();
        var top = _dpsSets.Count > 1 ? _dpsSets.MaxBy(x => x.Stats.Average) : null;
        for (int n = 1; n <= DpsSets.Max; n++) PnlDpsSets.Children.Add(DpsSetTile(n, _dpsSets.Find(x => x.Slot == n), top, canSave));
    }

    Border DpsSetTile(int n, DpsSet? set, DpsSet? top, bool canSave)
    {
        var body = new StackPanel();
        var head = new DockPanel();
        if (set != null)
        {
            var del = DpsSetButton("✕", $"ลบเซ็ต {n}", () => DeleteDpsSet(n));
            DockPanel.SetDock(del, Dock.Right);
            head.Children.Add(del);
        }
        var name = Text($"เซ็ต {n}", "Ink", 14, weight: FontWeights.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MinHeight = 26;
        head.Children.Add(name);
        body.Children.Add(head);
        body.Children.Add(Text(set == null ? "ว่าง" : set.Stats.Average.ToString("N0"), set == null ? "Muted" : set == top ? "Ember" : "Ink", 22, data: true, weight: FontWeights.Bold));
        var note = set == null ? "\n" : $"สูงสุด {set.Stats.Best10:N0}\n" + (top == null ? $"คริ {set.Stats.CritPercent:0.#}%"
            : set == top ? "แรงที่สุด" : $"น้อยกว่าเซ็ต {top.Slot} {100 * (1 - set.Stats.Average / Math.Max(1, top.Stats.Average)):0.#}%");
        body.Children.Add(Text(note, "Muted", 12.5));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var save = DpsSetButton("เซฟ", $"เซฟผลตอนนี้ลงเซ็ต {n}", () => SaveDpsSet(n));
        save.IsEnabled = canSave;
        buttons.Children.Add(save);
        if (set != null)
        {
            var see = DpsSetButton(_dpsView == n ? "กำลังดู" : "ดู", $"ดูผลของเซ็ต {n}", () => ViewDpsSet(_dpsView == n ? null : n));
            see.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(see);
        }
        body.Children.Add(buttons);
        var box = new Border { Child = body, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 8, 10), Margin = new Thickness(0, 0, 8, 8) };
        box.SetResourceReference(Border.BorderBrushProperty, _dpsView == n ? "Ember" : "CardBorder");
        return box;
    }

    Button DpsSetButton(string text, string name, Action run)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("Btn2"), FontSize = 13, MinWidth = 0, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run();
        return b;
    }

    void SaveDpsSet(int n)
    {
        if (DpsNow() is not { } now) return;
        var old = _dpsSets.Find(x => x.Slot == n);
        if (old != null && AppDialog.Show(this, $"เซ็ต {n} มีผลอยู่แล้ว (DPS เฉลี่ย {old.Stats.Average:N0}) · เซฟทับด้วยผลตอนนี้ (DPS เฉลี่ย {now.Average:N0}) ไหม?", "เซฟผล DPS",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        PutDpsSet(n, now);
    }

    void DeleteDpsSet(int n)
    {
        if (AppDialog.Show(this, $"ลบผลที่เซฟไว้ในเซ็ต {n} ไหม? ลบแล้วเอาคืนไม่ได้", "ลบผล DPS",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        PutDpsSet(n, null);
    }

    void PutDpsSet(int n, DpsStats? stats)
    {
        if (!DpsSets.Put(DpsSetsPath, n, stats, DateTimeOffset.UtcNow)) AppDialog.Show(this, "เขียนไฟล์ไม่ได้ ลองใหม่อีกครั้ง", "เซฟผล DPS");
        _dpsSetSig = null;
        ViewDpsSet(_dpsView);
    }

    void DpsLive_Click(object sender, RoutedEventArgs e) => ViewDpsSet(null);

    void ViewDpsSet(int? n)
    {
        _dpsView = n;
        _dpsDrawn = false;
        RenderDps();
    }
}
