using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>แท็บจดหมาย: สรุปว่าจดหมายจากอะไรได้อะไร กดรับหรือลบ และตั้งให้รับเองเมื่อใกล้เต็ม</summary>
public partial class MainWindow
{
    MailSnapshot? _mail;
    bool _mailBusy, _mailUi = true;
    /// <summary>open = ยังไม่รับ · done = อ่าน/รับแล้ว · "" = ทั้งหมด</summary>
    string _mailView = "open";

    void OpenMail()
    {
        _mailUi = true;
        CbMailAuto.IsChecked = _settings.MailAuto;
        TbMailAt.Text = _settings.MailAutoAt.ToString();
        CbMailDelete.IsChecked = _settings.MailAutoDelete;
        _mailUi = false;
        RenderMail();
    }

    void MailRule_Click(object sender, RoutedEventArgs e) => SaveMailRule();
    void MailRule_Text(object sender, TextChangedEventArgs e) => SaveMailRule();

    /// <summary>แก้แล้วบันทึกทันที · ช่องที่ยังไม่ใช่เลข 1–200 ใช้ค่าเดิม</summary>
    void SaveMailRule()
    {
        if (_mailUi) return;
        _settings.MailAuto = CbMailAuto.IsChecked == true;
        _settings.MailAutoDelete = CbMailDelete.IsChecked == true;
        if (int.TryParse(TbMailAt.Text?.Trim(), out var at) && at is >= 1 and <= MailSnapshot.Cap) _settings.MailAutoAt = at;
        _settings.Save(SettingsPath);
        ShowMailAuto();
    }

    void ShowMailAuto() => TxtMailAuto.Text = !_settings.MailAuto ? "ปิดอยู่ · แอปไม่รับจดหมายให้เอง"
        : $"ทำงานตอนฟาร์ม · ในกล่องถึง {_settings.MailAutoAt} จาก {MailSnapshot.Cap} ฉบับเมื่อไหร่ แอปรับให้ทั้งหมด" + (_settings.MailAutoDelete ? " แล้วลบฉบับที่อ่านและรับแล้ว" : " · ฉบับที่รับแล้วยังนับอยู่ในกล่อง จนกว่าจะลบ");

    async void MailRead_Click(object sender, RoutedEventArgs e) => await MailAsync(new MailCmd(), "กำลังเปิดกล่องจดหมายในเกม...");

    async void MailAll_Click(object sender, RoutedEventArgs e) => await MailAsync(new MailCmd(All: true), "กำลังรับของจากจดหมาย...");

