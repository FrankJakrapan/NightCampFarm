using static NightCamp.Desktop.PlatformHelpers;
using Avalonia.LogicalTree;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Controls.Primitives;
using NightCamp.Cdp;
using NightCamp.Core;
using EventLog = NightCamp.Core.EventLog;

namespace NightCamp.Desktop;

/// <summary>หน้าดันเจี้ยน: ตั้งค่า และรอบที่เหลือกับผลของวันนี้</summary>
public partial class MainWindow
{
    RunState? _savedDungeon;
    string? _dungeonSig;

    /// <summary>สถานะล่าสุด: จากรอบฟาร์มนี้ หรือที่บันทึกไว้ (ยังไม่กดเริ่ม)</summary>
    RunState? DungeonState() => _engine?.State ?? _savedDungeon;

    void LoadDungeon(AppSettings s)
    {
        CbDungeonOn.IsChecked = s.DungeonOn;
        CbDunEasy.IsChecked = s.DungeonTiers.Contains("easy");
        CbDunNormal.IsChecked = s.DungeonTiers.Contains("normal");
        CbDunHard.IsChecked = s.DungeonTiers.Contains("hard");
        TbDunTickets.Text = s.DungeonTicketsPerTier.ToString();
        TbDunMinRed.Text = s.DungeonMinRed.ToString();
        TbDunFails.Text = s.DungeonMaxFails.ToString();
        CbNightmareOn.IsChecked = s.NightmareOn;
        TbNmTier.Text = s.NightmareTier.ToString();
        TbNmRuns.Text = s.NightmareRuns.ToString();
        TbNmKeep.Text = s.NightmareKeepTickets.ToString();
        PickChip(ChipNmScene, s.NightmareScene);
    }

    List<string> PickedTiers() => [.. new[] { (CbDunEasy, "easy"), (CbDunNormal, "normal"), (CbDunHard, "hard") }.Where(x => x.Item1.IsChecked == true).Select(x => x.Item2)];

    void SaveDungeon(AppSettings s)
    {
        s.DungeonOn = CbDungeonOn.IsChecked == true;
        s.DungeonTiers = PickedTiers();
        s.DungeonTicketsPerTier = I(TbDunTickets.Text, 0, 3);
        s.DungeonMinRed = I(TbDunMinRed.Text, 0, 500);
        s.DungeonMaxFails = I(TbDunFails.Text, 1, 10);
        s.NightmareOn = CbNightmareOn.IsChecked == true;
        s.NightmareTier = I(TbNmTier.Text, 1, Dungeons.NightmareTiers);
        s.NightmareRuns = I(TbNmRuns.Text, 1, 50);
        s.NightmareKeepTickets = I(TbNmKeep.Text, 0, 999);
        s.NightmareScene = ChipTag(ChipNmScene);
    }

    /// <summary>บรรทัดสรุปบนหัวหน้า จากค่าที่ติ๊กอยู่ตอนนี้</summary>
    string DungeonNav()
    {
        var tiers = PickedTiers();
        return (CbDungeonOn.IsChecked != true ? "ดันเจี้ยนรายวันปิดอยู่"
                : tiers.Count == 0 ? "ดันเจี้ยนรายวันเปิดอยู่ แต่ยังไม่ได้เลือกระดับ" : "ดันเจี้ยนรายวันเปิดอยู่ · " + string.Join(" ", tiers.Select(t => Dungeons.TierName(t))))
            + (CbNightmareOn.IsChecked == true ? $" · แดนฝันร้าย ขั้น {TbNmTier.Text?.Trim()} วันละ {TbNmRuns.Text?.Trim()} รอบ" : " · แดนฝันร้ายปิดอยู่");
    }

    void DungeonRefresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_engine == null) { AppDialog.Show(this, "แอปอ่านรอบดันเจี้ยนจากเกม: กด ▶ เริ่มฟาร์ม ก่อน (รอบจะขึ้นเองภายในไม่กี่วินาที)", "ยังไม่ได้เริ่มฟาร์ม"); return; }
        _engine.RequestDungeonRefresh();
        TxtDungeonHead.Text = "จะอ่านรอบดันเจี้ยนจากเกมในรอบถัดไป (ไม่กี่วินาที)…";
        _dungeonSig = null;
    }

    /// <summary>เรียกทุกรอบตรวจ: วาดใหม่เฉพาะตอนข้อมูลเปลี่ยน</summary>
    void RenderDungeonIfChanged()
    {
        var st = DungeonState();
        var sig = $"{st?.DungeonUtc}|{st?.DungeonDay}|{st?.DungeonRun?.EnteredUtc}|{string.Join(",", st?.DungeonToday.Select(t => $"{t.Key}{t.Value.Runs}") ?? [])}|{Dungeons.DayOf(DateTimeOffset.UtcNow)}";
        if (sig == _dungeonSig) return;
        _dungeonSig = sig;
        RenderDungeon();
    }

    void RenderDungeon()
    {
        LstDungeon.Children.Clear();
        var (head, rows) = DungeonToday.Of(DungeonState(), _settings, DateTimeOffset.UtcNow);
        TxtDungeonHead.Text = head;
        foreach (var r in rows)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            void Cell(int col, string text, string color, bool bold = false)
            {
                var t = new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                if (bold) t.FontWeight = FontWeight.SemiBold;
                t.SetResourceReference(TextBlock.ForegroundProperty, color);
                Grid.SetColumn(t, col);
                row.Children.Add(t);
            }
            Cell(0, r.Now ? "▶" : r.Done ? "✓" : r.Picked ? "•" : "–", r.Now ? "Ember" : r.Done ? "GoodText" : "Muted", true);
            Cell(1, r.Name, r.Picked || r.Now ? "Ink" : "Muted", r.Now);
            Cell(2, r.Left, r.Now ? "Ember" : r.Picked ? "Ink" : "Muted");
            Cell(3, r.Result, "Muted");
            var bg = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6), Child = row };
            if (r.Now) bg.SetResourceReference(Border.BackgroundProperty, "InputBg");
            LstDungeon.Children.Add(bg);
        }
    }
}
