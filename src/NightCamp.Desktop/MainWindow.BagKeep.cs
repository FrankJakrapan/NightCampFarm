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

    /// <summary>ปุ่ม "🔒 ล็อก / 🔓 ปลดล็อก" ในแถว: ล็อกหรือปลดล็อกไอเทมชิ้นนั้น (หรือวัสดุชนิดนั้น) ในเกมจริง ทั้งในกระเป๋าและคลัง</summary>
    async void BagLock_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_bagBusy || (sender as Avalonia.Controls.Control)?.DataContext is not BagRow { CanLock: true } row || _bag is not { } b) return;
        bool on = !row.LockOn;
        long? uid = row.Item?.U;
        string? matId = row.Mat?.Id;
        var word = on ? "ล็อก" : "ปลดล็อก";
        BagBusy(true);
        try
        {
            using var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            TxtBagState.Text = $"กำลัง{word} {row.Name}...";
            bool? ok = null;
            bool connected = await WithGameAsync(async (game, ct) =>
            {
                ok = _runner is { Running: true } run
                    ? await run.BetweenTicksAsync(() => game.LockItemAsync(uid, matId, on, ct), ct)
                    : await game.LockItemAsync(uid, matId, on, ct);
            }, limit.Token);
            if (!connected || ok == null) { TxtBagState.Text = NoGame; return; }
            if (ok != true) { TxtBagState.Text = $"{word} {row.Name} ไม่สำเร็จ · ลองกดอีกครั้ง"; return; }
            if (uid is { } u)
            {
                _bag = _bag! with { Items = [.. _bag.Items.Select(i => i.U == u ? i with { Kept = on } : i)] };
                if (on && _sellList.Has(u)) Unpick([u]);
                foreach (var r in (LstBag.ItemsSource as List<BagRow>) ?? [])
                    if (r.Item?.U == u) r.TakeKeep(Row(_bag.Items.First(i => i.U == u)));
            }
            else if (matId is { Length: > 0 } id)
            {
                _bag = _bag! with { Materials = [.. _bag.Materials.Select(m => m.Id == id ? m with { Locked = on } : m)] };
                var us = _bag.Materials.Where(m => m.Id == id).Select(m => m.U).ToHashSet();
                if (on && us.Where(_sellList.Has).ToList() is { Count: > 0 } picked) Unpick(picked);
                foreach (var r in (LstBag.ItemsSource as List<BagRow>) ?? [])
                    if (r.Mat?.Id == id) r.TakeKeep(Row(_bag.Materials.First(m => m.U == r.U)));
            }
            try { AtomicFile.WriteAllText(BagPath, System.Text.Json.JsonSerializer.Serialize(new BagFile(_bag, _market, _marketAt, _asks))); } catch (IOException) { }
            _log?.Write("setting", new { lock_item = matId ?? uid?.ToString(), name = row.Name, on, in_store = row.Where == "คลัง" });
            TxtBagState.Text = $"{word} {row.Name} แล้ว";
        }
        catch (Exception ex) { TxtBagState.Text = $"{word}ไม่สำเร็จ: " + ex.Message; }
        finally { BagBusy(false); }
    }
}
