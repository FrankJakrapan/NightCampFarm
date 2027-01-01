using System.Windows;
using System.Windows.Controls;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "DPS หุ่นไล่กา": พาไปตีหุ่นในแคมป์ทีละตัวโดยไม่ต้องเริ่มฟาร์ม แล้วโชว์ดาเมจแยกตามหุ่น</summary>
public partial class MainWindow
{
    /// <summary>ผลที่โชว์อยู่ · รอบที่หยุดก่อนครบเวลาอยู่แค่ตรงนี้ ไม่ลงไฟล์</summary>
    List<DummyRun>? _dummyRuns;
    /// <summary>หุ่นที่กำลังตี และผลสดของมัน</summary>
    string? _dummyNow;
    DummyHit? _dummyLive;
    bool _dummyBusy;

    static string DummyPath => DummyStore.PathNextTo(StatePath!);

    async void DummyAll_Click(object sender, RoutedEventArgs e) => await RunDummiesAsync(DummyKind.All);
    void DummyStop_Click(object sender, RoutedEventArgs e) { if (_dummyBusy) { _errand?.Cancel(); TxtDummyState.Text = "กำลังหยุด..."; } }

    async Task RunDummiesAsync(IReadOnlyList<DummyKind> kinds)
    {
        if (_dummyBusy) return;
        if (_runner?.Running == true) { TxtDummyState.Text = "แอปฟาร์มอยู่ · กดหยุดฟาร์มก่อน แล้วกดทดสอบอีกครั้ง"; return; }
        if (_errand != null || _bagBusy) { TxtDummyState.Text = "แอปกำลังทำอย่างอื่นอยู่ · รอให้เสร็จแล้วกดอีกครั้ง"; return; }
        _dummyBusy = true;
        int secs = DummySecs;
        TxtDummyState.Text = "กำลังพาตัวละครไปที่ลานฝึกในแคมป์...";
        RenderDummy();
        string? said = null;
        try
        {
            said = await ErrandAsync("กำลังทดสอบ DPS กับหุ่นไล่กา", async (game, ct) =>
            {
                var who = (await game.ObserveAsync(ct)).CharName ?? "";
                if (await game.GoDummiesAsync(_settings.CampMap, ct) is { } fail) return fail;
                var notes = new List<string>();
                foreach (var kind in kinds)
                {
                    (_dummyNow, _dummyLive) = (kind.Type, null);
                    TxtDummyState.Text = $"กำลังเดินไปหา{kind.Name}...";
                    RenderDummy();
                    var hit = await game.HitDummyAsync(kind, secs, now =>
                    {
                        _dummyLive = now;
                        TxtDummyState.Text = now.Stats == null ? $"ถึง{kind.Name}แล้ว รอ AUTO ตีครั้งแรก..." : $"กำลังตี{kind.Name} · {now.Seconds:0} จาก {secs} วินาที";
                        RenderDummy();
                    }, ct);
                    if (hit.Stats is { } stats)
                    {
                        var run = new DummyRun(kind.Type, who, DateTimeOffset.UtcNow, secs, hit.Full, stats);
                        _dummyRuns = [.. (_dummyRuns ?? []).Where(r => r.Type != run.Type && r.Character == who), run];
                        if (hit.Full && !DummyStore.Put(DummyPath, run)) notes.Add("เก็บผลลงไฟล์ไม่ได้");
                    }
                    if (hit.Note != null) notes.Add(hit.Note);
                    ct.ThrowIfCancellationRequested();
                }
                return notes.Count > 0 ? string.Join(" · ", notes.Distinct()) : "ทดสอบเสร็จแล้ว · ตัวละครยืนอยู่ในแคมป์";
            });
        }
        finally
        {
            (_dummyBusy, _dummyNow, _dummyLive) = (false, null, null);
            TxtDummyState.Text = said ?? "";
            RenderDummy();
        }
    }

    int DummySecs => DummyStore.Seconds.Contains(_settings.DummySeconds) ? _settings.DummySeconds : 30;

