using System.Windows;
using System.Windows.Controls;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "DPS": ดาเมจที่ตัวละครทำได้จริง นับจากเลขดาเมจที่เกมส่งมา · เก็บใน dps.json แยกตามตัว จนกว่าจะกดเริ่มนับใหม่</summary>
public partial class MainWindow
{
    DpsStats? _dpsShown, _dpsFile;
    bool _dpsFileLoaded, _dpsDrawn;

    static string DpsPath => DpsStore.PathNextTo(StatePath!);

    /// <summary>ฟาร์มอยู่ = ค่าสด · หยุดอยู่ = ค่าที่เก็บไว้ในไฟล์</summary>
    DpsStats? DpsNow()
    {
        if (_engine is { } en) { _dpsFileLoaded = false; return en.Dps; }
        if (!_dpsFileLoaded) { _dpsFileLoaded = true; _dpsFile = DpsStore.Load(DpsPath); }
        return _dpsFile;
    }

    void DpsReset_Click(object sender, RoutedEventArgs e)
    {
        if (_engine is { } en) en.ResetDps(); else DpsStore.Save(DpsPath, null);
        _dpsFile = null;
        ViewDpsSet(null);
    }

    void RenderDps()
    {
        var live = DpsNow();
        RenderDpsSets(live != null);
        var view = _dpsSets.Find(x => x.Slot == _dpsView);
        var d = view?.Stats ?? live;
        if (_dpsDrawn && ReferenceEquals(d, _dpsShown)) return;
        _dpsDrawn = true;
        _dpsShown = d;
        BoxDpsEmpty.Visibility = d == null ? Visibility.Visible : Visibility.Collapsed;
        BoxDpsBody.Visibility = d != null ? Visibility.Visible : Visibility.Collapsed;
        BtnDpsReset.IsEnabled = live != null;
        if (d == null) { TxtDpsSince.Text = ""; return; }

        var tz = Tz();
        string At(DateTimeOffset? t) => t is { } x ? TimeZoneInfo.ConvertTime(x, tz).ToString("d/M HH:mm") : "-";
        string N(double x) => x.ToString("N0");
        string Peak(DpsPeak? p) => p == null ? "ยังไม่มี" : p.What + (p.Target != null ? $" ใส่ {p.Target}" : "") + $" · {At(p.At)}";
        TxtDpsSince.Text = view != null ? $"กำลังดูเซ็ต {view.Slot} · เซฟเมื่อ {At(view.At)}" : $"นับตั้งแต่ {At(d.Since)} · ล่าสุด {At(d.Last)}";
        DpsLive.Text = view != null ? "–" : N(d.Now);
        DpsAvg.Text = N(d.Average);
        DpsAvgFrom.Text = $"ตีจริง {(d.ActiveSeconds < 60 ? $"{d.ActiveSeconds:0} วิ" : Dur(TimeSpan.FromSeconds(d.ActiveSeconds)))}";
        DpsBest.Text = N(d.Best10);
        DpsBestSec.Text = N(d.BestSecond);
        DpsCrit.Text = d.MaxCrit is { } c ? N(c.Damage) : "–";
        DpsCritFrom.Text = Peak(d.MaxCrit);
        DpsHit.Text = d.MaxHit is { } h ? N(h.Damage) : "–";
        DpsHitFrom.Text = Peak(d.MaxHit);
        DpsPoison.Text = N(d.PoisonDamage);
        DpsPoisonFrom.Text = d.Damage > 0 ? $"{100.0 * d.PoisonDamage / d.Damage:0.#}% ของทั้งหมด" : "";
        DpsRate.Text = $"{d.CritPercent:0.#}%";
        DpsRateFrom.Text = $"โดน {N(d.Hits)} ครั้ง · พลาด {N(d.Misses)}";
        DpsTotal.Text = $"ดาเมจรวม {N(d.Damage)} · เป็นดาเมจต่อเนื่อง {N(d.DotDamage)}";
        FillDps(DpsElements, d.Elements, d.Damage, 20);
        FillDps(DpsSkills, d.Skills, d.Damage, 15);
    }

    /// <summary>แถวละธาตุ/สกิล: ชื่อ ดาเมจรวม % แถบสัดส่วน และแรงสุดต่อครั้ง</summary>
    void FillDps(StackPanel host, IReadOnlyList<DpsSlice> rows, long total, int most)
    {
        host.Children.Clear();
        foreach (var r in rows.OrderByDescending(r => r.Damage).Take(most))
        {
            var head = new DockPanel();
            var sum = Text($"{r.Damage:N0} ({100.0 * r.Damage / Math.Max(1, total):0.#}%)", "Ink", 14, data: true, weight: FontWeights.SemiBold);
            DockPanel.SetDock(sum, Dock.Right);
            head.Children.Add(sum);
            head.Children.Add(Text(r.Name, "Ink", 14));
            host.Children.Add(head);
            var track = new Grid { Height = 6, Margin = new Thickness(0, 4, 0, 2) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(r.Damage, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, total - r.Damage), GridUnitType.Star) });
            var bg = new Border { CornerRadius = new CornerRadius(3) };
            bg.SetResourceReference(Border.BackgroundProperty, "Track");
            Grid.SetColumnSpan(bg, 2);
            var fill = new Border { CornerRadius = new CornerRadius(3) };
            fill.SetResourceReference(Border.BackgroundProperty, "Ember");
            track.Children.Add(bg);
            track.Children.Add(fill);
            host.Children.Add(track);
            var foot = Text($"แรงสุด {r.Max:N0} · เฉลี่ย {(double)r.Damage / Math.Max(1, r.Hits):N0} · {r.Hits:N0} ครั้ง", "Muted", 13);
            foot.Margin = new Thickness(0, 0, 0, 12);
            host.Children.Add(foot);
        }
    }
}
