using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>เมนูซ้าย (หมวดพับได้ จัดลำดับได้ ย่อเหลือไอคอน เมนูย่อยของตั้งค่า) และการ์ดลัดบนหน้าแรก</summary>
public partial class MainWindow
{
    /// <summary>หนึ่งที่ที่กดไปได้ · Pan = หมวดย่อยในหน้าตั้งค่า (null = ทั้งหน้า)</summary>
    sealed record Dest(string Key, string Title, string Icon, string Color, TabItem Tab, string? Pan = null);

    static readonly string MenuPath = Path.Combine(AppContext.BaseDirectory, "data", "menu.json");

    MenuPrefs _menu = new();
    List<(string Name, Dest[] Items)> _groups = [];
    Dest _homeDest = null!, _settingsDest = null!;
    Dest[] _settingsSubs = [];
    readonly Dictionary<string, Button> _menuButtons = [];
    bool _menuReady, _compact, _menuEditing, _homeEditing;

    void SetupMenu()
    {
        _homeDest = new("home", "หน้าแรก", "🏡", "IconOrange", TabHome);
        _settingsDest = new("settings", "ตั้งค่า", "⚙", "IconBlue", TabSettings);
        Dest Sub(string pan, string title, string icon, string color) => new(pan, title, icon, color, TabSettings, pan);
        _settingsSubs =
        [
            Sub("PanStart", "เริ่มต้น", "🚩", "IconRed"),
            Sub("PanMap", "แมป", "🗺", "IconGreen"),
            Sub("PanPotion", "ยา", "❤", "IconRed"),
            Sub("PanCamp", "กลับแคมป์และขายของ", "🛒", "IconOrange"),
            Sub("PanFight", "การต่อสู้", "⚔", "IconBlue"),
            Sub("PanGuard", "กันตายซ้ำ", "💀", "IconPurple"),
            Sub("PanTrouble", "เมื่อมีปัญหา", "🛟", "IconTeal"),
            Sub("PanSystem", "เบราว์เซอร์และระบบ", "🖥", "IconBlue"),
            Sub("PanTheme", "สีแอป", "🎨", "IconPink"),
        ];
        _groups =
        [
            ("หลัก", [new("dash", "แดชบอร์ด", "🏠", "IconOrange", TabDash), _settingsDest]),
            ("ของ", [
                new("bag", "กระเป๋าและคลัง", "🎒", "IconRed", TabBag),
                new("wear", "สวมใส่", "🛡", "IconBlue", TabWear),
                new("clear", "เคลียร์ของ", "🧹", "IconOrange", TabClear),
                new("market", "ตลาดกลาง", "🏪", "IconTeal", TabMarket),
                new("mail", "จดหมาย", "✉", "IconPink", TabMail)]),
            ("ตัวละคร", [
                new("stat", "สเตตัส", "📊", "IconGreen", TabStat),
                new("skill", "สกิล", "✨", "IconYellow", TabSkill),
                new("rune", "รูน", "🔮", "IconPurple", TabRune),
                new("arts", "สมุดวิชามอน", "📖", "IconGreen", TabArts)]),
            ("กิจกรรม", [
                new("daily", "เช็คอินและรายวัน", "📅", "IconBlue", TabDaily),
                new("boss", "ล่าบอส", "👑", "IconYellow", TabBoss),
                new("dungeon", "ดันเจี้ยน", "🗝", "IconOrange", TabDungeon),
                new("season", "Season", "🎟", "IconRed", TabSeason),
                new("party", "ปาร์ตี้", "🤝", "IconTeal", TabParty)]),
            ("หาแมปที่คุ้ม", [
                new("exp", "ทดสอบแมป EXP", "⏱", "IconGreen", TabExp),
                new("money", "ทดสอบแมปเงิน", "💰", "IconYellow", TabMoney)]),
            ("รายงาน", [
                new("summary", "สรุป", "📈", "IconBlue", TabSummary),
                new("dps", "DPS", "⚔", "IconRed", TabDps),
                new("dummy", "DPS หุ่นไล่กา", "🎯", "IconOrange", TabDummy),
                new("log", "บันทึกเหตุการณ์", "📜", "IconPink", TabLog)]),
        ];
        _menu = MenuPrefs.Load(MenuPath);
        _compact = _menu.SideCompact ?? false;
        _menuReady = true;
        CompactNav(_compact);
        RenderHome();
    }

