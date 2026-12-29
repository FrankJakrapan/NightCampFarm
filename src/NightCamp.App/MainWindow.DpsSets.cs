using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ DPS: เลขเซ็ต 1–10 เซฟผลไว้เทียบชุดของ · กดดูแล้วทั้งหน้าโชว์ผลของช่องนั้นแทนค่าที่กำลังนับ</summary>
public partial class MainWindow
{
    List<DpsSet> _dpsSets = [];
    /// <summary>ช่องที่กำลังดู · null = ดูค่าที่กำลังนับ</summary>
    int? _dpsView;
    string? _dpsSetSig;

    static string DpsSetsPath => DpsSets.PathNextTo(StatePath!);

    /// <summary>วาดเลข 1–10 ใหม่เมื่อไฟล์เปลี่ยน (เซฟ ลบ หรือเปลี่ยนตัวละคร) หรือเริ่มมีดาเมจให้เซฟ</summary>
    void RenderDpsSets(bool canSave)
    {
        var file = $"{(File.Exists(DpsSetsPath) ? File.GetLastWriteTimeUtc(DpsSetsPath).Ticks : 0)}";
        if (_dpsSetSig?.Split('|')[0] != file)
        {
            _dpsSets = DpsSets.Load(DpsSetsPath);
            if (_dpsSets.All(x => x.Slot != _dpsView)) _dpsView = null;
        }
        var sig = $"{file}|{_dpsView}|{canSave}";
        if (sig == _dpsSetSig) return;
        _dpsSetSig = sig;
        PnlDpsSets.Children.Clear();
        PnlDpsSets.Children.Add(DpsSetButton(null, null, true));
        for (int n = 1; n <= DpsSets.Max; n++) PnlDpsSets.Children.Add(DpsSetButton(n, _dpsSets.Find(x => x.Slot == n), canSave));
        PnlDpsView.Visibility = _dpsView != null ? Visibility.Visible : Visibility.Collapsed;
        BtnDpsOver.IsEnabled = canSave;
        TxtDpsSets.Text = DpsSetsText();
    }

    /// <summary>ยังไม่เซฟ = วิธีใช้ · ดูอยู่ = เซ็ตนี้เทียบกับเซ็ตที่แรงสุด · ไม่งั้น = DPS เฉลี่ยของทุกเซ็ต</summary>
    string DpsSetsText()
    {
        if (_dpsSets.Count == 0) return "กดเลขเพื่อเซฟผลตอนนี้ลงเซ็ตนั้น ไว้เทียบชุดของ";
        var top = _dpsSets.MaxBy(x => x.Stats.Average)!;
        if (_dpsSets.Find(x => x.Slot == _dpsView) is { } set)
            return $"เซ็ต {set.Slot} · DPS เฉลี่ย {set.Stats.Average:N0}" + (_dpsSets.Count == 1 ? "" : set == top ? " · แรงที่สุด"
                : $" · น้อยกว่าเซ็ต {top.Slot} {100 * (1 - set.Stats.Average / Math.Max(1, top.Stats.Average)):0.#}%");
        return "DPS เฉลี่ย: " + string.Join(" · ", _dpsSets.OrderByDescending(x => x.Stats.Average).Select(x => $"เซ็ต {x.Slot} = {x.Stats.Average:N0}"));
    }

    /// <summary>n null = ช่อง "ตอนนี้" (ค่าที่กำลังนับ ยังไม่ได้เซฟ) · เลขว่าง = กดเซฟ · เลขที่เซฟแล้ว (สีส้ม) = กดดู</summary>
    Button DpsSetButton(int? n, DpsSet? set, bool canSave)
    {
        bool on = _dpsView == n;
        var b = new Button { Content = n is { } no ? $"{no}" : "ตอนนี้", Style = (Style)FindResource(on ? "Btn" : "Btn2"), FontSize = 14, MinWidth = 32, Padding = n == null ? new Thickness(12, 7, 12, 7) : new Thickness(6, 7, 6, 7), Margin = new Thickness(0, 0, 4, 0), IsEnabled = set != null || canSave };
        if (!on) b.SetResourceReference(ForegroundProperty, n == null ? "Ink" : set != null ? "Ember" : "Muted");
        var tip = n == null ? "ค่าที่กำลังนับอยู่ ยังไม่ได้เซฟ" : set == null ? $"เซ็ต {n} ว่าง · กดเพื่อเซฟผลตอนนี้" : $"ดูเซ็ต {n} · DPS เฉลี่ย {set.Stats.Average:N0}";
        b.ToolTip = tip;
        AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => { if (n is { } slot && set == null) SaveDpsSet(slot); else ViewDpsSet(n); };
        return b;
    }

    void DpsOver_Click(object sender, RoutedEventArgs e) { if (_dpsView is { } n) SaveDpsSet(n); }
    void DpsDelete_Click(object sender, RoutedEventArgs e) { if (_dpsView is { } n) DeleteDpsSet(n); }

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

    void ViewDpsSet(int? n)
    {
        _dpsView = n;
        _dpsDrawn = false;
        RenderDps();
    }
}
