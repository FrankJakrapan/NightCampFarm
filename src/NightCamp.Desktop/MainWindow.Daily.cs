using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>แท็บเช็คอินและรายวัน · ตัวช่วยที่แท็บสเตตัส สกิล และรูนใช้ร่วมกัน</summary>
public partial class MainWindow
{
    DailySnapshot? _daily;
    bool _dailyUi = true;

    // ---------- ตัวช่วยร่วม ----------

    /// <summary>ทำงานในเกมหนึ่งอย่างจากปุ่มในแท็บ · ฟาร์มอยู่ = แทรกระหว่างรอบ · ไม่สำเร็จ = null และบอกเหตุผลใน say</summary>
    async Task<T?> AskGameAsync<T>(TextBlock say, string doing, Func<CdpGame, CancellationToken, Task<T?>> work) where T : class
    {
        if (_errand != null || _bagBusy) { say.Text = "แอปกำลังทำอย่างอื่นอยู่ · รอให้เสร็จแล้วกดอีกครั้ง"; return null; }
        BagBusy(true);
        PnlDaily.IsEnabled = PnlStat.IsEnabled = PnlSkill.IsEnabled = PnlRune.IsEnabled = false;
        say.Text = doing + (Farming ? " (รอแอปทำขั้นที่ค้างอยู่ให้จบก่อน)" : "");
        T? got = null;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            if (!await WithGameAsync(async (game, ct) =>
            {
                async Task<CommandResult> Do()
                {
                    if ((await game.ObserveAsync(ct)).Screen != GameScreen.InGame) return CommandResult.Fail("ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอีกครั้ง");
                    got = await work(game, ct);
                    return CommandResult.Success();
                }
                var r = _runner is { Running: true } run ? await run.BetweenTicksAsync(Do, ct) : await Do();
                if (!r.Ok) throw new InvalidOperationException(r.Detail);
            }, limit.Token)) { say.Text = NoGame; return null; }
            if (got == null) say.Text = "อ่านจากเกมไม่ได้ · รอเกมโหลดเสร็จแล้วกดอีกครั้ง";
            return got;
        }
        catch (OperationCanceledException) { say.Text = "ใช้เวลานานเกินไป หยุดไว้ก่อน · กดอ่านอีกครั้งเพื่อดูว่าทำไปถึงไหน"; }
        catch (Exception ex) { say.Text = "ไม่สำเร็จ: " + ex.Message; }
        finally { BagBusy(false); PnlDaily.IsEnabled = PnlStat.IsEnabled = PnlSkill.IsEnabled = PnlRune.IsEnabled = true; }
        return null;
    }

    static T Must<T>(CommandResult r, T? v) where T : class => v ?? throw new InvalidOperationException(r.Detail ?? "เกมไม่ตอบ");

    static Border LineRow(Control left, params Control[] right)
    {
        var dock = new DockPanel();
        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        foreach (var r in right) side.Children.Add(r);
        DockPanel.SetDock(side, Dock.Right);
        dock.Children.Add(side);
        dock.Children.Add(left);
        var row = new Border { Child = dock, Padding = new Thickness(0, 8, 0, 8), BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent };
        row.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return row;
    }

    static StackPanel Lines(params (string Text, string Color, double Size)[] lines)
    {
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (t, c, s) in lines) if (t.Length > 0) p.Children.Add(Text(t, c, s, weight: s >= 14.5 ? FontWeight.SemiBold : null));
        return p;
    }

    Button SmallButton(string text, string name, Action click, bool on = true)
    {
        var b = new Button { Content = text, Classes = { "btn2" }, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = on };
        Avalonia.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    Border CardOf(Control body)
    {
        var card = new Border { Classes = { "card" }, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(20, 14, 20, 14), Child = body };
        return card;
    }

    CheckBox SwitchOf(string text, bool on, Action<bool> set)
    {
        var cb = new CheckBox { Content = text, Classes = { "switch" }, IsChecked = on };
        cb.Click += (_, _) => set(cb.IsChecked == true);
        return cb;
    }

    // ---------- เช็คอินและรายวัน ----------

    void OpenDaily()
    {
        _dailyUi = true;
        CbDailyCheckIn.IsChecked = _settings.DailyCheckIn;
        CbDailyQuests.IsChecked = _settings.DailyQuests;
        CbDailyUse.IsChecked = _settings.DailyUseItems;
        _dailyUi = false;
        RenderDaily();
    }

    void DailyRule_Click(object sender, RoutedEventArgs e)
    {
        if (_dailyUi) return;
        _settings.DailyCheckIn = CbDailyCheckIn.IsChecked == true;
        _settings.DailyQuests = CbDailyQuests.IsChecked == true;
        _settings.DailyUseItems = CbDailyUse.IsChecked == true;
        _settings.Save(SettingsPath);
        RenderDaily();
    }

    async void DailyRead_Click(object sender, RoutedEventArgs e) => await DailyAsync(new DailyCmd(), "กำลังอ่านกิจกรรมในเกม...");

    async void DailyClaim_Click(object sender, RoutedEventArgs e) => await DailyAsync(new DailyCmd(true, true, _settings.DailyUseItems), "กำลังรับเช็คอินและงานรายวัน...");

    async Task DailyAsync(DailyCmd cmd, string doing)
    {
        if (await AskGameAsync(TxtDailyState, doing, async (game, ct) => { var r = await game.ExecuteAsync(cmd, ct); return Must(r, r.Daily); }) is not { } d) return;
        if (_log != null && (d.Claimed.Count > 0 || d.Note != null)) Engine.NoteDaily(_log, d, auto: false);
        TakeDaily(d);
    }

    void TakeDaily(DailyResult d)
    {
        _daily = d.Box;
        TxtDailyState.Text = $"อ่านล่าสุด {d.Box.AtUtc.ToLocalTime():HH:mm}" + (d.Claimed.Count > 0 ? $" · รับแล้ว {d.Claimed.Count} อย่าง: {string.Join(", ", d.Claimed.Select(r => r.Name))}" : "") + (d.Note != null ? " · " + d.Note : "");
        RenderDaily();
    }

    void RenderDaily()
    {
        TxtDailyAuto.Text = !_settings.DailyCheckIn && !_settings.DailyQuests ? "ปิดอยู่ · แอปไม่รับให้เอง"
            : "ทำงานตอนฟาร์ม · ดูทุก 10 นาที มีอะไรรับได้ค่อยเปิดหน้ากิจกรรมไปกดรับ";
        PnlDaily.Children.Clear();
        if (_daily is not { } d)
        {
            PnlDaily.Children.Add(CardOf(Lines(("ยังไม่ได้อ่านกิจกรรม", "Ink", 17), ("เข้าเกมแล้วกด \"อ่านกิจกรรม\" แอปจะบอกว่าวันนี้เช็คอินหรือยัง และงานไหนรับรางวัลได้แล้ว", "Muted", 14))));
            BtnDailyClaim.IsEnabled = false;
            return;
        }
        BtnDailyClaim.IsEnabled = d.Wanted(new DailyCmd(true, true, _settings.DailyUseItems)).Count > 0;
        foreach (var tab in d.Rows.GroupBy(r => r.Tab))
        {
            var body = new StackPanel();
            int ready = tab.Count(r => r.Ready);
            body.Children.Add(Lines((tab.First().TabName, "Ink", 17), (ready > 0 ? $"รับได้ {ready} อย่าง" : "ตอนนี้ไม่มีอะไรให้รับ", ready > 0 ? "GoodText" : "Muted", 13)));
            foreach (var r in tab)
            {
                var how = r.Need > 1 ? $"{Math.Min(r.Have, r.Need):#,0} / {r.Need:#,0}" : "";
                var info = string.Join(" · ", new[] { how, r.Sub, r.Uses && r.Ready ? "กดรับแล้วเกมหักของที่ส่ง" : "" }.Where(x => x.Length > 0));
                var left = Lines((r.Name, "Ink", 14.5), (r.Rewards, r.Ready ? "GoodText" : "Muted", 13.5), (info, "Muted", 12.5));
                body.Children.Add(LineRow(left, r.Ready ? SmallButton("รับ", "รับ " + r.Name, async () => await DailyAsync(new DailyCmd(Keys: [r.Key]), $"กำลังรับ {r.Name}..."))
                    : Text(r.State == "done" ? "รับแล้ว" : "ยังไม่ครบ", r.State == "done" ? "GoodText" : "Muted", 13)));
            }
            PnlDaily.Children.Add(CardOf(body));
        }
    }
}
