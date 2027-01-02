using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using NightCamp.Cdp;
using NightCamp.Core;
using EventLog = NightCamp.Core.EventLog;

namespace NightCamp.App;

public partial class MainWindow : Window
{
    // ข้อมูลอยู่ในโฟลเดอร์ data ข้างไฟล์ .exe: เปิดแอปจากที่ไหนก็เห็นไฟล์ชุดเดียวกัน
    // (AppData\Local ถูก Windows แยกเก็บเมื่อแอปถูกเปิดจากโปรแกรมแบบ Store ทำให้หาไฟล์ไม่เจอ)
    internal static readonly string Root = Path.Combine(AppContext.BaseDirectory, "data");
    internal static readonly string SettingsPath = Path.Combine(Root, "settings.json");
    /// <summary>ไอคอน "เล่น Night Camp" สร้างการตั้งค่าก่อนเปิดแอปครั้งแรก: ไฟล์นี้บอกว่ายังต้องโชว์กล่องต้อนรับ</summary>
    internal static readonly string FirstRunMarker = Path.Combine(Root, "first-run");
    static readonly string StatePath = Path.Combine(Root, "state.json");
    static readonly string LogDir = Path.Combine(Root, "logs");
    // โปรไฟล์แยกตามเบราว์เซอร์ (Edge กับ Chrome ใช้โปรไฟล์ร่วมกันไม่ได้): เปลี่ยนเบราว์เซอร์ = ล็อกอินเกมในเบราว์เซอร์นั้นครั้งแรก
    static readonly string DefaultProfileDir = Path.Combine(Root, "EdgeProfile");
    static readonly string ChromeProfileDir = Path.Combine(Root, "ChromeProfile");
    // ที่อยู่แบบสั้น (ไม่มีไดรฟ์) = อยู่ในโฟลเดอร์ data: ย้ายโฟลเดอร์แอปไปไหนก็ยังใช้โปรไฟล์เดิม
    string ProfileDir => ResolveProfileDir(_settings);
    internal static string ResolveProfileDir(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.EdgeProfileDir) ? Path.GetFullPath(s.EdgeProfileDir!, Root)
        : EdgeLauncher.KindOf(s.EdgePath) == "chrome" ? ChromeProfileDir : DefaultProfileDir;

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x1, EsDisplayRequired = 0x2;
    static void KeepAwake(bool on) => SetThreadExecutionState(on ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous);


