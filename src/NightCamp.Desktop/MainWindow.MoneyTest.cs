using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>
/// เมนู "ทดสอบแมปเงิน": หน้าตาและการทำงานแบบเดียวกับทดสอบแมป EXP แต่ตั้งค่าแยก และจัดอันดับตามเงินสุทธิต่อชั่วโมง
/// (เหรียญ + ของดรอปราคาขายลุงโกโก้ − ค่ายา) · ผลเก็บใน moneytest.json · ทดสอบได้ทีละอย่าง (EXP หรือเงิน)
/// </summary>
public partial class MainWindow
{
    string? _moneySig, _moneyListSig;
    ExpTestReport? _moneyFileReport;
    bool _moneyFileLoaded;
    string _moneyBand = "near", _moneyRegion = "";
    bool _moneyChipUi;

    static string MoneyTestPath => ExpTestStore.MoneyPathNextTo(StatePath!);

    ExpTestReport? MoneyReport
    {
        get
        {
            if (_engine is { } en) return en.LastMoneyTest;
            if (!_moneyFileLoaded) { _moneyFileLoaded = true; _moneyFileReport = ExpTestStore.Load(MoneyTestPath); }
            return _moneyFileReport;
        }
    }

    static string Coins(long v) => v.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture);

    void LoadMoneyTestUi()
    {
        var s = _settings;
        TbMoneyMin.Text = s.MoneyTestMinutes.ToString("0.#", CultureInfo.InvariantCulture);
        TbMoneyMaps.Text = s.MoneyTestMaps.ToString(CultureInfo.InvariantCulture);
        CbMoneyLv.IsChecked = s.MoneyTestLvOn;
        TbMoneyLvMin.Text = s.MoneyTestLvMin.ToString(CultureInfo.InvariantCulture);
        TbMoneyLvMax.Text = s.MoneyTestLvMax.ToString(CultureInfo.InvariantCulture);
        CbMoneyApply.IsChecked = s.MoneyTestApply;
        TbMoneyBackups.Text = s.MoneyTestBackups.ToString(CultureInfo.InvariantCulture);
        _moneyListSig = null; _moneySig = null;
        RefreshMoneyTest(null);
    }

    /// <summary>กดบันทึก: อ่านช่องในเมนูเก็บลงตั้งค่า (ช่องผ่านการตรวจค่าแล้ว)</summary>
    void ApplyMoneySettingsFromUi()
    {
        var s = _settings;
        var before = (s.MoneyTestMinutes, s.MoneyTestMaps, s.MoneyTestLvOn, s.MoneyTestLvMin, s.MoneyTestLvMax, s.MoneyTestApply, s.MoneyTestBackups);
        var picks = (s.MoneyTestMaps, s.MoneyTestLvOn, s.MoneyTestLvMin, s.MoneyTestLvMax);
        static int I(string t, int def, int lo, int hi) => int.TryParse(t.Trim(), out var v) ? Math.Clamp(v, lo, hi) : def;
        s.MoneyTestMinutes = double.TryParse(TbMoneyMin.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? Math.Clamp(m, AppSettings.MinExpTestMinutes, 30) : s.MoneyTestMinutes;
        s.MoneyTestMaps = I(TbMoneyMaps.Text, s.MoneyTestMaps, 1, 30);
        s.MoneyTestLvOn = CbMoneyLv.IsChecked == true;
        s.MoneyTestLvMin = I(TbMoneyLvMin.Text, s.MoneyTestLvMin, 1, 999);
        s.MoneyTestLvMax = I(TbMoneyLvMax.Text, s.MoneyTestLvMax, 1, 999);
        s.MoneyTestApply = CbMoneyApply.IsChecked == true;
        s.MoneyTestBackups = I(TbMoneyBackups.Text, s.MoneyTestBackups, 0, 10);
        if (picks != (s.MoneyTestMaps, s.MoneyTestLvOn, s.MoneyTestLvMin, s.MoneyTestLvMax)) ReplanMoneyTest();
        if (before != (s.MoneyTestMinutes, s.MoneyTestMaps, s.MoneyTestLvOn, s.MoneyTestLvMin, s.MoneyTestLvMax, s.MoneyTestApply, s.MoneyTestBackups))
            _log?.Write("setting", new { money_test = true, minutes = s.MoneyTestMinutes, maps = s.MoneyTestMaps, listed = s.MoneyTestList.Count, lv_on = s.MoneyTestLvOn, lv = $"{s.MoneyTestLvMin}-{s.MoneyTestLvMax}", apply = s.MoneyTestApply, backups = s.MoneyTestBackups });
        TbMoneyMin.Text = s.MoneyTestMinutes.ToString("0.#", CultureInfo.InvariantCulture);
        TbMoneyMaps.Text = s.MoneyTestMaps.ToString(CultureInfo.InvariantCulture);
        TbMoneyLvMin.Text = s.MoneyTestLvMin.ToString(CultureInfo.InvariantCulture);
        TbMoneyLvMax.Text = s.MoneyTestLvMax.ToString(CultureInfo.InvariantCulture);
        TbMoneyBackups.Text = s.MoneyTestBackups.ToString(CultureInfo.InvariantCulture);
        _moneyListSig = null;
        RefreshMoneyTest(null);
    }

    void ReplanMoneyTest()
    {
        if (_engine is not { MoneyTestRunning: true } en) return;
        if (_catalog.Count == 0) LoadCatalog();
        if (OpenMaps() is { Count: > 0 } cat) en.ReplanMoneyTest(cat);
    }

    void MoneyStep_Click(object sender, RoutedEventArgs e) => ExpStep_Click(sender, e);
    void MoneyFind_Changed(object sender, TextChangedEventArgs e) { _moneyListSig = null; RenderMoneyMapList(); }

    void MoneyRun_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty) { SaveSettings_Click(sender, e); if (_dirty) return; }
        const string title = "ทดสอบแมปเงิน";
        if (_engine is not { } en || _runner is not { Running: true })
        {
            AppDialog.Show(this, "กด ▶ เริ่มฟาร์ม ก่อน แล้วค่อยกดทดสอบ (แอปต้องเข้าเกมอยู่)", title);
            return;
        }
        if (en.MoneyTestRunning)
        {
            if (AppDialog.Show(this, "กำลังทดสอบอยู่ ต้องการยกเลิกไหม?\n\nแมปที่ทดสอบเสร็จแล้วยังดูได้ในแท็บผลลัพธ์ · แอปกลับไปฟาร์มแมปหลักเดิม", title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            en.CancelMoneyTest();
            _log?.Write("money_test_cancel_click", new { });
            _moneyListSig = null; _moneySig = null;
            RefreshMoneyTest(null);
            TxtMoneyNow.Text = "ยกเลิกการทดสอบแล้ว · กลับไปฟาร์มแมปหลัก";
            return;
        }
        if (en.ExpTestRunning) { AppDialog.Show(this, "กำลังทดสอบแมป EXP อยู่ ทดสอบได้ทีละอย่าง: รอให้จบ หรือยกเลิกในเมนูทดสอบแมป EXP ก่อน", title); return; }
        if (_runner.Paused) { AppDialog.Show(this, "แอปพักอยู่ (ดูอย่างเดียว) กด ▶ ทำต่อ ก่อน", title); return; }
        if (_catalog.Count == 0) LoadCatalog();
        var cat = OpenMaps();
        if (cat.Count == 0) { AppDialog.Show(this, "ยังไม่มีข้อมูลแมป: แอปอ่านจากเกมเองหลังเข้าเกม รอสักครู่แล้วกดใหม่", title); return; }
        if (ExpCharLv is not { } lv) { AppDialog.Show(this, "ยังไม่รู้เลเวลตัวละคร: รอแอปอ่านจอเกมสักรอบแล้วกดใหม่", title); return; }
        var q = MoneyTestPlan.Pick(cat, _settings, lv, en.State.MapStats);
        if (q.Count == 0)
        {
            var (lo, hi) = MoneyTestPlan.LvWindow(_settings, lv);
            AppDialog.Show(this, $"ไม่มีแมปที่เข้าได้ซึ่งมอนตัวสูงสุด Lv {lo}–{hi} · ปรับช่วงเลเวล หรือติ๊กแมปที่อยากลองในรายการ แล้วลองใหม่", title);
            return;
        }
        var total = q.Count * (_settings.MoneyTestMinutes + 1.5);
        var list = string.Join("\n", q.Select((m, i) => $"{i + 1}. {m.Name} (มอน Lv {m.LvMin}–{m.LvMax})"));
        var after = _settings.MoneyTestApply ? $"เสร็จแล้วตั้งแมปหลัก + แมปสำรอง {_settings.MoneyTestBackups} แมปตามผลให้เลย" : "เสร็จแล้วสรุปผลในแท็บผลลัพธ์ แล้วกลับไปฟาร์มแมปหลักเดิม";
        if (AppDialog.Show(this, $"ทดสอบ {q.Count} แมป แมปละ {_settings.MoneyTestMinutes:0.#} นาที (รวมเดินทางประมาณ {total:0} นาที)\n\n{list}\n\n{after}\n\nเริ่มเลยไหม?",
                title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        en.RequestMoneyTest(cat);
        _log?.Write("money_test_request", new { maps = q.Count, listed = _settings.MoneyTestList.Count, minutes = _settings.MoneyTestMinutes });
        TxtMoneyNow.Text = $"กำลังเริ่มทดสอบ {q.Count} แมป…";
    }

    void MoneyApply_Click(object sender, RoutedEventArgs e)
    {
        if (MoneyReport is not { } rep) return;
        var ranked = MoneyTestPlan.Rank(rep.Results, _settings.MaxPotionsPerMinute).Where(x => x.Ok).ToList();
        if (ranked.Count == 0) { AppDialog.Show(this, "ผลรอบนี้ไม่มีแมปที่ได้เงินและใช้ยาไม่เกินเกณฑ์", "ทดสอบแมปเงิน"); return; }
        var backs = ranked.Skip(1).Take(_settings.MoneyTestBackups).Select(x => x.R.Name).ToList();
        if (AppDialog.Show(this, $"ตั้งแมปหลักเป็น {ranked[0].R.Name}" + (backs.Count > 0 ? $"\nแมปสำรอง: {string.Join(", ", backs)}" : "\nไม่มีแมปสำรอง (ล้างรายการแมปสำรองเดิม)") + "\n\nตกลงไหม?",
                "ทดสอบแมปเงิน", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        string? msg;
        if (_engine is { } en) msg = en.ApplyMoneyTest(rep);
        else
        {
            msg = MoneyTestPlan.Apply(_settings, rep);
            ExpTestStore.Save(MoneyTestPath, rep);
            _log?.Write("exp_test_apply", new { main = rep.AppliedMain, backups = rep.AppliedBackups, money = true });
        }
        if (msg == null) return;
        _settings.Save(SettingsPath);
        SyncMapControls();
        _mapsAppliedSeen = _engine?.MapsAppliedAt;
        _moneySig = null;
        RefreshMoneyTest(null);
    }

    /// <summary>ทุกรอบตรวจ + ตอนแก้ตั้งค่าในเมนู: ปุ่ม สถานะ รายการแมป และผลลัพธ์ (การตั้งแมปตามผลจัดการใน RefreshExpTest)</summary>
    void RefreshMoneyTest(Observation? o)
    {
        if (o?.Level is { } lv) _expLv = lv;
        var en = _engine;
        bool running = en?.MoneyTestRunning == true;
        BtnMoneyRun.Content = running ? "⏹ ยกเลิกการทดสอบ" : "▶ เริ่มทดสอบ";
        if (running && en!.MoneyTestQueue is { } tq)
        {
            int i = Math.Min(en.State.TestIndex + 1, tq.Count);
            var cur = en.State.TestIndex >= 0 && en.State.TestIndex < tq.Count ? tq[en.State.TestIndex].Name : "-";
            var clock = en.State.TestMeasureSinceUtc != null
                ? $" · จับเวลาแล้ว {en.State.TestMeasuredMinutes(DateTimeOffset.UtcNow):0.0}/{_settings.MoneyTestMinutes:0.#} นาที"
                : en.State.TestBankMin > 0 ? $" · ออกจากแมปชั่วคราว (จับเวลาไปแล้ว {en.State.TestBankMin:0.0}/{_settings.MoneyTestMinutes:0.#} นาที)"
                : en.State.TestArriveUtc != null ? " · ถึงแล้ว รอ AUTO ตีก่อนเริ่มจับเวลา" : " · กำลังเดินทาง";
            TxtMoneyNow.Text = $"กำลังทดสอบ {i}/{tq.Count}: {cur}{clock}";
        }
        else if (running) TxtMoneyNow.Text = "กำลังเริ่มทดสอบ… (รอรอบตรวจถัดไป)";
        else if (en?.ExpTestRunning == true) TxtMoneyNow.Text = "กำลังทดสอบแมป EXP อยู่ ทดสอบได้ทีละอย่าง: รอให้จบก่อน";
        else if (!TxtMoneyNow.Text.StartsWith("ยกเลิก", StringComparison.Ordinal))
            TxtMoneyNow.Text = "แอปพาไปฟาร์มทีละแมปด้วยระบบของเกม (กด M เลือกแมป วาร์ป เปิด AUTO) จับเวลาแมปละกี่นาทีตามที่ตั้ง แล้วเทียบเงินที่ได้จริง (เหรียญ + ของดรอป − ค่ายา)";

        if (ExpCharLv is { } clv)
        {
            var (lo, hi) = MoneyTestPlan.LvWindow(_settings, clv);
            TxtMoneyLvAuto.Text = _settings.MoneyTestLvOn
                ? $"เลเวลตัวละครตอนนี้ {clv} · ลองแมปที่มอนตัวสูงสุด Lv {lo}–{hi}"
                : $"อัตโนมัติ: เลเวลตัว {clv} → ลองแมปที่มอนตัวสูงสุด Lv {lo}–{hi} (ต่ำกว่าตัวได้ {_settings.EasierMapMaxLevelBelow} · สูงกว่าได้ 4)";
        }
        else TxtMoneyLvAuto.Text = "อัตโนมัติ: ตามเลเวลตัวละคร (รู้เลเวลหลังแอปเข้าเกม)";
        RenderMoneyMapList();
        RenderMoneyResults();
    }

    void RenderMoneyMapList()
    {
        var s = _settings;
        if (_catalog.Count == 0) LoadCatalog();
        var lv = ExpCharLv;
        var find = TbMoneyFind.Text.Trim();
        var running = _engine is { MoneyTestRunning: true } ? _engine.MoneyTestQueue : null;
        int at = _engine?.State.TestIndex ?? -1;
        var sig = $"{(running == null ? "" : at + ":" + string.Join(",", running.Select(m => m.Name)) + _engine!.ExpTestReplanPending)}|{string.Join(",", s.MoneyTestList)}|{lv}|{_catalog.Count}|{s.MoneyTestMaps}|{s.MoneyTestLvOn}|{s.MoneyTestLvMin}|{s.MoneyTestLvMax}|{find}|{_moneyBand}|{_moneyRegion}";
        if (sig == _moneyListSig) return;
        _moneyListSig = sig;
        MoneyMapList.Children.Clear();
        MoneyQueueList.Children.Clear();
        TxtMoneyTickHead.Text = s.MoneyTestList.Count > 0 ? $"ติ๊กแล้ว {s.MoneyTestList.Count} แมป · ลองก่อนตามลำดับที่ติ๊ก (#1, #2, …)" : "ไม่ติ๊กเลย = แอปเลือกเองทั้งหมด";
        if (running != null) TxtMoneyTickHead.Text += "\nกำลังทดสอบอยู่: ติ๊กเพิ่มแล้วเข้าคิวรอบนี้ให้เลย ต่อจากแมปที่กำลังทดสอบ";
        if (_catalog.Count == 0)
        {
            TxtMoneyListSub.Text = "ยังไม่มีข้อมูลแมป: แอปอ่านจากเกมเองหลังเข้าเกม (ครั้งเดียว เก็บไว้ใช้ต่อ)";
            return;
        }
        var open = OpenMaps();
        if (running != null)
        {
            var q = _engine!.ExpTestReplanPending && lv is { } rlv ? MoneyTestPlan.Replan(running, at, open, s, rlv, _engine.State.MapStats) : running;
            int left = Math.Max(0, q.Count - at - 1);
            TxtMoneyListSub.Text = $"คิวของรอบที่กำลังทดสอบ {q.Count} แมป · เหลืออีก {left} แมปหลังจากแมปนี้";
            for (int i = 0; i < q.Count; i++)
            {
                bool mine = s.MoneyTestList.Contains(q[i].Name);
                MoneyQueueList.Children.Add(ExpQueueRow(i + 1, mine, q[i].Name, MapLine(q[i]), i == q.Count - 1, i < at ? "✔ ผ่านไปแล้ว" : i == at ? "⏳ กำลังทดสอบ" : null));
            }
        }
        else if (lv is { } clv)
        {
            var q = MoneyTestPlan.Pick(open, s, clv, _engine?.State.MapStats);
            int mine = q.Count(m => s.MoneyTestList.Contains(m.Name));
            TxtMoneyListSub.Text = q.Count == 0 ? "ไม่มีแมปที่เข้าได้ในช่วงเลเวลนี้"
                : $"ทดสอบ {q.Count} แมปตามลำดับนี้ · 📌 ติ๊กไว้ {mine} · 🤖 แอปเลือก {q.Count - mine} (เรียงจาก \"EXP ที่นี่\" ของเกม = ฆ่าได้เร็ว ของดรอปเยอะ · ช่วงเลเวลเดียวกันไม่เกิน 2 แมป)";
            int n = 0;
            foreach (var m in q) MoneyQueueList.Children.Add(ExpQueueRow(++n, s.MoneyTestList.Contains(m.Name), m.Name, MapLine(m), n == q.Count));
        }
        else TxtMoneyListSub.Text = "รู้เลเวลตัวละครแล้วจะโชว์แมปที่แอปเลือกให้ดู";

        var win = lv is { } wlv ? MoneyTestPlan.LvWindow(s, wlv) : ((int, int)?)null;
        var bandNow = win == null ? "all" : _moneyBand;
        bool Near(MapInfo m) => win is { } w && m.Blocked == null && m.LvMax >= w.Item1 && m.LvMax <= w.Item2;
        bool InBand(MapInfo m) => bandNow == "all" || Near(m);
        bool Found(MapInfo m) => find.Length == 0 || m.Name.Contains(find, StringComparison.OrdinalIgnoreCase) || m.Region.Contains(find, StringComparison.OrdinalIgnoreCase);
        var band = _catalog.Where(m => InBand(m) && Found(m)).ToList();
        var regions = band.Where(m => m.Region.Length > 0).GroupBy(m => m.Region).OrderBy(g => g.Min(m => m.LvMin)).ToList();
        if (_moneyRegion != "" && regions.All(g => g.Key != _moneyRegion)) _moneyRegion = "";
        MoneyChips(ChipMoneyBand, "MoneyBand", bandNow,
            win is { } bw ? [("near", $"เลเวลเหมาะกับตัว (มอน Lv {bw.Item1}–{bw.Item2}) {_catalog.Count(Near)}"), ("all", $"ทุกแมป {_catalog.Count}")] : [("all", $"ทุกแมป {_catalog.Count}")],
            t => _moneyBand = t);
        MoneyChips(ChipMoneyRegion, "MoneyRegion", _moneyRegion, [("", $"ทุกโซน {band.Count}"), .. regions.Select(g => (g.Key, $"{g.Key} {g.Count()}"))], t => _moneyRegion = t);
        var maps = _catalog.Where(m => s.MoneyTestList.Contains(m.Name) || band.Contains(m) && (_moneyRegion == "" || m.Region == _moneyRegion))
            .OrderByDescending(m => s.MoneyTestList.Contains(m.Name)).ThenBy(m => s.MoneyTestList.IndexOf(m.Name))
            .ThenBy(m => m.Blocked != null).ThenByDescending(m => m.LvMax).ThenByDescending(m => m.LvMin).ThenBy(m => m.Name).ToList();
        int shown = maps.Count(m => !s.MoneyTestList.Contains(m.Name));
        TxtMoneyShown.Text = shown == 0 ? "ไม่มีแมปตามตัวกรองนี้ · ลองกด \"ทุกแมป\" หรือ \"ทุกโซน\""
            : $"{shown} แมป · เรียงจากมอนเลเวลสูงไปต่ำ" + (s.MoneyTestList.Count > 0 ? " · แมปที่ติ๊กไว้อยู่บนสุดเสมอ" : "");
        foreach (var m in maps)
        {
            int idx = s.MoneyTestList.IndexOf(m.Name);
            var title = new TextBlock { Text = (idx >= 0 ? $"#{idx + 1}  " : "") + m.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            var sub = new TextBlock { Text = MapLine(m) + (m.Blocked is { } why ? $" · เข้าไม่ได้: {why}" : ""), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            sub.SetResourceReference(TextBlock.ForegroundProperty, m.Blocked != null ? "BadText" : "Muted");
            var cb = new CheckBox
            {
                IsChecked = idx >= 0, IsEnabled = m.Blocked == null || idx >= 0, Margin = new Thickness(0, 5, 0, 5), Tag = m.Name,
                Content = new StackPanel { Children = { title, sub } }, VerticalContentAlignment = VerticalAlignment.Top,
            };
            cb.Click += MoneyMapTick_Click;
            MoneyMapList.Children.Add(cb);
        }
    }

    void MoneyChips(WrapPanel panel, string group, string current, IEnumerable<(string Tag, string Text)> items, Action<string> pick)
    {
        _moneyChipUi = true;
        panel.Children.Clear();
        foreach (var (tag, text) in items)
        {
            var chip = new RadioButton { GroupName = group, Tag = tag, Content = text, Classes = { "chipbtn" }, IsChecked = tag == current };
            chip.Checked += (_, _) => { if (_moneyChipUi) return; pick(tag); _moneyListSig = null; Dispatcher.UIThread.Post(RenderMoneyMapList); };
            panel.Children.Add(chip);
        }
        _moneyChipUi = false;
    }

    void MoneyMapTick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string name } cb) return;
        var l = _settings.MoneyTestList.Where(n => n != name).ToList();
        if (cb.IsChecked == true) l.Add(name);
        _settings.MoneyTestList = l;
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { money_test_list = l.Count, map = name, on = cb.IsChecked == true });
        ReplanMoneyTest();
        _moneyListSig = null;
        RenderMoneyMapList();
    }

    /// <summary>แท็บผลลัพธ์: แมปที่ได้เงินดีสุด สรุป และตารางทุกแมป (ระหว่างทดสอบอัปเดตทีละแมป)</summary>
    void RenderMoneyResults()
    {
        var rep = MoneyReport;
        var en = _engine;
        bool running = en?.MoneyTestRunning == true;
        var tq = running ? en!.MoneyTestQueue : null;
        var sig = rep == null ? "none" : $"{rep.StartedAt:O}|{rep.Results.Count}|{rep.FinishedAt:O}|{rep.AppliedMain}|{rep.Cancelled}|{running}|{(tq == null ? "" : string.Join(",", tq.Select(m => m.Name)))}|{en?.State.TestIndex}|{_settings.MaxPotionsPerMinute}";
        if (sig == _moneySig) return;
        _moneySig = sig;
        MoneyRows.Children.Clear();
        var tz = Tz();
        if (rep == null)
        {
            TxtMoneyBest.Text = "ยังไม่เคยทดสอบ";
            TxtMoneySum.Text = "ตั้งค่าในแท็บ ตั้งค่าทดสอบ แล้วกด ▶ เริ่มทดสอบ (ต้องกด ▶ เริ่มฟาร์ม ก่อน)";
            BtnMoneyApply.IsEnabled = false;
            return;
        }
        var ranked = MoneyTestPlan.Rank(rep.Results, _settings.MaxPotionsPerMinute);
        var best = ranked.FirstOrDefault(x => x.Ok).R;
        string when = $"เริ่ม {TimeZoneInfo.ConvertTime(rep.StartedAt, tz):d MMM HH:mm}" + (rep.FinishedAt is { } f ? $"–{TimeZoneInfo.ConvertTime(f, tz):HH:mm}" : "");
        string how = $"เลเวลตัว {rep.Level} · แมปละ {rep.MinutesPerMap:0.#} นาที · " + (rep.FromList ? "แมปที่ติ๊กไว้ + แอปเลือกเพิ่ม" : "แอปเลือกเอง") + (rep.LvRange != null ? $" (มอนตัวสูงสุด Lv {rep.LvRange})" : "");
        if (running && rep.FinishedAt == null)
            TxtMoneyBest.Text = $"กำลังทดสอบ… ทดสอบแล้ว {rep.Results.Count}/{tq?.Count ?? rep.Results.Count} แมป" + (best != null ? $" · ตอนนี้ดีสุด {best.Name} ({best.MoneyPerMin * 60:#,0} เหรียญ/ชม.)" : "");
        else if (best != null)
            TxtMoneyBest.Text = $"🏆 แมปที่ได้เงินดีสุด: {best.Name} · {best.MoneyPerMin * 60:#,0} เหรียญต่อชั่วโมง (สุทธิ)";
        else TxtMoneyBest.Text = rep.Cancelled ? "ยกเลิกกลางทาง: ยังไม่มีแมปที่วัดได้" : "ไม่มีแมปที่ได้เงินและใช้ยาไม่เกินเกณฑ์";
        var lines = new List<string> { when + " · " + how };
        if (rep.Cancelled) lines.Add("ยกเลิกกลางทาง (โชว์เฉพาะแมปที่ทดสอบเสร็จ)");
        if (best != null)
            lines.Add($"{best.Name}: เหรียญ {Coins((best.GoldPerMin ?? 0) * 60)} · ของดรอป {Coins((best.LootPerMin ?? 0) * 60)} · ค่ายา {Coins(-(best.PotionCostPerMin ?? 0) * 60)} ต่อชั่วโมง");
        if (rep.AppliedMain != null)
            lines.Add($"✅ ตั้งแมปหลักเป็น {rep.AppliedMain}" + (rep.AppliedBackups is { Count: > 0 } ab ? $" · แมปสำรอง {string.Join(", ", ab)}" : "") + " แล้ว");
        else if (best != null && rep.FinishedAt != null)
            lines.Add("ยังไม่ได้เอาไปตั้งแมป: กดปุ่ม ✅ ตั้งแมปหลัก/สำรองตามผลนี้");
        TxtMoneySum.Text = string.Join("\n", lines);
        BtnMoneyApply.IsEnabled = !running && best != null;

        MoneyRows.Children.Add(MoneyRow(true, "#", "แมป", "มอน Lv", "สุทธิ/ชม.", "เหรียญ/ชม.", "ของดรอป/ชม.", "ค่ายา/ชม.", "ยา/นาที", "ผล", null));
        int rank = 0;
        foreach (var (r, ok, why) in ranked)
        {
            string? brush = ok ? (rank == 0 ? "GoodText" : null) : r.MoneyPerMin is > 0 ? "Warn" : "BadText";
            string H(long? v) => v is { } x ? Coins(x * 60) : "–";
            MoneyRows.Children.Add(MoneyRow(false, ok ? (++rank).ToString(CultureInfo.InvariantCulture) : "–", r.Name, $"{r.LvMin}–{r.LvMax}",
                H(r.MoneyPerMin), H(r.GoldPerMin), H(r.LootPerMin), r.PotionCostPerMin is { } pc ? Coins(-pc * 60) : "–",
                r.RedPerMin is { } red ? $"{red:0.0}" : "–",
                ok ? (rank == 1 ? "ดีสุด" : "ใช้ได้") + (r.Minutes is { } mm ? $" · วัด {mm:0.#} นาที" : "") : why ?? "", brush));
        }
        if (tq != null)
            for (int i = Math.Max(0, en!.State.TestIndex); i < tq.Count; i++)
            {
                var m = tq[i];
                if (rep.Results.Any(r => r.Name == m.Name)) continue;
                MoneyRows.Children.Add(MoneyRow(false, "", m.Name, $"{m.LvMin}–{m.LvMax}", "", "", "", "", "", i == en.State.TestIndex ? "กำลังทดสอบ" : "รอทดสอบ", "Muted"));
            }
    }

    static Border MoneyRow(bool head, string rank, string name, string lv, string net, string coins, string loot, string pots, string red, string note, string? brush)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        foreach (var w in new[] { 34.0, -1, 70, 96, 90, 100, 84, 64, 170 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
        string[] cells = [rank, name, lv, net, coins, loot, pots, red, note];
        for (int c = 0; c < cells.Length; c++)
        {
            bool num = c is >= 2 and <= 7;
            var t = new TextBlock
            {
                Text = cells[c], FontSize = head ? 12.5 : 14, FontWeight = head || c == 3 || c == 1 && brush == "GoodText" ? FontWeight.SemiBold : FontWeight.Normal,
                TextWrapping = c == 1 || c == 8 ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = num ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, 0, num ? 12 : 8, 0),
            };
            t.SetResourceReference(TextBlock.ForegroundProperty, head ? "Muted" : brush ?? "Ink");
            Grid.SetColumn(t, c);
            g.Children.Add(t);
        }
        var b = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 2, 0, 2) };
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return b;
    }
}