    void RenderDummy()
    {
        _dummyRuns ??= DummyStore.Latest(DummyStore.Load(DummyPath));
        BtnDummyAll.IsEnabled = PnlDummySecs.IsEnabled = !_dummyBusy;
        BtnDummyStop.Visibility = _dummyBusy ? Visibility.Visible : Visibility.Collapsed;
        if (string.IsNullOrEmpty(TxtDummyState.Text))
            TxtDummyState.Text = "เปิดเกมและเข้าตัวละครไว้ แล้วกดทดสอบได้เลย ไม่ต้องเริ่มฟาร์ม · อยู่นอกแคมป์ แอปวาร์ปกลับให้ อาจเสียค่าวาร์ป";

        PnlDummySecs.Children.Clear();
        foreach (var n in DummyStore.Seconds)
        {
            var chip = new RadioButton { GroupName = "DummySecs", Content = $"{n} วิ", Style = (Style)FindResource("ChipBtn"), IsChecked = n == DummySecs };
            chip.Click += (_, _) => { _settings.DummySeconds = n; _settings.Save(SettingsPath); };
            PnlDummySecs.Children.Add(chip);
        }

        PnlDummy.Children.Clear();
        PnlDummy.ColumnDefinitions.Clear();
        for (int i = 0; i < DummyKind.All.Count; i++)
        {
            PnlDummy.ColumnDefinitions.Add(new ColumnDefinition());
            var card = DummyCard(DummyKind.All[i]);
            card.Margin = new Thickness(4 * i, 0, 4 * (DummyKind.All.Count - 1 - i), 0);
            Grid.SetColumn(card, i);
            PnlDummy.Children.Add(card);
        }
    }

    Border DummyCard(DummyKind kind)
    {
        bool on = _dummyNow == kind.Type;
        var run = _dummyRuns!.Find(r => r.Type == kind.Type);
        var d = on ? _dummyLive?.Stats : run?.Stats;
        var box = new StackPanel();
        box.Children.Add(Text(kind.Name, "Ink", 17, weight: FontWeights.Bold));
        box.Children.Add(Text(kind.Info, "Muted", 13));
        var go = new Button { Content = on ? "กำลังทดสอบ" : "ทดสอบตัวนี้", Style = (Style)FindResource("Btn2"), IsEnabled = !_dummyBusy, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 14) };
        go.Click += async (_, _) => await RunDummiesAsync([kind]);
        box.Children.Add(go);
        box.Children.Add(Text("DPS เฉลี่ย", "Muted", 14));
        box.Children.Add(Text(d == null ? "–" : d.Average.ToString("N0"), "Ember", 32, data: true, weight: FontWeights.Bold));
        var when = on ? _dummyLive?.Stats == null ? "ยังไม่เริ่มตี" : $"ตีไปแล้ว {_dummyLive.Seconds:0} จาก {DummySecs} วิ"
            : run == null ? "ยังไม่ได้ทดสอบ"
            : $"{run.Character} · {TimeZoneInfo.ConvertTime(run.At, Tz()):d/M HH:mm}" + (run.Full ? "" : $" · ไม่ครบเวลา ({run.Stats.ActiveSeconds:0} จาก {run.Planned} วิ)");
        box.Children.Add(Text(when, "Muted", 13));
        if (d != null)
        {
            var rows = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (var (name, value, note) in DummyStore.Rows(d))
            {
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, note == null ? 8 : 2) };
                var v = Text(value, "Ink", 14, data: true, weight: FontWeights.SemiBold);
                DockPanel.SetDock(v, Dock.Right);
                line.Children.Add(v);
                line.Children.Add(Text(name, "Ink", 14));
                rows.Children.Add(line);
                if (note == null) continue;
                var foot = Text(note, "Muted", 13);
                foot.Margin = new Thickness(0, 0, 0, 8);
                rows.Children.Add(foot);
            }
            box.Children.Add(rows);
            foreach (var (title, slices, most) in new[] { ("แยกตามสกิล", d.Skills, 15), ("แยกตามธาตุ", d.Elements, 20) })
            {
                var head = Text(title, "Ink", 15, weight: FontWeights.Bold);
                head.Margin = new Thickness(0, 10, 0, 8);
                box.Children.Add(head);
                var host = new StackPanel();
                FillDps(host, slices, d.Damage, most);
                box.Children.Add(host);
            }
        }
        return new Border { Style = (Style)FindResource("Card"), Child = box, VerticalAlignment = VerticalAlignment.Top };
    }
}