    async void MailDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_mailBusy || _mail is not { } m || m.Done.Count == 0) return;
        var body = $"ลบจดหมาย {m.Done.Count} ฉบับที่รับของแล้ว หรืออ่านแล้วและไม่มีของแนบ\nลบแล้วเอาคืนไม่ได้ · ฉบับที่ยังมีของหรือยังไม่อ่านไม่ถูกลบ\n\nลบเลยไหม?";
        if (AppDialog.Show(this, body, "ลบจดหมายที่อ่านและรับแล้ว", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await MailAsync(new MailCmd(DeleteDone: true), "กำลังลบจดหมายที่อ่านและรับแล้ว...");
    }

    async Task MailAsync(MailCmd cmd, string doing)
    {
        if (_mailBusy) return;
        if (_errand != null || _bagBusy) { TxtMailState.Text = "แอปกำลังทำอย่างอื่นอยู่ · รอให้เสร็จแล้วกดอีกครั้ง"; return; }
        _mailBusy = true;
        BagBusy(true); // งานกดในเกมอื่น ๆ รอก่อน
        ShowMailButtons();
        TxtMailState.Text = doing + (Farming ? " (รอแอปทำขั้นที่ค้างอยู่ให้จบก่อน)" : "");
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            CommandResult? r = null;
            if (!await WithGameAsync(async (game, ct) =>
            {
                async Task<CommandResult> Do()
                {
                    var o = await game.ObserveAsync(ct);
                    return o.Screen != GameScreen.InGame ? CommandResult.Fail("ตัวละครยังไม่ได้อยู่ในเกม · เข้าเกมแล้วกดอีกครั้ง") : await game.ExecuteAsync(cmd, ct);
                }
                r = _runner is { Running: true } run ? await run.BetweenTicksAsync(Do, ct) : await Do();
            }, limit.Token)) { TxtMailState.Text = NoGame; return; }
            if (r?.Mail is { } m)
            {
                if (_log != null) Engine.NoteMail(_log, m, auto: false);
                TakeMail(m);
            }
            else TxtMailState.Text = "ไม่สำเร็จ: " + r?.Detail;
        }
        catch (OperationCanceledException) { TxtMailState.Text = "ใช้เวลานานเกินไป หยุดไว้ก่อน · กดตรวจจดหมายอีกครั้งเพื่อดูว่ารับไปแล้วแค่ไหน"; }
        catch (Exception ex) { TxtMailState.Text = "ไม่สำเร็จ: " + ex.Message; }
        finally { _mailBusy = false; BagBusy(false); ShowMailButtons(); }
    }

    void TakeMail(MailResult m)
    {
        _mail = m.Box;
        RenderMail();
        var said = new[]
        {
            m.Claimed.Count > 0 ? $"รับแล้ว {m.Claimed.Count} ฉบับ: {MailSnapshot.PartsText(m.Got)}" : null,
            m.Deleted > 0 ? $"ลบแล้ว {m.Deleted} ฉบับ" : null, m.Note,
        }.Where(x => x != null).ToList();
        TxtMailState.Text = $"ตรวจล่าสุด {m.Box.AtUtc.ToLocalTime():HH:mm}" + (said.Count > 0 ? " · " + string.Join(" · ", said) : "");
    }

    /// <summary>เปลี่ยนตัวละคร: จดหมายของตัวก่อนไม่ใช่ของตัวนี้</summary>
    void ForgetMail() { _mail = null; TxtMailState.Text = ""; RenderMail(); }

    void ShowMailButtons()
    {
        BtnMailRead.IsEnabled = !_mailBusy;
        BtnMailAll.IsEnabled = !_mailBusy && _mail?.Open.Count > 0;
        BtnMailDelete.IsEnabled = !_mailBusy && _mail?.Done.Count > 0;
        BtnMailAll.Content = _mail?.Open.Count > 0 ? $"รับทั้งหมด {_mail.Open.Count} ฉบับ" : "รับทั้งหมด";
        BtnMailDelete.Content = _mail?.Done.Count > 0 ? $"ลบที่อ่านและรับแล้ว {_mail.Done.Count}" : "ลบที่อ่านและรับแล้ว";
        PnlMailGroups.IsEnabled = PnlMail.IsEnabled = !_mailBusy;
    }

    void RenderMail()
    {
        ShowMailAuto();
        ShowMailButtons();
        PnlMailGroups.Children.Clear();
        PnlMail.Children.Clear();
        PnlMailView.Children.Clear();
        BoxMailEmpty.Visibility = _mail == null ? Visibility.Visible : Visibility.Collapsed;
        BoxMailList.Visibility = BoxMail.Visibility = _mail != null ? Visibility.Visible : Visibility.Collapsed;
        if (_mail is not { } m) return;

        TxtMailSum.Text = $"จดหมาย {m.Letters.Count}/{MailSnapshot.Cap} ฉบับ · " + (m.Open.Count > 0 ? $"ยังไม่รับ {m.Open.Count} ฉบับ" : "รับครบแล้ว");
        TxtMailRewards.Text = m.Open.Count == 0 ? "ไม่มีของให้รับ" : "รับแล้วจะได้ " + MailSnapshot.PartsText(m.Rewards, 12);
        var notes = new List<string>();
        if (m.NextExpiry is { } x) notes.Add($"ฉบับที่หมดอายุก่อนเหลือ {DaysLeft(x)} วัน");
        if (m.Letters.Count(l => l.Claimable && l.Timed) is > 0 and var timed) notes.Add($"{timed} ฉบับเริ่มนับเวลาทันทีที่รับ ให้กดรับเองในเกม");
        if (m.Letters.Count(l => l.OtherHero != null) is > 0 and var others) notes.Add($"{others} ฉบับเป็นของฮีโร่ตัวอื่นในบัญชี");
        TxtMailNote.Text = string.Join(" · ", notes);
        TxtMailNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var g in m.Groups)
            PnlMailGroups.Children.Add(MailRow(g.Title, g.OpenIds.Count > 0 ? MailSnapshot.PartsText(g.Parts) : g.Timed > 0 ? "เริ่มนับเวลาทันทีที่รับ ให้กดรับเองในเกม" : "รับครบแล้ว หรือไม่มีของแนบ", g.OpenIds.Count > 0,
                g.OpenIds.Count > 0 ? $"ยังไม่รับ {g.OpenIds.Count} จาก {g.Count} ฉบับ" : $"{g.Count} ฉบับ", g.OpenIds, $"รับ {g.OpenIds.Count} ฉบับ"));

        foreach (var (key, name, n) in new[] { ("open", "ยังไม่รับ", m.Open.Count), ("done", "อ่านและรับแล้ว", m.Done.Count), ("", "ทั้งหมด", m.Letters.Count) })
        {
            var chip = new RadioButton { GroupName = "MailView", Content = $"{name} {n}", Style = (Style)FindResource("ChipBtn"), IsChecked = key == _mailView };
            chip.Click += (_, _) => { _mailView = key; RenderMail(); };
            PnlMailView.Children.Add(chip);
        }
        var list = _mailView == "open" ? m.Open : _mailView == "done" ? m.Done : m.Letters;
        if (list.Count == 0) PnlMail.Children.Add(Text("ไม่มีจดหมายในหมวดนี้", "Muted", 14));
        foreach (var l in list)
        {
            var info = string.Join(" · ", new[]
            {
                l.At?.ToLocalTime().ToString("d MMM", new System.Globalization.CultureInfo("th-TH")), l.Claimed || l.Expires is not { } ex ? null : $"เหลือ {DaysLeft(ex)} วัน",
                l.Claimed ? "รับแล้ว" : l.OtherHero != null ? "ของฮีโร่ตัวอื่น" : l.State == "held" ? "เกมกำลังแก้ไขฉบับนี้" : l.Claimable && l.Timed ? "เริ่มนับเวลาเมื่อรับ ให้กดรับในเกม" : l.CanClaim ? null : l.State == "unread" ? "ยังไม่อ่าน" : "อ่านแล้ว",
                l.Bound && l.CanClaim ? "ผูกกับตัวที่รับ" : null,
            }.Where(s => s != null));
            var row = MailRow(l.Title, l.Parts.Count > 0 ? MailSnapshot.PartsText(l.Parts) : l.Text, l.CanClaim, info, l.CanClaim ? [l.Id] : [], "รับ");
            if (l.Text.Length > 0) ToolTipService.SetToolTip(row, l.Text);
            PnlMail.Children.Add(row);
        }
    }

    static int DaysLeft(DateTimeOffset at) => Math.Max(0, (int)Math.Ceiling((at - DateTimeOffset.UtcNow).TotalDays));

    Border MailRow(string title, string what, bool open, string info, IReadOnlyList<string> ids, string button)
    {
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(title, "Ink", 14.5, weight: FontWeights.SemiBold));
        left.Children.Add(Text(what, open ? "GoodText" : "Muted", 13.5));
        left.Children.Add(Text(info, "Muted", 12.5));
        var dock = new DockPanel();
        if (ids.Count > 0)
        {
            var take = new Button { Content = button, Style = (Style)FindResource("Btn2"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            take.Click += async (_, _) => await MailAsync(new MailCmd(Claim: ids), $"กำลังรับ {title}...");
            DockPanel.SetDock(take, Dock.Right);
            dock.Children.Add(take);
        }
        dock.Children.Add(left);
        var row = new Border { Child = dock, Padding = new Thickness(0, 8, 0, 8), BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent };
        row.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return row;
    }
}
