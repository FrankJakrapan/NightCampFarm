using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>
/// เมนู "ทดสอบแมป EXP": ตั้งค่า (แมปละกี่นาที · ให้แอปเลือกเอง/เลือกจากรายการ · ช่วงเลเวลมอน · เอาผลไปตั้งแมป)
/// กับแท็บผลลัพธ์ (อันดับแมปจาก EXP ที่ได้จริง) · ตั้งค่าในเมนูนี้กดบันทึกที่แถบล่าง (Ctrl+S) · ติ๊กแมปในรายการมีผลทันที
/// </summary>
public partial class MainWindow
{
    int? _expLv;
    string? _expSig, _expListSig;
    DateTimeOffset? _mapsAppliedSeen;
    ExpTestReport? _expFileReport;
    bool _expFileLoaded;
    // ตัวกรองรายการ "เลือกแมปที่อยากลองแน่ ๆ": near = ช่วงเลเวลเดียวกับที่แอปเลือกให้ · all = ทุกแมป · โซน "" = ทุกโซน
    string _expBand = "near", _expRegion = "";
    bool _expChipUi;

    static string ExpTestPath => ExpTestStore.PathNextTo(StatePath!);

    ExpTestReport? ExpReport
    {
        get
        {
            if (_engine is { } en) return en.LastExpTest;
            if (!_expFileLoaded) { _expFileLoaded = true; _expFileReport = ExpTestStore.Load(ExpTestPath); }
            return _expFileReport;
        }
    }

    int? ExpCharLv => _expLv ?? CharLevel;

    void LoadExpTestUi()
    {
        var s = _settings;
        TbExpMin.Text = s.ExpTestMinutes.ToString("0.#", CultureInfo.InvariantCulture);
        TbExpMaps.Text = s.ExpTestMaps.ToString(CultureInfo.InvariantCulture);
        CbExpLv.IsChecked = s.ExpTestLvOn;
        TbExpLvMin.Text = s.ExpTestLvMin.ToString(CultureInfo.InvariantCulture);
        TbExpLvMax.Text = s.ExpTestLvMax.ToString(CultureInfo.InvariantCulture);
        CbExpApply.IsChecked = s.ExpTestApply;
        TbExpBackups.Text = s.ExpTestBackups.ToString(CultureInfo.InvariantCulture);
        TbExpEvery.Text = s.ExpTestEveryLv.ToString(CultureInfo.InvariantCulture);
        _expListSig = null; _expSig = null;
        RefreshExpTest(null);
    }