    void SaveMenu() => _menu.Save(MenuPath);

    // ---------- เมนูซ้าย ----------

    string CurrentKey()
    {
        if (Tabs.SelectedItem == TabHome) return _homeDest.Key;
        if (Tabs.SelectedItem == TabSettings) return (LstNav.SelectedItem as ListBoxItem)?.Tag as string ?? _settingsDest.Key;
        return _groups.SelectMany(g => g.Items).FirstOrDefault(d => d.Tab == Tabs.SelectedItem)?.Key ?? "";
    }

    /// <summary>เปลี่ยนหน้าแล้ว: กางหมวดที่หน้านั้นอยู่ให้เห็นว่าอยู่ตรงไหน</summary>
    void MenuFollowPage()
    {
        if (!_menuReady) return;
        var name = _groups.FirstOrDefault(g => g.Items.Any(d => d.Tab == Tabs.SelectedItem)).Name;
        bool changed = name != null && _menu.Folded.Remove(name);
        if (Tabs.SelectedItem == TabSettings && !_menu.SettingsOpen) changed = _menu.SettingsOpen = true;
        if (changed) SaveMenu();
        BuildMenu();
    }

    void BuildMenu()
    {
        if (!_menuReady) return;
        var focused = _menuButtons.FirstOrDefault(p => p.Value.IsKeyboardFocused).Key;
        MenuPanel.Children.Clear();
        _menuButtons.Clear();
        var here = CurrentKey();
        AddMenuItem(_homeDest, here);
        var order = MenuPrefs.Order(_menu.Groups, [.. _groups.Select(g => g.Name)]);
        foreach (var name in order)
        {
            var items = _groups.First(g => g.Name == name).Items;
            // ย่อเหลือไอคอน: ไม่มีหัวหมวดให้กดกาง จึงแสดงทุกรายการ
            bool open = _compact || !_menu.Folded.Contains(name);
            AddGroupHeader(name, open, order);
            if (!open) continue;
            foreach (var d in items)
            {
                AddMenuItem(d, here);
                if (d == _settingsDest && _menu.SettingsOpen)
                    foreach (var sub in _settingsSubs) AddMenuItem(sub, here, nested: true);
            }
        }
        if (!_compact)
        {
            var edit = MenuButton("edit", _menuEditing ? "✔ จัดเสร็จแล้ว" : "↕ จัดเรียงหมวด", "HeaderMuted", () => { _menuEditing = !_menuEditing; BuildMenu(); });
            edit.FontSize = 13;
            edit.Margin = new Thickness(0, 10, 0, 0);
            MenuPanel.Children.Add(edit);
        }
        if (focused != null && _menuButtons.TryGetValue(focused, out var again))
            Dispatcher.BeginInvoke(() => again.Focus());
    }

    Button MenuButton(string key, object content, string color, Action click)
    {
        var b = new Button { Content = content, Style = (Style)FindResource("MenuBtn") };
        b.SetResourceReference(ForegroundProperty, color);
        b.Click += (_, _) => click();
        _menuButtons[key] = b;
        return b;
    }

