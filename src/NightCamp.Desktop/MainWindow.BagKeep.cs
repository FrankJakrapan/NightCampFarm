using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>ปุ่ม "📌 ไม่ขาย" ในแถวของแท็บกระเป๋าและคลัง: เพิ่มของชนิดนั้นเข้าลิสต์ของที่เก็บไว้ทันที (ไม่ต้องกดบันทึก)
/// อุปกรณ์ → ลิสต์ในแท็บ "ของที่เก็บไว้" (KeepItems) · วัสดุ/ของอื่น → KeepMaterialIds · ของในลิสต์ไม่ขายเลย ทั้งตอนกลับแคมป์และตอนเลือกขายเอง</summary>
public partial class MainWindow
{
    const string KeptNote = "\n📌 อยู่ในลิสต์ของที่เก็บไว้: ไม่ขายเลย · กด 📌 อีกครั้งเพื่อเอาออก";

    bool KeptGear(string id) => id.Length > 0 && _settings.KeepItems.Any(k => k.Id == id);
    bool KeptMat(string id) => id.Length > 0 && _settings.KeepMaterialIds.Contains(id);

    void BagKeep_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Avalonia.Controls.Control)?.DataContext is not BagRow { CanKeep: true } row || _bag is not { } b) return;
        bool on = !row.KeepOn;
        if (row.Item is { } item)
        {
            // เปลี่ยนทั้งลิสต์ทีเดียว (engine อ่านลิสต์นี้จากอีกเธรดตอนกลับแคมป์) · ลิสต์ที่แก้ค้างในแท็บของที่เก็บไว้ก็ตามด้วย
            var name = item.Name;
            _settings.KeepItems = [.. _settings.KeepItems.Where(k => k.Id != item.Id), .. on ? new[] { new KeptItem(item.Id, name) } : []];
            _keepItems = [.. _keepItems.Where(k => k.Id != item.Id), .. on ? new[] { new KeptItem(item.Id, name) } : []];
        }
        else if (row.Mat is { } mat)
            _settings.KeepMaterialIds = [.. _settings.KeepMaterialIds.Where(id => id != mat.Id), .. on ? new[] { mat.Id } : []];
        else return;
        _settings.Save(SettingsPath);
        _log?.Write("setting", new { keep_from_bag = row.Item?.Id ?? row.Mat!.Id, name = row.BaseName, on, mat = row.Mat != null });
        // ชิ้นชนิดเดียวกันที่เลือกขายไว้: เอาออกจากลิสต์ขาย
        var same = row.Item is { } it ? b.Items.Where(i => i.Id == it.Id).Select(i => i.U) : b.Materials.Where(m => m.Id == row.Mat!.Id).Select(m => m.U);
        var us = same.ToHashSet();
        if (on && us.Where(_sellList.Has).ToList() is { Count: > 0 } picked) Unpick(picked);
        foreach (var r in (LstBag.ItemsSource as List<BagRow>) ?? [])
            if (us.Contains(r.U)) r.TakeKeep(r.Item is { } ri ? Row(ri) : Row(r.Mat!));
        ShowKeepItems();
        RunKeepSearch();
    }
}