    /// <summary>กดบันทึก: อ่านช่องในเมนูเก็บลงตั้งค่า (ช่องผ่านการตรวจค่าแล้ว · บันทึกไฟล์ทีเดียวพร้อมหน้าอื่น)</summary>
    void ApplyExpSettingsFromUi()
    {
        var s = _settings;
        var before = (s.ExpTestMinutes, s.ExpTestMaps, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax, s.ExpTestApply, s.ExpTestBackups, s.ExpTestEveryLv);
        var picks = (s.ExpTestMaps, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax);
        static int I(string t, int def, int lo, int hi) => int.TryParse(t.Trim(), out var v) ? Math.Clamp(v, lo, hi) : def;
        s.ExpTestMinutes = double.TryParse(TbExpMin.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? Math.Clamp(m, AppSettings.MinExpTestMinutes, 30) : s.ExpTestMinutes;
        s.ExpTestMaps = I(TbExpMaps.Text, s.ExpTestMaps, 1, 30);
        s.ExpTestLvOn = CbExpLv.IsChecked == true;
        s.ExpTestLvMin = I(TbExpLvMin.Text, s.ExpTestLvMin, 1, 999);
        s.ExpTestLvMax = I(TbExpLvMax.Text, s.ExpTestLvMax, 1, 999);
        s.ExpTestApply = CbExpApply.IsChecked == true;
        s.ExpTestBackups = I(TbExpBackups.Text, s.ExpTestBackups, 0, 10);
        s.ExpTestEveryLv = I(TbExpEvery.Text, s.ExpTestEveryLv, 0, 100);
        if (picks != (s.ExpTestMaps, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax)) ReplanExpTest();
        if (before != (s.ExpTestMinutes, s.ExpTestMaps, s.ExpTestLvOn, s.ExpTestLvMin, s.ExpTestLvMax, s.ExpTestApply, s.ExpTestBackups, s.ExpTestEveryLv))
            _log?.Write("setting", new { exp_test = true, minutes = s.ExpTestMinutes, maps = s.ExpTestMaps, listed = s.ExpTestList.Count, lv_on = s.ExpTestLvOn, lv = $"{s.ExpTestLvMin}-{s.ExpTestLvMax}", apply = s.ExpTestApply, backups = s.ExpTestBackups, every_lv = s.ExpTestEveryLv });
        // โชว์ค่าที่ใช้จริง (ปรับเข้าช่วงแล้ว)
        TbExpMin.Text = s.ExpTestMinutes.ToString("0.#", CultureInfo.InvariantCulture);
        TbExpMaps.Text = s.ExpTestMaps.ToString(CultureInfo.InvariantCulture);
        TbExpLvMin.Text = s.ExpTestLvMin.ToString(CultureInfo.InvariantCulture);
        TbExpLvMax.Text = s.ExpTestLvMax.ToString(CultureInfo.InvariantCulture);
        TbExpBackups.Text = s.ExpTestBackups.ToString(CultureInfo.InvariantCulture);
        TbExpEvery.Text = s.ExpTestEveryLv.ToString(CultureInfo.InvariantCulture);
        _expListSig = null;
        RefreshExpTest(null);
    }

    List<MapInfo> OpenMaps() => _catalog.Where(m => m.Blocked == null).ToList();

    /// <summary>กำลังทดสอบอยู่: แมปที่ติ๊กเพิ่ม/เอาออกและจำนวนแมปที่แก้ มีผลกับแมปที่ยังไม่ถึงคิวในรอบนี้เลย</summary>
    void ReplanExpTest()
    {
        if (_engine is not { ExpTestRunning: true } en) return;
        if (_catalog.Count == 0) LoadCatalog();
        if (OpenMaps() is { Count: > 0 } cat) en.ReplanExpTest(cat);
    }

    /// <summary>ปุ่ม −/+ ข้างช่องตัวเลข (Tag = ชื่อช่อง|ทีละเท่าไร) · แก้ค่าในช่อง (กดบันทึกทีหลัง)</summary>
    void ExpStep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string t } || t.Split('|') is not [var name, var step] || FindName(name) is not TextBox tb) return;
        double.TryParse(tb.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v);
        tb.Text = Math.Max(0, v + double.Parse(step, CultureInfo.InvariantCulture)).ToString("0.#", CultureInfo.InvariantCulture);
    }
    void ExpFind_Changed(object sender, TextChangedEventArgs e) { _expListSig = null; RenderExpMapList(); }

    void ExpRun_Click(object sender, RoutedEventArgs e)
    {
        // มีค่าที่แก้ค้างไว้: บันทึกก่อน ทดสอบด้วยค่าบนจอ (ค่าผิด = ไม่เริ่ม ดูข้อความที่แถบบันทึก)
        if (_dirty) { SaveSettings_Click(sender, e); if (_dirty) return; }
        const string title = "ทดสอบแมป EXP";
        if (_engine is not { } en || _runner is not { Running: true })
        {
            AppDialog.Show(this, "กด ▶ เริ่มฟาร์ม ก่อน แล้วค่อยกดทดสอบ (แอปต้องเข้าเกมอยู่)", title);
            return;
        }
        if (en.ExpTestRunning)
        {
            if (AppDialog.Show(this, "กำลังทดสอบอยู่ ต้องการยกเลิกไหม?\n\nแมปที่ทดสอบเสร็จแล้วยังดูได้ในแท็บผลลัพธ์ · แอปกลับไปฟาร์มแมปหลักเดิม\n(อยากเพิ่มแมปไม่ต้องยกเลิก ติ๊กในรายการได้เลย)", title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            en.CancelExpTest();
            _log?.Write("exp_test_cancel_click", new { });
            _expListSig = null; _expSig = null;
            RefreshExpTest(null);
            TxtExpNow.Text = "ยกเลิกการทดสอบแล้ว · กลับไปฟาร์มแมปหลัก";
            return;
        }
        if (en.MoneyTestRunning) { AppDialog.Show(this, "กำลังทดสอบแมปเงินอยู่ ทดสอบได้ทีละอย่าง: รอให้จบ หรือยกเลิกในเมนูทดสอบแมปเงินก่อน", title); return; }
        if (_runner.Paused) { AppDialog.Show(this, "แอปพักอยู่ (ดูอย่างเดียว) กด ▶ ทำต่อ ก่อน", title); return; }
        if (_catalog.Count == 0) LoadCatalog();
        var cat = OpenMaps();
        if (cat.Count == 0) { AppDialog.Show(this, "ยังไม่มีข้อมูลแมป: แอปอ่านจากเกมเองหลังเข้าเกม รอสักครู่แล้วกดใหม่", title); return; }
        if (ExpCharLv is not { } lv) { AppDialog.Show(this, "ยังไม่รู้เลเวลตัวละคร: รอแอปอ่านจอเกมสักรอบแล้วกดใหม่", title); return; }
        var q = ExpTestPlan.Pick(cat, _settings, lv, en.State.MapStats);
        if (q.Count == 0)
        {
            var (lo, hi) = ExpTestPlan.LvWindow(_settings, lv);
            AppDialog.Show(this, $"ไม่มีแมปที่เข้าได้ซึ่งมอนตัวสูงสุด Lv {lo}–{hi} · ปรับช่วงเลเวล หรือติ๊กแมปที่อยากลองในรายการ แล้วลองใหม่", title);
            return;
        }
        var total = q.Count * (_settings.ExpTestMinutes + 1.5);
        var list = string.Join("\n", q.Select((m, i) => $"{i + 1}. {m.Name} (มอน Lv {m.LvMin}–{m.LvMax})"));
        var after = _settings.ExpTestApply ? $"เสร็จแล้วตั้งแมปหลัก + แมปสำรอง {_settings.ExpTestBackups} แมปตามผลให้เลย" : "เสร็จแล้วสรุปผลในแท็บผลลัพธ์ แล้วกลับไปฟาร์มแมปหลักเดิม";
        if (AppDialog.Show(this, $"ทดสอบ {q.Count} แมป แมปละ {_settings.ExpTestMinutes:0.#} นาที (รวมเดินทางประมาณ {total:0} นาที)\n\n{list}\n\n{after}\n\nเริ่มเลยไหม?",
                title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        en.RequestExpTest(cat);
        _log?.Write("exp_test_request", new { maps = q.Count, listed = _settings.ExpTestList.Count, minutes = _settings.ExpTestMinutes });
        TxtExpNow.Text = $"กำลังเริ่มทดสอบ {q.Count} แมป…";
    }

    void ExpApply_Click(object sender, RoutedEventArgs e)
    {
        if (ExpReport is not { } rep) return;
        var ranked = ExpTestPlan.Rank(rep.Results, _settings.MaxPotionsPerMinute).Where(x => x.Ok).ToList();
        if (ranked.Count == 0) { AppDialog.Show(this, "ผลรอบนี้ไม่มีแมปที่วัดได้และใช้ยาไม่เกินเกณฑ์", "ทดสอบแมป EXP"); return; }
        var backs = ranked.Skip(1).Take(_settings.ExpTestBackups).Select(x => x.R.Name).ToList();
        if (AppDialog.Show(this, $"ตั้งแมปหลักเป็น {ranked[0].R.Name}" + (backs.Count > 0 ? $"\nแมปสำรอง: {string.Join(", ", backs)}" : "\nไม่มีแมปสำรอง (ล้างรายการแมปสำรองเดิม)") + "\n\nตกลงไหม?",
                "ทดสอบแมป EXP", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        string? msg;
        if (_engine is { } en) msg = en.ApplyExpTest(rep);
        else
        {
            msg = ExpTestPlan.Apply(_settings, rep);
            ExpTestStore.Save(ExpTestPath, rep);
            _log?.Write("exp_test_apply", new { main = rep.AppliedMain, backups = rep.AppliedBackups });
        }
        if (msg == null) return;
        _settings.Save(SettingsPath);
        SyncMapControls();
        _mapsAppliedSeen = _engine?.MapsAppliedAt;
        _expSig = null;
        RefreshExpTest(null);
    }

    /// <summary>แอปตั้งแมปหลัก/สำรองใหม่: ช่องเลือกแมปในหน้าตั้งค่าให้ตรง (ไม่นับเป็นการแก้ตั้งค่าค้าง)</summary>
    void SyncMapControls()
    {
        bool was = _loadingUi;
        _loadingUi = true;
        try
        {
            if (!CbMainRegion.Items.Contains(_settings.MainMap.Region)) CbMainRegion.Items.Add(_settings.MainMap.Region);
            CbMainRegion.SelectedItem = _settings.MainMap.Region;
            FillMaps(CbMainRegion, CbMainMap, _settings.MainMap);
            LstBackups.Items.Clear();
            foreach (var b in _settings.BackupMaps) LstBackups.Items.Add(new MapItem(Find(b), BackupWarn(Find(b))));
        }
        finally { _loadingUi = was; }
        MainMap_Changed(this, null!);
    }

    /// <summary>ทุกรอบตรวจ + ตอนแก้ตั้งค่าในเมนู: ปุ่ม สถานะ รายการแมป และผลลัพธ์</summary>
    void RefreshExpTest(Observation? o)
    {
        if (o?.Level is { } lv) _expLv = lv;
        var en = _engine;
        // แอปตั้งแมปตามผลทดสอบเอง (ติ๊กไว้): บันทึกการตั้งค่า + ช่องเลือกแมปให้ตรง
        if (en?.MapsAppliedAt is { } at && at != _mapsAppliedSeen)
        {
            _mapsAppliedSeen = at;
            _settings.Save(SettingsPath);
            SyncMapControls();
        }
        bool running = en?.ExpTestRunning == true;
        BtnExpRun.Content = running ? "⏹ ยกเลิกการทดสอบ" : "▶ เริ่มทดสอบ";
        if (running && en!.ExpTestQueue is { } tq)
        {
            int i = Math.Min(en.State.TestIndex + 1, tq.Count);
            var cur = en.State.TestIndex >= 0 && en.State.TestIndex < tq.Count ? tq[en.State.TestIndex].Name : "-";
            var clock = en.State.TestMeasureSinceUtc != null
                ? $" · จับเวลาแล้ว {en.State.TestMeasuredMinutes(DateTimeOffset.UtcNow):0.0}/{_settings.ExpTestMinutes:0.#} นาที"
                : en.State.TestBankMin > 0 ? $" · ออกจากแมปชั่วคราว (จับเวลาไปแล้ว {en.State.TestBankMin:0.0}/{_settings.ExpTestMinutes:0.#} นาที)"
                : en.State.TestArriveUtc != null ? " · ถึงแล้ว รอ AUTO ตีก่อนเริ่มจับเวลา" : " · กำลังเดินทาง";
            TxtExpNow.Text = $"กำลังทดสอบ {i}/{tq.Count}: {cur}{clock}";
        }
        else if (running) TxtExpNow.Text = "กำลังเริ่มทดสอบ… (รอรอบตรวจถัดไป)";
        else if (en?.MoneyTestRunning == true) TxtExpNow.Text = "กำลังทดสอบแมปเงินอยู่ ทดสอบได้ทีละอย่าง: รอให้จบก่อน";
        else if (!TxtExpNow.Text.StartsWith("ยกเลิก", StringComparison.Ordinal))
            TxtExpNow.Text = "";

        if (ExpCharLv is { } clv)
        {
            var (lo, hi) = ExpTestPlan.LvWindow(_settings, clv);
            TxtExpLvAuto.Text = _settings.ExpTestLvOn
                ? $"เลเวลตัวละครตอนนี้ {clv} · ลองแมปที่มอนตัวสูงสุด Lv {lo}–{hi}"
                : $"อัตโนมัติ: เลเวลตัว {clv} → ลองแมปที่มอนตัวสูงสุด Lv {lo}–{hi} (ต่ำกว่าตัวได้ {_settings.EasierMapMaxLevelBelow} · สูงกว่าได้ 4)";
        }
        else TxtExpLvAuto.Text = "อัตโนมัติ: ตามเลเวลตัวละคร (รู้เลเวลหลังแอปเข้าเกม)";
        int every = _settings.ExpTestEveryLv;
        TxtExpEvery.Text = every <= 0
            ? "0 = ปิด · ตั้งเช่น 5 = เลเวลขึ้นครบทุก 5 เลเวล แอปเริ่มทดสอบให้เองด้วยตั้งค่าในหน้านี้ (เหมือนกด ▶ เริ่มทดสอบ)"
            : (en?.ExpTestAutoNextLv is { } next
                ? $"ทดสอบรอบถัดไปตอนถึง Lv {next}" + (ExpCharLv is { } nlv ? $" (ตอนนี้ Lv {nlv})" : "")
                : $"ทดสอบทุก {every} เลเวล · เริ่มนับจากเลเวลตอนแอปเข้าเกม")
              + " · นับใหม่ทุกครั้งที่ทดสอบ (กดเองก็นับ)"
              + (_settings.ExpTestApply ? "" : "\nยังไม่ได้เปิด \"เอาผลไปตั้งแมปหลักและแมปสำรองให้เลย\": ทดสอบเสร็จแค่สรุปผล แล้วกลับไปฟาร์มแมปหลักเดิม");
        RenderExpMapList();
        RenderExpResults();
    }

    /// <summary>การ์ด "แมปที่จะทดสอบ" ตามลำดับ (📌 ติ๊กไว้ · 🤖 แอปเลือกให้) และการ์ดรายชื่อแมปทั้งหมดให้ติ๊กแมปที่อยากลองแน่ ๆ</summary>
    void RenderExpMapList()
    {
        var s = _settings;
        if (_catalog.Count == 0) LoadCatalog();
        var lv = ExpCharLv;
        var find = TbExpFind.Text.Trim();
        // กำลังทดสอบ: โชว์คิวจริงของรอบนี้ (รวมที่เพิ่งติ๊กเพิ่ม) ไม่ใช่รายการของรอบหน้า
        var running = _engine is { ExpTestRunning: true } ? _engine.ExpTestQueue : null;
        int at = _engine?.State.TestIndex ?? -1;
        var sig = $"{(running == null ? "" : at + ":" + string.Join(",", running.Select(m => m.Name)) + _engine!.ExpTestReplanPending)}|{string.Join(",", s.ExpTestList)}|{lv}|{_catalog.Count}|{s.ExpTestMaps}|{s.ExpTestLvOn}|{s.ExpTestLvMin}|{s.ExpTestLvMax}|{s.ExcludeMobElementsOn}:{string.Join(",", s.ExcludeMobElements)}|{find}|{_expBand}|{_expRegion}";
        if (sig == _expListSig) return;
        _expListSig = sig;
        ExpMapList.Children.Clear();
        ExpQueueList.Children.Clear();
        TxtExpTickHead.Text = s.ExpTestList.Count > 0 ? $"ติ๊กแล้ว {s.ExpTestList.Count} แมป · ลองก่อนตามลำดับที่ติ๊ก (#1, #2, …)" : "ไม่ติ๊กเลย = แอปเลือกเองทั้งหมด";
        if (running != null) TxtExpTickHead.Text += "\nกำลังทดสอบอยู่: ติ๊กเพิ่มแล้วเข้าคิวรอบนี้ให้เลย ต่อจากแมปที่กำลังทดสอบ";
        if (_catalog.Count == 0)
        {
            TxtExpListSub.Text = "ยังไม่มีข้อมูลแมป: แอปอ่านจากเกมเองหลังเข้าเกม (ครั้งเดียว เก็บไว้ใช้ต่อ)";
            return;
        }
        var open = OpenMaps();
        var byGame = ExpTestPlan.Recommended(open, s);
        if (running != null)
        {
            var q = _engine!.ExpTestReplanPending && lv is { } rlv ? ExpTestPlan.Replan(running, at, open, s, rlv, _engine.State.MapStats) : running;
            int left = Math.Max(0, q.Count - at - 1);
            TxtExpListSub.Text = $"คิวของรอบที่กำลังทดสอบ {q.Count} แมป · เหลืออีก {left} แมปหลังจากแมปนี้";
            for (int i = 0; i < q.Count; i++)
            {
                bool mine = s.ExpTestList.Contains(q[i].Name);
                ExpQueueList.Children.Add(ExpQueueRow(i + 1, mine, q[i].Name, MapLine(q[i]), i == q.Count - 1, i < at ? "✔ ผ่านไปแล้ว" : i == at ? "⏳ กำลังทดสอบ" : ExpByGame(byGame, q[i], mine)));
            }
        }
        else if (lv is { } clv)
        {
            var q = ExpTestPlan.Pick(open, s, clv, _engine?.State.MapStats);
            int mine = q.Count(m => s.ExpTestList.Contains(m.Name)), rec = q.Count(m => ExpByGame(byGame, m, s.ExpTestList.Contains(m.Name)) != null);
            TxtExpListSub.Text = q.Count == 0 ? "ไม่มีแมปที่เข้าได้ในช่วงเลเวลนี้"
                : $"ทดสอบ {q.Count} แมปตามลำดับนี้ · 📌 ติ๊กไว้ {mine} · ⭐ เกมแนะนำ {rec} · 🤖 แอปเลือก {q.Count - mine - rec} (เรียงจาก \"EXP ที่นี่\" ของเกม แล้วผลฟาร์มจริงที่เคยวัด · ช่วงเลเวลเดียวกันไม่เกิน 2 แมป)";
            int n = 0;
            foreach (var m in q) ExpQueueList.Children.Add(ExpQueueRow(++n, s.ExpTestList.Contains(m.Name), m.Name, MapLine(m), n == q.Count, ExpByGame(byGame, m, s.ExpTestList.Contains(m.Name))));
        }
        else TxtExpListSub.Text = "รู้เลเวลตัวละครแล้วจะโชว์แมปที่แอปเลือกให้ดู";

        // ตัวกรอง: ช่วงเลเวลเดียวกับที่แอปเลือกให้ (ซ่อนแมปที่เข้าไม่ได้) หรือทุกแมป · แล้วเลือกโซน · แมปที่ติ๊กไว้โชว์เสมอ
        var win = lv is { } wlv ? ExpTestPlan.LvWindow(s, wlv) : ((int, int)?)null;
        var bandNow = win == null ? "all" : _expBand;
        bool Near(MapInfo m) => win is { } w && m.Blocked == null && m.LvMax >= w.Item1 && m.LvMax <= w.Item2;
        bool InBand(MapInfo m) => bandNow == "all" || Near(m);
        bool Found(MapInfo m) => find.Length == 0 || m.Name.Contains(find, StringComparison.OrdinalIgnoreCase) || m.Region.Contains(find, StringComparison.OrdinalIgnoreCase);
        var band = _catalog.Where(m => InBand(m) && Found(m)).ToList();
        var regions = band.Where(m => m.Region.Length > 0).GroupBy(m => m.Region).OrderBy(g => g.Min(m => m.LvMin)).ToList();
        if (_expRegion != "" && regions.All(g => g.Key != _expRegion)) _expRegion = "";
        ExpChips(ChipExpBand, "ExpBand", bandNow,
            win is { } bw ? [("near", $"เลเวลเหมาะกับตัว (มอน Lv {bw.Item1}–{bw.Item2}) {_catalog.Count(Near)}"), ("all", $"ทุกแมป {_catalog.Count}")] : [("all", $"ทุกแมป {_catalog.Count}")],
            t => _expBand = t);
        ExpChips(ChipExpRegion, "ExpRegion", _expRegion, [("", $"ทุกโซน {band.Count}"), .. regions.Select(g => (g.Key, $"{g.Key} {g.Count()}"))], t => _expRegion = t);
        var maps = _catalog.Where(m => s.ExpTestList.Contains(m.Name) || band.Contains(m) && (_expRegion == "" || m.Region == _expRegion))
            .OrderByDescending(m => s.ExpTestList.Contains(m.Name)).ThenBy(m => s.ExpTestList.IndexOf(m.Name))
            .ThenBy(m => m.Blocked != null).ThenByDescending(m => m.LvMax).ThenByDescending(m => m.LvMin).ThenBy(m => m.Name).ToList();
        int shown = maps.Count(m => !s.ExpTestList.Contains(m.Name));
        TxtExpShown.Text = shown == 0 ? "ไม่มีแมปตามตัวกรองนี้ · ลองกด \"ทุกแมป\" หรือ \"ทุกโซน\""
            : $"{shown} แมป · เรียงจากมอนเลเวลสูงไปต่ำ" + (s.ExpTestList.Count > 0 ? " · แมปที่ติ๊กไว้อยู่บนสุดเสมอ" : "");
        foreach (var m in maps)
        {
            int idx = s.ExpTestList.IndexOf(m.Name);
            var exclWhy = s.ExcludedMobElementReason(m);
            var title = new TextBlock { Text = (idx >= 0 ? $"#{idx + 1}  " : "") + m.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            var sub = new TextBlock { Text = MapLine(m) + (m.Blocked is { } why ? $" · เข้าไม่ได้: {why}" : exclWhy is { } ew ? $" · 🚫 {ew}" : ""), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            sub.SetResourceReference(TextBlock.ForegroundProperty, m.Blocked != null || exclWhy != null ? "BadText" : "Muted");
            var cb = new CheckBox
            {
                IsChecked = idx >= 0, IsEnabled = (m.Blocked == null && exclWhy == null) || idx >= 0, Margin = new Thickness(0, 5, 0, 5), Tag = m.Name,
                Content = new StackPanel { Children = { title, sub } }, VerticalContentAlignment = VerticalAlignment.Top,
            };
            cb.Click += ExpMapTick_Click;
            ExpMapList.Children.Add(cb);
        }
    }

    /// <summary>แถบตัวกรองรายการแมป (ช่วงเลเวล / โซน) · กดแล้วกรองใหม่ทันที (ไม่ใช่ตั้งค่า ไม่ต้องบันทึก)</summary>
    void ExpChips(WrapPanel panel, string group, string current, IEnumerable<(string Tag, string Text)> items, Action<string> pick)
    {
        _expChipUi = true;
        panel.Children.Clear();
        foreach (var (tag, text) in items)
        {
            var chip = new RadioButton { GroupName = group, Tag = tag, Content = text, Style = (Style)FindResource("ChipBtn"), IsChecked = tag == current };
            chip.Checked += (_, _) => { if (_expChipUi) return; pick(tag); _expListSig = null; Dispatcher.BeginInvoke(RenderExpMapList); };
            panel.Children.Add(chip);
        }
        _expChipUi = false;
    }

    void ExpMapTick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string name } cb) return;
        // สร้างรายการใหม่แทนการแก้ของเดิม: แอปอาจกำลังอ่านรายการเดิมอยู่อีก thread
        var l = _settings.ExpTestList.Where(n => n != name).ToList();
        if (cb.IsChecked == true) l.Add(name);
        _settings.ExpTestList = l;
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { exp_test_list = l.Count, map = name, on = cb.IsChecked == true });
        ReplanExpTest();
        _expListSig = null;
        RenderExpMapList();
    }

    /// <summary>ป้ายของแมปที่มาจากรายการแนะนำของเกม · null = ผู้ใช้ติ๊กเอง หรือแอปเลือก</summary>
    static string? ExpByGame(List<MapInfo> byGame, MapInfo m, bool mine) => !mine && byGame.Find(g => g.Name == m.Name) is { } g ? $"⭐ เกมแนะนำ #{g.Rank}" : null;

    string MapLine(MapInfo m)
    {
        var parts = new List<string> { m.Region, $"มอน Lv {m.LvMin}–{m.LvMax}" };
        if (m.ExpPct is { } x) parts.Add($"EXP ที่นี่ {x}%");
        if (_engine?.State.MapStats.TryGetValue(m.Name, out var st) == true && st.Minutes >= 3) parts.Add($"เคยฟาร์มได้ {st.ExpPerHour:0.0}%/ชม.");
        if (m.Dungeon) parts.Add("ดันเจี้ยน");
        return string.Join(" · ", parts);
    }

    /// <summary>แถวในคิวทดสอบ: เลขลำดับในวงกลม (ทองตอนติ๊กไว้) ชื่อแมป รายละเอียด และป้ายว่าใครเลือก</summary>
    static Border ExpQueueRow(int n, bool mine, string name, string sub, bool last, string? state = null)
    {
        var num = new TextBlock { Text = n.ToString(CultureInfo.InvariantCulture), FontSize = 13, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        num.SetResourceReference(TextBlock.ForegroundProperty, mine ? "AccentFg" : "SecondaryBtnFg");
        var badge = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = num, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0) };
        badge.SetResourceReference(Border.BackgroundProperty, mine ? "Accent" : "SecondaryBtnBg");
        DockPanel.SetDock(badge, Dock.Left);
        var tag = new TextBlock { Text = state ?? (mine ? "📌 ติ๊กไว้" : "🤖 แอปเลือก"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 3, 0, 0) };
        tag.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(tag, Dock.Right);
        var title = new TextBlock { Text = name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var subT = new TextBlock { Text = sub, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        subT.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var b = new Border
        {
            Child = new DockPanel { Children = { badge, tag, new StackPanel { Children = { title, subT } } } },
            BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1), Padding = new Thickness(0, 9, 0, 9),
        };
        b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return b;
    }

    /// <summary>แท็บผลลัพธ์: แมปที่ดีสุด สรุป และตารางทุกแมป (ระหว่างทดสอบอัปเดตทีละแมป)</summary>
    void RenderExpResults()
    {
        var rep = ExpReport;
        var en = _engine;
        bool running = en?.ExpTestRunning == true;
        var tq = running ? en!.ExpTestQueue : null;
        var sig = rep == null ? "none" : $"{rep.StartedAt:O}|{rep.Results.Count}|{rep.FinishedAt:O}|{rep.AppliedMain}|{rep.Cancelled}|{running}|{(tq == null ? "" : string.Join(",", tq.Select(m => m.Name)))}|{en?.State.TestIndex}|{_settings.MaxPotionsPerMinute}";
        if (sig == _expSig) return;
        _expSig = sig;
        ExpRows.Children.Clear();
        var tz = Tz();
        if (rep == null)
        {
            TxtExpBest.Text = "ยังไม่เคยทดสอบ";
            TxtExpSum.Text = "ตั้งค่าในแท็บ ตั้งค่าทดสอบ แล้วกด ▶ เริ่มทดสอบ (ต้องกด ▶ เริ่มฟาร์ม ก่อน)";
            BtnExpApply.IsEnabled = false;
            return;
        }
        var ranked = ExpTestPlan.Rank(rep.Results, _settings.MaxPotionsPerMinute);
        var best = ranked.FirstOrDefault(x => x.Ok).R;
        string when = $"เริ่ม {TimeZoneInfo.ConvertTime(rep.StartedAt, tz):d MMM HH:mm}" + (rep.FinishedAt is { } f ? $"–{TimeZoneInfo.ConvertTime(f, tz):HH:mm}" : "");
        string how = $"เลเวลตัว {rep.Level} · แมปละ {rep.MinutesPerMap:0.#} นาที · " + (rep.FromList ? "แมปที่ติ๊กไว้ + แอปเลือกเพิ่ม" : "แอปเลือกเอง") + (rep.LvRange != null ? $" (มอนตัวสูงสุด Lv {rep.LvRange})" : "");
        if (running && rep.FinishedAt == null)
            TxtExpBest.Text = $"กำลังทดสอบ… ทดสอบแล้ว {rep.Results.Count}/{tq?.Count ?? rep.Results.Count} แมป" + (best != null ? $" · ตอนนี้ดีสุด {best.Name} ({best.ExpPerMin * 60:0.0}%/ชม.)" : "");
        else if (best != null)
            TxtExpBest.Text = $"🏆 แมปที่ดีสุด: {best.Name} · EXP {best.ExpPerMin * 60:0.0}% ต่อชั่วโมง" + (best.RedPerMin is { } r ? $" · ยา {r:0.0} ขวด/นาที" : "");
        else TxtExpBest.Text = rep.Cancelled ? "ยกเลิกกลางทาง: ยังไม่มีแมปที่วัดได้" : "ไม่มีแมปที่วัดได้และใช้ยาไม่เกินเกณฑ์";
        var lines = new List<string> { when + " · " + how };
        if (rep.Cancelled) lines.Add("ยกเลิกกลางทาง (โชว์เฉพาะแมปที่ทดสอบเสร็จ)");
        if (best != null && rep.FinishedAt != null && ExpCharLv is { } clv && clv == rep.Level && best.ExpPerMin is > 0)
            lines.Add($"ฟาร์ม {best.Name} ต่อ: ขึ้นเลเวลละประมาณ {100 / (best.ExpPerMin!.Value * 60):0.0} ชม.");
        if (rep.AppliedMain != null)
            lines.Add($"✅ ตั้งแมปหลักเป็น {rep.AppliedMain}" + (rep.AppliedBackups is { Count: > 0 } ab ? $" · แมปสำรอง {string.Join(", ", ab)}" : "") + " แล้ว");
        else if (best != null && rep.FinishedAt != null)
            lines.Add("ยังไม่ได้เอาไปตั้งแมป: กดปุ่ม ✅ ตั้งแมปหลัก/สำรองตามผลนี้");
        TxtExpSum.Text = string.Join("\n", lines);
        BtnExpApply.IsEnabled = !running && best != null;

        ExpRows.Children.Add(ExpRow(true, "#", "แมป", "มอน Lv", "EXP/ชม.", "ยา/นาที", "เงิน/ชม.", "EXP ที่นี่", "ผล", null));
        int rank = 0;
        foreach (var (r, ok, why) in ranked)
        {
            string? brush = ok ? (rank == 0 ? "GoodText" : null) : r.ExpPerMin is > 0 ? "Warn" : "BadText";
            ExpRows.Children.Add(ExpRow(false, ok ? (++rank).ToString(CultureInfo.InvariantCulture) : "–", r.Name, $"{r.LvMin}–{r.LvMax}",
                r.ExpPerMin is { } x ? $"{x * 60:0.0}%" : "–", r.RedPerMin is { } red ? $"{red:0.0}" : "–",
                r.GoldPerMin is { } g ? (g * 60).ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture) : "–",
                r.GameExpPct is { } gp ? $"{gp}%" : "–",
                ok ? (rank == 1 ? "ดีสุด" : "ใช้ได้") + (r.Minutes is { } mm ? $" · วัด {mm:0.#} นาที" : "") : why ?? "", brush));
        }
        if (tq != null)
            for (int i = Math.Max(0, en!.State.TestIndex); i < tq.Count; i++)
            {
                var m = tq[i];
                if (rep.Results.Any(r => r.Name == m.Name)) continue;
                ExpRows.Children.Add(ExpRow(false, "", m.Name, $"{m.LvMin}–{m.LvMax}", "", "", "", m.ExpPct is { } gp ? $"{gp}%" : "–",
                    i == en.State.TestIndex ? "กำลังทดสอบ" : "รอทดสอบ", "Muted"));
            }
    }

    static Border ExpRow(bool head, string rank, string name, string lv, string exp, string red, string gold, string gexp, string note, string? brush)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        foreach (var w in new[] { 34.0, -1, 76, 80, 70, 96, 80, 190 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
        string[] cells = [rank, name, lv, exp, red, gold, gexp, note];
        for (int c = 0; c < cells.Length; c++)
        {
            var t = new TextBlock
            {
                Text = cells[c], FontSize = head ? 12.5 : 14, FontWeight = head || c == 1 && brush == "GoodText" ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = c == 1 || c == 7 ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = c is >= 2 and <= 6 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, 0, c is >= 2 and <= 6 ? 12 : 8, 0),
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