    void AddGroupHeader(string name, bool open, List<string> order)
    {
        if (_compact)
        {
            var line = new Border { Height = 1, Margin = new Thickness(10, 4, 10, 4) };
            line.SetResourceReference(Border.BackgroundProperty, "HeaderBorder");
            MenuPanel.Children.Add(line);
            return;
        }
        var head = MenuButton("group:" + name, (open ? "▾  " : "▸  ") + name, "HeaderMuted", () =>
        {
            if (!_menu.Folded.Remove(name)) _menu.Folded.Add(name);
            SaveMenu();
            BuildMenu();
        });
        head.FontSize = 12.5;
        head.Padding = new Thickness(8, 0, 8, 0);
        head.Margin = new Thickness(0, 8, 0, 1);
        AutomationProperties.SetName(head, $"หมวด {name} {(open ? "กางอยู่" : "พับอยู่")}");
        var row = new DockPanel();
        if (_menuEditing)
        {
            foreach (var (arrow, by, say) in new[] { ("▼", 1, "ลง"), ("▲", -1, "ขึ้น") })
            {
                var move = MenuButton($"move{by}:{name}", arrow, "HeaderInk", () =>
                {
                    var next = order.ToList();
                    MenuPrefs.Move(next, name, by);
                    _menu.Groups = next;
                    SaveMenu();
                    BuildMenu();
                });
                move.Width = 30;
                move.Padding = default;
                move.Margin = new Thickness(2, 8, 0, 1);
                move.HorizontalContentAlignment = HorizontalAlignment.Center;
                move.IsEnabled = by < 0 ? order[0] != name : order[^1] != name;
                move.ToolTip = $"เลื่อนหมวดนี้{say}";
                AutomationProperties.SetName(move, $"เลื่อนหมวด {name} {say}");
                DockPanel.SetDock(move, Dock.Right);
                row.Children.Add(move);
            }
        }
        row.Children.Add(head);
        MenuPanel.Children.Add(row);
    }

