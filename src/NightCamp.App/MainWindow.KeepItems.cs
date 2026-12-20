using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "ของที่เก็บไว้": ค้นชื่ออุปกรณ์จากรายชื่อของเกม แล้วเลือกเก็บทีละชิ้นหรือทั้งชุด · ชิ้นในลิสต์ไม่ขายเลย</summary>
public partial class MainWindow
{
    const int KeepShowMax = 40;
    static string GearCatalogPath => GearCatalogStore.PathIn(Root);
    GearCatalog? _gearCatalog;
    bool _gearCatalogLoaded, _gearCatalogTried, _gearCatalogBusy;
    List<KeptItem> _keepItems = [];

    /// <summary>รายชื่อของจากเกม: อ่านจากไฟล์ครั้งแรกที่ใช้ · null = ยังไม่เคยอ่านจากเกม</summary>
    GearCatalog? KeepCatalog()
    {
        if (!_gearCatalogLoaded) { _gearCatalogLoaded = true; _gearCatalog = GearCatalogStore.Load(GearCatalogPath); }
        return _gearCatalog is { Items.Count: > 0 } c ? c : null;
    }

    void LoadKeepItems(AppSettings s)
    {
        _keepItems = [.. s.KeepItems];
        ShowCatalogState(null);
        ShowKeepItems();
        RunKeepSearch();
    }

    void ShowCatalogState(string? problem)
    {
        var cat = KeepCatalog();
        TxtKeepCatalog.Text = problem ?? (cat == null
            ? "ยังไม่มีรายชื่อของจากเกม · เข้าเกมแล้วกด อ่านรายชื่อจากเกมใหม่"
            : $"รายชื่อจากเกม {cat.Items.Count:N0} ชิ้น · อ่านเมื่อ {cat.At.ToLocalTime():d MMM HH:mm}");
    }

    void KeepSearch_TextChanged(object sender, TextChangedEventArgs e) => RunKeepSearch();

