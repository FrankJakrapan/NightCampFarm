using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บ "ปาร์ตี้": อ่านสถานะจากหน้า P ของเกม และให้หัวตี้ปรับกติกา จัดการสมาชิก หรือชวนเพื่อนจากในแอปได้ทันที</summary>
public partial class MainWindow
{
    PartySnapshot? _partySnap;
    bool _partyBusy, _partyUi;
    string _partyCandMode = "all";

    async void PartyRead_Click(object sender, RoutedEventArgs e) => await ReadPartyTabAsync();

    async Task ReadPartyTabAsync(string? note = null)
    {
        if (_partyBusy) return;
        _partyBusy = true;
        BtnPartyRead.IsEnabled = false;
        TxtPartyState.Text = note ?? (Farming ? "กำลังอ่านข้อมูลปาร์ตี้จากเกม (รอแอปทำขั้นที่ค้างอยู่ให้จบก่อน)..." : "กำลังอ่านข้อมูลปาร์ตี้จากเกม...");
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            PartySnapshot? got = null;
            bool up = await WithGameAsync(async (game, ct) => got = await game.ReadPartyAsync(ct), limit.Token);
            if (!up) { TxtPartyState.Text = NoGame; return; }
            if (got == null) { TxtPartyState.Text = "ยังอ่านหน้าปาร์ตี้ไม่ได้ (อาจยังไม่ได้เข้าตัวละคร)"; return; }
            _partySnap = got;
            RenderParty(note);
        }
        catch (Exception ex) { TxtPartyState.Text = "อ่านข้อมูลปาร์ตี้ไม่สำเร็จ: " + ex.Message; }
        finally
        {
            _partyBusy = false;
            BtnPartyRead.IsEnabled = true;
        }
    }

    void RenderParty(string? note = null)
    {
        if (_partySnap is not { } p) return;
        var syncTag = _settings.PartySync switch
        {
            PartySyncMode.Leader => " · Sync: 👑 จอหัวตี้",
            PartySyncMode.Follower => " · Sync: 🐾 จอลูกตี้",
            _ => "",
        };
        if (!p.InParty)
        {
            TxtPartyTitle.Text = $"{p.SelfName} · ยังไม่อยู่ในปาร์ตี้";
            TxtPartyState.Text = note ?? $"ออนไลน์: {(p.Online ? "พร้อมชวน/สร้างปาร์ตี้" : "ออฟไลน์")}{syncTag} · อ่านเมื่อ {DateTime.Now:HH:mm:ss}";
        }
        else
        {
            var leader = p.Members.FirstOrDefault(m => m.IsLeader)?.Name ?? "-";
            var role = p.IsLeader ? "👑 คุณเป็นหัวตี้" : $"🐾 ลูกตี้ (หัวตี้: {leader})";
            TxtPartyTitle.Text = $"ปาร์ตี้ {p.Members.Count}/5 · {role}";
            TxtPartyState.Text = note ?? $"ของดรอป: {PartyRules.LootLabel(p.Loot)} · EXP: {PartyRules.ExpLabel(p.Exp)} · ออโต้: {PartyRules.GroupLabel(p.Group)}{syncTag} · อ่านเมื่อ {DateTime.Now:HH:mm:ss}";
        }

        if (p.Incoming is { } inc)
        {
            TxtPartyIncoming.Text = $"📩 {inc.Summary}";
            BdPartyIncoming.Visibility = Visibility.Visible;
        }
        else BdPartyIncoming.Visibility = Visibility.Collapsed;

        bool canEditRules = p.InParty && p.IsLeader;
        _partyUi = true;
        try
        {
            PickChip(ChipPartyLoot, p.Loot);
            PickChip(ChipPartyExp, p.Exp);
            PickChip(ChipPartyGrp, p.Group);
            PickChip(ChipPartyWait, p.WaitSeconds.ToString());
        }
        finally { _partyUi = false; }

        SetChipGroupEnabled(ChipPartyLoot, canEditRules);
        SetChipGroupEnabled(ChipPartyExp, canEditRules);
        SetChipGroupEnabled(ChipPartyGrp, canEditRules);
        SetChipGroupEnabled(ChipPartyWait, canEditRules);
        TxtPartyRuleBadge.Text = !p.InParty ? "ยังไม่อยู่ในตี้" : p.IsLeader ? "ปรับได้ (หัวตี้)" : "ดูอย่างเดียว (ไม่ใช่หัวตี้)";
        TxtPartyRuleHint.Text = !p.InParty
            ? "ชวนคนเข้าตี้ทางขวาเพื่อตั้งปาร์ตี้ก่อน จึงจะปรับกติกาได้"
            : p.IsLeader
                ? "หัวตี้สามารถกดสลับกติกาได้ทันทีจากในแอป มีผลในเกมทันที"
                : "หัวตี้เท่านั้นที่แก้กติกาได้ · กด 🔃 อ่านข้อมูลปาร์ตี้ เพื่ออัปเดตล่าสุด";
        if (!string.IsNullOrWhiteSpace(p.EvenWhy))
        {
            TxtPartyEvenWarn.Text = "⚠ แบ่งเท่ากัน: " + p.EvenWhy;
            TxtPartyEvenWarn.Visibility = Visibility.Visible;
        }
        else TxtPartyEvenWarn.Visibility = Visibility.Collapsed;

        TxtPartyMembersHead.Text = $"👥  สมาชิกในปาร์ตี้ ({p.Members.Count}/5)";
        BtnPartyLeave.Visibility = p.InParty ? Visibility.Visible : Visibility.Collapsed;
        PnlPartyMembers.Children.Clear();
        foreach (var m in p.Members) PnlPartyMembers.Children.Add(PartyMemberRow(m, p));

        RenderPartyCandidates();

        PnlPartyLog.Children.Clear();
        if (p.RecentLogs.Count == 0)
            PnlPartyLog.Children.Add(new TextBlock { Text = "ยังไม่มีข้อความปาร์ตี้ในรอบนี้", Style = (Style)FindResource("Label") });
        else
            foreach (var line in p.RecentLogs)
                PnlPartyLog.Children.Add(new TextBlock { Text = "• " + line, Style = (Style)FindResource("Label"), Margin = new Thickness(0, 0, 0, 4) });
    }

    static void SetChipGroupEnabled(WrapPanel panel, bool enabled)
    {
        foreach (var rb in panel.Children.OfType<RadioButton>())
            rb.IsEnabled = enabled;
    }

    FrameworkElement PartyMemberRow(PartyMemberInfo m, PartySnapshot snap)
    {
        var row = new Border
        {
            Style = (Style)FindResource("Card"),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 6),
        };
        var dp = new DockPanel();
        var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(acts, Dock.Right);

        if (!m.IsMe && m.Online)
        {
            var go = new Button { Content = "พาไปหา", Style = (Style)FindResource("Btn2"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0) };
            go.Click += (_, _) => _ = RunPartyActionAsync("goto", m.Peer, m.Name);
            acts.Children.Add(go);
        }
        if (snap.InParty && snap.IsLeader && !m.IsMe)
        {
            var lead = new Button { Content = "👑 ให้เป็นหัวตี้", Style = (Style)FindResource("Btn2"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0) };
            lead.Click += (_, _) =>
            {
                if (AppDialog.Show(this, $"โอนหัวตี้ให้ {m.Name} ใช่ไหม?", "โอนหัวตี้", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    _ = RunPartyActionAsync("lead", m.Peer, m.Name);
            };
            acts.Children.Add(lead);

            var kick = new Button { Content = "เตะ", Style = (Style)FindResource("Btn2"), Padding = new Thickness(8, 3, 8, 3) };
            kick.Click += (_, _) =>
            {
                if (AppDialog.Show(this, $"เอา {m.Name} ออกจากปาร์ตี้ใช่ไหม?", "เตะออกจากปาร์ตี้", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    _ = RunPartyActionAsync("kick", m.Peer, m.Name);
            };
            acts.Children.Add(kick);
        }
        dp.Children.Add(acts);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = (m.IsLeader ? "👑 " : "") + m.Name + (m.IsMe ? " (คุณ)" : "");
        var status = !m.Online ? "ออฟไลน์" : m.Dead ? "หมดแรง" : $"HP {m.HpPct}%";
        info.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = (Brush)FindResource("Ink") });
        info.Children.Add(new TextBlock
        {
            Text = $"Lv {m.Level} · {m.JobName} · {(string.IsNullOrWhiteSpace(m.MapName) ? "-" : m.MapName)} · {status}",
            Style = (Style)FindResource("Label"),
            FontSize = 13,
            Margin = new Thickness(0, 2, 0, 0),
        });
        dp.Children.Add(info);
        row.Child = dp;
        return row;
    }

    void RenderPartyCandidates()
    {
        if (PnlPartyCandidates == null || _partySnap is not { } p) return;
        PnlPartyCandidates.Children.Clear();
        bool onlineOnly = CbPartyOnlineOnly?.IsChecked == true;
        var q = (TbPartyFind?.Text ?? "").Trim();
        var list = p.Candidates.Where(c =>
            (!onlineOnly || c.Online)
            && (_partyCandMode != "friend" || c.IsFriend)
            && (_partyCandMode != "map" || c.InSameMap)
            && (q.Length == 0 || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.MapName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Take(40)
            .ToList();
        TxtPartyCandCount.Text = $"แสดง {list.Count} คน";
        if (list.Count == 0)
        {
            PnlPartyCandidates.Children.Add(new TextBlock
            {
                Text = "ไม่พบรายชื่อที่ตรงกับตัวกรอง (ลองปิด \"เฉพาะออนไลน์\" หรือกด 🔃 อ่านข้อมูลปาร์ตี้ ใหม่)",
                Style = (Style)FindResource("Label"),
            });
            return;
        }
        foreach (var c in list) PnlPartyCandidates.Children.Add(PartyCandidateRow(c));
    }

    FrameworkElement PartyCandidateRow(PartyCandidateInfo c)
    {
        var row = new Border
        {
            Style = (Style)FindResource("Card"),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 6),
        };
        var dp = new DockPanel();
        var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(acts, Dock.Right);

        if (c.IsFriend && c.Online)
        {
            var go = new Button { Content = "พาไปหา", Style = (Style)FindResource("Btn2"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0) };
            go.Click += (_, _) => _ = RunPartyActionAsync("goto", c.Id, c.Name);
            acts.Children.Add(go);
        }
        var inv = new Button
        {
            Content = c.CanInvite ? c.ActionLabel : (c.DisabledReason ?? "ชวนไม่ได้"),
            Style = c.CanInvite ? (Style)FindResource("Btn") : (Style)FindResource("Btn2"),
            IsEnabled = c.CanInvite,
            Padding = new Thickness(10, 4, 10, 4),
        };
        if (c.CanInvite)
        {
            var actKind = c.ActionKind == "request" ? "request" : "invite";
            inv.Click += (_, _) => _ = RunPartyActionAsync(actKind, c.Id, c.Name);
        }
        acts.Children.Add(inv);
        dp.Children.Add(acts);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = (c.IsFriend ? "⭐ " : "") + c.Name + (c.InSameMap ? " · แมปเดียวกัน" : "");
        var sub = c.Online
            ? $"Lv {c.Level} · {c.JobName} · {(string.IsNullOrWhiteSpace(c.MapName) ? "-" : c.MapName)}" + (string.IsNullOrWhiteSpace(c.Channel) ? "" : $" · CH {c.Channel}")
            : "ออฟไลน์";
        info.Children.Add(new TextBlock { Text = head, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("Ink") });
        info.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Label"), FontSize = 12.5, Margin = new Thickness(0, 1, 0, 0) });
        dp.Children.Add(info);
        row.Child = dp;
        return row;
    }

    async void PartyLoot_Click(object sender, RoutedEventArgs e)
    {
        if (_partyUi || _partySnap == null || sender is not RadioButton { Tag: string code }) return;
        await ApplyPartyRulesAsync(code, _partySnap.Exp, _partySnap.Group, _partySnap.WaitSeconds);
    }

    async void PartyExp_Click(object sender, RoutedEventArgs e)
    {
        if (_partyUi || _partySnap == null || sender is not RadioButton { Tag: string code }) return;
        await ApplyPartyRulesAsync(_partySnap.Loot, code, _partySnap.Group, _partySnap.WaitSeconds);
    }

    async void PartyGrp_Click(object sender, RoutedEventArgs e)
    {
        if (_partyUi || _partySnap == null || sender is not RadioButton { Tag: string code }) return;
        await ApplyPartyRulesAsync(_partySnap.Loot, _partySnap.Exp, code, _partySnap.WaitSeconds);
    }

    async void PartyWait_Click(object sender, RoutedEventArgs e)
    {
        if (_partyUi || _partySnap == null || sender is not RadioButton { Tag: string raw } || !int.TryParse(raw, out int sec)) return;
        await ApplyPartyRulesAsync(_partySnap.Loot, _partySnap.Exp, _partySnap.Group, sec);
    }

    async Task ApplyPartyRulesAsync(string loot, string exp, string grp, int waitSec)
    {
        if (_partyBusy) return;
        _partyBusy = true;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            CommandResult? res = null;
            bool up = await WithGameAsync(async (game, ct) => res = await game.SetPartyRulesAsync(loot, exp, grp, waitSec, ct), limit.Token);
            if (!up) { TxtPartyState.Text = NoGame; return; }
            await Task.Delay(250);
            _partyBusy = false;
            await ReadPartyTabAsync(res is { Ok: false } ? $"⚠ {res.Detail}" : "✅ อัปเดตกติกาปาร์ตี้ให้ทั้งตี้แล้ว");
        }
        catch (Exception ex) { TxtPartyState.Text = "เปลี่ยนกติกาไม่สำเร็จ: " + ex.Message; }
        finally { _partyBusy = false; }
    }

    async Task RunPartyActionAsync(string kind, string? targetId, string? targetName)
    {
        if (_partyBusy) return;
        _partyBusy = true;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            CommandResult? res = null;
            bool up = await WithGameAsync(async (game, ct) => res = await game.PartyActionAsync(kind, targetId, targetName, ct), limit.Token);
            if (!up) { TxtPartyState.Text = NoGame; return; }
            await Task.Delay(350);
            _partyBusy = false;
            await ReadPartyTabAsync(res is { Ok: true } ? $"✅ {res.Detail}" : $"⚠ {res?.Detail ?? "ไม่สำเร็จ"}");
        }
        catch (Exception ex) { TxtPartyState.Text = "ทำรายการปาร์ตี้ไม่สำเร็จ: " + ex.Message; }
        finally { _partyBusy = false; }
    }

    void PartyLeave_Click(object sender, RoutedEventArgs e)
    {
        if (AppDialog.Show(this, "ออกจากปาร์ตี้ปัจจุบันใช่ไหม?", "ออกจากปาร์ตี้", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            _ = RunPartyActionAsync("leave", null, null);
    }

    void PartyIncomingAccept_Click(object sender, RoutedEventArgs e) => _ = RunPartyActionAsync("accept", null, null);
    void PartyIncomingReject_Click(object sender, RoutedEventArgs e) => _ = RunPartyActionAsync("reject", null, null);

    void PartyCandFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true, Tag: string mode }) _partyCandMode = mode;
        RenderPartyCandidates();
    }

    void PartyCandFind_Changed(object sender, TextChangedEventArgs e) => RenderPartyCandidates();

    void LoadPartyExtras()
    {
        if (CbPartyAutoRejoin == null) return;
        CbPartyAutoRejoin.IsChecked = _settings.PartyAutoRejoin;
        TbPartyInviteNames.Text = _settings.PartyInviteNames;
        UpdatePartyPresetSummary();

        CbVaultDepositOn.IsChecked = _settings.VaultDepositOn;
        TbVaultTriggerAt.Text = _settings.VaultDepositTriggerAt.ToString();
        TbVaultKeep.Text = _settings.VaultDepositKeep.ToString();
        CbGoldTradeOn.IsChecked = _settings.GoldTradeOn;
        TbGoldTradeTarget.Text = _settings.GoldTradeTargetName;
        TbGoldTradeTriggerAt.Text = _settings.GoldTradeTriggerAt.ToString();
        TbGoldTradeKeep.Text = _settings.GoldTradeKeep.ToString();
        TxtGoldSettingsInfo.Text = "กดบันทึกเพื่อใช้งานทันที";
    }

    void UpdatePartyPresetSummary()
    {
        if (TxtPartyPresetInfo == null) return;
        TxtPartyPresetInfo.Text = $"พรีเซ็ท: {PartyRules.LootLabel(_settings.PartyLootPreset)} · {PartyRules.ExpLabel(_settings.PartyExpPreset)} · {PartyRules.GroupLabel(_settings.PartyGroupPreset)} · รอ {_settings.PartyWaitPreset} วิ";
    }

    void SavePartyPreset_Click(object sender, RoutedEventArgs e)
    {
        _settings.PartyAutoRejoin = CbPartyAutoRejoin.IsChecked == true;
        _settings.PartyInviteNames = TbPartyInviteNames.Text.Trim();
        if (ChipTag(ChipPartyLoot) is { Length: > 0 } loot) _settings.PartyLootPreset = loot;
        if (ChipTag(ChipPartyExp) is { Length: > 0 } exp) _settings.PartyExpPreset = exp;
        if (ChipTag(ChipPartyGrp) is { Length: > 0 } grp) _settings.PartyGroupPreset = grp;
        if (int.TryParse(ChipTag(ChipPartyWait), out int wait) && wait > 0) _settings.PartyWaitPreset = wait;
        _settings.Save(SettingsPath);
        UpdatePartyPresetSummary();
        TxtPartyState.Text = "✅ บันทึกพรีเซ็ทปาร์ตี้ & ชวน/รับอัตโนมัติแล้ว";
    }

    void SaveGoldSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(TbVaultTriggerAt.Text.Replace(",", "").Trim(), out long vt) || vt < 0
            || !long.TryParse(TbVaultKeep.Text.Replace(",", "").Trim(), out long vk) || vk < 0
            || !long.TryParse(TbGoldTradeTriggerAt.Text.Replace(",", "").Trim(), out long gt) || gt < 0
            || !long.TryParse(TbGoldTradeKeep.Text.Replace(",", "").Trim(), out long gk) || gk < 0)
        {
            TxtGoldSettingsInfo.Text = "⚠ กรุณากรอกตัวเลขจำนวนเงินให้ถูกต้อง";
            return;
        }
        _settings.VaultDepositOn = CbVaultDepositOn.IsChecked == true;
        _settings.VaultDepositTriggerAt = vt;
        _settings.VaultDepositKeep = vk;
        _settings.GoldTradeOn = CbGoldTradeOn.IsChecked == true;
        _settings.GoldTradeTargetName = TbGoldTradeTarget.Text.Trim();
        _settings.GoldTradeTriggerAt = gt;
        _settings.GoldTradeKeep = gk;
        _settings.Save(SettingsPath);
        TxtGoldSettingsInfo.Text = "✅ บันทึกตั้งค่าฝากคลัง & เทรดเงินแล้ว";
    }
}
