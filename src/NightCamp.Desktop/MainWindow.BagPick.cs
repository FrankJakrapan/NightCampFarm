using System.IO;
using System.Text.Json;
using Avalonia.Interactivity;
using NightCamp.Core;

namespace NightCamp.Desktop;

/// <summary>ติ๊กเลือกในรายการ และล็อก/ปลดล็อกเฉพาะที่ติ๊ก (แท็บกระเป๋าและคลัง)</summary>
public partial class MainWindow
{
    /// <summary>ชิ้นที่ติ๊กไว้แต่ขายไม่ได้ (ล็อกอยู่ หรืออยู่ในลิสต์ของที่เก็บไว้) · ที่ขายได้ ติ๊ก = อยู่ในลิสต์ขาย (_sellList)</summary>
    readonly HashSet<long> _pick = [];

    bool CanSell(BagItem i) => i.Blocked == null && !KeptGear(i.Id);
    bool CanSell(BagMaterial m) => m.CanSell && m.Count > 0 && !KeptMat(m.Id);
    static bool CanLock(BagItem i) => i is { Worn: false, InSet: false, NoSale: false };
    static bool CanLock(BagMaterial m) => m.Id.Length > 0 && (m.CanSell || m.Locked);
    bool Ticked(long u, bool canSell) => canSell ? _sellList.Has(u) : _pick.Contains(u);

    /// <summary>ที่ติ๊กไว้และยังไม่ได้อยู่ในสภาพที่จะเปลี่ยนไป (on = จะล็อก: นับเฉพาะที่ยังไม่ล็อก)</summary>
    (List<long> Us, List<string> Mats) LockPicks(bool on) => _bag is not { } b ? ([], []) :
        (b.Items.Where(i => CanLock(i) && i.Kept != on && Ticked(i.U, CanSell(i))).Select(i => i.U).ToList(),
         b.Materials.Where(m => CanLock(m) && m.Locked != on && Ticked(m.U, CanSell(m))).Select(m => m.Id).Distinct().ToList());

    void ShowLockPicked()
    {
        void Show(Avalonia.Controls.Button b, string text, bool on)
        {
            var (us, mats) = LockPicks(on);
            int n = us.Count + mats.Count;
            b.Content = $"{text} {n}";
            b.IsVisible = n > 0;
            b.IsEnabled = !_bagBusy;
        }
        Show(BtnLockPicked, "🔒 ล็อก", true);
        Show(BtnUnlockPicked, "🔓 ปลดล็อก", false);
        int put = PutTicked().Count;
        BtnPutPicked.Content = $"📦 ฝากเข้าคลัง {put}";
        BtnPutPicked.IsVisible = put > 0 && _sellList.When == SellWhen.NotYet;
        BtnPutPicked.IsEnabled = !_bagBusy;
    }

    /// <summary>ชิ้นที่ติ๊กไว้และฝากเข้าคลังได้ (รวมที่ล็อกอยู่)</summary>
    List<long> PutTicked() => _bag is not { } b ? [] :
        [.. b.Items.Where(i => DepositPick.Can(i) && Ticked(i.U, CanSell(i))).Select(i => i.U), .. b.Materials.Where(m => DepositPick.Can(m) && Ticked(m.U, CanSell(m))).Select(m => m.U)];

    /// <summary>ย้ายที่ติ๊กไว้ไปลิสต์ฝาก · ยังไม่ไปฝากจนกว่าจะกด "ฝากเข้าคลังตอนนี้" ในแถบที่ขึ้นมา</summary>
    void PutPicked_Click(object sender, RoutedEventArgs e)
    {
        var us = PutTicked().ToHashSet();
        if (_bagBusy || us.Count == 0) return;
        _putNote = null;
        _put.UnionWith(us);
        _pick.ExceptWith(us);
        foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
            if (us.Contains(r.U) && r.Sell == null) r.Picked = false;
        Unpick(us.Where(_sellList.Has).ToList());
        SyncPutRows();
        ShowSellBar();
    }

    void LockPicked_Click(object sender, RoutedEventArgs e) => _ = LockPickedAsync(true);
    void UnlockPicked_Click(object sender, RoutedEventArgs e) => _ = LockPickedAsync(false);

    async Task LockPickedAsync(bool on)
    {
        var (us, mats) = LockPicks(on);
        int all = us.Count + mats.Count;
        if (_bagBusy || all == 0) return;
        string word = on ? "ล็อก" : "ปลดล็อก";
        if (!on && AppDialog.Show(this, $"ปลดล็อกที่เลือกไว้ {all} รายการ\n\nตอนฟาร์ม ถ้าเปิดขายอัตโนมัติไว้ ของที่ปลดล็อกแล้วอาจถูกขายตามเงื่อนไขที่ตั้งไว้",
            "ปลดล็อกที่เลือก", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || _bagBusy) return;
        BagBusy(true);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            TxtBagState.Text = $"กำลัง{word}ที่เลือก {all} รายการ...";
            (List<long> Us, List<string> Mats)? got = null;
            bool up = await WithGameAsync(async (game, ct) =>
            {
                got = _runner is { Running: true } run
                    ? await run.BetweenTicksAsync(() => game.LockPicksAsync(us, mats, on, ct), ct)
                    : await game.LockPicksAsync(us, mats, on, ct);
            }, limit.Token);
            if (!up) { TxtBagState.Text = NoGame; return; }
            if (got is not { } done) { TxtBagState.Text = $"{word}ไม่ได้ · เข้าเกมให้เรียบร้อยแล้วกดอีกครั้ง"; return; }
            ApplyLock(done.Us, done.Mats, on);
            int n = done.Us.Count + done.Mats.Count;
            _log?.Write("setting", new { lock_picked = n, left = all - n, on });
            TxtBagState.Text = $"{word}แล้ว {n} รายการ" + (n < all ? $" · ไม่สำเร็จ {all - n} รายการ ยังติ๊กไว้ให้ กดอีกครั้งได้" : "");
        }
        catch (Exception ex) { TxtBagState.Text = $"{word}ไม่สำเร็จ: {ex.Message}"; }
        finally { BagBusy(false); }
    }

    /// <summary>ล็อก/ปลดล็อกในเกมสำเร็จแล้ว: แก้ข้อมูลและแถวเดิมให้ตรง (รายการไม่กระโดด) · เอาติ๊กออก ของที่เพิ่งปลดจึงไม่เข้าลิสต์ขายเอง</summary>
    void ApplyLock(IReadOnlyCollection<long> us, IReadOnlyCollection<string> mats, bool on)
    {
        if (_bag is not { } b) return;
        var hit = us.Concat(b.Materials.Where(m => mats.Contains(m.Id)).Select(m => m.U)).ToHashSet();
        _bag = b with { Items = [.. b.Items.Select(i => us.Contains(i.U) ? i with { Kept = on } : i)], Materials = [.. b.Materials.Select(m => mats.Contains(m.Id) ? m.WithLock(on) : m)] };
        _pick.ExceptWith(hit);
        if (hit.Where(_sellList.Has).ToList() is { Count: > 0 } selling) Unpick(selling);
        foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
            if (!r.Sold && hit.Contains(r.U)) r.TakeKeep(r.Item != null ? Row(_bag.Items.First(i => i.U == r.U)) : Row(_bag.Materials.First(m => m.U == r.U)));
        try { AtomicFile.WriteAllText(BagPath, JsonSerializer.Serialize(new BagFile(_bag, _market, _marketAt, _asks))); } catch (IOException) { }
        ShowSellBar();
        ShowPutBar();
    }
}
