using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>แท็บสเตตัส แท็บสกิล และแท็บรูน</summary>
public partial class MainWindow
{
    BuildSnapshot? _build;
    RuneSnapshot? _runes;

    /// <summary>แผนของตัวที่อ่านล่าสุด · อ่านอย่างเดียว จะแก้ให้ใช้ EditPlan</summary>
    BuildPlan Plan => _build?.Character is { } who && _settings.BuildPlans.TryGetValue(who, out var p) ? p : new();

    /// <summary>แก้แผนแล้วบันทึกทันที · แก้บนสำเนาแล้วสลับทั้งก้อน เพราะ engine อ่านแผนอยู่อีกเธรด</summary>
    void EditPlan(Action<BuildPlan> edit)
    {
        if (_build?.Character is not { } who) return;
        var p = JsonSerializer.Deserialize<BuildPlan>(JsonSerializer.Serialize(Plan))!;
        edit(p);
        _settings.BuildPlans = new(_settings.BuildPlans) { [who] = p };
        _settings.Save(SettingsPath);
        RenderBuild();
    }

    static void Shift<T>(List<T> list, int i, int by) { int to = i + by; if (to >= 0 && to < list.Count) (list[i], list[to]) = (list[to], list[i]); }

    async void BuildRead_Click(object sender, RoutedEventArgs e) => await BuildAsync(new BuildCmd(), "กำลังอ่านสเตตัสและสกิล...");

    async Task BuildAsync(BuildCmd cmd, string doing)
    {
        var say = Tabs.SelectedItem == TabStat ? TxtStatState : TxtSkillState;
        // แผนเป็นของตัวที่อ่านไว้: เปลี่ยนตัวในเกมแล้วต้องอ่านใหม่ก่อน ไม่เอาแผนตัวอื่นไปกด
        var who = _build?.Character;
        var b = await AskGameAsync(say, doing, async (game, ct) =>
        {
            if (cmd.Plan != null) { var now = await game.ExecuteAsync(new BuildCmd(), ct); if (Must(now, now.Build).Now.Character != who) return now.Build! with { Note = "ในเกมเป็นตัวละครอื่น · อ่านค่าของตัวนี้ให้ใหม่แล้ว ยังไม่ได้กดอะไร" }; }
            var r = await game.ExecuteAsync(cmd, ct);
            if (r.Build is { } got) await LoadIconsAsync(game, [.. got.Now.IconKeys], ct);
            return Must(r, r.Build);
        });
        if (b == null) return;
        if (_log != null && b.Done.Count > 0) Engine.NoteBuild(_log, b, auto: false);
        TakeBuild(b, cmd.Plan != null);
    }

    void TakeBuild(BuildResult b, bool raised = true)
    {
        _build = b.Now;
        var said = $"อ่านล่าสุด {b.Now.AtUtc.ToLocalTime():HH:mm}" + (b.Done.Count > 0 ? " · " + string.Join(" · ", b.Done) : raised && b.Note == null ? " · ยังไม่มีอะไรให้อัปตามที่ตั้งไว้" : "") + (b.Note != null ? " · " + b.Note : "");
        TxtStatState.Text = TxtSkillState.Text = said;
        RenderBuild();
    }

    /// <summary>เปลี่ยนตัวละคร: ของตัวก่อนไม่ใช่ของตัวนี้</summary>
    void ForgetPages()
    {
        _daily = null; _build = null; _runes = null; _artRead = null;
        TxtDailyState.Text = TxtStatState.Text = TxtSkillState.Text = TxtRuneState.Text = "";
        RenderDaily(); RenderBuild(); RenderRunes();
    }

    void RenderBuild() { RenderStats(); RenderSkills(); }