    /// <summary>กดช่องค้นหาครั้งแรกแต่ยังไม่มีรายชื่อ = อ่านจากเกมให้เลย</summary>
    async void KeepSearch_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (KeepCatalog() == null && !_gearCatalogTried) await ReadGearCatalogAsync();
    }

    async void KeepCatalog_Click(object sender, RoutedEventArgs e) => await ReadGearCatalogAsync();

    async Task ReadGearCatalogAsync()
    {
        if (_gearCatalogBusy) return;
        _gearCatalogBusy = _gearCatalogTried = true;
        BtnKeepCatalog.IsEnabled = false;
        TxtKeepCatalog.Text = "กำลังอ่านรายชื่อของจากเกม...";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            List<GearInfo>? got = null;
            if (!await WithGameAsync(async (game, ct) => got = await game.ReadGearCatalogAsync(ct), limit.Token)) { ShowCatalogState(NoGame); return; }
            if (got == null) { ShowCatalogState("เกมยังโหลดไม่เสร็จ · เข้าเกมแล้วกดอีกครั้ง"); return; }
            _gearCatalog = new GearCatalog { At = DateTimeOffset.UtcNow, Items = got };
            _gearCatalogLoaded = true;
            GearCatalogStore.Save(GearCatalogPath, _gearCatalog);
            ShowCatalogState(null);
            ShowKeepItems();
            RunKeepSearch();
        }
        catch (Exception ex) { ShowCatalogState("อ่านรายชื่อไม่สำเร็จ: " + ex.Message); }
        finally { _gearCatalogBusy = false; BtnKeepCatalog.IsEnabled = true; }
    }

    static string SlotName(string id) => AppSettings.GearSlots.FirstOrDefault(s => s.Id == id).Name ?? id;
    static string GradeName(string id) => AppSettings.GearGrades.FirstOrDefault(g => g.Id == id).Name ?? id;
    static string GearLine(GearInfo g) => $"{SlotName(g.Slot)} · {GradeName(g.Rarity)}" + (g.Lv > 0 ? $" · Lv {g.Lv}" : "");

    bool IsKept(string id) => _keepItems.Any(k => k.Id == id);

    void RunKeepSearch()
    {
        PanelKeepResults.Children.Clear();
        var q = TbKeepSearch.Text.Trim();
        var cat = KeepCatalog();
        if (cat == null || q.Length == 0) return;
        var hits = cat.Search(q);
        if (hits.Count == 0) { PanelKeepResults.Children.Add(KeepNote($"ไม่เจออุปกรณ์ที่ชื่อมี \"{q}\"")); return; }
        PanelKeepResults.Children.Add(KeepNote(hits.Count > KeepShowMax
            ? $"เจอ {hits.Count:N0} ชิ้น · แสดง {KeepShowMax} ชิ้นแรก พิมพ์ชื่อให้ละเอียดขึ้นเพื่อหาชิ้นอื่น"
            : $"เจอ {hits.Count} ชิ้น"));
        if (hits.Count is > 1 and <= KeepShowMax && hits.Any(g => !IsKept(g.Id)))
        {
            var all = KeepButton($"＋ เก็บทั้งหมดที่เจอ ({hits.Count} ชิ้น)", () => AddKeep(hits));
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Margin = new Thickness(0, 6, 0, 4);
            PanelKeepResults.Children.Add(all);
        }
        foreach (var g in hits.Take(KeepShowMax)) PanelKeepResults.Children.Add(KeepResultRow(cat, g));
    }

    FrameworkElement KeepResultRow(GearCatalog cat, GearInfo g)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var one = KeepButton(IsKept(g.Id) ? "✓ เก็บแล้ว" : "＋ เก็บ", () => AddKeep([g]));
        one.IsEnabled = !IsKept(g.Id);
        buttons.Children.Add(one);
        var set = cat.SetOf(g);
        if (set.Count > 1 && set.Any(x => !IsKept(x.Id)))
        {
            var whole = KeepButton($"＋ ทั้งชุด ({set.Count} ชิ้น)", () => AddKeep(set));
            whole.ToolTip = string.Join("\n", set.Select(x => x.Name));
            whole.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(whole);
        }
        return KeepRow(g.Name, GearLine(g) + (set.Count > 1 ? $" · ชุดเดียวกัน {set.Count} ชิ้น" : ""), buttons);
    }

    void ShowKeepItems()
    {
        PanelKeepItems.Children.Clear();
        var cat = KeepCatalog();
        var byId = cat?.Items.GroupBy(g => g.Id).ToDictionary(x => x.Key, x => x.First()) ?? [];
        // ชื่อในเกมเปลี่ยน = ใช้ชื่อใหม่ (ค่าที่บันทึกเปลี่ยนตอนกดบันทึกครั้งหน้า)
        _keepItems = [.. _keepItems.Select(k => byId.TryGetValue(k.Id, out var g) && g.Name != k.Name ? k with { Name = g.Name } : k)];
        TxtKeepTitle.Text = $"📌  ที่เลือกเก็บไว้ ({_keepItems.Count})";
        if (_keepItems.Count == 0) { PanelKeepItems.Children.Add(KeepNote("ยังไม่ได้เลือก · ค้นชื่อทางซ้ายแล้วกด ＋ เก็บ")); return; }
        foreach (var k in _keepItems.OrderBy(k => k.Name, StringComparer.Ordinal))
        {
            var remove = KeepButton("✕", () => RemoveKeep(k.Id));
            remove.ToolTip = $"เอา {k.Name} ออกจากลิสต์";
            System.Windows.Automation.AutomationProperties.SetName(remove, $"เอา {k.Name} ออก");
            PanelKeepItems.Children.Add(KeepRow(k.Name, byId.TryGetValue(k.Id, out var g) ? GearLine(g) : k.Id, remove));
        }
    }

    void AddKeep(IEnumerable<GearInfo> items)
    {
        foreach (var g in items)
            if (!IsKept(g.Id)) _keepItems.Add(new KeptItem(g.Id, g.Name));
        MarkDirty();
        ShowKeepItems();
        RunKeepSearch();
    }

    void RemoveKeep(string id)
    {
        _keepItems.RemoveAll(k => k.Id == id);
        MarkDirty();
        ShowKeepItems();
        RunKeepSearch();
    }

    Button KeepButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(StyleProperty, "Btn2");
        b.Click += (_, _) => click();
        return b;
    }

    static TextBlock KeepNote(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    static FrameworkElement KeepRow(string title, string sub, FrameworkElement buttons)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        text.Children.Add(name);
        var line = new TextBlock { Text = sub, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        text.Children.Add(line);
        DockPanel.SetDock(buttons, Dock.Right);
        buttons.Margin = new Thickness(10, 0, 0, 0);
        var row = new DockPanel { Children = { buttons, text } };
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = row };
        border.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return border;
    }
}