    void AddMenuItem(Dest d, string here, bool nested = false)
    {
        var icon = new TextBlock { Text = d.Icon, FontSize = nested ? 14 : 16, Width = nested ? 26 : 30, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, d.Color);
        var row = new DockPanel();
        row.Children.Add(icon);
        if (!_compact)
        {
            if (d == _settingsDest)
            {
                var chevron = new TextBlock { Text = _menu.SettingsOpen ? "▾" : "▸", VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(chevron, Dock.Right);
                row.Children.Add(chevron);
            }
            row.Children.Add(new TextBlock { Text = d.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        var b = MenuButton(d.Key, row, "HeaderInk", () =>
        {
            // กดตั้งค่าตอนอยู่หน้าตั้งค่าแล้ว = พับหรือกางเมนูย่อย
            if (d == _settingsDest && Tabs.SelectedItem == TabSettings) { _menu.SettingsOpen = !_menu.SettingsOpen; SaveMenu(); BuildMenu(); }
            else Go(d);
        });
        b.Padding = new Thickness(nested ? (_compact ? 16 : 28) : 12, 0, 8, 0);
        if (nested) b.FontSize = 13.5;
        // เมนูย่อยพับอยู่: ให้แถบเลือกไปอยู่ที่ "ตั้งค่า"
        if (d.Key == here || d == _settingsDest && Tabs.SelectedItem == TabSettings && !_menu.SettingsOpen) b.Tag = "on";
        b.ToolTip = d.Pan != null && LstNav.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == d.Pan)?.ToolTip is string { Length: > 0 } now
            ? $"{d.Title}\n{now}" : _compact ? d.Title : null;
        AutomationProperties.SetName(b, d.Title);
        MenuPanel.Children.Add(b);
    }

    void Go(Dest d)
    {
        if (d.Pan != null) LstNav.SelectedItem = LstNav.Items.OfType<ListBoxItem>().First(i => (string)i.Tag == d.Pan);
        d.Tab.IsSelected = true;
    }

    void ToggleSide_Click(object sender, RoutedEventArgs e)
    {
        _menu.SideCompact = !_compact;
        SaveMenu();
        CompactNav(ActualWidth < 1080);
    }

    // ---------- หน้าแรก ----------

    Dest[] HomeChoices() => [.. _groups.SelectMany(g => g.Items), .. _settingsSubs];

    List<string> HomeKeys()
    {
        var all = HomeChoices();
        return _menu.Home is { } saved
            ? [.. saved.Where(k => all.Any(d => d.Key == k)).Distinct()]
            : [.. _groups.SelectMany(g => g.Items).Select(d => d.Key)];
    }

    void HomeEdit_Click(object sender, RoutedEventArgs e)
    {
        _homeEditing = !_homeEditing;
        RenderHome();
    }

    void HomeReset_Click(object sender, RoutedEventArgs e) => SetHome(null);

    void SetHome(List<string>? keys)
    {
        _menu.Home = keys;
        SaveMenu();
        RenderHome();
    }

    void RenderHome()
    {
        var keys = HomeKeys();
        var all = HomeChoices();
        BtnHomeEdit.Content = _homeEditing ? "✔ จัดเสร็จแล้ว" : "✏ ปรับการ์ด";
        BtnHomeReset.Visibility = _homeEditing ? Visibility.Visible : Visibility.Collapsed;
        BoxHomeHidden.Visibility = _homeEditing && keys.Count < all.Length ? Visibility.Visible : Visibility.Collapsed;
        TxtHomeEmpty.Visibility = keys.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        WrapHome.Children.Clear();
        foreach (var key in keys)
        {
            var d = all.First(x => x.Key == key);
            var icon = new TextBlock { Text = d.Icon, FontSize = 28, HorizontalAlignment = HorizontalAlignment.Left };
            icon.SetResourceReference(TextBlock.ForegroundProperty, d.Color);
            var body = new StackPanel();
            body.Children.Add(icon);
            body.Children.Add(new TextBlock { Text = d.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            var where = new TextBlock { Text = d.Pan != null ? "ตั้งค่า" : _groups.First(g => g.Items.Contains(d)).Name, FontSize = 12.5 };
            where.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            body.Children.Add(where);

            if (_homeEditing)
            {
                var tools = new UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
                Tool("◀", $"เลื่อน {d.Title} ไปก่อน", keys[0] != key, () => { MenuPrefs.Move(keys, key, -1); SetHome(keys); });
                Tool("▶", $"เลื่อน {d.Title} ไปหลัง", keys[^1] != key, () => { MenuPrefs.Move(keys, key, 1); SetHome(keys); });
                Tool("✕", $"ซ่อนการ์ด {d.Title}", true, () => { keys.Remove(key); SetHome(keys); });
                body.Children.Add(tools);
                var card = new Border { Child = body, Width = 190, Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 12, 12) };
                WrapHome.Children.Add(card);

                void Tool(string text, string say, bool on, Action click)
                {
                    var b = new Button { Content = text, IsEnabled = on, Style = (Style)FindResource("Btn2"), Padding = default, MinHeight = 30, Margin = new Thickness(0, 0, 4, 0), ToolTip = say };
                    AutomationProperties.SetName(b, say);
                    b.Click += (_, _) => click();
                    tools.Children.Add(b);
                }
            }
            else
            {
                var b = new Button { Content = body, Style = (Style)FindResource("HomeCard") };
                AutomationProperties.SetName(b, d.Title);
                b.Click += (_, _) => Go(d);
                WrapHome.Children.Add(b);
            }
        }

        WrapHomeHidden.Children.Clear();
        foreach (var d in all.Where(x => !keys.Contains(x.Key)))
        {
            var add = new Button { Content = "＋ " + (d.Pan != null ? "ตั้งค่า › " : "") + d.Title, Style = (Style)FindResource("Btn2"), Margin = new Thickness(0, 0, 8, 8) };
            add.Click += (_, _) => { keys.Add(d.Key); SetHome(keys); };
            WrapHomeHidden.Children.Add(add);
        }
    }
}