    readonly SystemClock _clock = new();
    AppSettings _settings;
    ReconnectingCdp? _cdp;
    EventLog? _log;
    Engine? _engine;
    Runner? _runner;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => CompactNav(ActualWidth < 1080);
        PreviewKeyDown += SaveShortcut;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.F || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            e.Handled = true;
            TbFind.Focus();
            TbFind.SelectAll();
        };
        Directory.CreateDirectory(Root);
        _settings = AppSettings.Load(SettingsPath);
        bool firstRun = !File.Exists(SettingsPath) || File.Exists(FirstRunMarker);
        if (!File.Exists(SettingsPath))
        {
            // เครื่องใหม่: เลือกพอร์ตเบราว์เซอร์ที่ว่างเอง ตั้งต้นตามที่อยู่โฟลเดอร์ (ติดตั้งหลายที่ในเครื่องเดียวจะได้ไม่ชนกัน)
            _settings.CdpPort = EdgeLauncher.PickFreePort(PortSeed());
            _settings.InstanceName = InstalledName();
            _settings.Save(SettingsPath);
        }
        ShowInstanceName();
        SetupValidation();
        _loadingUi = true;
        LoadSettingsToUi();
        LoadGpus();
        _loadingUi = false;
        ValidateAll();
        SetupDirtyTracking();
        UpdateNavSummaries();
        LstNav.SelectedIndex = 0;
        SetupMenu();
        if (firstRun)
            ContentRendered += (_, _) =>
            {
                try { File.Delete(FirstRunMarker); } catch (IOException) { }
                Tabs.SelectedItem = TabSettings;
                AppDialog.Show(this,
                    "ยินดีต้อนรับ! ก่อนเริ่มฟาร์มให้ตั้งค่า 3 อย่างนี้แล้วกด \"บันทึกการตั้งค่า\":\n\n" +
                    "1. เริ่มต้น → เลือกเซิร์ฟเวอร์ และช่องตัวละคร\n" +
                    "2. แมป → เลือกแมปหลักที่เหมาะกับเลเวลตัวละคร (และแมปสำรอง ถ้าใช้) · ต้องเลือกก่อนถึงจะเริ่มฟาร์มได้\n" +
                    "3. กลับแคมป์และขายของ › ขายอะไรบ้าง → เลือกธาตุอาวุธที่จะเก็บไว้\n\n" +
                    "จากนั้นกด ▶ เริ่มฟาร์ม แอปจะเปิดเบราว์เซอร์ให้ ล็อกอินเกมเองในหน้าต่างนั้นครั้งแรกครั้งเดียว",
                    "Night Camp Farm · ตั้งค่าครั้งแรก", MessageBoxButton.OK, MessageBoxImage.Information);
            }; // เปิดหน้าตั้งค่าครั้งแรกที่ "เริ่มต้น"
        ThemeManager.Changed += SyncThemeButtons;
        Closed += (_, _) => ThemeManager.Changed -= SyncThemeButtons;
        SyncThemeButtons();
        SetupThemeUi();
        TxtProfile.Text = "โปรไฟล์เบราว์เซอร์ของแอป: " + ProfileDir + "\nแอปเปิดหน้าต่างเบราว์เซอร์แยกของตัวเอง ล็อกอินเกมครั้งแรกแล้วให้เบราว์เซอร์จำไว้";
        SourceInitialized += (_, _) => RegisterStopHotkey();
        Closing += async (_, e) =>
        {
            if (_runner?.Running != true && _errand == null) return;
            e.Cancel = true;
            _closing = true;
            await StopErrandAsync();
            await StopAsync("ปิดแอป");
            Close();
        };
        RefreshDash(); // เพิ่งเปิดแอป: แท็บยังไม่ถูกนับว่าเปิดอยู่ ไม่งั้นว่างจนถึงนาทีแรก
        ShowSummary();
        LoadBossesFromState();
        SetupBag();
        SetupMarketSell();
        SetupMini();
        SetupUpdates();
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--new-night")) new StateStore(StatePath).NewNight(DateTimeOffset.UtcNow);
        if (args.Contains("--start")) Loaded += (_, _) => Start_Click(this, new RoutedEventArgs());
        _expTestOnStart = args.Contains("--exp-test"); // เริ่มฟาร์มแล้วทดสอบ EXP ทันที (เหมือนกดปุ่ม)
        if (_expTestOnStart && !args.Contains("--start")) Loaded += (_, _) => Start_Click(this, new RoutedEventArgs());
    }

    // ---------- run control ----------

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_runner?.Running == true) return;
        if (!_settings.HasMainMap)
        {
            TxtRun.Text = "ยังไม่ได้เลือกแมปหลัก";
            Tabs.SelectedItem = TabSettings;
            ShowError(_mainMapErr, CbMainMap.SelectedItem is MapItem ? "เลือกแมปแล้ว กด 💾 บันทึกการตั้งค่า ก่อนเริ่มฟาร์ม" : "เลือกแมปหลักที่เหมาะกับเลเวลตัวละคร แล้วกด 💾 บันทึกการตั้งค่า ก่อนเริ่มฟาร์ม");
            RevealField(CbMainRegion);
            return;
        }
        try
        {
            SetRunUi(running: true);
            TxtRun.Text = "กำลังเปิดเบราว์เซอร์...";
            await EnsureOwnPortAsync();
            _cdp = new ReconnectingCdp(_settings, ProfileDir);
            await _cdp.EnsureAsync(CancellationToken.None);
            _ = ShowActiveGpuAsync();
            var game = NewGame(_cdp);
            _log = new EventLog(LogDir, _clock, _settings.Log, "boot");
            _log.Written += line => Dispatcher.BeginInvoke(() => AddLogLine(line));
            _engine = new Engine(game, _clock, _settings, new StateStore(StatePath), _log) { SellList = _sellList, MarketQueue = _mkQueue, PartySync = new PartySyncStore(PartySyncStore.DefaultPath), Party = _extras?.StartParty(_settings, _clock) };
            _engine.StoreChecked += r => Dispatcher.BeginInvoke(() => StoreChecked(r));
            _engine.MailRead += m => Dispatcher.BeginInvoke(() => TakeMail(m));
            _engine.DailyRead += d => Dispatcher.BeginInvoke(() => TakeDaily(d));
            _engine.BuildRead += b => Dispatcher.BeginInvoke(() => TakeBuild(b));
            if (_engine.ClearHaltOnStart()) TxtGoal.Text = "เริ่มใหม่หลังแอปหยุด: เป้าหมาย = แมปหลัก";
            _runner = new Runner(_engine, _clock, _settings) { Paused = ChkObserve.IsChecked == true };
            _runner.Ticked += r => Dispatcher.BeginInvoke(() => ShowTick(r));
            _runner.Faulted += ex => Dispatcher.BeginInvoke(() =>
            {
                SetProblem("ข้อผิดพลาด: " + ex.Message);
                _fault = ex.Message;
                _log?.Problem("exception", ex.GetType().Name + ": " + ex.Message);
            });
            _lastSeen = null; _fault = null; _lastTickAt = DateTimeOffset.UtcNow;
            _runner.Start();
            KeepAwake(true); // no sleep / screen-off while farming
            SetPill(_runner.Paused ? "เฝ้าดูอย่างเดียว" : "กำลังฟาร์ม", _runner.Paused ? PillWarn : PillRun);
            ShowSellBar();
            ReplanExpTest(); // รอบทดสอบที่ค้างจากครั้งก่อน: เอาแมปที่ติ๊กตอนแอปหยุดเข้าคิวด้วย
            if (_expTestOnStart) { _expTestOnStart = false; ExpTest_Click(this, new RoutedEventArgs()); }
        }
        catch (Exception ex)
        {
            TxtRun.Text = "เริ่มไม่สำเร็จ: " + ex.Message;
            SetRunUi(running: false);
        }
    }

    void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_runner == null) return;
        _runner.Paused = !_runner.Paused;
        BtnPause.Content = _runner.Paused ? "▶ ทำต่อ" : "⏸ พัก";
        SetPill(_runner.Paused ? "พัก (ดูอย่างเดียว)" : "กำลังฟาร์ม", _runner.Paused ? PillWarn : PillRun);
        _log?.Write(_runner.Paused ? "paused" : "resumed");
        ShowSellBar();
    }

    async void Stop_Click(object sender, RoutedEventArgs e) => await StopAsync("กดหยุด");

    async Task StopAsync(string reason)
    {
        if (_runner == null) return;
        TxtRun.Text = "กำลังหยุด...";
        await StopErrandAsync();
        await _runner.StopAsync(); // cancels any click that is waiting to be sent
        // ตัวทำอาชีพเสริม (Auto Season) ทำงานอยู่ในเกม: สั่งหยุดด้วย ไม่ให้ทำต่อเองหลังกดหยุด
        if (_engine != null)
            try { using var rc = new CancellationTokenSource(TimeSpan.FromSeconds(4)); await _engine.ReleaseGameAsync(rc.Token); } catch { }
        _engine?.Shutdown(reason);
        if (_engine?.Party is { } party) await party.DisposeAsync();
        _log?.Dispose();
        if (_cdp != null) await _cdp.DisposeAsync();
        _runner = null;
        _engine = null;
        _cdp = null;
        ReloadSaved();
        SetRunUi(running: false);
        KeepAwake(false);
        SetPill("หยุดแล้ว (" + reason + ")", PillIdle);
        TxtPlan.Text = $"แอปหยุดทำงานแล้ว ({reason}) · กด ▶ เริ่มฟาร์ม เพื่อทำต่อ";
        ShowSummary();
        RenderDps();
        BagFarmStopped();
        ShowSellBar();
    }

    // ---------- การ์ดจอของเบราว์เซอร์เกม ----------

    List<Gpu> _gpus = [];

    void LoadGpus()
    {
        _gpus = GpuList.Read();
        CbGpu.Items.Clear();
        CbGpu.Items.Add(new ComboBoxItem { Tag = GpuList.Auto, Content = "ให้ Windows เลือกเอง" });
        foreach (var g in _gpus)
            CbGpu.Items.Add(new ComboBoxItem { Tag = g.Id, Content = g.Name + (_gpus.Count < 2 ? "" : g.Discrete ? " (การ์ดแยก)" : " (ออนบอร์ด)") });
        Pick(CbGpu, GpuList.Resolve(_gpus, _settings.BrowserGpu)?.Id ?? GpuList.Auto);
        ShowDashGpu();
    }

    async void Gpu_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || CbGpu.SelectedItem == null) return;
        _settings.BrowserGpu = Tag(CbGpu); // บันทึกทันที ไม่ต้องกดบันทึกการตั้งค่า
        _settings.Save(SettingsPath);
        ShowDashGpu();
        UpdateNavSummaries();
        await ShowActiveGpuAsync();
    }

    /// <summary>แดชบอร์ดบอกการ์ดจอที่เลือกไว้ กดแล้วไปเปลี่ยนในหน้าตั้งค่า</summary>
    void ShowDashGpu() => BtnDashGpu.Content = $"🖥 เปิดเกมด้วยการ์ดจอ: {(CbGpu.SelectedItem as ComboBoxItem)?.Content} · เปลี่ยน →";

    /// <summary>บอกการ์ดจอที่หน้าต่างเกมใช้อยู่จริง · หน้าต่างเดิมเปิดค้างด้วยการ์ดอื่น = เตือนให้ปิดก่อน (เปลี่ยนการ์ดได้ตอนเปิดใหม่เท่านั้น)</summary>
    async Task ShowActiveGpuAsync()
    {
        var active = await EdgeLauncher.ActiveGpuAsync(_settings.CdpPort, CancellationToken.None);
        TxtGpu.Visibility = TxtDashGpu.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        if (active == null) return;
        var want = GpuList.Resolve(_gpus, _settings.BrowserGpu);
        bool ok = want == null || active.Contains(want.Name, StringComparison.OrdinalIgnoreCase);
        var name = _gpus.FirstOrDefault(g => active.Contains(g.Name, StringComparison.OrdinalIgnoreCase))?.Name ?? active;
        TxtGpu.Text = TxtDashGpu.Text = ok ? $"✔ หน้าต่างเกมใช้ {name} อยู่"
            : $"หน้าต่างเกมที่เปิดอยู่ยังใช้ {name} · กดหยุด ปิดหน้าต่างเกม แล้วกด ▶ เริ่มฟาร์มใหม่ เพื่อเปลี่ยนเป็น {want!.Name}";
        foreach (var tb in new[] { TxtGpu, TxtDashGpu }) tb.SetResourceReference(TextBlock.ForegroundProperty, ok ? "GoodText" : "BadText");
    }

    void NewNight_Click(object sender, RoutedEventArgs e)
    {
        if (_runner?.Running == true)
        {
            AppDialog.Show(this, "หยุดก่อนแล้วค่อยเริ่มคืนใหม่", "Night Camp");
            return;
        }
        if (AppDialog.Show(this, "ล้างเป้าหมาย/เส้นตายรอบสำรองที่ค้างอยู่ แล้วเริ่มนับคืนใหม่?", "เริ่มคืนใหม่",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        new StateStore(StatePath).NewNight(DateTimeOffset.UtcNow);
        TxtGoal.Text = "เริ่มคืนใหม่: เป้าหมาย = แมปหลัก";
    }

    void SetRunUi(bool running)
    {
        BtnStart.IsEnabled = !running;
        BtnPause.IsEnabled = running;
        BtnStop.IsEnabled = running;
        CbGpu.IsEnabled = !running;
        BtnNewNight.IsEnabled = !running;
        ChkObserve.IsEnabled = !running;
        BtnPause.Content = "⏸ พัก";
    }

    // สีสถานะชุดเดียวกับปุ่มหลัก ใช้ได้ทั้งสองธีม (ตัวอักษรขาว)
    const string PillRun = "#2A7D52", PillWarn = "#94610F", PillIdle = "#566074";
    static readonly System.Windows.Media.Brush RunBrush = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(PillRun)!;

    void SetPill(string text, string color)
    {
        TxtRun.Text = text;
        Pill.Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(color)!;
    }

    /// <summary>หน้าต่างแคบ หรือกดย่อเมนูเอง: เมนูหลักเหลือแต่ไอคอน (ชื่ออยู่ใน tooltip) ให้เนื้อหากว้างขึ้น</summary>
    void CompactNav(bool narrow)
    {
        bool side = _menu.SideCompact ?? narrow;
        _compact = side;
        SideCol.Width = new GridLength(side ? 74 : 212);
        TxtBrand.Visibility = TxtFire.Visibility = side ? Visibility.Collapsed : Visibility.Visible;
        BtnSide.Content = side ? "»" : "«";
        BtnSide.ToolTip = side ? "ขยายเมนู" : "ย่อเมนู";
        BuildMenu();
        // เมนูย่อแล้ว: ปุ่มท้ายเมนูต้องย่อตาม
        var wide = side ? Visibility.Collapsed : Visibility.Visible;
        SideBox.Margin = side ? new Thickness(10, 8, 10, 6) : new Thickness(10, 14, 10, 12);
        BoxBrand.Margin = new Thickness(side ? 0 : 4, 0, 0, side ? 6 : 14);
        BtnSide.Width = side ? 54 : 30;
        BtnHelp.Content = side ? "❓" : "❓ คำอธิบาย";
        _navCompact = side; DrawProfileButton();
        BtnThemeLight.Content = side ? "☀" : "☀ สว่าง";
        BtnThemeDark.Content = side ? "🌙" : "🌙 มืด";
        BtnThemeCustom.Visibility = wide;
        BtnVersion.FontSize = side ? 11 : 13;
        // ตารางกระเป๋าแคบเกินจะใส่ทุกคอลัมน์ · ขึ้นกับความกว้างหน้าต่าง ไม่ใช่การย่อเมนู
        var names = narrow ? Visibility.Collapsed : Visibility.Visible;
        Resources["BagStatW"] = new GridLength(narrow ? 0 : 1, GridUnitType.Star);
        Resources["BagStatVis"] = names;
        BoxFind.Width = narrow ? 170 : 210;
        TxtInstance.MaxWidth = narrow ? 80 : 160;
    }

    void SetProblem(string? text)
    {
        TxtStuck.Text = text ?? "";
        DashProblem.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    static void Fill(ColumnDefinition fill, ColumnDefinition rest, double? part, double? whole)
    {
        double f = part is { } p && whole is > 0 ? Math.Clamp(p / whole.Value, 0, 1) : 0;
        fill.Width = new GridLength(f, GridUnitType.Star);
        rest.Width = new GridLength(1 - f, GridUnitType.Star);
    }

    /// <summary>หัวแดชบอร์ด: ตัวละครอยู่ไหน และค่าสดจากจอเกม</summary>
    void ShowLive(Observation o)
    {
        bool camp = o.MapName != null && _settings.CampNames.Contains(o.MapName);
        DashWho.Text = (o.CharName is { Length: > 0 } c ? c : "ตอนนี้") + (o.Level is { } lv ? $" · Lv {lv}" : "") + (o.Channel is { Length: > 0 } ch ? $" · CH {ch}" : "")
            + (_engine != null && _dash?.Summary is { FarmTotal.TotalMinutes: >= 1 } sum ? $" · ฟาร์มมา {Dur(sum.FarmTotal)}" : "");
        DashHeadline.Text = o.Screen switch
        {
            GameScreen.InGame when camp => $"อยู่แคมป์ {o.MapName}",
            GameScreen.InGame when _engine?.CurrentBoss is { } hunt => $"กำลังล่าบอส {hunt.Name} Lv {hunt.Lv}",
            GameScreen.InGame when o.AutoOn => $"กำลังฟาร์มที่ {o.MapName}",
            GameScreen.InGame => $"อยู่ที่ {o.MapName}",
            GameScreen.Dead => "ตัวละครหมดแรง",
            GameScreen.Login or GameScreen.ServerSelect or GameScreen.CharacterSelect => "อยู่นอกเกม · กำลังเข้าใหม่",
            GameScreen.Loading => "เกมกำลังโหลด",
            GameScreen.Summary => "เกมเปิดหน้าสรุป",
            GameScreen.Blocked => o.BlockReason ?? "หน้าต่างเกมไม่พร้อม",
            _ => "ยังอ่านหน้าจอเกมไม่ได้",
        };
        DashAutoText.Text = o.AutoOn ? "AUTO เปิด" : "AUTO ปิด";
        if (o.AutoOn) DashAuto.Background = RunBrush; else DashAuto.SetResourceReference(Border.BackgroundProperty, "Coal");

        DashHpText.Text = o.Hp is { } hp && o.HpMax is { } hm ? $"{hp:#,0} / {hm:#,0}" : "–";
        Fill(DashHpFill, DashHpRest, o.Hp, o.HpMax);
        DashBagText.Text = o.Weight is { } wt && o.WeightMax is { } wm && wm > 0 ? $"{wt:#,0} / {wm:#,0} · {100.0 * wt / wm:0}%" : "–";
        Fill(DashBagFill, DashBagRest, o.Weight, o.WeightMax);
        bool heavy = o.Weight is { } w2 && o.WeightMax is > 0 && 100.0 * w2 / o.WeightMax.Value >= _settings.ShopWeightPercent;
        DashBagBar.SetResourceReference(Border.BackgroundProperty, heavy ? "Warn" : "Coal");

        var hour = TimeSpan.FromHours(1);
        DashExpBarText.Text = o.ExpMax ? "MAX" : o.ExpPercent is { } xp ? $"{xp:0.00}%" : "–";
        Fill(DashExpBarGrid.ColumnDefinitions[0], DashExpBarGrid.ColumnDefinitions[1], o.ExpMax ? 100 : o.ExpPercent, 100);
        DashJobBarText.Text = o.JobLevel is not { } jl ? "–" : $"Job Lv {jl} · " + (o.JobMax ? "MAX" : o.JobPercent is { } jp ? $"{jp:0.00}%" : "–")
            + (!o.JobMax && _engine?.Economy.JobPerHour(hour) is { } jh ? $" · {jh:+0.0;-0.0;0}%/ชม." : "");
        Fill(DashJobBarGrid.ColumnDefinitions[0], DashJobBarGrid.ColumnDefinitions[1], o.JobMax ? 100 : o.JobPercent, 100);
        ShowDashNumbers(o);
        ShowBoosts(o);
    }

    void ShowTick(TickReport r)
    {
        TxtSeen.Text = r.Seen;
        TxtPlan.Text = r.Plan; RefreshExtraNotes();
        _lastSeen = r.Observation; _lastPlanText = r.Plan; _lastTickAt = DateTimeOffset.UtcNow; _fault = null;
        FollowCharacter(_engine?.State.Character);
        ShowLive(r.Observation);
        RefreshExpTest(r.Observation);
        RefreshMoneyTest(r.Observation);
        if (Tabs.SelectedItem == TabDps) RenderDps();
        if (_engine is { } en)
        {
            var s = en.State;
            var tz = Tz();
            var main = en.MainTarget;
            TxtGoal.Text = s.Goal == FarmGoal.Main
                ? $"แมปหลัก: {main.Name}" + (s.AutoMain != null ? $"  (แอปเลือกเอง · EXP {s.AutoMainExp?.ToString() ?? "?"}%)" : "")
                : $"แมปสำรอง: {en.CurrentTarget.Name}" +
                  (s.BackupDeadlineUtc is { } d ? $" · กลับหลัก {TimeZoneInfo.ConvertTime(d, tz):HH:mm}" : " · เริ่มนับเมื่อยืนยันฟาร์ม");
            if (s.Avoid is { } av) TxtGoal.Text = $"หลบบอส {av.Boss} Lv {av.Lv}: ฟาร์มที่ {av.To.Name} แทน {av.From} · ถึงราว {TimeZoneInfo.ConvertTime(av.UntilUtc, tz):HH:mm}\n" + TxtGoal.Text;
            if (en.AvoidNote is { } an) TxtGoal.Text += "\n⚠ " + an;
            if (s.GoalReason != null) TxtGoal.Text += $"\n({s.GoalReason})";
            if (s.LastMapCheckUtc is { } mc) TxtGoal.Text += $"\nเช็ก EXP% ล่าสุด {TimeZoneInfo.ConvertTime(mc, tz):HH:mm}";
            SetProblem(s.StuckStep != null ? $"ติดที่ขั้น {s.StuckStep}: {s.StuckReason}" : null);
            if (en.PotionPlan is { } pp) TxtPotion.Text = "❤ " + pp.Explain + (en.SpPlan is { } sp ? "\n\n💧 " + sp.Explain : "");
            if (s.MapBook is { Count: > 0 } book)
            {
                if (!ReferenceEquals(book, _bookShown)) { _bookShown = book; _catalog = [.. book]; WriteCatalogFile(); RefreshMapCombos(); }
            }
            else if (en.LatestCatalog is { } cat) SaveCatalog(cat);
            TxtEconomy.Text = en.Economy.Describe();
            if (!ReferenceEquals(_dashEngine, en)) { _dashEngine = en; _dash = null; RefreshDash(); } // เริ่มรอบใหม่: ไม่โชว์ผลรอบก่อนค้างไว้
            BtnExpTest.Content = en.ExpTestRunning ? "⏹ ยกเลิกการทดสอบ EXP" : "🧪 ทดสอบ EXP: ลองฟาร์มหลายแมป แล้วเลือกแมปที่ดีที่สุด";
            if (s.TestResults.Count > 0 || s.TestQueue != null)
            {
                var head = s.TestQueue is { } tq ? $"กำลังทดสอบ {Math.Min(s.TestIndex + 1, tq.Count)}/{tq.Count}: {(s.TestIndex < tq.Count && s.TestIndex >= 0 ? tq[s.TestIndex].Name : "-")}" : "ผลทดสอบล่าสุด (เรียงจาก EXP มากสุด):";
                var rows = s.TestResults.OrderByDescending(r => r.ExpPerMin ?? -1)
                    .Select(r => r.ExpPerMin is { } x ? $"{r.Name} (มอน Lv {r.LvMin}–{r.LvMax}): EXP {x:0.00}%/นาที · ยา {r.RedPerMin:0.0} ขวด/นาที · เงิน {r.GoldPerMin:+#,0;-#,0;0}/นาที" : $"{r.Name}: {r.Note}");
                TxtExpTest.Text = head + "\n" + string.Join("\n", rows);
            }
            var ms = en.State.MapStats.Where(kv => kv.Value.Minutes >= 3).OrderByDescending(kv => kv.Value.ExpPerHour)
                .Select(kv => $"{(kv.Key == en.CurrentTarget.Name ? "▶ " : "")}{kv.Key}: EXP {kv.Value.ExpPerHour:0.0}%/ชม. · ยา {kv.Value.RedPerMinute:0.0} ขวด/นาที · เงิน {kv.Value.GoldPerHour:+#,0;-#,0;0}/ชม. ({kv.Value.Minutes:0} นาที){(en.State.RejectedMaps.ContainsKey(kv.Key) ? " ⛔ พัก" : "")}");
            TxtMapStats.Text = ms.Any() ? string.Join("\n", ms) : "ยังไม่มี (เก็บระหว่างฟาร์มอัตโนมัติ)";
            TxtShop.Text = s.LastShopResult ?? "ยังไม่ได้ไปร้านรอบนี้";
            var ss = en.SeasonStatus();
            var lt = en.LifeTrainStatus();
            var ds = en.DungeonStatus();
            RenderDungeonIfChanged();
            RenderArtsIfChanged();
            var lf = en.LifeFarmStatus();
            BoxSeasonDash.Visibility = ds == null && ss == null && lt == null && lf == null ? Visibility.Collapsed : Visibility.Visible;
            TxtSeasonDash.Text = string.Join("\n", new[] { ds == null ? null : "🗝 ดันเจี้ยน · " + ds, ss == null ? null : "🎟 Auto Season · " + ss, lt == null ? null : "🌱 ฝึกอาชีพเสริม · " + lt, lf == null ? null : "⛏ ขุดอาชีพเสริม · " + lf }.Where(x => x != null));
            if (s.SeasonUtc != _seasonShownAt) { _seasonShownAt = s.SeasonUtc; RenderSeason(); UpdateNavSummaries(); }
            if (en.CurrentBoss is { } cb)
                TxtGoal.Text = $"ล่าบอส: {cb.Name} Lv {cb.Lv} ที่ {en.CurrentTarget.Name}" + (cb.Area is { Count: > 0 } ca ? $" (แมป {Math.Min(s.BossAreaIndex + 1, ca.Count)}/{ca.Count} ในย่าน)" : "") + (cb.End is { } be ? $" · หมดรอบ {TimeZoneInfo.ConvertTime(be, tz):HH:mm}" : "");
            if (s.BossListUtc != _bossShownAt || s.BossKills != _bossKillsShown || en.BossReadError != _bossErrShown || DateTimeOffset.UtcNow - _bossRenderedAt > TimeSpan.FromSeconds(30))
            {
                if (s.BossList is { } bl) _bosses = bl;
                _bossKills = _bossKillsShown = s.BossKills;
                _weaponSets = s.WeaponSets ?? _weaponSets;
                ShowAvoidBoss();
                if (s.BossWiki is { Count: > 0 } bw) { _bossWiki = bw; _wikiAt = s.WikiAt; }
                _bossShownAt = s.BossListUtc;
                _bossErrShown = en.BossReadError;
                RenderBosses();
            }
        }
    }

    void AddLogLine(string line)
    {
        LstLog.Items.Add(line);
        while (LstLog.Items.Count > 300) LstLog.Items.RemoveAt(0);
        LstLog.ScrollIntoView(LstLog.Items[^1]);
    }

    // ---------- hotkey ----------

    /// <summary>จุดเริ่มไล่หาพอร์ต: 9340–9539 ตามที่อยู่โฟลเดอร์ข้อมูล (คงที่ทุกครั้งที่เปิด)</summary>
    internal static int PortSeed()
    {
        uint h = 2166136261;
        foreach (char c in Root.ToLowerInvariant()) h = (h ^ c) * 16777619;
        return 9340 + (int)(h % 200);
    }

    /// <summary>พอร์ตที่ตั้งไว้ถูกโปรแกรมอื่นหรือแอปอีกชุดใช้อยู่ → ย้ายไปพอร์ตว่างแล้วจำไว้ · เบราว์เซอร์ของชุดนี้ที่เปิดค้างไว้ใช้ต่อได้</summary>
    async Task EnsureOwnPortAsync()
    {
        if (!await EdgeLauncher.EnsureOwnPortAsync(_settings, ProfileDir, PortSeed(), CancellationToken.None)) return;
        _settings.Save(SettingsPath);
        TbPort.Text = _settings.CdpPort.ToString();
    }

    // ---------- settings ----------

    void LoadSettingsToUi()
    {
        var s = _settings;
        // Premium is no longer used: the app sells, buys and travels with the free AUTO only.
        s.UsePremiumShop = false;
        s.ManagePremiumWarpBack = false;
        Pick(CbServer, s.Server);
        Pick(CbSlot, (s.CharacterSlot > 0 ? s.CharacterSlot : 1).ToString());
        LoadCatalog();
        RenderSeason();
        RenderDungeon();
        FillRegions(CbMainRegion);
        FillRegions(CbBackupRegion);
        CbMainRegion.SelectedItem = s.MainMap.Region;
        LstBackups.Items.Clear();
        foreach (var b in s.BackupMaps) LstBackups.Items.Add(new MapItem(Find(b), BackupWarn(Find(b))));
        CbAutoMapLive.IsChecked = s.AutoPickMap;
        LoadExpTestUi();
        LoadMoneyTestUi();
        LoadBossSettingsUi();
        CbBoostExp.IsChecked = s.UseExpBoost; CbBoostJob.IsChecked = s.UseJobBoost; CbBoostDrop.IsChecked = s.UseDropBoost;
        TbBoostExpN.Text = s.BoostKeepOf("exp").ToString(); TbBoostJobN.Text = s.BoostKeepOf("job").ToString(); TbBoostDropN.Text = s.BoostKeepOf("drop").ToString();
        CbAutoLogin.IsChecked = s.AutoLogin;
        CbBrowserRestart.IsChecked = s.BrowserRestartOn;
        TbBrowserRestart.Text = s.BrowserRestartHours.ToString();
        LoadDungeon(s);
        LoadArts(s);
        CbSeasonOn.IsChecked = s.SeasonOn;
        CbSeasonClaim.IsChecked = s.SeasonClaim;
        TbSeasonLv.Text = s.SeasonBossLvAbove.ToString();
        TbSeasonTries.Text = s.SeasonBossTries.ToString();
        TbSeasonHp.Text = s.SeasonBossGiveUpHp.ToString();
        CbLifeTrainOn.IsChecked = s.LifeTrainOn;
        TbTrainFarm.Text = s.LifeTrainFarm.ToString();
        TbTrainMine.Text = s.LifeTrainMine.ToString();
        TbTrainWood.Text = s.LifeTrainWood.ToString();
        TbTrainFish.Text = s.LifeTrainFish.ToString();
        CbLifeFarmOn.IsChecked = s.LifeFarmOn;
        PickChip(ChipLifeFarmSkill, SeasonKinds.Trainable.Contains(s.LifeFarmSkill) ? s.LifeFarmSkill : "mine");
        TbLifeFarmTargetLv.Text = s.LifeFarmTargetLv.ToString();
        TbEdge.Text = s.EdgePath;
        PickChip(ChipBrowser, EdgeLauncher.KindOf(s.EdgePath));
        foreach (var rb in ChipBrowser.Children.OfType<RadioButton>())
        {
            var k = (string)rb.Tag;
            bool have = EdgeLauncher.FindBrowser(k) != null || EdgeLauncher.KindOf(s.EdgePath) == k && File.Exists(s.EdgePath);
            rb.IsEnabled = have;
            rb.ToolTip = have ? null : "ไม่พบเบราว์เซอร์นี้ในเครื่อง";
        }
        TbPort.Text = s.CdpPort.ToString();
        TbInstanceName.Text = s.InstanceName;
        CbBackup.IsChecked = s.BackupEnabled;
        TbBackupMin.Text = s.BackupMinutes.ToString();
        CbDeathRest.IsChecked = s.DeathRestOn;
        TbDeathRestMin.Text = s.DeathRestMinutes.ToString();
        CbAvoidBoss.IsChecked = s.AvoidBoss;
        TbAvoidBossLv.Text = s.AvoidBossLvBelow.ToString();
        CbChannelHop.IsChecked = s.ChannelHop;
        CbHopAllowInParty.IsChecked = s.HopAllowInParty;
        PickChip(ChipPartySync, s.PartySync switch { PartySyncMode.Leader => "leader", PartySyncMode.Follower => "follower", _ => "off" });
        TbPartyLeader.Text = s.PartyLeaderName;
        CbPartyWarpFriend.IsChecked = s.PartyWarpViaFriend;
        CbPartyFollowCh.IsChecked = s.PartyFollowChannel;
        LoadExtras(s);
        LoadPartyExtras();
        TbHopMinOthers.Text = Math.Max(1, s.HopMinOthers).ToString();
        TbHopAfter.Text = s.HopAfterSeconds.ToString();
        TbHopWait.Text = s.HopWaitAtCampSeconds.ToString();
        TbHopCooldown.Text = Math.Max(5, s.HopCooldownMinutes).ToString();
        TbMaxDeaths.Text = s.MaxDeaths.ToString();
        TbDunMinRed.Text = s.DungeonMinRed.ToString();
        TbDeathWindow.Text = s.DeathWindowMinutes.ToString();
        CbLvRange.IsChecked = s.LevelRangeOn;
        TbLvBelow.Text = s.LevelBelow.ToString();
        TbLvAbove.Text = s.LevelAbove.ToString();
        RefreshBackupWarns();
        if (_exclMobElements.Count == 0) BuildExclMobElements();
        CbExclMobElements.IsChecked = s.ExcludeMobElementsOn;
        foreach (var (el, cb) in _exclMobElements) cb.IsChecked = s.ExcludeMobElements.Any(x => string.Equals(x, el, StringComparison.OrdinalIgnoreCase));
        UpdateExclMobSummary();
        CbWarp.IsChecked = s.AllowWarp;
        TbTick.Text = s.TickSeconds.ToString();
        TbClickMin.Text = Sec(s.ClickDelayMinSec); TbClickMax.Text = Sec(s.ClickDelayMaxSec);
        TbWarpDelayMin.Text = Sec(s.MapDelayMinSec); TbWarpDelayMax.Text = Sec(s.MapDelayMaxSec);
        TbStuck.Text = s.StuckMinutes.ToString();
        TbCamp.Text = s.CampAutoMaxMinutes.ToString();
        TbRetry.Text = s.MaxAttemptsPerStep.ToString();
        TbCooldown.Text = s.StepCooldownMinutes.ToString();
        TbLogFile.Text = (s.Log.MaxFileBytes / 1024).ToString();
        TbLogDays.Text = s.Log.MaxDays.ToString();
        TbLogTotal.Text = (s.Log.MaxTotalBytes / 1024 / 1024).ToString();

        PickChip(ChipRedSize, s.PotionPlan);
        PickChip(ChipBlueSize, s.SpPotionPlan);
        PickChip(ChipAutoHp, s.AutoHpPercent is 0 or 30 or 50 or 70 ? s.AutoHpPercent.ToString() : "70");
        PickChip(ChipAutoSp, s.AutoSpPercent is 0 or 20 or 40 ? s.AutoSpPercent.ToString() : "40");
        PickChip(ChipWeight, (Math.Clamp((int)Math.Round(s.ShopWeightPercent / 5.0) * 5, 40, 90)).ToString());
        CbBuyPotions.IsChecked = s.BuyPotions;
        CbBrewPotions.IsChecked = s.BrewPotions;
        CbBrewSwift.IsChecked = s.BrewSwift;
        TbBrewSwift.Text = s.BrewSwiftTo.ToString();
        CbManageAuto.IsChecked = s.ManageGameAuto;
        PickChip(ChipMonsters, s.AutoAllMonsters ? "all" : "game");
        CbAutoBoss.IsChecked = s.AutoBoss;
        PickChip(ChipSkillMode, s.AutoSkillMode == "basic" ? "basic" : "all");
        CbSkillOnly.IsChecked = s.AutoSkillMode == "only";
        CbKeepBuffs.IsChecked = s.AutoKeepBuffs;
        foreach (var cb in SkillSlotBoxes()) cb.IsChecked = !s.AutoSkillOff.Contains((string)cb.Tag);
        PickChip(ChipRange, s.AutoRange == "near" ? "near" : "map");
        SlRadius.Value = Math.Clamp(s.AutoRadius, 200, 2000);
        RunRadius.Text = ((int)SlRadius.Value).ToString();
        CbAutoNoSteal.IsChecked = s.AutoNoSteal;
        CbAutoGroup.IsChecked = s.AutoGroup;
        CbAutoFlee.IsChecked = s.AutoFlee;
        CbTravelFightBack.IsChecked = s.TravelFightBack;
        CbAutoRetaliate.IsChecked = s.AutoRetaliate;
        CbAutoSanta.IsChecked = s.AutoSanta;
        CbAutoQuest.IsChecked = s.AutoQuest;
        CbAutoRise.IsChecked = s.AutoRise;
        CbAutoWarpOut.IsChecked = s.AutoWarpOut;
        CbAutoStand.IsChecked = s.AutoStand;
        CbAutoRest.IsChecked = s.AutoRest;
        PickChip(ChipLoot, s.AutoLoot);
        UpdateAutoEnabled();
        TbMinRed.Text = s.MinRedPotions.ToString();
        TbBuyRed.Text = s.BuyRedTo.ToString();
        CbRedReserve.IsChecked = s.RedReserveOn;
        TbRedReserve.Text = s.RedReserveLarge.ToString();
        TbBuyBlue.Text = s.BuyBlueTo.ToString();
        TbMinBlue.Text = s.MinBluePotions.ToString();
        TbGoldReserve.Text = s.GoldReserve.ToString();
        CbDeposit.IsChecked = s.DepositKeptGear;
        CbDepositCards.IsChecked = s.DepositCards ?? s.DepositKeptGear;
        TbRepair.Text = s.RepairBelowPercent.ToString();
        CbRepairEvery.IsChecked = s.RepairEveryTrip;
        TbKeepLeaves.Text = s.KeepReviveLeaves.ToString();
        TbKeepFeathers.Text = s.KeepFeathers.ToString();
        TbMinTravelHp.Text = s.MinTravelHpPercent.ToString();
        TbTravelPotionHp.Text = s.TravelPotionHpPercent.ToString();
        CbSellMats.IsChecked = s.SellMonsterMaterials;
        CbKeepBoss.IsChecked = s.KeepBossItems;
        CbKeepCraft.IsChecked = s.KeepCraftMats;
        CbMatQuotaOn.IsChecked = s.MatQuotaOn;
        TbMatQuotaMinPct.Text = Math.Clamp(s.MatQuotaMinPercent, 40, 100).ToString();
        CbMatQuotaAutoStore.IsChecked = s.MatQuotaStoreAuto;
        TbMatQuotaStoreCap.Text = Math.Clamp(s.MatQuotaStoreCap, 0, 100_000).ToString();
        CbMatQuotaSellStore.IsChecked = s.MatQuotaSellFromStore;
        CbMatQuotaRotate.IsChecked = s.MatQuotaRotateMap;
        CbMatQuotaAutoMap.IsChecked = s.MatQuotaAutoFindMap;
        TbMatQuotaMinLv.Text = Math.Clamp(s.MatQuotaMinMonsterLv, 1, 999).ToString();
        RefreshMatQuotaHint();
        CbSellOffClass.IsChecked = s.SellOffClassWeapons;
        CbSellWrongElem.IsChecked = s.SellWrongElementWeapons;
        CbKeepBestWeapon.IsChecked = s.KeepBestWeaponOnly;
        TbKeepBestWeaponCount.Text = Math.Clamp(s.KeepBestWeaponCount, 1, 20).ToString();
        CbSellWeaponsStore.IsChecked = s.SellWeaponsFromStore;
        Pick(CbElement, s.KeepWeaponElement);
        Pick(CbArmorRows, Math.Clamp(s.KeepArmorMinRows, 0, 5).ToString());
        CbKeepLuck.IsChecked = s.KeepLuckTop;
        if (_sellKinds.Count == 0) BuildSellKindsGrid();
        var keepKinds = s.GearKeepKinds().ToHashSet();
        foreach (var (k, cb) in _sellKinds) cb.IsChecked = !keepKinds.Contains(k);
        UpdateSellKindsSummary();
        if (_keepWtypes.Count == 0) BuildKeepWtypes();
        foreach (var (k, cb) in _keepWtypes) cb.IsChecked = s.KeepWeaponTypes.Contains(k);
        LoadKeepItems(s);
        CbAutoMap.IsChecked = s.AutoPickMap;
        TbMapMin.Text = s.MapMinExpPercent.ToString();
        TbMapTarget.Text = s.MapTargetExpPercent.ToString();
        TbMapEvery.Text = s.MapCheckMinutes.ToString();
        TbMaxPotMin.Text = s.MaxPotionsPerMinute.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        TbLvBelowChar.Text = s.EasierMapMaxLevelBelow.ToString();
        TbTrialMin.Text = s.MapTrialMinutes.ToString();
        TbRestMin.Text = s.MapRestMinutes.ToString();
    }

    /// <summary>ช่องติ๊กสกิล Q E R F … (Tag = ช่องของเกม เช่น "q", "2:q")</summary>
    IEnumerable<CheckBox> SkillSlotBoxes() =>
        Descendants(PnlAutoSkill).OfType<CheckBox>().Where(c => c.Tag is string);

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    /// <summary>หมวดการต่อสู้: ปิดสวิตช์หลัก = ใช้ค่าในเกม (ยังกดดูแท็บย่อยได้) · แถบรัศมีขึ้นเฉพาะโหมดรัศมีรอบตัว</summary>
    void UpdateAutoEnabled()
    {
        bool on = CbManageAuto.IsChecked == true;
        foreach (var p in new FrameworkElement[] { PnlAutoHunt, PnlAutoSkill, PnlAutoHow }) p.IsEnabled = on;
        PnlRadius.Visibility = ChipTag(ChipRange) == "near" ? Visibility.Visible : Visibility.Collapsed;
        CbSkillOnly.IsEnabled = CbKeepBuffs.IsEnabled = ChipTag(ChipSkillMode) != "basic";
    }

    /// <summary>ปุ่มตัวเลือกแบบในเกม (แถว RadioButton ใน WrapPanel)</summary>
    static void PickChip(System.Windows.Controls.Panel p, string tag)
    {
        var all = p.Children.OfType<System.Windows.Controls.RadioButton>().ToList();
        (all.FirstOrDefault(r => (string)r.Tag == tag) ?? all[0]).IsChecked = true;
    }

    static int I(string t, int min, int max)
    {
        var v = int.Parse(t.Trim());
        if (v < min || v > max) throw new FormatException($"ค่า {v} ต้องอยู่ระหว่าง {min}–{max}");
        return v;
    }

    static string ChipTag(System.Windows.Controls.Panel p) =>
        (string)(p.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag
                 ?? p.Children.OfType<System.Windows.Controls.RadioButton>().First().Tag);

    /// <summary>ปุ่ม − / + ข้างช่องจำนวน (Tag = "ชื่อช่อง|ขั้น")</summary>
    void Step_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string t } || t.Split('|') is not [var name, var step]) return;
        if (FindName(name) is not TextBox tb) return;
        if (step.Contains('.'))
        {
            // ช่องวินาทีมีทศนิยม (หน่วงเวลาการกด): ทีละ 0.1
            double.TryParse(tb.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d);
            tb.Text = Sec(Math.Max(0, Math.Round(d + double.Parse(step, System.Globalization.CultureInfo.InvariantCulture), 1)));
            return;
        }
        int.TryParse(tb.Text.Trim(), out var v);
        tb.Text = Math.Max(0, v + int.Parse(step)).ToString();
    }

    static string Sec(double v) => v.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
    static double SecOf(string t) => Math.Round(double.Parse(t.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture), 2);

    static void Pick(System.Windows.Controls.ComboBox cb, string tag)
    {
        cb.SelectedItem = cb.Items.OfType<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag)
                          ?? cb.Items[0];
    }

    static string Tag(System.Windows.Controls.ComboBox cb) =>
        (string)((System.Windows.Controls.ComboBoxItem)cb.SelectedItem).Tag;

    // ---------- ตารางชนิด × ระดับ ของอุปกรณ์ที่ขายได้ ----------
    readonly Dictionary<string, CheckBox> _sellKinds = [];
    readonly Dictionary<string, CheckBox> _keepWtypes = [];
    readonly Dictionary<string, CheckBox> _exclMobElements = [];

    /// <summary>ช่องติ๊กธาตุมอนที่ไม่ต้องการไปฟาร์ม (ตั้งค่า › แมป › แมปหลัก)</summary>
    void BuildExclMobElements()
    {
        foreach (var el in AppSettings.MobElements)
        {
            var cb = new CheckBox { Content = el, Margin = new Thickness(0, 2, 16, 6), ToolTip = $"ติ๊ก = ไม่ไปแมปที่มีมอนธาตุ{el}" };
            System.Windows.Automation.AutomationProperties.SetName(cb, $"งดไปแมปมอนธาตุ{el}");
            _exclMobElements[el] = cb;
            WrapExclMobElements.Children.Add(cb);
        }
    }

    string? ExcludedMobWarnUi(MapInfo? m)
    {
        if (CbExclMobElements.IsChecked != true || m?.Elements is not { Count: > 0 } els) return null;
        foreach (var el in els)
        {
            var ne = el.Trim() == "ไร้ธาตุ" ? "ไม่มีธาตุ" : el.Trim();
            if (_exclMobElements.Any(kv => kv.Value.IsChecked == true && string.Equals(kv.Key, ne, StringComparison.OrdinalIgnoreCase)))
                return $"มีมอนธาตุ{el} (ตั้งงดไว้)";
        }
        return null;
    }

    void UpdateExclMobSummary()
    {
        if (TxtExclMobSummary == null) return;
        var picked = AppSettings.MobElements.Where(el => _exclMobElements.TryGetValue(el, out var cb) && cb.IsChecked == true).ToList();
        TxtExclMobSummary.SetResourceReference(TextBlock.ForegroundProperty, picked.Count == 0 ? "DirtyText" : "Muted");
        TxtExclMobSummary.Text = picked.Count == 0
            ? "เปิดใช้งานอยู่ แต่ยังไม่ได้เลือกธาตุ (จะยังไม่ข้ามแมปไหน)"
            : $"กำลังงด {picked.Count} ธาตุ: {string.Join(", ", picked)}";
    }

    void UpdateSellKindsSummary()
    {
        if (TxtSellKindsSummary == null || _sellKinds.Count == 0) return;
        var legendSell = AppSettings.GearSlots
            .Where(s => _sellKinds.TryGetValue(s.Id + "|legend", out var cb) && cb.IsChecked == true)
            .Select(s => s.Name).ToList();
        TxtSellKindsSummary.SetResourceReference(TextBlock.ForegroundProperty, legendSell.Count > 0 ? "DirtyText" : "Muted");
        TxtSellKindsSummary.Text = legendSell.Count > 0
            ? $"⚠ ตอนนี้ระดับตำนานที่เปิดให้ขายได้ (เมื่อออปต่ำกว่าแถวที่ตั้ง): {string.Join(", ", legendSell)} · ถ้าไม่อยากขายชิ้นไหนให้เอาติ๊กถูกออก"
            : "✔ ระดับตำนานทุกชนิดตั้งเป็นไม่ขายไว้ทั้งหมดแล้ว";
    }

    /// <summary>ช่องติ๊กชนิดอาวุธที่ไม่ขายเลย (การ์ดอาวุธ ในแท็บ ขายอะไรบ้าง)</summary>
    void BuildKeepWtypes()
    {
        foreach (var (id, name) in AppSettings.WeaponTypes)
        {
            var cb = new CheckBox { Content = name, Margin = new Thickness(0, 0, 14, 6), ToolTip = $"ติ๊ก = ไม่ขาย{name}เลย ทุกระดับ" };
            System.Windows.Automation.AutomationProperties.SetName(cb, $"ไม่ขาย{name}");
            _keepWtypes[id] = cb;
            WrapKeepWtypes.Children.Add(cb);
        }
    }

    /// <summary>ชนิด|ระดับ ที่มีอยู่จริงในเกม (อ่านจากข้อมูลไอเทมของเกม ธ.ค. 2026) · ช่องอื่นโชว์ "–"</summary>
    static readonly Dictionary<string, string[]> GearKindsInGame = new()
    {
        ["weapon"] = ["common", "rare", "epic", "legend"],
        ["shield"] = ["common", "rare", "epic", "legend"],
        ["hat"] = ["common", "rare", "epic", "legend", "fashion"],
        ["glasses"] = ["common", "rare", "epic", "legend", "fashion"],
        ["hair"] = ["common", "legend"],
        ["top"] = ["common", "rare", "epic", "legend"],
        ["pants"] = ["common", "rare", "epic", "legend"],
        ["robe"] = ["epic", "legend", "fashion"],
        ["cape"] = ["legend", "fashion"],
        ["acc"] = ["common", "rare", "epic", "legend"],
        ["tool"] = ["common"],
    };

    /// <summary>สีระดับแบบในเกม (จุดสีหน้าหัวคอลัมน์)</summary>
    static readonly Dictionary<string, string> GradeColor = new()
    {
        ["common"] = "#B9B2A3", ["rare"] = "#6FB6FF", ["epic"] = "#C792FF", ["legend"] = "#FFC94D", ["fashion"] = "#FF9AD5",
    };

    void BuildSellKindsGrid()
    {
        var g = GridSellKinds;
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var _ in AppSettings.GearGrades) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        TextBlock Clickable(string text, string tip, Action click)
        {
            var t = new TextBlock { Text = text, FontSize = 14, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            t.MouseLeftButtonUp += (_, _) => click();
            return t;
        }
        void Toggle(IEnumerable<CheckBox> boxes)
        {
            var list = boxes.ToList();
            bool on = list.Any(c => c.IsChecked != true);
            foreach (var c in list) c.IsChecked = on;
            UpdateSellKindsSummary();
        }

        for (int c = 0; c < AppSettings.GearGrades.Length; c++)
        {
            var (gid, gname) = AppSettings.GearGrades[c];
            var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(GradeColor[gid])),
            });
            var ht = Clickable(gname, $"กด = ติ๊ก/เอาออก {gname} ทุกชนิด", () => Toggle(_sellKinds.Where(kv => kv.Key.EndsWith("|" + gid)).Select(kv => kv.Value)));
            ht.FontWeight = FontWeights.SemiBold;
            head.Children.Add(ht);
            Grid.SetColumn(head, c + 1);
            g.Children.Add(head);
        }

        int row = 1;
        foreach (var (sid, sname) in AppSettings.GearSlots)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            if (row % 2 == 1)
            {
                var stripe = new Border { CornerRadius = new CornerRadius(6), Opacity = 0.45 };
                stripe.SetResourceReference(Border.BackgroundProperty, "InputBg");
                Grid.SetRow(stripe, row);
                Grid.SetColumnSpan(stripe, AppSettings.GearGrades.Length + 1);
                g.Children.Add(stripe);
            }
            var name = Clickable(sname, $"กด = ติ๊ก/เอาออก {sname} ทุกระดับ", () => Toggle(_sellKinds.Where(kv => kv.Key.StartsWith(sid + "|")).Select(kv => kv.Value)));
            name.Margin = new Thickness(10, 0, 16, 0);
            Grid.SetRow(name, row);
            g.Children.Add(name);
            var have = GearKindsInGame.TryGetValue(sid, out var h) ? h : [];
            for (int c = 0; c < AppSettings.GearGrades.Length; c++)
            {
                var (gid, gname) = AppSettings.GearGrades[c];
                FrameworkElement cell;
                if (have.Contains(gid))
                {
                    var cb = new CheckBox
                    {
                        Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = $"{sname} ระดับ{gname}: ติ๊ก = ขายได้ · ไม่ติ๊ก = เก็บไว้",
                    };
                    System.Windows.Automation.AutomationProperties.SetName(cb, $"ขาย{sname} ระดับ{gname}");
                    _sellKinds[sid + "|" + gid] = cb;
                    cell = cb;
                }
                else
                {
                    var dash = new TextBlock { Text = "–", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    dash.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                    cell = dash;
                }
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, c + 1);
                g.Children.Add(cell);
            }
            row++;
        }
    }

    void SellKindsAll_Click(object sender, RoutedEventArgs e)
    {
        bool on = (sender as Button)?.Tag as string == "1";
        foreach (var cb in _sellKinds.Values) cb.IsChecked = on;
        UpdateSellKindsSummary();
    }

    void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var bad = ValidateAll();
        if (CbMainMap.SelectedItem is not MapItem mm) { ShowError(_mainMapErr, "เลือกแมปหลักก่อน"); bad.Insert(0, CbMainMap); }
        else if (mm.Info.Blocked is { } why) { ShowError(_mainMapErr, $"แมปนี้ตอนนี้เข้าไม่ได้: {why} · เลือกแมปอื่น"); bad.Insert(0, CbMainMap); }
        else ShowError(_mainMapErr, null);
        if (bad.Count > 0)
        {
            SetSaved($"  บันทึกไม่ได้: มี {bad.Count} ช่องที่ค่าไม่ถูกต้อง (ดูข้อความสีแดงใต้ช่อง)", "BadText");
            RevealField(bad[0]);
            return;
        }
        try
        {
            var s = _settings;
            s.Server = Tag(CbServer);
            s.CharacterSlot = int.Parse(Tag(CbSlot));
            s.AutoLogin = CbAutoLogin.IsChecked == true;
            s.BrowserRestartOn = CbBrowserRestart.IsChecked == true;
            s.BrowserRestartHours = I(TbBrowserRestart.Text, 1, 48);
            SaveDungeon(s);
            SaveArts(s);
            s.SeasonOn = CbSeasonOn.IsChecked == true;
            s.SeasonClaim = CbSeasonClaim.IsChecked == true;
            s.SeasonBossLvAbove = I(TbSeasonLv.Text, 0, 50);
            s.SeasonBossTries = I(TbSeasonTries.Text, 1, 100);
            s.SeasonBossGiveUpHp = I(TbSeasonHp.Text, 0, 100);
            s.LifeTrainOn = CbLifeTrainOn.IsChecked == true;
            s.LifeTrainFarm = I(TbTrainFarm.Text, 0, 99);
            s.LifeTrainMine = I(TbTrainMine.Text, 0, 99);
            s.LifeTrainWood = I(TbTrainWood.Text, 0, 99);
            s.LifeTrainFish = I(TbTrainFish.Text, 0, 99);
            s.LifeFarmOn = CbLifeFarmOn.IsChecked == true;
            s.LifeFarmSkill = ChipTag(ChipLifeFarmSkill);
            s.LifeFarmTargetLv = I(TbLifeFarmTargetLv.Text, 0, 99);
            if (CbMainMap.SelectedItem is not MapItem main) throw new FormatException("ยังไม่ได้เลือกแมปที่จะฟาร์ม");
            // ชั้นดันเจี้ยน/หอคอย และแมปพิเศษที่ไม่มีหมุดบนแผนที่ (Region ว่าง): จำรหัสแมปไว้ เดินทางด้วยระบบเส้นทางของเกม
            s.MainMap = new MapRef { Region = main.Info.Region, Name = main.Info.Name, Id = main.Info.Dungeon || string.IsNullOrEmpty(main.Info.Region) ? main.Info.Id : null };
            // เบราว์เซอร์ที่เลือก: ใช้ที่อยู่เดิมถ้าเป็นเบราว์เซอร์เดียวกันและมีไฟล์ ไม่งั้นหาที่ติดตั้งในเครื่อง
            var kind = ChipTag(ChipBrowser);
            var browser = TbEdge.Text.Trim();
            if (EdgeLauncher.KindOf(browser) != kind || !File.Exists(browser))
                browser = EdgeLauncher.FindBrowser(kind) ?? throw new FormatException(kind == "chrome" ? "ไม่พบ Google Chrome ในเครื่องนี้" : "ไม่พบ Microsoft Edge ในเครื่องนี้");
            s.EdgePath = browser;
            s.CdpPort = I(TbPort.Text, 1024, 65535);
            s.InstanceName = TbInstanceName.Text.Trim();
            s.BackupEnabled = CbBackup.IsChecked == true;
            s.BackupMaps = LstBackups.Items.OfType<MapItem>().Select(m => new MapRef { Region = m.Info.Region, Name = m.Info.Name, Id = m.Info.Dungeon || string.IsNullOrEmpty(m.Info.Region) ? m.Info.Id : null }).ToList();
            s.BackupMinutes = I(TbBackupMin.Text, 5, 240);
            s.DeathRestOn = CbDeathRest.IsChecked == true;
            s.DeathRestMinutes = I(TbDeathRestMin.Text, 1, 480);
            s.AvoidBoss = CbAvoidBoss.IsChecked == true;
            s.AvoidBossLvBelow = I(TbAvoidBossLv.Text, 0, 99);
            s.ChannelHop = CbChannelHop.IsChecked == true;
            s.HopAllowInParty = CbHopAllowInParty.IsChecked == true;
            s.PartySync = ChipTag(ChipPartySync) switch { "leader" => PartySyncMode.Leader, "follower" => PartySyncMode.Follower, _ => PartySyncMode.Off };
            s.PartyLeaderName = TbPartyLeader.Text.Trim();
            s.PartyWarpViaFriend = CbPartyWarpFriend.IsChecked == true;
            s.PartyFollowChannel = CbPartyFollowCh.IsChecked == true;
            SaveExtras(s);
            s.HopMinOthers = I(TbHopMinOthers.Text, 1, 20);
            s.HopAfterSeconds = I(TbHopAfter.Text, 10, 600);
            s.HopWaitAtCampSeconds = I(TbHopWait.Text, 5, 300);
            s.HopCooldownMinutes = I(TbHopCooldown.Text, 5, 60);
            s.MaxDeaths = I(TbMaxDeaths.Text, 1, 20);
            s.DungeonMinRed = I(TbDunMinRed.Text, 0, 500);
            s.DeathWindowMinutes = I(TbDeathWindow.Text, 5, 480);
            s.LevelRangeOn = CbLvRange.IsChecked == true;
            s.LevelBelow = I(TbLvBelow.Text, 0, 50);
            s.LevelAbove = I(TbLvAbove.Text, 0, 50);
            s.ExcludeMobElementsOn = CbExclMobElements.IsChecked == true;
            s.ExcludeMobElements = AppSettings.MobElements.Where(el => _exclMobElements.TryGetValue(el, out var cb) && cb.IsChecked == true).ToList();
            _expListSig = null; _moneyListSig = null;
            s.AllowWarp = CbWarp.IsChecked == true;
            s.TickSeconds = I(TbTick.Text, 2, 60);
            s.ClickDelayMinSec = SecOf(TbClickMin.Text); s.ClickDelayMaxSec = SecOf(TbClickMax.Text);
            s.MapDelayMinSec = SecOf(TbWarpDelayMin.Text); s.MapDelayMaxSec = SecOf(TbWarpDelayMax.Text);
            s.StuckMinutes = I(TbStuck.Text, 2, 60);
            s.CampAutoMaxMinutes = I(TbCamp.Text, 2, 60);
            s.MaxAttemptsPerStep = I(TbRetry.Text, 1, 10);
            s.StepCooldownMinutes = I(TbCooldown.Text, 1, 60);
            s.Log.MaxFileBytes = I(TbLogFile.Text, 64, 102400) * 1024L;
            s.Log.MaxDays = I(TbLogDays.Text, 1, 90);
            s.Log.MaxTotalBytes = I(TbLogTotal.Text, 1, 1024) * 1024L * 1024L;
            s.PotionPlan = ChipTag(ChipRedSize);
            s.SpPotionPlan = ChipTag(ChipBlueSize);
            s.AutoHpPercent = int.Parse(ChipTag(ChipAutoHp));
            s.AutoSpPercent = int.Parse(ChipTag(ChipAutoSp));
            s.BuyPotions = CbBuyPotions.IsChecked == true;
            s.BrewPotions = CbBrewPotions.IsChecked == true;
            s.BrewSwift = CbBrewSwift.IsChecked == true;
            s.BrewSwiftTo = I(TbBrewSwift.Text, 5, 100);
            s.ManageGameAuto = CbManageAuto.IsChecked == true;
            s.AutoAllMonsters = ChipTag(ChipMonsters) == "all";
            s.AutoBoss = CbAutoBoss.IsChecked == true;
            s.AutoSkillMode = ChipTag(ChipSkillMode) == "basic" ? "basic" : CbSkillOnly.IsChecked == true ? "only" : "all";
            s.AutoKeepBuffs = CbKeepBuffs.IsChecked == true;
            s.AutoSkillOff = SkillSlotBoxes().Where(cb => cb.IsChecked != true).Select(cb => (string)cb.Tag).ToList();
            s.AutoRange = ChipTag(ChipRange);
            s.AutoRadius = (int)SlRadius.Value;
            s.AutoNoSteal = CbAutoNoSteal.IsChecked == true;
            s.AutoGroup = CbAutoGroup.IsChecked == true;
            s.AutoFlee = CbAutoFlee.IsChecked == true;
            s.TravelFightBack = CbTravelFightBack.IsChecked == true;
            s.AutoRetaliate = CbAutoRetaliate.IsChecked == true;
            s.AutoSanta = CbAutoSanta.IsChecked == true;
            s.AutoQuest = CbAutoQuest.IsChecked == true;
            s.AutoRise = CbAutoRise.IsChecked == true;
            s.AutoWarpOut = CbAutoWarpOut.IsChecked == true;
            s.AutoStand = CbAutoStand.IsChecked == true;
            s.AutoRest = CbAutoRest.IsChecked == true;
            s.AutoLoot = ChipTag(ChipLoot);
            s.ManageGameAutoPotion = true; // แอปตั้งจุดกินยาใน AUTO ของเกมให้เสมอ
            s.MinRedPotions = I(TbMinRed.Text, 0, 1000);
            s.ShopWeightPercent = int.Parse(ChipTag(ChipWeight));
            s.BuyRedTo = I(TbBuyRed.Text, 0, 2000);
            s.RedReserveOn = CbRedReserve.IsChecked == true;
            s.RedReserveLarge = I(TbRedReserve.Text, 0, 500);
            s.BuyBlueTo = I(TbBuyBlue.Text, 0, 1000);
            s.MinBluePotions = I(TbMinBlue.Text, 0, 500);
            s.GoldReserve = I(TbGoldReserve.Text, 0, 100_000_000);
            if (s.BuyPotions && s.MinRedPotions > 0 && s.BuyRedTo <= s.MinRedPotions)
                throw new FormatException("ยาแดงให้ครบ ต้องมากกว่าจำนวน \"กลับไปซื้อเมื่อยาแดงเหลือไม่ถึง\" (ยา › ซื้อและต้มยา)");
            s.DepositKeptGear = CbDeposit.IsChecked == true;
            s.DepositCards = CbDepositCards.IsChecked == true;
            s.RepairBelowPercent = I(TbRepair.Text, 0, 99);
            s.RepairEveryTrip = CbRepairEvery.IsChecked == true;
            s.KeepReviveLeaves = I(TbKeepLeaves.Text, 0, 9999);
            s.KeepFeathers = I(TbKeepFeathers.Text, 0, 999);
            s.MinTravelHpPercent = I(TbMinTravelHp.Text, 10, 100);
            s.TravelPotionHpPercent = I(TbTravelPotionHp.Text, 0, 95);
            var beforeQuota = (s.KeepBestWeaponOnly, s.KeepBestWeaponCount, s.MatQuotaOn, s.MatQuotaMinPercent, s.MatQuotaStoreAuto, s.MatQuotaStoreCap, s.MatQuotaSellFromStore, s.MatQuotaRotateMap, s.MatQuotaAutoFindMap, s.MatQuotaMinMonsterLv);
            s.SellMonsterMaterials = CbSellMats.IsChecked == true;
            s.KeepBossItems = CbKeepBoss.IsChecked == true;
            s.KeepCraftMats = CbKeepCraft.IsChecked == true;
            s.MatQuotaOn = CbMatQuotaOn.IsChecked == true;
            s.MatQuotaMinPercent = I(TbMatQuotaMinPct.Text, 40, 100);
            s.MatQuotaStoreAuto = CbMatQuotaAutoStore.IsChecked == true;
            s.MatQuotaStoreCap = I(TbMatQuotaStoreCap.Text, 0, 100_000);
            s.MatQuotaSellFromStore = CbMatQuotaSellStore.IsChecked == true;
            s.MatQuotaRotateMap = CbMatQuotaRotate.IsChecked == true;
            s.MatQuotaAutoFindMap = CbMatQuotaAutoMap.IsChecked == true;
            s.MatQuotaMinMonsterLv = I(TbMatQuotaMinLv.Text, 1, 999);
            s.SellOffClassWeapons = CbSellOffClass.IsChecked == true;
            s.KeepWeaponTypes = [.. _keepWtypes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key)];
            s.KeepItems = [.. _keepItems];
            s.SellWrongElementWeapons = CbSellWrongElem.IsChecked == true;
            s.KeepBestWeaponOnly = CbKeepBestWeapon.IsChecked == true;
            s.KeepBestWeaponCount = I(TbKeepBestWeaponCount.Text, 1, 20);
            s.SellWeaponsFromStore = CbSellWeaponsStore.IsChecked == true;
            s.KeepWeaponElement = Tag(CbElement);
            s.KeepArmorMinRows = int.Parse(Tag(CbArmorRows));
            s.KeepLuckTop = CbKeepLuck.IsChecked == true;
            // ชนิด|ระดับ ที่ไม่มีช่องในตาราง (ของที่เกมยังไม่มี) คงค่าเดิมไว้
            s.KeepGearKinds = [.. s.GearKeepKinds().Where(k => !_sellKinds.ContainsKey(k)),
                               .. _sellKinds.Where(kv => kv.Value.IsChecked != true).Select(kv => kv.Key)];
            s.AutoPickMap = CbAutoMap.IsChecked == true;
            CbAutoMapLive.IsChecked = s.AutoPickMap;
            s.MapMinExpPercent = I(TbMapMin.Text, 1, 100);
            s.MapTargetExpPercent = I(TbMapTarget.Text, s.MapMinExpPercent, 100);
            s.MapCheckMinutes = I(TbMapEvery.Text, 5, 600);
            if (!double.TryParse(TbMaxPotMin.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mpm) || mpm < 0 || mpm > 100)
                throw new FormatException("ยาแดงต่อนาที ต้องอยู่ระหว่าง 0–100");
            s.MaxPotionsPerMinute = mpm;
            s.EasierMapMaxLevelBelow = I(TbLvBelowChar.Text, 1, 50);
            s.MapTrialMinutes = I(TbTrialMin.Text, 10, 180);
            s.MapRestMinutes = I(TbRestMin.Text, 5, 1440);
            ApplyBossSettingsFromUi();
            ApplyExpSettingsFromUi();
            ApplyMoneySettingsFromUi();
            if (beforeQuota != (s.KeepBestWeaponOnly, s.KeepBestWeaponCount, s.MatQuotaOn, s.MatQuotaMinPercent, s.MatQuotaStoreAuto, s.MatQuotaStoreCap, s.MatQuotaSellFromStore, s.MatQuotaRotateMap, s.MatQuotaAutoFindMap, s.MatQuotaMinMonsterLv))
                _log?.Write("setting", new { keep_best_weapon = s.KeepBestWeaponOnly ? s.KeepBestWeaponCount : 0, mat_quota = s.MatQuotaOn, mat_quota_pct = s.MatQuotaMinPercent, mat_quota_cap = MatQuotaPlanner.StoreCap(s), mat_quota_store = s.MatQuotaSellFromStore, mat_quota_rotate = s.MatQuotaRotateMap, mat_quota_auto_map = s.MatQuotaAutoFindMap, mat_quota_min_lv = s.MatQuotaMinMonsterLv });
            s.Save(SettingsPath);
            ShowInstanceName();
            SetDirty(false);
            SetSaved("  ✔ บันทึกแล้ว" + (_runner?.Running == true ? " (มีผลรอบถัดไปที่กดเริ่ม)" : ""), "GoodText");
        }
        catch (FormatException ex)
        {
            SetSaved("  ค่าไม่ถูกต้อง: " + ex.Message, "BadText");
        }
    }

    // ---------- map lists (from the game's own map; refreshed whenever the app reads it) ----------

    static readonly string CatalogPath = Path.Combine(Root, "maps.json");
    List<MapInfo> _catalog = [];

    sealed class MapItem(MapInfo info, string? warn = null)
    {
        public MapInfo Info { get; } = info;
        /// <summary>เข้าไม่ได้ (เลเวลอาชีพเสริมไม่ถึง ฯลฯ): ตัวแดง เลือกไม่ได้</summary>
        public bool IsBlocked => Info.Blocked != null;
        /// <summary>ในรายการแมปสำรอง: เหตุที่แอปจะข้ามแมปนี้ (ตัวแดง)</summary>
        public string? Warn { get; } = warn;
        public bool HasWarn => Warn != null || IsBlocked;
        public override string ToString() => (Info.Blocked != null ? "⛔ " : "") + Info.Name
            + (Info.LvMax > 0 ? $"  ·  มอน Lv {Info.LvMin}–{Info.LvMax}" : "")
            + (Info.ExpPct is { } x ? $"  ·  EXP {x}%" : "")
            + (Info.Dungeon ? "  ·  ดันเจี้ยน" : "")
            + (Info.Blocked is { } b ? $"  ·  {b}" : Warn is { } w ? $"  ·  ⚠ {w}" : "");
    }

    /// <summary>เลเวลตัวละครล่าสุดที่รู้ (ใช้เช็กช่วงเลเวลแมปสำรองบนจอ)</summary>
    int? CharLevel => _engine?.State.MapBookLv ?? _savedCharLv;
    int? _savedCharLv;

    /// <summary>
    /// แมปสำรองที่แอปจะข้าม: ตรงกับเงื่อนไขตอนเดินทางจริง (แมปที่มีรหัส = ดันเจี้ยน ไม่เช็กเลเวล
    /// · แมปธรรมดา มอนต่ำสุด/สูงสุดต้องอยู่ในช่วง เลเวลตัวละคร − "ต่ำกว่าได้ไม่เกิน" ถึง + "สูงกว่าได้ไม่เกิน")
    /// </summary>
    string? BackupWarn(MapInfo m)
    {
        if (ExcludedMobWarnUi(m) is { } ew) return ew;
        if (CbLvRange.IsChecked != true || m.Blocked != null || m.Id != null && m.Dungeon || m.LvMax <= 0 || CharLevel is not { } lv) return null;
        if (!int.TryParse(TbLvBelow.Text.Trim(), out var below) || !int.TryParse(TbLvAbove.Text.Trim(), out var above)) return null;
        int min = lv - below, max = lv + above;
        if (m.LvMin < min) return $"มอนต่ำสุด Lv {m.LvMin} ต่ำกว่าที่รับได้ ({min}) แอปจะข้ามแมปนี้";
        if (m.LvMax > max) return $"มอนสูงสุด Lv {m.LvMax} สูงกว่าที่รับได้ ({max}) แอปจะข้ามแมปนี้";
        return null;
    }

    /// <summary>มอนของแมปเกินช่วงเลเวลที่ตั้งไว้ (เงื่อนไขเดียวกับตอนเลือกแมปจริง) · null = อยู่ในช่วง หรือไม่ได้จำกัด</summary>
    string? LevelNote(MapInfo m)
    {
        if (CbLvRange.IsChecked != true || m.LvMax <= 0 || CharLevel is not { } lv) return null;
        if (!int.TryParse(TbLvBelow.Text.Trim(), out var below) || !int.TryParse(TbLvAbove.Text.Trim(), out var above)) return null;
        return m.LvMin < lv - below || m.LvMax > lv + above ? $"มอนเกินช่วงเลเวลที่ตั้งไว้ (Lv {lv - below}–{lv + above}) แอปอาจไปแมปอื่นแทน · ปรับช่วงได้ที่แท็บแมปสำรอง" : null;
    }

    /// <summary>วาดรายการแมปสำรองใหม่ให้คำเตือนตรงกับเลเวลและช่วงที่ตั้งตอนนี้</summary>
    void RefreshBackupWarns()
    {
        var sel = LstBackups.SelectedIndex;
        var items = LstBackups.Items.OfType<MapItem>().Select(m => new MapItem(m.Info, BackupWarn(m.Info))).ToList();
        LstBackups.Items.Clear();
        foreach (var m in items) LstBackups.Items.Add(m);
        LstBackups.SelectedIndex = Math.Min(sel, LstBackups.Items.Count - 1);
        MainMap_Changed(this, null!);
        BackupMap_Changed(this, null!);
        ShowRecommended();
        RunMapSearch();
    }

    /// <summary>รายละเอียดแมปแบบการ์ดแมปในเกม: EXP ที่นี่ · ธาตุมอน · แพ้ธาตุ · ต้านธาตุ · ทางเข้า (ดันเจี้ยน) และคำเตือนถ้าเข้าไม่ได้/งดธาตุ</summary>
    void ShowMapInfo(MapInfo? m, TextBlock info, TextBlock warn)
    {
        info.Inlines.Clear();
        var msgs = new List<string>();
        if (m?.Blocked is { } bl) msgs.Add($"⛔ ตอนนี้เข้าแมปนี้ไม่ได้: {bl}");
        if (ExcludedMobWarnUi(m) is { } ew) msgs.Add($"🚫 {ew} · แอปจะข้ามแมปนี้เมื่อมีแมปอื่นให้ไป");
        warn.Text = string.Join("\n", msgs);
        warn.Visibility = msgs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (m == null || m.Id == null) { info.Visibility = Visibility.Collapsed; return; }
        void Add(string text, string? brush = null, bool bold = false)
        {
            var r = new System.Windows.Documents.Run(text);
            if (brush != null) r.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, brush);
            if (bold) r.FontWeight = FontWeights.SemiBold;
            info.Inlines.Add(r);
        }
        if (m.ExpPct is { } x)
        {
            Add("EXP ที่นี่ ");
            Add($"{x}%", x >= 95 ? "GoodText" : x >= 60 ? "Ember" : "BadText", true);
            Add(_engine?.State.MapBookLv is { } blv ? $" (ที่ Lv {blv})" : "");
        }
        if (m.Elements is { Count: > 0 } els) Add($"  ·  มอนธาตุ {string.Join(", ", els)}");
        Add("  ·  แพ้ธาตุ ");
        Add(m.WeakTo is { Count: > 0 } wk ? string.Join(", ", wk) : "ไม่มีเด่น", m.WeakTo is { Count: > 0 } ? "GoodText" : null, m.WeakTo is { Count: > 0 });
        if (m.Resist is { Count: > 0 } rs) { Add("  ·  ต้านธาตุ "); Add(string.Join(", ", rs), "BadText"); }
        if (m.Dungeon) Add($"  ·  ดันเจี้ยน/หอคอย" + (m.Parent != null ? $" (ทางลงจาก {m.Parent})" : ""));
        if (m.MineLv is { } ml && m.Blocked == null) Add($"  ·  บันไดลงถามขุดแร่ Lv {ml}");
        info.Visibility = Visibility.Visible;
    }

    void MainMap_Changed(object sender, SelectionChangedEventArgs e)
    {
        ShowMapInfo((CbMainMap.SelectedItem as MapItem)?.Info, TxtMainMapInfo, TxtMainMapWarn);
        ShowRecommended();
    }
    void AvoidBoss_Changed(object sender, RoutedEventArgs e) => ShowAvoidBoss();

    /// <summary>การ์ดหนีบอส: แมปหลักและแมปสำรองที่เลือกไว้มีบอสอะไร เกิดเมื่อไหร่ ต้องหนีไหม</summary>
    void ShowAvoidBoss()
    {
        if (TxtAvoidBoss == null || _bosses == null) return;
        if (_bosses.Count == 0) { TxtAvoidBoss.Text = "ยังไม่มีตารางบอส · แอปอ่านให้ตอนฟาร์ม"; return; }
        var now = DateTimeOffset.UtcNow;
        var tz = Tz();
        string Hm(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm");
        int min = CharLevel is { } lv && int.TryParse(TbAvoidBossLv.Text, out var below) ? lv - below : 0;
        string Line(string head, MapInfo m)
        {
            var at = new MapRef { Region = m.Region, Name = m.Name, Id = m.Dungeon ? m.Id : null };
            var parts = _bosses.Where(b => BossWatch.Fixed(b, at)).Select(b => $"{b.Name} Lv {b.Lv} "
                    + (b.Lv < min ? "(อ่อนกว่า ไม่หนี)" : BossWatch.FixedUntil(b, now, TimeSpan.Zero) is { } u ? $"เกิดอยู่ถึง {Hm(u)}" : b.Next is { } n && n > now ? $"เกิด {Hm(n)}" : "รออ่านเวลาเกิด"))
                .Concat(_bosses.Where(b => BossWatch.MayRoam(b, at)).Select(b => $"{b.Name} Lv {b.Lv} " + (b.Lv < min ? "(อ่อนกว่า ไม่หนี)" : "เดินสุ่มแมปในย่าน หนีเมื่อมาแมปนี้"))).ToList();
            return $"{head} {m.Name}: " + (parts.Count == 0 ? "ไม่มีบอส" : string.Join(" · ", parts));
        }
        var lines = new List<string>();
        if (CbMainMap.SelectedItem is MapItem main) lines.Add(Line("แมปหลัก", main.Info));
        lines.AddRange(LstBackups.Items.OfType<MapItem>().Select(x => Line("สำรอง", x.Info)));
        if (LstBackups.Items.Count == 0) lines.Add("⚠ ยังไม่มีแมปสำรองให้หนีไป เพิ่มอย่างน้อย 1 แมป");
        TxtAvoidBoss.Text = string.Join("\n", lines);
    }

    void BackupMap_Changed(object sender, SelectionChangedEventArgs e)
    {
        var m = (CbBackupMap.SelectedItem as MapItem)?.Info;
        ShowMapInfo(m, TxtBackupMapInfo, TxtBackupMapWarn);
        if (m != null && BackupWarn(m) is { } w)
        {
            TxtBackupMapWarn.Text = "⚠ " + w + " · ปรับ \"ช่วงเลเวลมอนที่รับได้\" ด้านล่างถ้าจะใช้แมปนี้";
            TxtBackupMapWarn.Visibility = Visibility.Visible;
        }
    }

    /// <summary>ได้ข้อมูลแมปใหม่จากเกม: เติมรายการแมปใหม่ (รวมดันเจี้ยน) โดยไม่เปลี่ยนสิ่งที่เลือกไว้ และไม่นับเป็นการแก้ตั้งค่า</summary>
    void RefreshMapCombos()
    {
        bool was = _loadingUi;
        _loadingUi = true;
        try
        {
            var mainReg = CbMainRegion.SelectedItem as string ?? _settings.MainMap.Region;
            var keepMain = CbMainMap.SelectedItem is MapItem mi ? new MapRef { Region = mi.Info.Region, Name = mi.Info.Name } : _settings.MainMap;
            var backReg = CbBackupRegion.SelectedItem as string;
            var keepBack = CbBackupMap.SelectedItem is MapItem bi ? new MapRef { Region = bi.Info.Region, Name = bi.Info.Name } : null;
            FillRegions(CbMainRegion);
            FillRegions(CbBackupRegion);
            CbMainRegion.SelectedItem = mainReg;
            FillMaps(CbMainRegion, CbMainMap, keepMain);
            if (backReg != null) { CbBackupRegion.SelectedItem = backReg; FillMaps(CbBackupRegion, CbBackupMap, keepBack); }
            var backs = LstBackups.Items.OfType<MapItem>().Select(m => Find(new MapRef { Region = m.Info.Region, Name = m.Info.Name })).Select(i => new MapItem(i, BackupWarn(i))).ToList();
            LstBackups.Items.Clear();
            foreach (var b in backs) LstBackups.Items.Add(b);
        }
        finally { _loadingUi = was; }
        MainMap_Changed(this, null!);
        BackupMap_Changed(this, null!);
    }

    IReadOnlyList<MapInfo>? _bookShown;

    void LoadCatalog()
    {
        // ข้อมูลแมปจากเกม (รวมดันเจี้ยน/หอคอย พร้อม EXP% แพ้ธาตุ เงื่อนไขเข้า) ที่แอปอ่านไว้ล่าสุด
        try
        {
            var st = new StateStore(StatePath).Load();
            _savedCharLv = st?.MapBookLv;
            _savedSeason = st?.Season;
            _savedDungeon = st;
            _charShown ??= st?.Character;
            if (st?.MapBook is { Count: > 0 } book) { _catalog = book; return; }
        }
        catch (Exception) { }
        foreach (var path in new[] { CatalogPath, Path.Combine(AppContext.BaseDirectory, "maps.json") })
        {
            try
            {
                if (!File.Exists(path)) continue;
                _catalog = System.Text.Json.JsonSerializer.Deserialize<List<MapInfo>>(File.ReadAllText(path)) ?? [];
                if (_catalog.Count > 0) return;
            }
            catch (Exception) { }
        }
    }

    void SaveCatalog(IReadOnlyList<MapInfo> cat)
    {
        if (cat.Count == 0 || cat.SequenceEqual(_catalog)) return;
        _catalog = [.. cat];
        WriteCatalogFile();
    }

    /// <summary>
    /// เก็บรายชื่อแมปล่าสุดลง maps.json ด้วย: กด "เริ่มคืนใหม่" แล้ว state.json ถูกล้าง แอปใช้ไฟล์นี้แทนจนกว่าจะอ่านจากเกมรอบใหม่
    /// (เดิมไฟล์นี้ค้างเป็นรายชื่อเก่า แมปในหน้าตั้งค่า/ทดสอบ EXP เลยหายไปบางส่วน)
    /// </summary>
    void WriteCatalogFile()
    {
        try { File.WriteAllText(CatalogPath, System.Text.Json.JsonSerializer.Serialize(_catalog)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    IEnumerable<MapItem> MapsIn(string? region) =>
        _catalog.Where(m => m.Region == region).OrderBy(m => m.LvMin).ThenBy(m => m.LvMax).Select(m => new MapItem(m));

    /// <summary>A saved map that is not in the list (yet) still shows by name.</summary>
    MapInfo Find(MapRef r) => _catalog.FirstOrDefault(m => m.Region == r.Region && m.Name == r.Name) ?? new MapInfo(r.Region, r.Name, 0, 0);

    void FillRegions(System.Windows.Controls.ComboBox cb)
    {
        cb.Items.Clear();
        foreach (var r in _catalog.Select(m => m.Region).Distinct()) cb.Items.Add(r);
        if (_settings.MainMap.Region is { Length: > 0 } mr && !cb.Items.Contains(mr)) cb.Items.Add(mr);
    }

    void FillMaps(System.Windows.Controls.ComboBox regions, System.Windows.Controls.ComboBox maps, MapRef? keep)
    {
        maps.Items.Clear();
        var list = MapsIn(regions.SelectedItem as string).ToList();
        if (keep != null && keep.Region == regions.SelectedItem as string && list.All(m => m.Info.Name != keep.Name))
            list.Insert(0, new MapItem(Find(keep)));
        foreach (var m in list) maps.Items.Add(m);
        maps.SelectedItem = list.FirstOrDefault(m => m.Info.Name == keep?.Name) 
                            // ยังไม่เคยเลือกแมปหลัก: เว้นว่างไว้ให้เลือกเอง ไม่หยิบแมปแรกของโซนให้
                            ?? (maps == CbMainMap && !_settings.HasMainMap ? null : list.FirstOrDefault());
    }

    void MainRegion_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        FillMaps(CbMainRegion, CbMainMap, _settings.MainMap);

    void BackupRegion_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        FillMaps(CbBackupRegion, CbBackupMap, null);

    // ---------- แมปที่เหมาะกับเรา (อันดับเดียวกับแผนที่ในเกม) ----------

    const int RecShort = 5; // เท่าที่แผนที่ในเกมโชว์
    bool _recAll;

    void ShowRecommended()
    {
        if (PnlRecMaps == null) return;
        ShowAvoidBoss();
        PnlRecMaps.Children.Clear();
        var all = _catalog.Where(m => m.Rank != null).OrderBy(m => m.Rank).ToList();
        BtnRecMore.Visibility = all.Count > RecShort ? Visibility.Visible : Visibility.Collapsed;
        BtnRecMore.Content = _recAll ? "ย่อรายการ" : $"ดูเพิ่มอีก {all.Count - RecShort} แมป";
        TxtRecNote.Text = all.Count == 0
            ? "ยังไม่มีข้อมูล · เปิดเกมและเข้าตัวละครไว้ แล้วกด อ่านจากเกมใหม่"
            : "อันดับเดียวกับปุ่ม \"แมพที่เหมาะกับเรา\" ในแผนที่ของเกม" + (CharLevel is { } lv ? $" · คิดที่ Lv {lv}" : "");
        var main = (CbMainMap.SelectedItem as MapItem)?.Info;
        foreach (var m in _recAll ? all : all.Take(RecShort))
            PnlRecMaps.Children.Add(RecRow(m, main != null && main.Region == m.Region && main.Name == m.Name, LstBackups.Items.OfType<MapItem>().FirstOrDefault(x => x.Info.Name == m.Name)));
    }

    /// <summary>แถวแมปกับปุ่ม: กว้างพอปุ่มอยู่ขวา · คอลัมน์แคบปุ่มลงไปอยู่ใต้ข้อความ ชื่อแมปจะได้ไม่ถูกบีบ</summary>
    static DockPanel ActionRow(FrameworkElement text, Button main, Button back)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { main, back } };
        var row = new DockPanel { Children = { buttons, text } };
        void Fit(double width)
        {
            bool narrow = width < 560;
            DockPanel.SetDock(buttons, narrow ? Dock.Bottom : Dock.Right);
            buttons.Margin = narrow ? new Thickness(0, 7, 0, 0) : default;
            main.Margin = new Thickness(narrow ? 0 : 10, 0, 0, 0);
            back.Margin = new Thickness(6, 0, 0, 0);
        }
        Fit(0);
        row.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(e.NewSize.Width); };
        return row;
    }

    FrameworkElement RecRow(MapInfo m, bool isMain, MapItem? backup)
    {
        TextBlock Text(string s, string brush, double size = 13) { var x = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap }; x.SetResourceReference(TextBlock.ForegroundProperty, brush); return x; }
        Border Badge(string s, string brush)
        {
            var x = Text(s, brush);
            x.FontWeight = FontWeights.SemiBold;
            var b = new Border { Child = x, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 2, 6, 0) };
            b.SetResourceReference(Border.BorderBrushProperty, brush);
            return b;
        }
        Button Act(string s, string hint, Action go)
        {
            var b = new Button { Content = s, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = hint, IsEnabled = m.Blocked == null };
            b.SetResourceReference(StyleProperty, "Btn2");
            System.Windows.Automation.AutomationProperties.SetName(b, $"{s} {m.Name}");
            b.Click += (_, _) => go();
            return b;
        }
        var text = new StackPanel();
        var name = Text(m.Name, "Ink", 15);
        name.FontWeight = FontWeights.SemiBold;
        text.Children.Add(name);
        var badges = new WrapPanel();
        if (m.ExpPct is { } x) badges.Children.Add(Badge($"EXP {x}%", "GoodText"));
        if (m.Fit is { } fit) badges.Children.Add(Badge(fit, fit switch { "เหมาะ" => "GoodText", "ลำบาก" => "BadText", _ => "DirtyText" }));
        var sub = Text($"Lv {m.LvMin}–{m.LvMax} · {m.Region}" + (m.Dungeon ? " · ดันเจี้ยน" : ""), "Muted");
        sub.VerticalAlignment = VerticalAlignment.Center;
        sub.Margin = new Thickness(4, 2, 0, 0);
        badges.Children.Add(sub);
        text.Children.Add(badges);
        if (m.Blocked is { } why) text.Children.Add(Text("⛔ ตอนนี้เข้าไม่ได้: " + why, "BadText"));
        else
        {
            if (ExcludedMobWarnUi(m) is { } ew) text.Children.Add(Text("🚫 " + ew, "BadText"));
            if (LevelNote(m) is { } far) text.Children.Add(Text("⚠ " + far, "DirtyText"));
        }

        var mainBtn = Act(isMain ? "✔ แมปหลัก" : "ตั้งเป็นแมปหลัก", isMain ? "ใช้เป็นแมปหลักอยู่" : "ฟาร์มแมปนี้เป็นหลัก", () => UseAsMainMap(m));
        if (isMain) mainBtn.IsEnabled = false;
        var backBtn = backup == null
            ? Act("＋ แมปสำรอง", "ไปฟาร์มแมปนี้เมื่อตายซ้ำที่แมปหลัก", () => AddAsBackupMap(m))
            : Act("✔ แมปสำรอง", "กดเพื่อเอาออกจากแมปสำรอง", () => { LstBackups.Items.Remove(backup); SetDirty(true); ShowRecommended(); });
        if (isMain && backup == null) backBtn.IsEnabled = false; // แมปหลักอยู่แล้ว เป็นสำรองของตัวเองไม่ได้ประโยชน์
        var row = ActionRow(text, mainBtn, backBtn);
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = row };
        border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return border;
    }

    void RecMore_Click(object sender, RoutedEventArgs e) { _recAll = !_recAll; ShowRecommended(); }

    async void RecRead_Click(object sender, RoutedEventArgs e)
    {
        BtnRecRead.IsEnabled = false;
        try
        {
            TxtRecNote.Text = "กำลังอ่านแผนที่จากเกม...";
            IReadOnlyList<MapInfo>? book = null;
            int? lv = null;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            if (!await WithGameAsync(async (game, ct) => { book = await game.ReadMapBookAsync(ct); lv = await game.ReadLevelAsync(ct); }, limit.Token))
            {
                ShowRecommended();
                TxtRecNote.Text = "ยังไม่ได้เปิดเกม · กด ▶ เริ่มฟาร์ม ให้เข้าเกมก่อน แล้วกดอ่านอีกครั้ง";
                return;
            }
            if (book is not { Count: > 0 })
            {
                ShowRecommended();
                TxtRecNote.Text = "ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอ่านอีกครั้ง";
                return;
            }
            if (_engine is { } en) en.RequestMapBookRefresh(); // กำลังรัน: state เป็นของ engine ให้มันอ่านและเก็บเอง
            else
            {
                _savedCharLv = lv ?? _savedCharLv;
                var store = new StateStore(StatePath);
                if (store.Load() is { } st) { st.MapBook = [.. book]; st.MapBookUtc = DateTimeOffset.UtcNow; st.MapBookLv = lv ?? st.MapBookLv; st.MapBookVer = Engine.MapBookVersion; store.SaveIfChanged(st); }
            }
            _catalog = [.. book];
            WriteCatalogFile();
            RefreshMapCombos();
        }
        catch (Exception ex) { ShowRecommended(); TxtRecNote.Text = "อ่านแผนที่ไม่สำเร็จ: " + ex.Message; }
        finally { BtnRecRead.IsEnabled = true; }
    }

    // ---------- ค้นหาแมปจากชื่อมอน / ของดรอป / ชื่อแมป ----------

    static readonly string MonBookPath = MonBookStore.PathNextTo(StatePath);
    MonBook? _monFile;
    DateTime _monFileTime;

    /// <summary>ข้อมูลมอนล่าสุด: จากตัวที่กำลังรัน ไม่งั้นจากไฟล์ที่อ่านไว้รอบก่อน</summary>
    MonBook? CurrentMonBook()
    {
        if (_engine?.MonBook is { } live) return live;
        try
        {
            var t = File.Exists(MonBookPath) ? File.GetLastWriteTimeUtc(MonBookPath) : default;
            if (t != _monFileTime) { _monFileTime = t; _monFile = MonBookStore.Load(MonBookPath); }
        }
        catch (IOException) { }
        return _monFile;
    }

    static string PctText(double p) => p >= 1 ? $"{p:0.#}%" : $"{p:0.###}%";

    void MapSearch_Changed(object sender, TextChangedEventArgs e) => RunMapSearch();

    void RunMapSearch()
    {
        PnlMapSearch.Children.Clear();
        var q = TbMapSearch.Text.Trim();
        var book = CurrentMonBook();
        string noBook = book == null ? " · ยังไม่มีข้อมูลมอนจากเกม (กด ▶ เริ่มฟาร์มตอนล็อกอินเกมอยู่ แอปอ่านให้เองไม่กี่วินาที) ตอนนี้ค้นได้แค่ชื่อแมป" : "";
        if (q.Length == 0) { TxtMapSearchNote.Text = "พิมพ์ชื่อมอน ของที่ดรอป หรือชื่อแมป แล้วกดตั้งเป็นแมปหลัก/สำรองได้เลย" + noBook; return; }

        var byId = _catalog.Where(m => m.Id != null).GroupBy(m => m.Id!).ToDictionary(g => g.Key, g => g.First());
        var hits = new Dictionary<MapInfo, (List<string> why, int score)>(ReferenceEqualityComparer.Instance);
        void Hit(MapInfo m, string why, int score)
        {
            if (!hits.TryGetValue(m, out var h)) hits[m] = h = ([], 0);
            if (!h.why.Contains(why)) h.why.Add(why);
            hits[m] = (h.why, Math.Max(h.score, score));
        }
        var cmp = StringComparison.OrdinalIgnoreCase;
        foreach (var m in _catalog)
            if (m.Name.Contains(q, cmp)) Hit(m, "ชื่อแมปตรง", 3);
        if (book != null)
            foreach (var mon in book.Mons)
            {
                bool byName = mon.Name.Contains(q, cmp);
                var drops = mon.Drops.Where(d => d.Name.Contains(q, cmp)).OrderByDescending(d => d.Pct).ToList();
                if (!byName && drops.Count == 0) continue;
                string lv = mon.Lo > 0 ? (mon.Hi > mon.Lo ? $" Lv {mon.Lo}–{mon.Hi}" : $" Lv {mon.Lo}") : "";
                string why = byName
                    ? $"{(mon.Boss ? "บอส" : "มอน")} {mon.Name}{lv}"
                    : $"{drops[0].Name} {PctText(drops[0].Pct)} จาก{(mon.Boss ? "บอส" : "")} {mon.Name}" + (drops.Count > 1 ? $" (+อีก {drops.Count - 1} อย่าง)" : "");
                foreach (var id in mon.Maps)
                    if (byId.TryGetValue(id, out var map)) Hit(map, why, byName ? 2 : 1);
            }

        var rows = hits.OrderBy(h => h.Key.Blocked != null)
            .ThenByDescending(h => h.Key.ExpPct ?? -1)
            .ThenByDescending(h => h.Value.score)
            .ThenBy(h => h.Key.LvMin)
            .ToList();
        TxtMapSearchNote.Text = rows.Count == 0
            ? $"ไม่เจอแมปที่มี \"{q}\"" + noBook
            : $"เจอ {rows.Count} แมป · เรียงจาก EXP ที่นี่มากสุด (แมปที่เข้าไม่ได้อยู่ท้าย)" + (rows.Count > 30 ? " · แสดง 30 แมปแรก" : "") + noBook;
        foreach (var (map, (why, _)) in rows.Take(30).Select(h => (h.Key, h.Value)))
            PnlMapSearch.Children.Add(MapSearchRow(map, why));
    }

    FrameworkElement MapSearchRow(MapInfo m, List<string> why)
    {
        var text = new StackPanel();
        var title = new TextBlock { Text = new MapItem(m).ToString(), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, m.Blocked != null ? "BadText" : "Ink");
        text.Children.Add(title);
        var sub = new TextBlock { Text = m.Region + "  ·  " + string.Join("  ·  ", why.Take(3)) + (why.Count > 3 ? $"  ·  +อีก {why.Count - 3}" : ""), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        text.Children.Add(sub);
        if (m.Blocked is { } bl)
        {
            var w = new TextBlock { Text = "⛔ ตอนนี้เข้าไม่ได้: " + bl, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            w.SetResourceReference(TextBlock.ForegroundProperty, "BadText");
            text.Children.Add(w);
        }
        else if (ExcludedMobWarnUi(m) is { } ew)
        {
            var w = new TextBlock { Text = "🚫 " + ew, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            w.SetResourceReference(TextBlock.ForegroundProperty, "BadText");
            text.Children.Add(w);
        }
        var main = new Button { Content = "ตั้งเป็นแมปหลัก", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var back = new Button { Content = "＋ แมปสำรอง", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        main.SetResourceReference(StyleProperty, "Btn2");
        back.SetResourceReference(StyleProperty, "Btn2");
        main.Click += (_, _) => UseAsMainMap(m);
        back.Click += (_, _) => AddAsBackupMap(m);
        main.IsEnabled = back.IsEnabled = m.Blocked == null;
        var row = ActionRow(text, main, back);
        row.Margin = new Thickness(0, 8, 0, 0);
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = row };
        border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return border;
    }

    void UseAsMainMap(MapInfo m)
    {
        if (m.Blocked is { } why) { AppDialog.Show(this, $"{m.Name} ตอนนี้เข้าไม่ได้: {why}\nเลือกแมปอื่นเป็นแมปหลัก", "แมปหลัก"); return; }
        if (!CbMainRegion.Items.Contains(m.Region)) CbMainRegion.Items.Add(m.Region);
        CbMainRegion.SelectedItem = m.Region;
        var item = CbMainMap.Items.OfType<MapItem>().FirstOrDefault(x => x.Info.Name == m.Name);
        if (item == null) { item = new MapItem(m); CbMainMap.Items.Insert(0, item); }
        CbMainMap.SelectedItem = item;
        MarkDirty();
        TxtMapSearchNote.Text = $"✔ ตั้ง {m.Name} เป็นแมปหลักแล้ว · กด 💾 บันทึกการตั้งค่า เพื่อใช้จริง";
    }

    void AddAsBackupMap(MapInfo m)
    {
        if (m.Blocked is { } why) { AppDialog.Show(this, $"{m.Name} ตอนนี้เข้าไม่ได้: {why}\nเลือกแมปอื่นเป็นแมปสำรอง", "แมปสำรอง"); return; }
        bool added = LstBackups.Items.OfType<MapItem>().All(x => x.Info.Name != m.Name);
        if (added) LstBackups.Items.Add(new MapItem(m, BackupWarn(m)));
        CbBackup.IsChecked = true;
        MarkDirty();
        ShowRecommended();
        TxtMapSearchNote.Text = added ? $"✔ เพิ่ม {m.Name} ในรายการแมปสำรองแล้ว · กด 💾 บันทึกการตั้งค่า เพื่อใช้จริง" : $"{m.Name} อยู่ในรายการแมปสำรองแล้ว";
    }

    void AddBackup_Click(object sender, RoutedEventArgs e)
    {
        if (CbBackupMap.SelectedItem is MapItem { Info.Blocked: { } why } bm)
        {
            AppDialog.Show(this, $"{bm.Info.Name} ตอนนี้เข้าไม่ได้: {why}\nเลือกแมปอื่นเป็นแมปสำรอง", "แมปสำรอง");
            return;
        }
        if (CbBackupMap.SelectedItem is MapItem m && LstBackups.Items.OfType<MapItem>().All(x => x.Info.Name != m.Info.Name))
        {
            LstBackups.Items.Add(new MapItem(m.Info, BackupWarn(m.Info)));
            SetDirty(true);
            ShowRecommended();
        }
    }

    void RemoveBackup_Click(object sender, RoutedEventArgs e)
    {
        if (LstBackups.SelectedItem != null) { LstBackups.Items.Remove(LstBackups.SelectedItem); SetDirty(true); ShowRecommended(); }
    }

    bool _expTestOnStart;

    void ExpTest_Click(object sender, RoutedEventArgs e)
    {
        // (ปุ่มเก่าบนแดชบอร์ดซ่อนอยู่ · --exp-test ก็มาทางนี้) ใช้ตัวเดียวกับเมนูทดสอบแมป EXP
        ExpRun_Click(sender, e);
    }

    void Boost_Click(object sender, RoutedEventArgs e)
    {
        // มีผลทันที ระหว่างฟาร์มก็ได้
        if (sender is not CheckBox cb || cb.Tag is not string kind) return;
        _settings.SetBoost(kind, cb.IsChecked == true);
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { boost = kind, on = cb.IsChecked == true });
    }

    void BoostKeep_Changed(object sender, TextChangedEventArgs e)
    {
        // มีผลทันที ระหว่างฟาร์มก็ได้ · ช่องว่าง/0 = ใช้จนหมด
        if (sender is not TextBox tb || tb.Tag is not string kind || !IsLoaded) return;
        int n = int.TryParse(tb.Text.Trim(), out var v) ? Math.Clamp(v, 0, 9999) : 0;
        if (_settings.BoostKeepOf(kind) == n) return;
        _settings.BoostKeep[kind] = n;
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { boost_keep = kind, n });
    }

    void ShowBoosts(Observation o)
    {
        if (o.Boosts is not { } bs)
        {
            if (o.Screen == GameScreen.InGame) TxtBoosts.Text = "อ่านจากเกมไม่ได้";
            return;
        }
        TxtBoosts.Text = string.Join(" · ", new[] { ("exp", "EXP"), ("job", "Job"), ("drop", "Drop") }.Where(k => bs.ContainsKey(k.Item1)).Select(k =>
        {
            var b = bs[k.Item1];
            int keep = _settings.BoostKeepOf(k.Item1);
            return $"{k.Item2} มี {b.Have:#,0} ใบ" + (b.LeftSeconds > 0 ? $" ได้ผลอีก {(b.LeftSeconds + 59) / 60} นาที" : "")
                + (keep > 0 && b.Have <= keep ? " (เหลือเท่าที่เก็บไว้)" : "");
        }));
    }

    void AutoMapLive_Click(object sender, RoutedEventArgs e)
    {
        // Takes effect right away, also while farming.
        _settings.AutoPickMap = CbAutoMapLive.IsChecked == true;
        CbAutoMap.IsChecked = _settings.AutoPickMap;
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { auto_pick_map = _settings.AutoPickMap });
        if (!_settings.AutoPickMap && _engine != null) _engine.ClearAutoMap();
    }

    // ---------- settings page: categories, unsaved changes, inline validation ----------

    bool _loadingUi, _dirty;
    readonly Dictionary<TextBox, Func<string?>> _rules = [];
    readonly Dictionary<FrameworkElement, TextBlock> _errors = [];
    TextBlock _mainMapErr = null!;

    void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LstNav.SelectedItem is not ListBoxItem item) return;
        foreach (var p in SettingsContent.Children.OfType<FrameworkElement>())
        {
            p.Visibility = p.Name == (string)item.Tag ? Visibility.Visible : Visibility.Collapsed;
            if (p is Panel { IsVisible: true } on)
                foreach (var c in on.Children) ScrollTop(c);
        }
        MenuFollowPage();
    }

    /// <summary>เลื่อนเนื้อหากลับบนสุด · แท็บย่อยมีตัวเลื่อนอยู่ในเทมเพลต (ก่อนแสดงครั้งแรกยังไม่มี)</summary>
    static void ScrollTop(object? o) =>
        ((o is TabControl t ? t.Template?.FindName("Scroll", t) : o) as ScrollViewer)?.ScrollToTop();

    /// <summary>ลิงก์ข้ามไปหมวดหรือแท็บย่อยที่เกี่ยวข้อง (Tag = ชื่อหมวดหรือแท็บ)</summary>
    void GoSection_Click(object sender, RoutedEventArgs e) =>
        OpenPathTo((DependencyObject)FindName((string)((Button)sender).Tag));

    /// <summary>เปิดแท็บบน หมวด แท็บย่อย และส่วนที่พับไว้ทั้งหมดที่ครอบสิ่งนี้อยู่</summary>
    void OpenPathTo(DependencyObject? cur)
    {
        for (; cur != null; cur = LogicalTreeHelper.GetParent(cur))
        {
            if (cur is Expander ex) ex.IsExpanded = true;
            if (cur is TabItem tab) tab.IsSelected = true;
            if (cur is FrameworkElement fe && fe.Parent == SettingsContent)
                LstNav.SelectedItem = LstNav.Items.OfType<ListBoxItem>().First(i => (string)i.Tag == fe.Name);
        }
    }

    void Sub_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != sender) return; // รายการข้างในแท็บก็ส่งเหตุการณ์นี้ขึ้นมาด้วย
        ScrollTop(sender);
    }

    void ToggleBagFilter_Click(object sender, RoutedEventArgs e)
    {
        bool show = PnlBagFilter.Visibility != Visibility.Visible;
        PnlBagFilter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // พับไว้แต่ยังกรองอยู่: บอกที่ปุ่ม จะได้ไม่งงว่าของหายไปไหน
        bool active = new[] { CbBagUsable, CbBagNotOurs, CbBagHide }.Any(c => c.IsChecked == true)
            || new[] { CbBagWear, CbBagWeapon, CbBagElement, CbBagStars }.Any(c => c.Visibility == Visibility.Visible && c.SelectedIndex > 0);
        BtnToggleBagFilter.Content = show ? "▴ ซ่อนตัวกรอง" : active ? "▾ ตัวกรอง (กำลังกรองอยู่)" : "▾ ตัวกรองและเรียงลำดับ";
    }

    void ToggleBagEvery_Click(object sender, RoutedEventArgs e)
    {
        bool show = PnlBagEvery.Visibility != Visibility.Visible;
        PnlBagEvery.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        BtnToggleBagEvery.Content = (show ? "▴" : "▾") + " ทำกับทุกชิ้น";
    }

    void Tabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        ShowSaveBar();
        MenuFollowPage();
        if (IsLoaded)
        {
            RefreshDashIfShown(); RefreshSummaryIfShown();
            if (Tabs.SelectedItem == TabDummy) RenderDummy(); if (Tabs.SelectedItem == TabDps) RenderDps();
            if (Tabs.SelectedItem == TabClear) OpenClear();
            if (Tabs.SelectedItem == TabMail) OpenMail(); if (Tabs.SelectedItem == TabDaily) OpenDaily(); if (Tabs.SelectedItem == TabStat || Tabs.SelectedItem == TabSkill) RenderBuild(); if (Tabs.SelectedItem == TabRune) RenderRunes();
        }
        if (TabParty?.IsSelected == true && _partySnap == null && !_partyBusy)
            _ = ReadPartyTabAsync();
    }

    /// <summary>แถบบันทึก: เห็นตลอดในแท็บที่มีค่าต้องบันทึก · แท็บอื่นเห็นเฉพาะตอนมีค่าค้าง จะได้ไม่ลืมก่อนกดเริ่ม</summary>
    void ShowSaveBar()
    {
        if (SaveBar != null && TabSeason != null)
            SaveBar.Visibility = _dirty || TabSettings.IsSelected || TabSeason.IsSelected || TabDungeon.IsSelected || TabArts.IsSelected || TabBoss.IsSelected || TabExp.IsSelected || TabMoney.IsSelected ? Visibility.Visible : Visibility.Collapsed;
    }

    void SaveShortcut(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.S || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control || SaveBar.Visibility != Visibility.Visible) return;
        e.Handled = true;
        SaveSettings_Click(this, e);
    }

    /// <summary>ทิ้งค่าที่แก้ค้างไว้ กลับไปใช้ค่าที่บันทึกล่าสุด</summary>
    void DiscardSettings_Click(object sender, RoutedEventArgs e)
    {
        _loadingUi = true;
        try { LoadSettingsToUi(); }
        finally { _loadingUi = false; }
        ValidateAll();
        ShowError(_mainMapErr, null);
        SetDirty(false);
        SetSaved("คืนค่าที่บันทึกไว้ล่าสุดแล้ว", "Muted");
    }

    void SetupDirtyTracking()
    {
        // ค่าบนจออยู่ครบเมื่อสลับหมวด (แค่ซ่อน) จึงจับเฉพาะการแก้จริงของผู้ใช้
        CbLvRange.Click += (_, _) => RefreshBackupWarns();
        static bool InPanel(object? src, DependencyObject root)
        {
            for (var d = src as DependencyObject; d != null; d = LogicalTreeHelper.GetParent(d))
                if (d == root) return true;
            return false;
        }
        TextChangedEventHandler typed = (_, e) =>
        {
            if (e.OriginalSource is TextBox tb && tb != TbMapSearch && tb != TbBossFind && tb != TbExpFind && tb != TbMoneyFind && tb != TbArtFind && tb != TbBaseColor && tb != TbAccentColor)
            {
                Validate(tb); if (tb == TbMinRed) Validate(TbBuyRed); MarkDirty();
                if (tb == TbLvBelow || tb == TbLvAbove) RefreshBackupWarns();
            }
        };
        SelectionChangedEventHandler picked = (_, e) =>
        {
            if (e.OriginalSource is ComboBox cb && cb != CbBackupRegion && cb != CbBackupMap && cb != CbGpu && cb != CbBossElement && cb != CbBossSort)
            {
                if (cb == CbMainMap && CbMainMap.SelectedItem is MapItem) ShowError(_mainMapErr, null);
                MarkDirty();
            }
        };
        RoutedEventHandler toggled = (_, e) =>
        {
            // ติ๊กแมปในรายการทดสอบ EXP มีผลทันที (เข้าคิวรอบที่กำลังทดสอบได้เลย) ไม่ต้องบันทึก · สีแอปก็บันทึกเองใน ui.json
            if (e.OriginalSource is CheckBox c && c != ChkObserve && c != CbMini && c != CbAlerts && c.Parent != ExpMapList && c.Parent != MoneyMapList && !InPanel(c, PanTheme)) MarkDirty();
            if (e.OriginalSource is RadioButton { GroupName: var g } && g.StartsWith("Chip")) { MarkDirty(); UpdateNavSummaries(); }
            if (e.OriginalSource is CheckBox cb && (cb == CbExclMobElements || cb.Parent == WrapExclMobElements)) { UpdateExclMobSummary(); RefreshBackupWarns(); UpdateNavSummaries(); }
            if (e.OriginalSource is CheckBox sk && sk.Parent == GridSellKinds) UpdateSellKindsSummary();
            UpdateAutoEnabled();
        };
        SlRadius.ValueChanged += (_, _) => { RunRadius.Text = ((int)SlRadius.Value).ToString(); MarkDirty(); };
        foreach (var page in new UIElement[] { SettingsContent, SeasonContent, DungeonContent, ArtsContent, LogContent, BossContent, ExpContent, MoneyContent })
        {
            page.AddHandler(TextBoxBase.TextChangedEvent, typed);
            page.AddHandler(Selector.SelectionChangedEvent, picked);
            page.AddHandler(ToggleButton.CheckedEvent, toggled);
            page.AddHandler(ToggleButton.UncheckedEvent, toggled);
        }
    }

    void MarkDirty() { if (!_loadingUi) SetDirty(true); }

    /// <summary>ค่าปัจจุบันของแต่ละหมวดใต้ชื่อในเมนู (รวมค่าที่ยังไม่บันทึก) ดูได้โดยไม่ต้องเปิดหมวด</summary>
    void UpdateNavSummaries()
    {
        static string Name(ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        var backups = LstBackups.Items.Count;
        var excl = CbExclMobElements.IsChecked == true
            ? AppSettings.MobElements.Where(el => _exclMobElements.TryGetValue(el, out var cb) && cb.IsChecked == true).ToList()
            : [];
        NavMap.Text = (CbMainMap.SelectedItem is MapItem m ? m.Info.Name : "ยังไม่ได้เลือกแมป")
                      + (CbBackup.IsChecked == true ? $" · สำรอง {backups} แมป" + (CbAvoidBoss.IsChecked == true ? " · หนีบอส" : "") : " · ไม่ใช้สำรอง")
                      + (CbChannelHop.IsChecked == true ? " · ย้าย CH หนีคน" : "")
                      + (excl.Count > 0 ? $" · งดธาตุ {string.Join(",", excl)}" : "");
        TxtStartMap.Text = NavMap.Text.Split(" · ")[0];
        bool noMap = CbMainMap.SelectedItem is not MapItem;
        BtnDashMap.Content = noMap ? "⚠ ยังไม่ได้เลือกแมปหลัก · เลือกก่อนเริ่มฟาร์ม →" : $"📍 แมปหลัก: {TxtStartMap.Text} · เปลี่ยน →";
        BtnDashMap.SetResourceReference(ForegroundProperty, noMap ? "DirtyText" : "InfoText");
        TxtStartElement.Text = Name(CbElement);
        NavGuard.Text = $"ตาย {TbMaxDeaths.Text?.Trim()} ครั้ง · ยาแดงอย่างน้อย {TbDunMinRed.Text?.Trim()}";
        NavStart.Text = $"ช่อง {(CbSlot.SelectedItem as ComboBoxItem)?.Tag} · {Name(CbServer)}";
        NavPotion.Text = $"ดื่มที่ HP {ChipTag(ChipAutoHp)}% · ซื้อเมื่อเหลือ {TbMinRed.Text.Trim()} ให้ครบ {TbBuyRed.Text.Trim()}";
        NavCamp.Text = $"ของหนัก {ChipTag(ChipWeight)}% · เก็บอาวุธธาตุ " + System.Text.RegularExpressions.Regex.Replace(Name(CbElement), @"^\S+\s+", "");
        NavFight.Text = CbManageAuto.IsChecked != true ? "ใช้ค่าที่ตั้งในเกมเอง"
            : (ChipTag(ChipRange) == "near" ? $"รัศมี {(int)SlRadius.Value}" : "ทั้งแมพ") + " · " +
              (ChipTag(ChipLoot) switch { "fight" => "ตีก่อนแล้วเก็บ", "off" => "ไม่เก็บของ", _ => "เก็บทันที" });
        NavTrouble.Text = (CbAutoLogin.IsChecked == true ? "เข้าเกมใหม่เองเมื่อหลุด" : "ไม่เข้าเกมเองเมื่อหลุด")
            + (CbBrowserRestart.IsChecked == true ? $" · เปิดใหม่ทุก {TbBrowserRestart.Text.Trim()} ชม." : "");
        NavSystem.Text = (ChipTag(ChipBrowser) == "chrome" ? "Chrome" : "Edge") + $" · {(CbGpu.SelectedItem as ComboBoxItem)?.Content}";
        NavDungeon.Text = DungeonNav();
        NavArts.Text = ArtNav();
        NavSeason.Text = (CbSeasonOn.IsChecked != true ? "Auto Season ปิดอยู่"
            : SeasonNow() is { Current: { } c } ? $"Auto Season เปิดอยู่ · ข้อ {c.No} {c.Words}" : "Auto Season เปิดอยู่ · รออ่านจากเกม")
            + (CbLifeTrainOn.IsChecked == true ? " · ฝึกอาชีพเสริม" : "")
            + (CbLifeFarmOn.IsChecked == true ? " · ขุดอาชีพเสริม" : "");
    }

    void SetDirty(bool on)
    {
        _dirty = on;
        UpdateNavSummaries();
        TxtDirty.Visibility = BtnDiscard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) TxtSaved.Text = "";
        BtnSave.SetResourceReference(StyleProperty, on ? "Btn" : "Btn2");
        ShowSaveBar();
    }

    void SetSaved(string text, string brushKey)
    {
        TxtSaved.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        TxtSaved.Text = text;
    }

    void MatQuotaUi_Changed(object sender, RoutedEventArgs e) => RefreshMatQuotaHint();
    void MatQuotaText_Changed(object sender, TextChangedEventArgs e) => RefreshMatQuotaHint();

    void RefreshMatQuotaHint()
    {
        if (TxtMatQuotaPctHint == null || TxtMatQuotaStoreHint == null || PanMatQuotaManualCap == null) return;
        int pct = int.TryParse(TbMatQuotaMinPct.Text.Trim(), out var pv) ? Math.Clamp(pv, 40, 100) : 80;
        int daily = MatQuotaPlanner.DailyQuota(pct);
        TxtMatQuotaPctHint.Text = $"= ขายได้ {daily:N0} ชิ้น/วัน/ชนิด ก่อนราคาจะลดต่ำกว่า {pct}% (400 ชิ้นแรก 100% จากนั้นลด 1% ทุก 50 ชิ้น)";
        bool auto = CbMatQuotaAutoStore.IsChecked == true;
        PanMatQuotaManualCap.Visibility = auto ? Visibility.Collapsed : Visibility.Visible;
        int cap = auto ? daily : (int.TryParse(TbMatQuotaStoreCap.Text.Trim(), out var cv) ? Math.Clamp(cv, 0, 100_000) : 2000);
        bool rotate = CbMatQuotaRotate.IsChecked == true;
        TxtMatQuotaStoreHint.Text = $"เก็บส่วนเกินเข้าคลังได้ {cap:N0} ชิ้น/ชนิด ({(auto ? "คำนวณจาก 1 วันเต็ม" : "กำหนดเอง")}) · "
            + (rotate ? "เกินกว่านี้แล้วยังเต็ม = สลับไปแมปถัดไป" : "ปิดย้ายแมป = ฝากคลังต่อที่แมปเดิม");
    }

    void SetupValidation()
    {
        static string? Int(string t, int min, int max) =>
            !int.TryParse(t.Trim(), out var v) ? "ใส่เป็นตัวเลขจำนวนเต็ม"
            : v < min || v > max ? $"ต้องอยู่ระหว่าง {min:#,0}–{max:#,0}" : null;
        void R(TextBox tb, int min, int max) => _rules[tb] = () => Int(tb.Text, min, max);
        R(TbDeathRestMin, 1, 480);
        R(TbBackupMin, 5, 240); R(TbAvoidBossLv, 0, 99); R(TbLvBelow, 0, 50); R(TbLvAbove, 0, 50); R(TbHopMinOthers, 1, 20); R(TbHopAfter, 10, 600); R(TbHopWait, 5, 300); R(TbHopCooldown, 5, 60);
        R(TbMaxDeaths, 1, 20); R(TbDeathWindow, 5, 480);
        R(TbMinRed, 0, 1000); R(TbMinBlue, 0, 500); R(TbRepair, 0, 99); R(TbKeepLeaves, 0, 9999); R(TbKeepFeathers, 0, 999); R(TbBrewSwift, 5, 100); R(TbKeepBestWeaponCount, 1, 20);
        R(TbMatQuotaMinPct, 40, 100); R(TbMatQuotaStoreCap, 0, 100_000); R(TbMatQuotaMinLv, 1, 999);
        R(TbMinTravelHp, 10, 100); R(TbTravelPotionHp, 0, 95);
        R(TbBuyBlue, 0, 1000); R(TbGoldReserve, 0, 100_000_000); R(TbRedReserve, 0, 500); R(TbBrowserRestart, 1, 48); R(TbDunTickets, 0, 3); R(TbDunMinRed, 0, 500); R(TbNmTier, 1, Dungeons.NightmareTiers); R(TbNmRuns, 1, 50); R(TbNmKeep, 0, 999); R(TbSeasonLv, 0, 50); R(TbSeasonTries, 1, 100); R(TbSeasonHp, 0, 100);
        R(TbTrainFarm, 0, 99); R(TbTrainMine, 0, 99); R(TbTrainWood, 0, 99); R(TbTrainFish, 0, 99);
        _rules[TbBuyRed] = () => Int(TbBuyRed.Text, 0, 2000) ??
            (CbBuyPotions.IsChecked == true && int.TryParse(TbBuyRed.Text.Trim(), out var buy) && int.TryParse(TbMinRed.Text.Trim(), out var min) && min > 0 && buy <= min
                ? $"ต้องมากกว่า {min} (จำนวนที่กลับไปซื้อ)" : null);
        R(TbPort, 1024, 65535); R(TbTick, 2, 60); R(TbStuck, 2, 60); R(TbCamp, 2, 60);
        R(TbRetry, 1, 10); R(TbCooldown, 1, 60); R(TbLogFile, 64, 102400); R(TbLogDays, 1, 90); R(TbLogTotal, 1, 1024);
        // หน่วงเวลาการกด (วินาที มีทศนิยม): ช้าสุดต้องไม่น้อยกว่าเร็วสุด
        static string? Dbl(string t, double min, double max) =>
            !double.TryParse(t.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? "ใส่เป็นตัวเลข เช่น 0.5"
            : v < min || v > max ? $"ต้องอยู่ระหว่าง {min:0.0}–{max:0.0} วินาที" : null;
        void Range(TextBox lo, TextBox hi, double min, double max)
        {
            _rules[lo] = () => Dbl(lo.Text, min, max);
            _rules[hi] = () => Dbl(hi.Text, min, max) ??
                (double.TryParse(lo.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
                 && double.TryParse(hi.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b) && b < a
                    ? "ช้าสุดต้องไม่น้อยกว่าเร็วสุด" : null);
        }
        Range(TbClickMin, TbClickMax, 0.2, 10); Range(TbWarpDelayMin, TbWarpDelayMax, 0.8, 10);
        // แท็บล่าบอส / ทดสอบแมป EXP (ใช้แถบบันทึกเดียวกัน)
        R(TbBossWarpGap, 0, 300); R(TbBossLoot, 0, 120); R(TbBossRestHours, 1, 24); R(TbBossRestMin, 1, 600);
        static string? Clock(string t) => AppSettings.ParseClock(t) == null ? "ใส่เวลาแบบ 08:00 (00:00–23:59)" : null;
        _rules[TbBossFrom] = () => Clock(TbBossFrom.Text);
        _rules[TbBossTo] = () => Clock(TbBossTo.Text);
        R(TbExpMaps, 1, 30); R(TbExpBackups, 0, 10); R(TbExpLvMin, 1, 999); R(TbExpEvery, 0, 100);
        _rules[TbExpLvMax] = () => Int(TbExpLvMax.Text, 1, 999) ??
            (int.TryParse(TbExpLvMin.Text.Trim(), out var elo) && int.TryParse(TbExpLvMax.Text.Trim(), out var ehi) && ehi < elo ? "ต้องไม่น้อยกว่าเลเวลเริ่ม" : null);
        _rules[TbExpMin] = () => !double.TryParse(TbExpMin.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var em) ? "ใส่เป็นตัวเลข"
            : em < AppSettings.MinExpTestMinutes || em > 30 ? $"ต้องอยู่ระหว่าง {AppSettings.MinExpTestMinutes:0.#}–30 นาที" : null;
        R(TbMoneyMaps, 1, 30); R(TbMoneyBackups, 0, 10); R(TbMoneyLvMin, 1, 999);
        _rules[TbMoneyLvMax] = () => Int(TbMoneyLvMax.Text, 1, 999) ??
            (int.TryParse(TbMoneyLvMin.Text.Trim(), out var mlo) && int.TryParse(TbMoneyLvMax.Text.Trim(), out var mhi) && mhi < mlo ? "ต้องไม่น้อยกว่าเลเวลเริ่ม" : null);
        _rules[TbMoneyMin] = () => !double.TryParse(TbMoneyMin.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mm) ? "ใส่เป็นตัวเลข"
            : mm < AppSettings.MinExpTestMinutes || mm > 30 ? $"ต้องอยู่ระหว่าง {AppSettings.MinExpTestMinutes:0.#}–30 นาที" : null;

        // ช่องที่มีปุ่ม −/+ และหน่วยอยู่ข้าง ๆ: ข้อความผิดอยู่ใต้ทั้งแถว
        foreach (var tb in _rules.Keys) _errors[tb] = AddErrorLine(tb.Parent is StackPanel { Orientation: Orientation.Horizontal } row ? row : tb);
        _mainMapErr = AddErrorLine(BoxMainMap);
    }

    /// <summary>ข้อความแจ้งค่าผิดใต้ช่องนั้นเลย</summary>
    static TextBlock AddErrorLine(FrameworkElement field)
    {
        var err = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        err.SetResourceReference(TextBlock.ForegroundProperty, "BadText");
        var host = (Panel)field.Parent;
        host.Children.Insert(host.Children.IndexOf(field) + 1, err);
        return err;
    }

    static void ShowError(TextBlock err, string? message)
    {
        err.Text = message == null ? "" : "⚠ " + message;
        err.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    bool Validate(TextBox tb)
    {
        if (!_rules.TryGetValue(tb, out var rule)) return true;
        var msg = rule();
        ShowError(_errors[tb], msg);
        if (msg == null) tb.ClearValue(Control.BorderBrushProperty); else tb.SetResourceReference(Control.BorderBrushProperty, "BadText");
        return msg == null;
    }

    List<FrameworkElement> ValidateAll() => [.. _rules.Keys.Where(tb => !Validate(tb))];

    /// <summary>พาไปหมวดและเปิดส่วนที่พับไว้ ให้เห็นช่องที่ผิด</summary>
    void RevealField(FrameworkElement field)
    {
        OpenPathTo(field);
        // เลื่อนให้เห็นข้อความสีแดงใต้ช่องด้วย ไม่ใช่แค่ตัวช่อง
        var err = field is TextBox tb ? _errors.GetValueOrDefault(tb) : _mainMapErr;
        Dispatcher.BeginInvoke(() => { field.BringIntoView(); field.Focus(); err?.BringIntoView(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---------- theme ----------

    bool _syncingTheme;
    void ThemeLight_Click(object sender, RoutedEventArgs e) { if (!_syncingTheme) ThemeManager.Apply("light", save: true); }
    void ThemeDark_Click(object sender, RoutedEventArgs e) { if (!_syncingTheme) ThemeManager.Apply("dark", save: true); }

    void SyncThemeButtons()
    {
        _syncingTheme = true;
        BtnThemeLight.IsChecked = ThemeManager.Current == "light";
        BtnThemeDark.IsChecked = ThemeManager.Current == "dark";
        _syncingTheme = false;
    }

    // ---------- help ----------

    void Help_Click(object sender, RoutedEventArgs e)
    {
        var key = (sender as FrameworkElement)?.Tag as string ?? "overview";
        var (title, body) = HelpText.Get(key, _engine?.PotionPlan);
        new HelpWindow(title, body, key == "clear" ? ClearGuide.Steps : null) { Owner = this }.ShowDialog();
    }

    // ---------- summary ----------

    void Summary_Click(object sender, RoutedEventArgs e) => ShowSummary();

    void SummaryMore_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    NightSummary? _lastSummary;
    /// <summary>หน้าสรุปเปิดอยู่ = อ่าน log ใหม่ทุก 1 นาที</summary>
    System.Windows.Threading.DispatcherTimer? _sumClock;
    int _sumAsk;
    string? _barShownFor;

    void RefreshSummaryIfShown()
    {
        if (Tabs.SelectedItem == TabSummary && WindowState != WindowState.Minimized) ShowSummary();
    }

    /// <summary>เริ่มนับใหม่จากตอนนี้ · ไม่ลบ log กด "ดูทั้งรอบ" กลับไปดูยอดเดิมได้</summary>
    void SummaryReset_Click(object sender, RoutedEventArgs e) => SetSummarySince(DateTimeOffset.UtcNow);

    void SummaryAll_Click(object sender, RoutedEventArgs e) => SetSummarySince(null);

    void SetSummarySince(DateTimeOffset? since)
    {
        _settings.SummarySinceUtc = since;
        _settings.Save(SettingsPath);
        ShowSummary();
    }

    async void ShowSummary()
    {
        _sumClock ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMinutes(1), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { RefreshSummaryIfShown(); RefreshDashIfShown(); }, Dispatcher);
        // อ่าน log ทั้งโฟลเดอร์นอกเธรดหน้าจอ (ทำทุกนาที หน้าจอจะได้ไม่กระตุก) · กดซ้ำระหว่างอ่าน = ใช้ผลของครั้งล่าสุด
        RefreshDashIfShown();
        int ask = ++_sumAsk;
        var since = _settings.SummarySinceUtc;
        try
        {
            var got = await Task.Run(() => NightSummary.FromDirectory(LogDir, since: since));
            if (ask != _sumAsk) return;
            _lastSummary = got;
            if (_lastSummary == null) ShowSummaryEmpty("กด ▶ เริ่มฟาร์ม แล้วกลับมาดูสรุปที่นี่ แอปจะสรุปให้จากไฟล์ log ของรอบล่าสุด");
            else RenderSummary(_lastSummary);
        }
        catch (Exception ex) { if (ask != _sumAsk) return; _lastSummary = null; ShowSummaryEmpty("อ่านไฟล์ log ไม่ได้: " + ex.Message + "\nกด \"เปิดโฟลเดอร์ log\" เพื่อตรวจไฟล์"); }
    }

    void ShowSummaryEmpty(string text)
    {
        SumEmpty.Visibility = Visibility.Visible;
        SumBody.Visibility = Visibility.Collapsed;
        SumEmptyText.Text = text;
        SumSession.Text = "";
        BtnCopySummary.IsEnabled = BtnSumReset.IsEnabled = false;
        BtnSumAll.Visibility = false ? Visibility.Visible : Visibility.Collapsed;
    }

    static string Dur(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} ชม. {t.Minutes} นาที" : $"{Math.Max(0, (int)t.TotalMinutes)} นาที";

    void RenderMoneyBreakdown(NightSummary n)
    {
        bool any = n.GoldEarned > 0 || n.GoldSpent > 0 || n.VaultDeposited > 0 || n.VaultWithdrawn > 0;
        BoxSumMoney.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (!any) return;
        var remain = $"ในตัว {n.FirstGold:N0} → {n.LastGold:N0}";
        if (n.LastVaultGold is { } vg) remain += $" · คลังร่วม {vg:N0}";
        TxtSumMoneyRemain.Text = remain;
        double e = n.GoldEarned, s = n.GoldSpent, v = n.VaultDeposited;
        SumColEarn.Width = new GridLength(e + s + v <= 0 ? 1 : e, GridUnitType.Star);
        SumColSpend.Width = new GridLength(s, GridUnitType.Star);
        SumColVault.Width = new GridLength(v, GridUnitType.Star);
        TxtSumEarnLegend.Text = $"รายรับ +{n.GoldEarned:N0}";
        TxtSumSpendLegend.Text = $"รายจ่าย -{n.GoldSpent:N0}";
        SumVaultLegendWrap.Visibility = v > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtSumVaultLegend.Text = $"ฝากเข้าคลัง {n.VaultDeposited:N0}";

        void Fill(StackPanel host, string title, string textBrush, string barBrush, long total, (string label, long val)[] rows)
        {
            host.Children.Clear();
            host.Children.Add(Text(title, textBrush, 13, weight: FontWeights.SemiBold));
            var items = rows.Where(r => r.val > 0).ToList();
            if (items.Count == 0) { host.Children.Add(Text("ไม่มีรายการ", "Muted", 13)); return; }
            double max = Math.Max(1, total);
            foreach (var (label, val) in items)
            {
                var pct = 100.0 * val / max;
                var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
                var amt = Text($"{val:N0} ({pct:0}%)", textBrush, 13, data: true, weight: FontWeights.SemiBold);
                DockPanel.SetDock(amt, Dock.Right);
                dp.Children.Add(amt);
                dp.Children.Add(Text(label, "Ink", 13));
                host.Children.Add(dp);
                var tr = new Grid { Height = 5, Margin = new Thickness(0, 0, 0, 4) };
                tr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(val, GridUnitType.Star) });
                tr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, max - val), GridUnitType.Star) });
                var bg = new Border { CornerRadius = new CornerRadius(2.5) };
                bg.SetResourceReference(Border.BackgroundProperty, "Track");
                Grid.SetColumnSpan(bg, 2);
                var fl = new Border { CornerRadius = new CornerRadius(2.5) };
                fl.SetResourceReference(Border.BackgroundProperty, barBrush);
                tr.Children.Add(bg); tr.Children.Add(fl);
                host.Children.Add(tr);
            }
        }

        Fill(SumMoneyIn, "ที่มาของรายรับ", "GoodText", "GoodText", n.GoldEarned,
        [
            ($"ขายของร้านลุงโกโก้ ({n.ShopTrips} รอบ)", n.Sold),
            ("ขายของที่ติ๊กไว้", n.PickSold),
            ("รับจากจดหมาย (ตลาดกลาง)", n.MailMarketGold),
            ("รับจากจดหมาย (รางวัลบอส/อื่น ๆ)", n.MailOtherGold),
            ("ดรอปจากมอน / รางวัลในเกม", n.DropOrOtherGold),
        ]);
        Fill(SumMoneyOut, "รายการที่จ่ายไป (แยกชัดเจน)", "BadText", "BadText", n.GoldSpent,
        [
            ("ค่าต้มยาเอง (วัตถุดิบ)", n.BrewSpent),
            ("ซื้อยาจากร้านลุงโกโก้", n.BuyPotionsSpent),
            ("ซื้อขนนกไออุ่น", n.FeathersSpent),
            ("ค่าซ่อมอุปกรณ์", n.RepairSpent),
            ("ค่าวาร์ปเดินทาง", n.WarpSpent),
            ("เสียตอนตาย (ประมาณจากเงินที่ลดหลังตาย)", n.DeathSpent),
            ("มัดจำวางขายตลาดกลาง (2%)", n.MarketDepositSpent),
            ("ซื้อของอาชีพเสริม (เมล็ด/วัตถุดิบ)", n.LifeBuySpent),
            ("ใช้จ่ายเองในเกมนอกระบบแอป", n.OtherSpent),
        ]);
        bool showVault = n.VaultDeposited > 0 || n.VaultWithdrawn > 0;
        SumMoneyVault.Visibility = showVault ? Visibility.Visible : Visibility.Collapsed;
        if (showVault)
        {
            long vTotal = Math.Max(1, n.VaultDeposited + n.VaultWithdrawn);
            Fill(SumMoneyVault, "ฝากเข้าคลังร่วม (โอนย้าย ไม่นับเป็นรายจ่าย)", "DirtyText", "Accent", vTotal,
            [
                ("ฝากเข้าคลังร่วม", n.VaultDeposited),
                ("ถอนจากคลังร่วม (ไม่นับเป็นรายรับ)", n.VaultWithdrawn),
            ]);
        }
    }

    static TextBlock Text(string text, string brush, double size = 14, bool data = false, FontWeight? weight = null)
    {
        var tb = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = weight ?? FontWeights.Normal };
        if (data) tb.FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Leelawadee UI");
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return tb;
    }

    /// <summary>รายการในการ์ดเลื่อนสุดแล้ว: ส่งล้อเมาส์ต่อให้ทั้งหน้าเลื่อน ไม่ให้ค้างอยู่ในการ์ด</summary>
    void InnerList_Wheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var list = (ScrollViewer)sender;
        if (e.Delta > 0 ? list.VerticalOffset > 0 : list.VerticalOffset < list.ScrollableHeight) return;
        e.Handled = true;
        ((UIElement)list.Parent).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    /// <summary>ตายเพราะตัวอะไร: รวมตามตัวที่ตีเราตาย มากสุดก่อน พร้อมเวลาและแมปของ 5 ครั้งล่าสุด · ไม่ตายเลย = ไม่โชว์การ์ด</summary>
    void RenderDeaths(NightSummary n, Func<DateTimeOffset, string> at)
    {
        SumKillers.Children.Clear();
        if (n.DeathNotes.Count == 0) SumKillers.Children.Add(Text("ยังไม่ตายเลย", "Muted"));
        foreach (var (killer, known, notes) in n.DeathsByKiller)
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var count = Text($"{notes.Count} ครั้ง", "BadText", 15, data: true, weight: FontWeights.SemiBold);
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(Text(killer, known ? "Ink" : "Muted", 15, weight: FontWeights.SemiBold));
            SumKillers.Children.Add(head);
            foreach (var d in notes.Reverse().Take(5))
                SumKillers.Children.Add(Text($"{at(d.At)}  {d.Where}", "Muted", 13));
            if (notes.Count > 5) SumKillers.Children.Add(Text($"และก่อนหน้านั้นอีก {notes.Count - 5} ครั้ง", "Muted", 13));
            SumKillers.Children.Add(new Border { Height = 12 });
        }
    }

    /// <summary>บอสที่ล้มในรอบนี้: รวมตามตัว มากสุดก่อน พร้อมเวลาและแมปของ 5 ครั้งล่าสุด · ไม่มี = ไม่โชว์การ์ด</summary>
    void RenderBossKills(NightSummary n, Func<DateTimeOffset, string> at)
    {
        SumBossKills.Children.Clear();
        if (n.BossKills.Count == 0) SumBossKills.Children.Add(Text("ยังไม่ได้ฆ่าบอส", "Muted"));
        foreach (var (name, total, times) in n.BossKillsByName)
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var count = Text($"{total} ครั้ง", "GoodText", 15, data: true, weight: FontWeights.SemiBold);
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(Text(name, "Ink", 15, weight: FontWeights.SemiBold));
            SumBossKills.Children.Add(head);
            foreach (var (t, map) in times.Reverse().Take(5)) SumBossKills.Children.Add(Text($"{at(t)}  {map}", "Muted", 13));
            if (times.Count > 5) SumBossKills.Children.Add(Text($"และก่อนหน้านั้นอีก {times.Count - 5} ครั้ง", "Muted", 13));
            SumBossKills.Children.Add(new Border { Height = 12 });
        }
    }

    void RenderSummary(NightSummary n)
    {
        var tz = Tz();
        string At(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm");
        SumEmpty.Visibility = Visibility.Collapsed;
        SumBody.Visibility = Visibility.Visible;
        BtnCopySummary.IsEnabled = BtnSumReset.IsEnabled = true;
        BtnSumAll.Visibility = n.Since != null ? Visibility.Visible : Visibility.Collapsed;
        SumSession.Text = $"รอบ {n.SessionId}" + (n.Since is { } sc ? $" · นับใหม่ตั้งแต่ {At(sc)}" : "") + $" · อัปเดต {At(DateTimeOffset.Now)}";

        var start = n.Start ?? n.End ?? DateTimeOffset.Now;
        var end = n.End ?? start;
        var total = end - start;
        var th = new System.Globalization.CultureInfo("th-TH");
        SumWhen.Text = $"{TimeZoneInfo.ConvertTime(start, tz).ToString("d MMM", th)} · {At(start)}–{At(end)} · ทั้งหมด {Dur(total)}";
        SumHeadline.Text = $"ฟาร์มได้จริง {Dur(n.FarmTotal)} จาก {Dur(total)}";
        var sub = new List<string> { n.Deaths == 0 ? "ไม่ตายเลย" : $"ตาย {n.Deaths} ครั้ง" };
        if (n.Disconnected >= TimeSpan.FromMinutes(1)) sub.Add($"หลุดจากเกม {Dur(n.Disconnected)}");
        if (n.BackupStarts.Count > 0) sub.Add($"ไปแมปสำรอง {n.BackupStarts.Count} รอบ");
        SumSubline.Text = string.Join(" · ", sub);

        // แถบเวลาทั้งคืน: สัดส่วนจริงของเวลาฟาร์ม / เดินทาง-รอ / หลุด
        double farm = n.FarmTotal.TotalMinutes, wait = n.Unclear.TotalMinutes, disc = n.Disconnected.TotalMinutes;
        double rest = Math.Max(0, total.TotalMinutes - farm - wait - disc);
        if (farm + wait + disc + rest <= 0) rest = 1;
        SumColFarm.Width = new GridLength(farm, GridUnitType.Star);
        SumColWait.Width = new GridLength(wait, GridUnitType.Star);
        SumColDisc.Width = new GridLength(disc, GridUnitType.Star);
        SumColRest.Width = new GridLength(rest, GridUnitType.Star);
        SumLegFarm.Text = Dur(n.FarmTotal);
        SumLegWait.Text = Dur(n.Unclear);
        SumLegDisc.Text = Dur(n.Disconnected);
        if (_barShownFor != n.SessionId && SystemParameters.ClientAreaAnimation) // ผู้ใช้ปิดแอนิเมชันของ Windows = ไม่ขยับ · รีเฟรชทุกนาทีไม่ต้องขยับซ้ำ
            SumBarScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450))
                { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });

        _barShownFor = n.SessionId;

        if (n.First is { } f && n.Last is { } l)
        {
            var gained = (l.lv - f.lv) * 100 + (l.exp - f.exp);
            SumExp.Text = (gained >= 0 ? "+" : "") + gained.ToString("0.0") + "%";
            SumExpFrom.Text = $"Lv {f.lv} · {f.exp:0.00}%  →  Lv {l.lv} · {l.exp:0.00}%" + (l.lv > f.lv ? $"  (+{l.lv - f.lv} เลเวล)" : "");
            if (gained == 0 && l.exp >= 100) { SumExp.Text = "MAX"; SumExpFrom.Text = $"Lv {l.lv} · เลเวลสูงสุดแล้ว"; }
        }
        else { SumExp.Text = "–"; SumExpFrom.Text = "ยังอ่านเลเวลจากเกมไม่ได้"; }
        if (n.GoldGained is { } gg)
        {
            SumGold.Text = (gg >= 0 ? "+" : "") + gg.ToString("N0");
            SumGold.SetResourceReference(TextBlock.ForegroundProperty, gg >= 0 ? "GoodText" : "BadText");
            SumGoldFrom.Text = $"ได้ +{n.GoldEarned:N0} · ใช้ -{n.GoldSpent:N0} · เหลือ {n.LastGold:N0}"
                + (n.LastVaultGold is { } vg2 ? $" · คลัง {vg2:N0}" : "")
                + (n.VaultDeposited > 0 ? $" · ฝาก {n.VaultDeposited:N0}" : "");
            RenderMoneyBreakdown(n);
        }
        else { SumGold.Text = "–"; SumGoldFrom.Text = "ยังอ่านเงินจากเกมไม่ได้"; BoxSumMoney.Visibility = Visibility.Collapsed; }
        if (n.Kills is { } km)
        {
            SumKills.Text = km.ToString("N0");
            SumKillsRate.Text = n.KillsPerHour is { } kph ? $"{kph:N0} ตัว/ชม." : "ตัว";
        }
        else { SumKills.Text = "–"; SumKillsRate.Text = "ยังอ่านจำนวนมอนไม่ได้"; }
        SumBossTotal.Text = n.BossKillTotal.ToString("N0");
        SumBossKinds.Text = n.BossKillsByName.Count is > 1 and var kinds ? $"ตัว · {kinds} ชนิด" : "ตัว";
        SumDeaths.Text = n.Deaths.ToString();
        SumDeaths.SetResourceReference(TextBlock.ForegroundProperty, n.Deaths > 0 ? "BadText" : "Ink");
        SumPotions.Text = n.Potions.ToString();
        SumRecover.Text = n.RecoverOk.ToString();
        SumRecoverFail.Text = n.RecoverFail > 0 ? $"ครั้ง · พลาด {n.RecoverFail}" : "ครั้ง";
        SumRecoverFail.SetResourceReference(TextBlock.ForegroundProperty, n.RecoverFail > 0 ? "BadText" : "Muted");

        RenderDeaths(n, At);
        RenderBossKills(n, At);
        BoxSumFights.Visibility = n.DeathNotes.Count > 0 || n.BossKills.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        SumMaps.Children.Clear();
        var maps = n.FarmByMap.Where(kv => kv.Value > TimeSpan.Zero).OrderByDescending(kv => kv.Value).ToList();
        if (maps.Count == 0) SumMaps.Children.Add(Text("ยังไม่มีช่วงที่ยืนยันว่ากำลังฟาร์ม", "Muted"));
        var longest = maps.Count > 0 ? maps[0].Value.TotalMinutes : 1;
        foreach (var (map, t) in maps)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var d = Text(Dur(t), "Ink", 14, data: true, weight: FontWeights.SemiBold);
            DockPanel.SetDock(d, Dock.Right);
            row.Children.Add(d);
            row.Children.Add(Text(map, "Ink"));
            SumMaps.Children.Add(row);
            var track = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 12) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(t.TotalMinutes, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, longest - t.TotalMinutes), GridUnitType.Star) });
            var bg = new Border { CornerRadius = new CornerRadius(3) };
            bg.SetResourceReference(Border.BackgroundProperty, "Track");
            Grid.SetColumnSpan(bg, 2);
            var fill = new Border { CornerRadius = new CornerRadius(3) };
            fill.SetResourceReference(Border.BackgroundProperty, "Ember");
            track.Children.Add(bg);
            track.Children.Add(fill);
            SumMaps.Children.Add(track);
        }

        SumEvents.Children.Clear();
        var events = new List<(DateTimeOffset at, string text, string brush)>();
        foreach (var b in n.BackupStarts) events.Add((b, "เริ่มฟาร์มแมปสำรอง", "Ink"));
        foreach (var (o, c) in n.MainReturns)
        {
            events.Add((o, "สั่งกลับแมปหลัก", "Ink"));
            if (c is { } cc) events.Add((cc, "ถึงแมปหลัก เริ่มฟาร์มต่อ", "GoodText"));
        }
        foreach (var (at, text, brush) in events.OrderBy(e => e.at))
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var time = Text(At(at), "Muted", 14, data: true);
            time.Width = 52;
            DockPanel.SetDock(time, Dock.Left);
            row.Children.Add(time);
            row.Children.Add(Text(text, brush));
            SumEvents.Children.Add(row);
        }
        if (events.Count == 0) SumEvents.Children.Add(Text("ไม่มีการย้ายแมปในรอบนี้", "Muted"));
        if (n.LastFailure != null)
        {
            var fail = Text("ปัญหาล่าสุด: " + n.LastFailure, "BadText", 14);
            fail.Margin = new Thickness(0, 6, 0, 0);
            SumEvents.Children.Add(fail);
        }
        var last = Text("ขั้นสุดท้ายที่แอปทำ: " + (n.LastStep ?? "-"), "Muted", 13);
        last.Margin = new Thickness(0, 6, 0, 0);
        SumEvents.Children.Add(last);
    }

    void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSummary == null) return;
        Clipboard.SetText(_lastSummary.ToThaiText(Tz()));
        BtnCopySummary.Content = "✔ คัดลอกแล้ว";
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); BtnCopySummary.Content = "📋 คัดลอก"; };
        t.Start();
    }

    void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(LogDir);
        Process.Start(new ProcessStartInfo("explorer.exe", LogDir) { UseShellExecute = true });
    }

    // ---------- ล่าบอส ----------

    List<BossInfo> _bosses = [];
    List<WeaponSet>? _weaponSets;
    Dictionary<string, BossWiki>? _bossWiki;
    DateTimeOffset? _wikiAt;
    DateTimeOffset? _bossShownAt;
    string? _bossErrShown;
    DateTimeOffset _bossRenderedAt;

    /// <summary>ตารางบอสที่แอปอ่านไว้ล่าสุด (ตอนแอปหยุดอยู่ก็เลือกบอสได้)</summary>
    System.Windows.Threading.DispatcherTimer? _bossClock;

    void LoadBossesFromState()
    {
        // นาทีที่เหลือขยับเองทุก 20 วิ (ตอนแอปหยุดอยู่ก็ขยับ)
        _bossClock ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(20), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { if (_bosses.Count > 0 && DateTimeOffset.UtcNow - _bossRenderedAt > TimeSpan.FromSeconds(15)) RenderBosses(); }, Dispatcher);
        try
        {
            var st = new StateStore(StatePath).Load();
            _bosses = st?.BossList ?? [];
            _bossKills = st?.BossKills;
            _weaponSets = st?.WeaponSets;
            _bossWiki = st?.BossWiki; _wikiAt = st?.WikiAt;
        }
        catch (Exception) { _bosses = []; }
        ShowAvoidBoss();
        bool was = _loadingUi;
        _loadingUi = true;
        try { LoadBossSettingsUi(); }
        finally { _loadingUi = was; }
        RenderBosses();
    }

    void LoadBossSettingsUi()
    {
        CbBossHunt.IsChecked = _settings.BossHuntOn;
        TbBossWarpGap.Text = _settings.BossWarpGapSeconds.ToString();
        TbBossLoot.Text = _settings.BossLootSeconds.ToString();
        CbBossPotion.IsChecked = _settings.BossPotionOn;
        CbBossSet.IsChecked = _settings.BossSetOn;
        CbBossSetOrder.SelectedIndex = BossSet.Orders.ToList().IndexOf(_settings.BossSetRank);
        CbBossSetPay.IsChecked = _settings.BossSetPay;
        CbBossRest.IsChecked = _settings.BossRestOn;
        TbBossRestHours.Text = _settings.BossRestAfterHours.ToString();
        TbBossRestMin.Text = _settings.BossRestMinutes.ToString();
        CbBossHours.IsChecked = _settings.BossHoursOn;
        TbBossFrom.Text = _settings.BossHoursFrom;
        TbBossTo.Text = _settings.BossHoursTo;
    }

    /// <summary>กดบันทึก: ค่าในแท็บล่าบอสเก็บลงตั้งค่า (ช่องผ่านการตรวจค่าแล้ว) · มีผลทันที ระหว่างฟาร์มก็ได้</summary>
    void ApplyBossSettingsFromUi()
    {
        var s = _settings;
        string Clock(TextBox tb) => AppSettings.ParseClock(tb.Text) is { } t ? t.ToString(@"hh\:mm") : throw new FormatException("เวลาล่าบอสใส่แบบ 08:00");
        bool hunt = CbBossHunt.IsChecked == true, hoursOn = CbBossHours.IsChecked == true, potion = CbBossPotion.IsChecked == true;
        int gap = int.Parse(TbBossWarpGap.Text.Trim());
        int loot = int.Parse(TbBossLoot.Text.Trim());
        string from = Clock(TbBossFrom), to = Clock(TbBossTo);
        bool restOn = CbBossRest.IsChecked == true;
        int restHours = int.Parse(TbBossRestHours.Text!.Trim()), restMin = int.Parse(TbBossRestMin.Text!.Trim());
        bool restChanged = restOn != s.BossRestOn || restHours != s.BossRestAfterHours || restMin != s.BossRestMinutes;
        bool setOn = CbBossSet.IsChecked == true;
        bool setPay = CbBossSetPay.IsChecked == true;
        string setOrder = BossSet.Orders[Math.Max(0, CbBossSetOrder.SelectedIndex)];
        bool setChanged = setOn != s.BossSetOn || setPay != s.BossSetPay || setOrder != s.BossSetRank;
        s.BossSetOn = setOn; s.BossSetPay = setPay; s.BossSetOrder = setOrder; s.BossSetMain = setOrder[0] - '0';
        s.BossRestOn = restOn; s.BossRestAfterHours = restHours; s.BossRestMinutes = restMin;
        bool changed = restChanged || setChanged || hunt != s.BossHuntOn || potion != s.BossPotionOn || gap != s.BossWarpGapSeconds || loot != s.BossLootSeconds || hoursOn != s.BossHoursOn || from != s.BossHoursFrom || to != s.BossHoursTo;
        s.BossHuntOn = hunt; s.BossPotionOn = potion; s.BossWarpGapSeconds = gap; s.BossLootSeconds = loot; s.BossHoursOn = hoursOn; s.BossHoursFrom = from; s.BossHoursTo = to;
        TbBossFrom.Text = from; TbBossTo.Text = to;
        if (!changed) return;
        _log?.Write("setting", new { boss_hunt = hunt, picks = s.BossPicks.Count, boss_warp_gap = gap, boss_potion70 = potion, boss_set = setOn ? $"order {setOrder}" + (setPay ? " pay" : "") : "off", boss_rest = restOn ? $"{restHours}h/{restMin}m" : "off", boss_hours = hoursOn ? $"{from}-{to}" : "off" });
        // เปิดล่า/เข้าช่วงเวลาล่า: อ่านตารางบอสใหม่เลย ไม่รอรอบ 10 นาทีของตอนไม่ได้ล่า
        if (hunt) _engine?.RequestBossRefresh();
        RenderBosses();
    }

    void BossRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_engine == null) { AppDialog.Show(this, "แอปอ่านตารางบอสจากเกม: กด ▶ เริ่มฟาร์ม ก่อน (ตารางจะขึ้นเองภายในไม่กี่วินาที)", "ล่าบอส"); return; }
        _engine.RequestBossRefresh();
        TxtBossNow.Text = "จะอ่านตารางบอสจากเกมในรอบถัดไป (ไม่กี่วินาที)…";
    }

    void BossFind_Changed(object sender, TextChangedEventArgs e) => RenderBosses();

    // ---------- Auto Season ----------
    DateTimeOffset? _seasonShownAt;
    SeasonInfo? _savedSeason;

    /// <summary>Season Pass ล่าสุด: จากรอบฟาร์มนี้ หรือที่บันทึกไว้ (ยังไม่กดเริ่ม)</summary>
    SeasonInfo? SeasonNow() => _engine?.State.Season ?? _savedSeason;

    void SeasonRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_engine == null) { AppDialog.Show(this, "แอปอ่าน Season Pass จากเกม: กด ▶ เริ่มฟาร์ม ก่อน (ข้อจะขึ้นเองภายในไม่กี่วินาที)", "Auto Season"); return; }
        _engine.RequestSeasonRefresh();
        TxtSeasonHead.Text = "จะอ่าน Season Pass จากเกมในรอบถัดไป (ไม่กี่วินาที)…";
    }

    /// <summary>รายการทุกข้อ: เสร็จแล้ว (จาง) · ข้อปัจจุบัน (เน้น + ความคืบหน้า + แอปทำให้ได้ไหม) · ข้อถัดไป</summary>
    void RenderSeason()
    {
        LstSeason.Children.Clear();
        if (SeasonNow() is not { } se)
        {
            TxtSeasonHead.Text = "ข้อใน Season Pass";
            LstSeason.Children.Add(new TextBlock { Text = "ยังไม่ได้อ่านจากเกม · กด ▶ เริ่มฟาร์ม แล้วแอปจะอ่านเอง", Style = (Style)FindResource("Label"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        var cur = se.Current;
        int done = se.Steps.Count(x => x.Done);
        TxtSeasonHead.Text = $"{se.Title} · เสร็จ {done}/{se.Steps.Count}" + (se.EndsAt is { } end ? $" · จบ {TimeZoneInfo.ConvertTime(end, Tz()):d MMM yyyy}" : "");
        foreach (var st in se.Steps)
        {
            bool isCur = st.No == cur?.No;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bg = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 8, 5), Child = row };
            if (isCur) bg.SetResourceReference(Border.BackgroundProperty, "InputBg");
            var no = new TextBlock { Text = st.Done ? "✓" : st.No.ToString(), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            no.SetResourceReference(TextBlock.ForegroundProperty, st.Done ? "GoodText" : isCur ? "Ember" : "Muted");
            var words = new TextBlock { Text = st.Words + (st.Done ? "" : $"  ({st.Have:#,0}/{st.Need:#,0})"), TextWrapping = TextWrapping.Wrap, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            words.SetResourceReference(TextBlock.ForegroundProperty, st.Done || !st.Open && !isCur ? "Muted" : "Ink");
            if (isCur) words.FontWeight = FontWeights.SemiBold;
            var who = new TextBlock
            {
                Text = st.Done ? (st.Claimable ? "🎁 รอรับรางวัล" : "") : SeasonKinds.AppDoes(st.Kind) ? "แอปทำให้" : "✋ ทำเอง",
                FontSize = 12.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            who.SetResourceReference(TextBlock.ForegroundProperty, st.Claimable ? "Ember" : SeasonKinds.AppDoes(st.Kind) ? "GoodText" : "Muted");
            Grid.SetColumn(words, 1); Grid.SetColumn(who, 2);
            row.Children.Add(no); row.Children.Add(words); row.Children.Add(who);
            bg.ToolTip = $"ข้อ {st.No}: {st.Words}\nรางวัลฟรี: {(st.Reward.Length > 0 ? st.Reward : "-")}" + (st.Done ? "" : "\nวิธีทำ: " + SeasonKinds.Hint(st.Kind));
            System.Windows.Automation.AutomationProperties.SetName(bg, $"ข้อ {st.No} {st.Words} {(st.Done ? "เสร็จแล้ว" : $"{st.Have} จาก {st.Need}")}");
            LstSeason.Children.Add(bg);
        }
    }

    /// <summary>หน้าต่างรายละเอียดบอส: ธาตุ/แพ้ธาตุ · ที่เกิด (บอส "ย่าน" = ทุกแมปพร้อมโอกาส) · เวลาเกิด · ของดรอปพร้อมโอกาส (ตารางดรอปของเกม)</summary>
    void ShowBossDetail(BossInfo b)
    {
        var tz = Tz();
        var now = DateTimeOffset.UtcNow;
        string Hm(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm");
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        TextBlock T(string text, string brush = "Ink", double size = 14, bool bold = false, double top = 0)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            root.Children.Add(t);
            return t;
        }
        T($"{b.Name}  Lv {b.Lv}", "TitleInk", 22, true);
        T(b.Element is { } el ? $"ธาตุ{el}" + (b.WeakTo is { Count: > 0 } wk ? $"  ·  แพ้ธาตุ {string.Join(", ", wk)} (ตีแรงขึ้น)" : "  ·  ไม่มีธาตุที่แพ้ชัดเจน") : "ยังไม่มีข้อมูลธาตุ (กด อ่านตารางบอสจากเกม)", "InfoText", 15, true, 6);
        T(b.LiveAt(now) ? $"เกิดอยู่ · ถึง {Hm(b.End!.Value)}" : b.Start is { } st && st > now ? $"เกิด {Hm(st)}" : b.Next is { } nx ? $"เกิดรอบหน้า {Hm(nx)}" : "ยังไม่รู้เวลาเกิด", b.LiveAt(now) ? "GoodText" : "Muted", 14, false, 4);
        if (_bossWiki?.GetValueOrDefault(b.BossId) is { } wk2)
        {
            T("ค่าพลัง", "Ink", 16, true, 16);
            var g2 = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            for (int c = 0; c < 4; c++) g2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c % 2 == 0 ? 70 : 1, c % 2 == 0 ? GridUnitType.Pixel : GridUnitType.Star) });
            var stats = new List<(string K, string V)>
            {
                ("HP", wk2.Hp.ToString("#,0")), ("ATK", $"{wk2.AtkMin:#,0}–{wk2.AtkMax:#,0}"),
                ("DEF", $"{wk2.Def} · MDEF {wk2.Mdef}"), ("HIT", $"{wk2.Hit} · FLEE {wk2.Flee}"),
                ("EXP", wk2.Exp.ToString("#,0")), ("JOB", wk2.Jexp.ToString("#,0")),
            };
            for (int i = 0; i < stats.Count; i++)
            {
                if (i % 2 == 0) g2.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var k = new TextBlock { Text = stats[i].K, FontSize = 13, Margin = new Thickness(0, 3, 6, 3) };
                k.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var v = new TextBlock { Text = stats[i].V, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 12, 3) };
                v.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                Grid.SetRow(k, i / 2); Grid.SetColumn(k, (i % 2) * 2); Grid.SetRow(v, i / 2); Grid.SetColumn(v, (i % 2) * 2 + 1);
                g2.Children.Add(k); g2.Children.Add(v);
            }
            root.Children.Add(g2);
            var hits = new List<string>();
            if (wk2.AtkElement is { } ae) hits.Add($"ตีด้วยธาตุ{ae}");
            if (wk2.Status is { } stt) hits.Add($"ทำให้ติดสถานะ {stt}");
            if (wk2.Race is { } rc) hits.Add($"เผ่า{rc}");
            if (hits.Count > 0) T(string.Join("  ·  ", hits), "Ember", 13.5, true, 6);
            if (wk2.SetText is { } setText) T($"เซ็ตบอส{(wk2.SetName is { } sn ? " " + sn : "")}: {setText}", "Muted", 13, false, 4);
            T($"จากวิกิของเกม" + (_wikiAt is { } wa ? $" (ข้อมูล ณ {TimeZoneInfo.ConvertTime(wa, tz):d MMM yyyy})" : "") + " · ถ้าเกมอัปเดตแล้ว ตัวเลขอาจต่างจากในเกมได้", "Muted", 12, false, 4);
        }
        T("ที่เกิด", "Ink", 16, true, 16);
        if (b.Area is { Count: > 0 } area)
        {
            double sum = Math.Max(1, area.Sum(a => a.Weight));
            T($"ย่าน{b.MapName} · สุ่มเกิดแมปใดแมปหนึ่ง (แอปไล่ดูจากบนลงล่าง)", "Muted", 13, false, 2);
            foreach (var a in area) T($"• {a.Name}  ~{100 * a.Weight / sum:0}%", "Ink", 13.5, false, 2);
        }
        else T(b.Roaming ? $"ย่าน{b.MapName}" : b.MapName, "Ink", 14, false, 2);
        T("ของที่ดรอป", "Ink", 16, true, 16);
        if (b.Drops is not { Count: > 0 } drops) T(b.Drops == null ? "ยังไม่มีข้อมูล (กด อ่านตารางบอสจากเกม แล้วเปิดใหม่)" : "ไม่มีของดรอป", "Muted", 13.5, false, 2);
        else
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            int row = 0;
            void Cell(string text, int col, string brush, bool bold = false, HorizontalAlignment ha = HorizontalAlignment.Left)
            {
                var t = new TextBlock { Text = text, FontSize = 13.5, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 8, 3), HorizontalAlignment = ha };
                t.SetResourceReference(TextBlock.ForegroundProperty, brush);
                Grid.SetRow(t, row); Grid.SetColumn(t, col); grid.Children.Add(t);
            }
            foreach (var d in drops)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Cell(d.Name + (d.Count is { Length: > 0 } c ? $"  {c}" : ""), 0, "Ink");
                Cell(d.Kind, 1, "Muted");
                Cell(d.Pct >= 1 ? $"{d.Pct:0.#}%" : $"{d.Pct:0.##}%", 2, d.Pct >= 10 ? "GoodText" : d.Pct >= 1 ? "Ember" : "BadText", true, HorizontalAlignment.Right);
                row++;
            }
            root.Children.Add(grid);
            T("% คือโอกาสดรอปต่อการล้มบอส 1 ครั้ง (ตามตารางดรอปของเกม)", "Muted", 12.5, false, 8);
        }
        var close = new Button { Content = "ปิด", Style = (Style)FindResource("Btn2"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(18, 6, 18, 6) };
        root.Children.Add(close);
        var w = new Window
        {
            Title = $"บอส · {b.Name}", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 560, SizeToContent = SizeToContent.Height,
            MaxHeight = Math.Max(400, ActualHeight - 60), ResizeMode = ResizeMode.CanResizeWithGrip, ShowInTaskbar = false, FontFamily = FontFamily,
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };
        w.SetResourceReference(BackgroundProperty, "CardBg");
        close.Click += (_, _) => w.Close();
        w.ShowDialog();
    }

    /// <summary>เลื่อนขึ้น (-1) / ลง (+1) / เอาออก (0) · แทนทั้งรายการ ไม่แก้ของเดิมที่แอปกำลังอ่าน</summary>
    void MovePick(int idx, int dir)
    {
        var list = _settings.BossPicks.ToList();
        if (idx < 0 || idx >= list.Count) return;
        var p = list[idx];
        if (dir == 0) list.RemoveAt(idx);
        else
        {
            int j = idx + dir;
            if (j < 0 || j >= list.Count) return;
            (list[j], list[idx]) = (list[idx], list[j]);
        }
        _settings.BossPicks = list;
        SaveBossPicks((dir == 0 ? "remove " : dir < 0 ? "up " : "down ") + p.Name);
    }

    /// <summary>บอสที่แสดงอยู่ (ตามธาตุ/คำค้น/การเรียง) และยังไม่ได้เลือก</summary>
    List<BossInfo> _bossAddable = [];

    void BossPickAll_Click(object sender, RoutedEventArgs e)
    {
        var have = _settings.BossPicks.Select(p => p.Key).ToHashSet();
        var add = _bossAddable.Where(b => have.Add(b.Key)).Select(b => new BossPick { Key = b.Key, Name = b.Name, Lv = b.Lv, MapName = b.MapName }).ToList();
        if (add.Count == 0) return;
        _settings.BossPicks = [.. _settings.BossPicks, .. add];
        SaveBossPicks($"add all {add.Count}");
    }

    void BossPickClear_Click(object sender, RoutedEventArgs e)
    {
        int n = _settings.BossPicks.Count;
        if (n == 0) return;
        if (AppDialog.Show(this, $"เอาบอสทั้ง {n} ตัวออกจากลำดับที่จะล่า?\n\nลำดับที่เรียงไว้จะหายไป ต้องเลือกใหม่", "เอาออกทั้งหมด", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _settings.BossPicks = [];
        SaveBossPicks($"clear {n}");
    }

    void SaveBossPicks(string what)
    {
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { boss_picks = string.Join(" > ", _settings.BossPicks.Select(p => p.Name)), change = what });
        RenderBosses();
    }

    /// <summary>บอสที่ตัวละครนี้ล้มแล้ว (จากเกม) · null = ยังไม่เคยอ่านได้</summary>
    Dictionary<string, BossKill>? _bossKills, _bossKillsShown;

    int BossKillCount(BossInfo b) => _bossKills?.GetValueOrDefault(b.BossId)?.Count ?? 0;

    bool _fillingBossElements;
    string _bossElementsSig = "";

    void BossElement_Changed(object sender, SelectionChangedEventArgs e) { if (!_fillingBossElements && BossAll != null) RenderBosses(); }

    /// <summary>ตัวเลือกธาตุ = ธาตุที่มีจริงในตารางบอส พร้อมจำนวนตัว · ตารางเปลี่ยนแล้วคงธาตุที่เลือกไว้</summary>
    void FillBossElements()
    {
        var els = _bosses.Where(b => !string.IsNullOrEmpty(b.Element)).GroupBy(b => b.Element!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, Count: g.Count())).ToList();
        var sig = string.Join("|", els);
        if (CbBossElement.Items.Count > 0 && sig == _bossElementsSig) return;
        _bossElementsSig = sig;
        var keep = (CbBossElement.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        _fillingBossElements = true;
        try
        {
            CbBossElement.Items.Clear();
            CbBossElement.Items.Add(new ComboBoxItem { Tag = "", Content = "ทุกธาตุ" });
            foreach (var (el, count) in els) CbBossElement.Items.Add(new ComboBoxItem { Tag = el, Content = $"ธาตุ{el} ({count})" });
            CbBossElement.SelectedItem = CbBossElement.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == keep) ?? CbBossElement.Items[0];
        }
        finally { _fillingBossElements = false; }
    }

    void RenderBosses()
    {
        _bossRenderedAt = DateTimeOffset.UtcNow;
        var now = DateTimeOffset.UtcNow;
        var tz = Tz();
        string Hm(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm");
        DateTimeOffset NextAt(BossInfo b) => b.LiveAt(now) ? b.Start!.Value : b.Start is { } s && s > now ? s : b.Next ?? DateTimeOffset.MaxValue;
        string Mins(double m) { int n = (int)Math.Ceiling(Math.Max(0, m)); return n >= 60 ? $"{n / 60} ชม. {n % 60} นาที" : $"{n} นาที"; }
        // บรรทัดบน: สถานะ+เวลา · บรรทัดล่าง: นาทีที่เหลือ (สี)
        // เกิดอยู่: เหลือเยอะ = เขียว · 6–15 นาที = เหลือง · 5 นาทีสุดท้าย = แดง · ใกล้เกิด (ภายใน 15 นาที) = ฟ้า
        (string text, string brush, string? count, string countBrush) When(BossInfo? b)
        {
            if (b == null) return ("ไม่มีในตารางล่าสุด", "Muted", null, "Muted");
            if (b.LiveAt(now))
            {
                var left = (b.End!.Value - now).TotalMinutes;
                return ($"เกิดอยู่ · ถึง {Hm(b.End!.Value)}", "GoodText", $"เหลือ {Mins(left)}", left <= 5 ? "BadText" : left <= 15 ? "Ember" : "GoodText");
            }
            var n = NextAt(b);
            if (n == DateTimeOffset.MaxValue) return ("ยังไม่รู้เวลา", "Muted", null, "Muted");
            var mins = (n - now).TotalMinutes;
            return ($"เกิด {Hm(n)}", "Muted", (mins <= 15 ? "ใกล้เกิด · อีก " : "อีก ") + Mins(mins), mins <= 15 ? "InfoText" : "Muted");
        }
        StackPanel Status(BossInfo? b)
        {
            var (wt, wb, cnt, cb) = When(b);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Tb(wt, wb, 13, wb != "Muted"));
            if (cnt != null) sp.Children.Add(Tb(cnt, cb, cb == "Muted" ? 13 : 15, cb != "Muted"));
            return sp;
        }
        TextBlock Tb(string text, string brush, double size = 14, bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }
        Button Small(string text, string tip, RoutedEventHandler click, bool enabled = true)
        {
            var b = new Button { Content = text, ToolTip = tip, IsEnabled = enabled, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0), FontSize = 13 };
            b.Style = (Style)FindResource("Btn2");
            b.Click += click;
            return b;
        }
        Border Row(UIElement left, UIElement mid, params UIElement[] buttons)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(left);
            Grid.SetColumn(mid, 1); g.Children.Add(mid);
            var bp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var b in buttons) bp.Children.Add(b);
            Grid.SetColumn(bp, 2); g.Children.Add(bp);
            var border = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 2, 0, 2) };
            border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            return border;
        }
        StackPanel NameCell(string name, int lv, string map, string? note = null, BossInfo? info = null)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Tb($"{name}  Lv {lv}", "Ink", 15, true));
            sp.Children.Add(Tb(map + (note != null ? " · " + note : ""), "Muted", 13));
            if (info?.Element is { } el)
                sp.Children.Add(Tb($"ธาตุ{el}" + (info.WeakTo is { Count: > 0 } wk ? $" · แพ้ธาตุ {string.Join(", ", wk)}" : ""), "InfoText", 13));
            if (info != null && _settings.BossSetOn && _weaponSets is { } ws && info.Hits != null && BossSet.Pick(ws, _settings.BossSetRank, _settings.BossSetPay, info) is { } bs)
            {
                sp.Children.Add(Tb($"จะใช้เซ็ต {bs.No} ({bs.ElementText} ตีได้ {BossSet.Power(info, bs.Element) * 100:0}%)", "GoodText", 13));
                if (BossSet.Blocked(ws, _settings.BossSetRank, _settings.BossSetPay, info) is { } bl)
                    sp.Children.Add(Tb($"เซ็ต {bl.No} ({bl.ElementText} ตีได้ {BossSet.Power(info, bl.Element) * 100:0}%) เหมาะกว่า แต่ต้องเสียเหรียญถอดรูน", "Warn", 13));
            }
            if (info != null && _bossKills != null)
                sp.Children.Add(BossKillCount(info) is > 0 and var kn ? Tb($"ฆ่าแล้ว {kn:N0} ครั้ง", "GoodText", 13, true) : Tb("ยังไม่เคยฆ่า", "Muted", 13));
            return sp;
        }

        var picks = _settings.BossPicks;
        var pickedKeys = picks.Select(p => p.Key).ToHashSet();
        var q = TbBossFind.Text.Trim();
        BossAll.Children.Clear();
        TxtBossSets.Text = _weaponSets is not { Count: > 0 } wsets ? "ยังไม่ได้อ่านเซ็ตจากเกม (ติ๊กแล้วกดบันทึก จะอ่านให้ตอนฟาร์ม)"
            : string.Join("  ·  ", wsets.Select(x => $"เซ็ต {x.No} {x.ElementText}" + (x.On ? " (ใส่อยู่)" : x.Why is { } why ? $" ({why})" : BossSet.Cost(wsets, x.No) switch { 0 => " (สลับฟรี)", { } n => $" (สลับเสีย {n:N0} เหรียญ)", _ => " (ไม่รู้ค่าถอดรูน)" })));
        FillBossElements();
        var el0 = (CbBossElement.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var list = _bosses.Where(b => el0.Length == 0 || b.Element == el0).Where(b => q.Length == 0 || b.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || b.MapName.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(NextAt).ToList();
        // เรียงซ้ำแบบคงลำดับเดิม: ฆ่าเท่ากัน = ตามเวลาเกิด
        int sort = _bossKills == null ? 0 : CbBossSort.SelectedIndex;
        if (sort == 1) list = [.. list.OrderByDescending(BossKillCount)];
        else if (sort == 2) list = [.. list.OrderBy(BossKillCount)];
        string by = sort switch { 1 => "เรียงจากฆ่ามากสุด", 2 => "เรียงจากฆ่าน้อยสุด", _ => "เรียงตามเวลาเกิด" };
        TxtBossKills.Text = _bossKills == null ? "ยังไม่มีจำนวนที่ฆ่าจากเกม (ยังไม่ได้เริ่มฟาร์มให้แอปอ่าน หรือตัวละครนี้ยังไม่เคยฆ่าบอส)"
            : _bossKills.Count == 0 ? "ตัวละครนี้ยังไม่เคยฆ่าบอส" : $"ตัวละครนี้ฆ่าบอสแล้ว {_bossKills.Values.Sum(k => k.Count):N0} ครั้ง · {_bossKills.Count} ชนิด";
        TxtBossAllHead.Text = _bosses.Count == 0 ? "บอสทั้งหมด" : list.Count < _bosses.Count ? $"แสดง {list.Count} จาก {_bosses.Count} ตัว · {by}" : $"บอสทั้งหมด {_bosses.Count} ตัว · {by}";
        _bossAddable = [.. list.Where(b => !pickedKeys.Contains(b.Key))];
        bool part = list.Count < _bosses.Count;
        BtnBossAll.IsEnabled = _bossAddable.Count > 0;
        BtnBossAll.Content = _bossAddable.Count > 0 ? (part ? $"+ ล่าที่แสดงทั้งหมด ({_bossAddable.Count})" : $"+ ล่าทุกตัว ({_bossAddable.Count})")
            : list.Count > 0 ? "✓ เลือกครบแล้ว" : "+ ล่าทุกตัว";
        BtnBossClear.Visibility = picks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_bosses.Count == 0)
            BossAll.Children.Add(Tb("ยังไม่มีตาราง: กด ▶ เริ่มฟาร์ม แล้วแอปจะอ่านจากเมนูแข่งล่าบอสของเกมเอง (หรือกด \"อ่านตารางบอสจากเกม\")", "Muted"));
        else if (list.Count == 0) BossAll.Children.Add(Tb("ไม่มีบอสที่ตรงกับตัวกรอง", "Muted"));
        foreach (var b in list)
        {
            bool have = pickedKeys.Contains(b.Key);
            var bb = b;
            BossAll.Children.Add(Row(NameCell(b.Name, b.Lv, b.Roaming ? "ย่าน" + b.MapName : b.MapName, b.Area is { Count: > 0 } ar ? $"สุ่มเกิด 1 ใน {ar.Count} แมป" : b.Roaming ? "สุ่มเกิดในย่าน" : null, b), Status(b),
                Small("ดรอป", "ดูรายละเอียดบอส: ธาตุ ที่เกิด และของที่ดรอป", (_, _) => ShowBossDetail(bb)),
                Small(have ? "✓ เลือกแล้ว" : "+ ล่า", have ? "อยู่ในลำดับที่จะล่าแล้ว" : "เพิ่มไปท้ายลำดับที่จะล่า", (_, _) =>
                {
                    if (_settings.BossPicks.Any(p => p.Key == bb.Key)) return;
                    // แทนทั้งรายการ ไม่แก้ของเดิม: แอปที่กำลังฟาร์มอ่านรายการนี้อยู่อีกเธรด
                    _settings.BossPicks = [.. _settings.BossPicks, new BossPick { Key = bb.Key, Name = bb.Name, Lv = bb.Lv, MapName = bb.MapName }];
                    SaveBossPicks("add " + bb.Name);
                }, !have)));
        }

        // ล้มแล้วแต่ไม่อยู่ในตารางแข่งล่าบอส (ดันเจี้ยน เนื้อเรื่อง ฯลฯ) · ไม่รู้ธาตุ = ไม่โชว์ตอนกรองธาตุ
        var inTable = _bosses.Select(b => b.BossId).ToHashSet();
        var others = el0.Length > 0 ? [] : (_bossKills ?? []).Where(k => !inTable.Contains(k.Key) && (q.Length == 0 || k.Value.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Select(k => k.Value).OrderByDescending(k => k.Count).ThenBy(k => k.Name, StringComparer.Ordinal).ToList();
        if (others.Count > 0)
        {
            var head = Tb("บอสอื่นที่เคยฆ่า (ไม่อยู่ในตารางแข่งล่าบอส)", "Ink", 15, true);
            head.Margin = new Thickness(0, 16, 0, 4);
            BossAll.Children.Add(head);
            foreach (var k in others) BossAll.Children.Add(Row(Tb(k.Name, "Ink", 15, true), Tb($"ฆ่าแล้ว {k.Count:N0} ครั้ง", "GoodText", 13, true)));
        }

        BossPicked.Children.Clear();
        if (picks.Count == 0)
            BossPicked.Children.Add(Tb("ยังไม่ได้เลือก: กด \"+ ล่า\" ที่บอสทางซ้าย", "Muted"));
        var st = _engine?.State;
        for (int i = 0; i < picks.Count; i++)
        {
            var p = picks[i];
            int idx = i;
            var info = _bosses.FirstOrDefault(b => b.Key == p.Key);
            string? note = null, nb = "Muted";
            if (_engine?.CurrentBoss?.Key == p.Key) { note = "▶ กำลังล่า"; nb = "GoodText"; }
            else if (st?.BossSkip.TryGetValue(p.Key, out var until) == true) { note = $"ข้ามถึง {Hm(until)}"; nb = "BadText"; }
            var name = NameCell($"{idx + 1}. {p.Name}", info?.Lv ?? p.Lv, info is { Roaming: true } ? "ย่าน" + info.MapName : info?.MapName ?? p.MapName, null, info);
            var status = Status(info);
            if (note != null) status.Children.Add(Tb(note, nb, 13, true));
            BossPicked.Children.Add(Row(name, status,
                Small("▲", "เลื่อนขึ้น (ล่าก่อน)", (_, _) => MovePick(idx, -1), idx > 0),
                Small("▼", "เลื่อนลง", (_, _) => MovePick(idx, +1), idx < picks.Count - 1),
                Small("✖", "เอาออกจากลำดับ", (_, _) => MovePick(idx, 0))));
        }

        var seenAt = _engine?.State.BossListUtc ?? _bossShownAt;
        string table = _engine?.BossReadError is { } be ? $" · อ่านตารางบอสไม่ได้ ({be}) จะลองใหม่ใน 1 นาที"
            : _bosses.Count == 0 ? "" : seenAt is { } sa ? $" · ตารางจากเกม {Hm(sa)}" : "";
        TxtBossNow.Text = (_engine?.CurrentBoss is { } cb ? $"กำลังล่า {cb.Name} ที่ {_engine.CurrentTarget.Name}" + (cb.Area is { Count: > 0 } ca ? $" (ไล่ดูแมป {Math.Min(_engine.State.BossAreaIndex + 1, ca.Count)}/{ca.Count} ในย่าน{cb.MapName})" : "") + (cb.End is { } ce ? $" · หมดรอบ {Hm(ce)}" : "")
            : !_settings.BossHuntOn ? "ปิดอยู่ · เปิดแล้วแอปจะไปตีบอสที่เลือกตอนเกิด แล้วกลับมาฟาร์มแมปหลักเอง"
            : picks.Count == 0 ? "เปิดอยู่ แต่ยังไม่ได้เลือกบอส"
            : _engine is { } re && re.BossResting(DateTimeOffset.UtcNow) ? $"เปิดอยู่ · พักตีบอสถึง {Hm(re.State.BossRestUntilUtc!.Value)} ฟาร์มแมปหลักไปก่อน"
            : !_settings.BossHoursAllow(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Tz()).TimeOfDay) ? $"เปิดอยู่ · นอกช่วงเวลาล่าบอส ({_settings.BossHoursFrom}–{_settings.BossHoursTo} น.) ฟาร์มแมปหลักไปก่อน"
            : "เปิดอยู่ · ตอนนี้ไม่มีบอสที่เลือกเกิดอยู่ ฟาร์มแมปหลักไปก่อน") + table;
    }

    TimeZoneInfo Tz()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(_settings.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Local; }
    }
}
