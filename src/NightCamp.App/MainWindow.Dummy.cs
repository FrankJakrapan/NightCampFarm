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
    /// <summary>ผลในชุด A-B-C ของทุกตัวละคร · null = ต้องอ่านไฟล์ใหม่</summary>
    List<DummySet>? _dummySets;

    static string DummyPath => DummyStore.PathNextTo(StatePath!);
    static string DummySetsPath => DummySets.PathNextTo(StatePath!);

    async void DummyAll_Click(object sender, RoutedEventArgs e) => await RunDummiesAsync(DummyKind.All);
    void DummyStop_Click(object sender, RoutedEventArgs e) { if (_dummyBusy) { _errand?.Cancel(); TxtDummyState.Text = "กำลังหยุด..."; } }

    async Task RunDummiesAsync(IReadOnlyList<DummyKind> kinds)
    {
        if (_dummyBusy) return;
        if (_runner?.Running == true) { TxtDummyState.Text = "แอปฟาร์มอยู่ · กดหยุดฟาร์มก่อน แล้วกดทดสอบอีกครั้ง"; return; }
        if (_errand != null || _bagBusy) { TxtDummyState.Text = "แอปกำลังทำอย่างอื่นอยู่ · รอให้เสร็จแล้วกดอีกครั้ง"; return; }
        _dummyBusy = true;
        int secs = DummySecs;
        var slot = DummySlot;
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
                int kept = 0;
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
                        if (slot != null && hit.Full)
                        {
                            if (DummySets.Add(DummySetsPath, slot, run)) kept++; else notes.Add($"เก็บลงชุด {slot} ไม่ได้");
                            _dummySets = null;
                        }
                    }
                    if (hit.Note != null) notes.Add(hit.Note);
                    ct.ThrowIfCancellationRequested();
                }
                if (kept > 0) notes.Add($"เก็บลงชุด {slot} แล้ว {kept} ตัว");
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
    string? DummySlot => DummySets.Slots.Contains(_settings.DummySlot) ? _settings.DummySlot : null;

    void RenderDummy()
    {
        _dummyRuns ??= DummyStore.Latest(DummyStore.Load(DummyPath));
        BtnDummyAll.IsEnabled = PnlDummySecs.IsEnabled = PnlDummySlots.IsEnabled = !_dummyBusy;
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

        PnlDummySlots.Children.Clear();
        foreach (var s in DummySets.Slots.Prepend(""))
        {
            var chip = new RadioButton { GroupName = "DummySlot", Content = s == "" ? "ไม่เก็บ" : $"ชุด {s}", Style = (Style)FindResource("ChipBtn"), IsChecked = s == (DummySlot ?? "") };
            chip.Click += (_, _) => { _settings.DummySlot = s; _settings.Save(SettingsPath); };
            PnlDummySlots.Children.Add(chip);
        }
        RenderDummySets();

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

    /// <summary>ตารางเทียบชุด A-B-C ของตัวละครที่ทดสอบล่าสุด · ยังไม่มีผลในชุดไหนเลย = ไม่โชว์</summary>
    void RenderDummySets()
    {
        _dummySets ??= DummySets.Load(DummySetsPath);
        PnlDummySets.Children.Clear();
        var who = _dummyRuns!.FirstOrDefault()?.Character ?? _dummySets.MaxBy(s => s.At)?.Character;
        var mine = _dummySets.Where(s => s.Character == who).ToList();
        if (who == null || mine.Count == 0) return;

        var grid = new Grid();
        for (int i = 0; i <= DummySets.Slots.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Put(UIElement what, int col, int span = 1)
        {
            Grid.SetRow(what, grid.RowDefinitions.Count - 1);
            Grid.SetColumn(what, col);
            Grid.SetColumnSpan(what, span);
            grid.Children.Add(what);
        }
        void NewRow() => grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        NewRow();
        for (int i = 0; i < DummySets.Slots.Length; i++)
        {
            var slot = DummySets.Slots[i];
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var name = Text($"ชุด {slot}", "Ink", 17, weight: FontWeights.Bold);
            name.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(name);
            if (mine.Any(s => s.Slot == slot))
            {
                var clear = new Button { Content = "ล้าง", Style = (Style)FindResource("Btn2"), FontSize = 13, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(10, 0, 0, 0), IsEnabled = !_dummyBusy };
                clear.Click += (_, _) => ClearDummySet(slot, who);
                head.Children.Add(clear);
            }
            Put(head, i + 1);
        }
        foreach (var kind in DummyKind.All)
        {
            var sets = mine.Where(s => s.Type == kind.Type).ToList();
            if (sets.Count == 0) continue;
            NewRow();
            var title = new StackPanel { Margin = new Thickness(0, 14, 0, 6) };
            title.Children.Add(Text(kind.Name, "Ink", 15, weight: FontWeights.Bold));
            title.Children.Add(Text(DummySets.Verdict(sets), "Muted", 14));
            Put(title, 0, DummySets.Slots.Length + 1);
            var best = DummySets.Best(sets);
            bool first = true;
            foreach (var (label, values) in DummySets.Rows(sets))
            {
                NewRow();
                var l = Text(label, "Ink", 14);
                l.Margin = new Thickness(0, 0, 8, 5);
                Put(l, 0);
                for (int i = 0; i < values.Length; i++)
                {
                    var v = Text(values[i] ?? "–", values[i] == null ? "Muted" : first && DummySets.Slots[i] == best ? "Ember" : "Ink", first ? 17 : 14, data: true, weight: first ? FontWeights.Bold : FontWeights.Normal);
                    v.Margin = new Thickness(0, 0, 8, 5);
                    Put(v, i + 1);
                }
                first = false;
            }
        }
        var box = new StackPanel();
        box.Children.Add(Text($"เทียบชุด A-B-C · {who}", "Ink", 17, weight: FontWeights.Bold));
        grid.Margin = new Thickness(0, 10, 0, 0);
        box.Children.Add(grid);
        PnlDummySets.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = box, Margin = new Thickness(0, 0, 0, 12) });
    }

    void ClearDummySet(string slot, string who)
    {
        if (_dummyBusy || AppDialog.Show(this, $"ล้างผลในชุด {slot} ของ {who} ทุกหุ่นไหม? ล้างแล้วเอาคืนไม่ได้", "ล้างชุด " + slot,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!DummySets.Clear(DummySetsPath, slot, who)) AppDialog.Show(this, "เขียนไฟล์ไม่ได้ ลองใหม่อีกครั้ง", "ล้างชุด " + slot);
        _dummySets = null;
        RenderDummy();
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