    void RenderStats()
    {
        PnlStat.Children.Clear();
        if (_build is not { } b)
        {
            PnlStat.Children.Add(CardOf(Lines(("ยังไม่ได้อ่านสเตตัส", "Ink", 17), ("เข้าเกมแล้วกด \"อ่านจากเกม\" จะเห็นแต้มที่เหลือ เพดาน และตั้งลำดับที่จะอัปได้", "Muted", 14))));
            return;
        }
        var plan = Plan;
        var cap = b.StatCap is { } c ? $"{c:0.#}" : "อ่านไม่ได้";

        var top = new StackPanel();
        top.Children.Add(Lines(($"{b.Character} · {b.Job} Lv {b.Level}", "Ink", 17), ($"แต้มสเตตัสเหลือ {b.StatLeft:N0} · เพดานตอนนี้ {cap} (ขึ้นตามเลเวล)", b.StatLeft > 0 ? "GoodText" : "Muted", 14)));
        var auto = SwitchOf("อัปสเตตัสเองตามลำดับ", plan.StatAuto, on => EditPlan(p => p.StatAuto = on));
        auto.Margin = new Thickness(0, 10, 0, 2);
        top.Children.Add(auto);
        top.Children.Add(Text("ทำงานตอนฟาร์ม ทันทีที่เลเวลขึ้น · อัปตัวแรกจนชนเพดานแล้วค่อยไปตัวถัดไป ไม่อัปเกินเพดาน · แต้มที่ลงแล้วเอาคืนฟรีไม่ได้", "Muted", 13));
        PnlStat.Children.Add(CardOf(top));

        var order = new StackPanel();
        order.Children.Add(Lines(("ลำดับที่จะอัป", "Ink", 16), (plan.StatOrder.Count == 0 ? "ยังไม่ได้เลือก · กดเพิ่มจากรายการด้านล่าง" : "", "Muted", 13.5)));
        var next = plan.NextStat(b);
        for (int i = 0; i < plan.StatOrder.Count; i++)
        {
            int at = i;
            if (b.Stats.FirstOrDefault(s => s.Id == plan.StatOrder[at]) is not { } s) continue;
            bool full = BuildPlan.AtCap(b, s);
            var state = b.StatCap == null ? "อ่านเพดานไม่ได้ · ยังไม่อัป" : s.Base >= BuildPlan.StatMax ? "เต็ม 99 แล้ว" : full ? "ชนเพดานแล้ว" : s == next ? $"อัปต่อไป · ใช้ {s.Cost} แต้ม" : $"อีก 1 ใช้ {s.Cost} แต้ม";
            var name = s.Id.ToUpperInvariant();
            order.Children.Add(LineRow(Lines(($"{i + 1}. {name} {s.Name}", "Ink", 14.5), ($"ลงเอง {s.Base} · รวมของสวมใส่ {s.Total:0.#} / {cap} · {state}", s == next ? "GoodText" : "Muted", 13)),
                SmallButton("▲", "เลื่อน " + name + " ขึ้น", () => EditPlan(p => Shift(p.StatOrder, at, -1)), at > 0),
                SmallButton("▼", "เลื่อน " + name + " ลง", () => EditPlan(p => Shift(p.StatOrder, at, 1)), at < plan.StatOrder.Count - 1),
                SmallButton("✕", "เอา " + name + " ออก", () => EditPlan(p => p.StatOrder.RemoveAt(at)))));
        }
        var go = SmallButton("อัปตามลำดับนี้ตอนนี้", "อัปตามลำดับนี้ตอนนี้", async () => await BuildAsync(new BuildCmd(Plan, Stats: true), "กำลังอัปสเตตัส..."), next != null);
        go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 12, 0, 0);
        order.Children.Add(go);
        PnlStat.Children.Add(CardOf(order));

        var rest = b.Stats.Where(s => !plan.StatOrder.Contains(s.Id)).ToList();
        if (rest.Count == 0) return;
        var others = new StackPanel();
        others.Children.Add(Lines(("ไม่อัป", "Ink", 16)));
        foreach (var s in rest)
            others.Children.Add(LineRow(Lines(($"{s.Id.ToUpperInvariant()} {s.Name}", "Ink", 14.5), ($"ลงเอง {s.Base} · รวมของสวมใส่ {s.Total:0.#} / {cap}", "Muted", 13)),
                SmallButton("+ เพิ่มในลำดับ", "เพิ่ม " + s.Id.ToUpperInvariant() + " ในลำดับ", () => EditPlan(p => p.StatOrder.Add(s.Id)))));
        PnlStat.Children.Add(CardOf(others));
    }

    string? _skillClass;

    Image? PicOf(string? key, double size) => key != null && IconOf(key) is { } img
        ? new Image { Source = img, Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center } : null;

    /// <summary>รูปนำหน้าข้อความ · ยังไม่มีรูป = เว้นที่ไว้ แถวจะได้ตรงกัน</summary>
    DockPanel WithIcon(string key, double size, StackPanel text)
    {
        var box = new Border { Width = size, Height = size, Margin = new Thickness(0, 2, 12, 2), VerticalAlignment = VerticalAlignment.Top, Child = PicOf(key, size) };
        DockPanel.SetDock(box, Dock.Left);
        var row = new DockPanel();
        row.Children.Add(box); row.Children.Add(text);
        return row;
    }

    void RenderSkills()
    {
        PnlSkill.Children.Clear();
        if (_build is not { } b)
        {
            PnlSkill.Children.Add(CardOf(Lines(("ยังไม่ได้อ่านสกิล", "Ink", 17), ("เข้าเกมแล้วกด \"อ่านจากเกม\" จะเห็นสกิลทั้งหมด ตั้งคิวที่จะอัป และเลือกรูนที่จะใส่ได้", "Muted", 14))));
            return;
        }
        var plan = Plan;
        var top = new StackPanel();
        top.Children.Add(Lines(($"{b.Character} · {b.Job} เลเวลอาชีพ {b.JobLevel}", "Ink", 17), ($"แต้มสกิลเหลือ {b.SkillLeft:N0} · รูนในถุง {b.Runes.Count:N0} เม็ด", b.SkillLeft > 0 ? "GoodText" : "Muted", 14)));
        var auto = SwitchOf("อัปสกิลเองตามคิว", plan.SkillAuto, on => EditPlan(p => p.SkillAuto = on));
        auto.Margin = new Thickness(0, 10, 0, 2);
        top.Children.Add(auto);
        top.Children.Add(Text("ทำงานตอนฟาร์ม ทันทีที่เลเวลอาชีพขึ้น · อัปตัวแรกจนถึงเลเวลที่ตั้ง แล้วค่อยไปตัวถัดไป", "Muted", 13));
        var runeAuto = SwitchOf("ใส่รูนที่เลือกไว้ให้เอง", plan.RuneAuto, on => EditPlan(p => p.RuneAuto = on));
        runeAuto.Margin = new Thickness(0, 10, 0, 2);
        top.Children.Add(runeAuto);
        top.Children.Add(Text("ใส่เฉพาะช่องที่เปิดแล้วและยังว่าง · ใช้ขั้นสูงสุดที่มีในถุง · ไม่ถอดรูนเดิมเอง · จะเปลี่ยนรูนที่ใส่อยู่ต้องกดปุ่มเปลี่ยนรูนแล้วยืนยันค่าถอด", "Muted", 13));
        PnlSkill.Children.Add(CardOf(top));

        var queue = new StackPanel();
        queue.Children.Add(Lines(("คิวที่จะอัป", "Ink", 16), (plan.SkillQueue.Count == 0 ? "ยังไม่ได้เลือก · กดเพิ่มจากสกิลด้านล่าง" : "", "Muted", 13.5)));
        var next = plan.NextSkill(b);
        for (int i = 0; i < plan.SkillQueue.Count; i++)
        {
            int at = i;
            var g = plan.SkillQueue[at];
            var s = b.Skill(g.Id);
            int max = s?.Max ?? g.Level, now = s?.Level ?? 0;
            var state = s == null ? "อาชีพตอนนี้ไม่มีสกิลนี้" : now >= g.Level ? "ครบแล้ว" : !b.Met(s) ? "รอ " + NeedText(b, s) : s == next ? "อัปต่อไป" : "รอคิว";
            queue.Children.Add(LineRow(WithIcon("skill:" + g.Id, 36, Lines(($"{i + 1}. {g.Name}", "Ink", 14.5), ($"ตอนนี้ Lv {now} → ตั้งไว้ Lv {g.Level} (สูงสุด {max}) · {state}", s == next && s != null || now >= g.Level ? "GoodText" : "Muted", 13))),
                SmallButton("−", "ลดเลเวลที่ตั้งของ " + g.Name, () => EditPlan(p => p.SkillQueue[at].Level--), g.Level > 1),
                SmallButton("+", "เพิ่มเลเวลที่ตั้งของ " + g.Name, () => EditPlan(p => p.SkillQueue[at].Level++), g.Level < max),
                SmallButton("▲", "เลื่อน " + g.Name + " ขึ้น", () => EditPlan(p => Shift(p.SkillQueue, at, -1)), at > 0),
                SmallButton("▼", "เลื่อน " + g.Name + " ลง", () => EditPlan(p => Shift(p.SkillQueue, at, 1)), at < plan.SkillQueue.Count - 1),
                SmallButton("✕", "เอา " + g.Name + " ออก", () => EditPlan(p => p.SkillQueue.RemoveAt(at)))));
        }
        var acts = new WrapPanel { Margin = new Thickness(-4, 12, 0, 0) };
        acts.Children.Add(SmallButton("อัปตามคิวนี้ตอนนี้", "อัปตามคิวนี้ตอนนี้", async () => await BuildAsync(new BuildCmd(Plan, Skills: true), "กำลังอัปสกิล..."), next != null));
        acts.Children.Add(SmallButton("ใส่รูนที่เลือกตอนนี้", "ใส่รูนที่เลือกตอนนี้", async () => await BuildAsync(new BuildCmd(Plan, Runes: true), "กำลังใส่รูน..."), plan.NextRune(b) != null));
        var swaps = plan.Swaps(b);
        if (swaps.Count > 0) acts.Children.Add(SmallButton($"เปลี่ยนรูนที่ใส่อยู่ {swaps.Count} ช่อง (−{swaps.Sum(x => x.Cost):N0} เหรียญ)", "ถอดรูนเดิมแล้วใส่รูนที่เลือก", async () => await SwapRunesAsync(b, swaps)));
        queue.Children.Add(acts);
        PnlSkill.Children.Add(CardOf(queue));

        var classes = b.Classes;
        if (classes.All(g => g.Key != _skillClass)) _skillClass = null;
        if (classes.Count > 1)
        {
            var tabs = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
            foreach (var name in classes.Select(g => (string?)g.Key).Prepend(null))
            {
                var tab = new RadioButton { Content = name == null ? $"ทุกคลาส ({b.Skills.Count})" : $"{name} ({classes.First(g => g.Key == name).Count()})", GroupName = "SkillClass", IsChecked = name == _skillClass, Classes = { "chipbtn" } };
                tab.Click += (_, _) => { _skillClass = name; RenderSkills(); };
                tabs.Children.Add(tab);
            }
            PnlSkill.Children.Add(tabs);
        }
        foreach (var group in classes.Where(g => _skillClass == null || g.Key == _skillClass))
        {
            var body = new StackPanel();
            body.Children.Add(Lines((group.Key, "Ink", 18), ($"เรียนแล้ว {group.Count(s => s.Level > 0)} จาก {group.Count()} สกิล · ลงไป {group.Sum(s => s.Level):N0} แต้ม", "Muted", 13)));
            foreach (var s in group)
            {
                var info = Lines((s.Name, "Ink", 14.5), ($"Lv {s.Level} / {s.Max}" + (b.Met(s) ? "" : " · ต้องมี " + NeedText(b, s)), "Muted", 13));
                if (s.Slots.Count > 0) info.Children.Add(RunePickers(b, plan, s));
                var left = WithIcon(s.IconKey, 44, info);
                bool queued = plan.SkillQueue.Any(g => g.Id == s.Id);
                body.Children.Add(LineRow(left, s.Level >= s.Max ? Text("เต็มแล้ว", "GoodText", 13) : queued ? Text("อยู่ในคิว", "Muted", 13)
                    : SmallButton("+ เพิ่มในคิว", "เพิ่ม " + s.Name + " ในคิว", () => EditPlan(p => p.AddSkill(b, s.Id, s.Max)))));
            }
            PnlSkill.Children.Add(CardOf(body));
        }
    }

    static string NeedText(BuildSnapshot b, BuildSkill s) => string.Join(s.AnyNeed ? " หรือ " : " และ ", s.Needs.Select(n => $"{b.Skill(n.Id)?.Name ?? n.Id} Lv {n.Level}"));

    /// <summary>ถอดรูนเสียเหรียญ: บอกทุกช่องกับยอดรวม แล้วให้กดยืนยันก่อนทุกครั้ง</summary>
    async Task SwapRunesAsync(BuildSnapshot b, List<RuneSwap> swaps)
    {
        double cost = swaps.Sum(x => x.Cost);
        var body = string.Join("\n", swaps.Select(x => $"• {x.SkillName} ช่อง {x.Slot + 1}: {x.Old} → {x.Piece.Name} (ค่าถอด {x.Cost:N0})"))
            + $"\n\nเสียค่าถอดรวม {cost:N0} เหรียญ" + (b.Coins is { } have ? $" · ตอนอ่านล่าสุดมี {have:N0}" : "") + "\nรูนที่ถอดกลับเข้าถุงรูน";
        if (b.Coins < cost) { AppDialog.Show(this, body + "\n\nเหรียญไม่พอ", "เปลี่ยนรูน", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (AppDialog.Show(this, body, "ถอดรูนเดิมแล้วใส่ใหม่", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await BuildAsync(new BuildCmd(Plan, Swaps: swaps), "กำลังเปลี่ยนรูน...");
    }

    WrapPanel RunePickers(BuildSnapshot b, BuildPlan plan, BuildSkill s)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < s.Slots.Count; i++)
        {
            int slot = i;
            var it = s.Slots[slot];
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4) };
            var label = Text($"ช่อง {slot + 1}" + (it.Rune != null ? $": {it.Rune}" : s.Level < it.Need ? $" (เปิดที่ Lv {it.Need})" : ""), it.Rune != null ? "GoodText" : "Muted", 13);
            label.VerticalAlignment = VerticalAlignment.Center;
            var wish = plan.Runes.FirstOrDefault(w => w.Skill == s.Id && w.Slot == slot);
            if (PicOf(it.IconKey ?? (wish != null ? RunePiece.KeyOf(wish.Kind, 1) : null), 24) is { } pic) { pic.Margin = new Thickness(0, 0, 6, 0); if (it.Rune == null) pic.Opacity = 0.55; line.Children.Add(pic); }
            line.Children.Add(label);
            {
                var kinds = b.Kinds.Where(k => s.Fits.Contains(k.Id)).ToList();
                var box = new ComboBox { Width = 190, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Avalonia.Automation.AutomationProperties.SetName(box, $"รูนที่จะใส่ใน {s.Name} ช่อง {slot + 1}");
                box.Items.Add(it.Rune != null ? "ใช้รูนเดิม" : "ไม่ใส่");
                foreach (var k in kinds) box.Items.Add($"{k.Name} (มี {b.Runes.Count(r => r.Kind == k.Id)})");
                box.SelectedIndex = 1 + kinds.FindIndex(k => plan.Runes.Any(w => w.Skill == s.Id && w.Slot == slot && w.Kind == k.Id));
                box.SelectionChanged += (_, _) =>
                {
                    int pick = box.SelectedIndex - 1;
                    EditPlan(p =>
                    {
                        p.Runes.RemoveAll(w => w.Skill == s.Id && w.Slot == slot);
                        if (pick >= 0) p.Runes.Add(new() { Skill = s.Id, SkillName = s.Name, Slot = slot, Kind = kinds[pick].Id, KindName = kinds[pick].Name });
                    });
                };
                line.Children.Add(box);
            }
            wrap.Children.Add(line);
        }
        return wrap;
    }

    // ---------- รูน ----------

    async void RuneRead_Click(object sender, RoutedEventArgs e)
    {
        var got = await AskGameAsync(TxtRuneState, "กำลังอ่านรูนและราคาตลาดกลาง...", async (game, ct) =>
        {
            var r = await game.ReadRunesAsync(ct);
            if (r != null) await LoadIconsAsync(game, [.. r.IconKeys], ct);
            return r;
        });
        if (got == null) return;
        _runes = got;
        TxtRuneState.Text = $"อ่านล่าสุด {got.AtUtc.ToLocalTime():HH:mm}";
        RenderRunes();
    }

    bool _runeWorn;

    void RenderRunes()
    {
        PnlRune.Children.Clear();
        if (_runes is not { } r)
        {
            PnlRune.Children.Add(CardOf(Lines(("ยังไม่ได้อ่านรูน", "Ink", 17), ("เข้าเกมแล้วกด \"อ่านรูนและราคา\" จะเห็นกล่องรูนที่ยังไม่เปิด รูนที่มี และราคาในตลาดกลาง", "Muted", 14))));
            return;
        }
        var tabs = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var worn in new[] { false, true })
        {
            var tab = new RadioButton { Content = worn ? $"รูนที่ใส่อยู่ ({r.Worn?.Count ?? 0})" : $"รูนที่มี ({r.Pieces.Count})", GroupName = "RuneView", IsChecked = worn == _runeWorn, Classes = { "chipbtn" } };
            tab.Click += (_, _) => { _runeWorn = worn; RenderRunes(); };
            tabs.Children.Add(tab);
        }
        PnlRune.Children.Add(tabs);
        if (_runeWorn) { RenderWornRunes(r); return; }
        PnlRune.Children.Add(CardOf(Lines(($"มูลค่าประมาณ {r.Worth:N0} เหรียญ", "Ink", 19),
            ($"กล่องรูน {r.Boxes.Sum(b => b.Total):N0} กล่อง · รูนในถุง {r.Pieces.Count:N0}" + (r.Cap > 0 ? $" / {r.Cap:N0}" : "") + " เม็ด", "Ink", 14),
            ("คิดจากราคากลางที่ขายได้จริง 7 วัน ไม่มีคนซื้อใช้ราคาถูกสุดที่วางอยู่ · ไม่นับรูนที่ผูกตัว · รูนชื่อเดียวกันราคาต่างกันได้ตามค่าที่สุ่มได้", "Muted", 13))));

        var boxes = new StackPanel();
        boxes.Children.Add(Lines(("กล่องที่ยังไม่ได้เปิด", "Ink", 16)));
        foreach (var b in r.Boxes)
            boxes.Children.Add(PriceRow(b.MarketKey, b.Name, b.Total > 0 ? $"ในตัว {b.Bag:N0} · ในคลัง {b.Store:N0}" : "ไม่มี", b.Total, r));
        PnlRune.Children.Add(CardOf(boxes));

        var list = new StackPanel();
        list.Children.Add(Lines(("รูนที่มี", "Ink", 16), (r.Pieces.Count == 0 ? "ไม่มีรูนในถุง" : "", "Muted", 13.5)));
        foreach (var g in r.Groups)
        {
            var row = PriceRow(g.Key, g.Name, $"{g.Count:N0} เม็ด" + (g.Bound > 0 ? $" · ผูกตัว {g.Bound:N0} เม็ด ขายไม่ได้" : ""), g.Count - g.Bound, r, g.Pieces[0]);
            ToolTip.SetTip(row, string.Join("\n", g.Pieces.Take(12).Select(p => string.Join(" · ", new[] { p.Words, p.Grade, p.Bound ? "ผูกตัว" : "" }.Where(x => x.Length > 0)))));
            list.Children.Add(row);
        }
        PnlRune.Children.Add(CardOf(list));
    }

    /// <summary>รูนที่ใส่อยู่ แยกตามสกิล</summary>
    void RenderWornRunes(RuneSnapshot r)
    {
        if (r.Worn is not { Count: > 0 } worn)
        {
            PnlRune.Children.Add(CardOf(Lines((r.Worn == null ? "อ่านรูนที่ใส่อยู่ไม่ได้" : "ยังไม่ได้ใส่รูน", "Ink", 17), (r.Worn == null ? "กด \"อ่านรูนและราคา\" อีกครั้งตอนอยู่ในเกม" : "เลือกรูนให้แต่ละสกิลได้ในแท็บสกิล", "Muted", 14))));
            return;
        }
        foreach (var g in worn.GroupBy(w => w.Skill))
        {
            var body = new StackPanel();
            body.Children.Add(WithIcon("skill:" + g.Key, 32, Lines((g.First().SkillName, "Ink", 16))));
            foreach (var w in g.OrderBy(w => w.Slot))
                body.Children.Add(LineRow(WithIcon(w.Piece.MarketKey, 36, Lines(($"ช่อง {w.Slot + 1} · {w.Piece.Name}", "Ink", 14.5), (RuneHelp.Effect(w.Piece), "GoodText", 13.5), (RuneHelp.About(w.Piece), "Muted", 13)))));
            PnlRune.Children.Add(CardOf(body));
        }
    }

    Border PriceRow(string key, string name, string have, int sellable, RuneSnapshot r, RunePiece? best = null)
    {
        var sold = r.Sold?.GetValueOrDefault(key);
        var ask = r.Asks?.GetValueOrDefault(key);
        var price = r.Price(key);
        var parts = new[] { sold is { Median: > 0 } ? $"ขายได้จริง ~{sold.Median:N0} ({sold.Sales:N0} ครั้งใน 7 วัน)" : "7 วันยังไม่มีคนซื้อ", ask is { Cheapest: > 0 } ? $"ถูกสุดที่วางอยู่ {ask.Cheapest:N0}" : "ไม่มีคนวางขาย" };
        var left = WithIcon(key, 36, Lines((name, "Ink", 14.5), (best == null ? "" : RuneHelp.Effect(best), "GoodText", 13.5), (best == null ? "" : RuneHelp.About(best), "Muted", 13), (have, "Muted", 13), (r.Sold == null && r.Asks == null ? "อ่านราคาตลาดไม่ได้" : string.Join(" · ", parts), "Muted", 12.5)));
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var one = Text(price is { } v ? $"{v:N0}" : "ไม่มีราคา", price != null ? "Ink" : "Muted", 15, data: true, weight: FontWeight.SemiBold);
        one.TextAlignment = TextAlignment.Right;
        side.Children.Add(one);
        if (price is { } each && sellable > 1) { var all = Text($"รวม {each * sellable:N0}", "Muted", 12.5); all.TextAlignment = TextAlignment.Right; side.Children.Add(all); }
        return LineRow(left, side);
    }

    // ---------- อันดับล่าบอส ----------

    void BossRank_Click(object sender, RoutedEventArgs e)
    {
        var w = new RankWindow((say, job) => AskGameAsync(say, "กำลังอ่านอันดับจากเกม...", (game, ct) => game.ReadBossRankAsync(job, ct)));
        w.Show(this);
    }
}
