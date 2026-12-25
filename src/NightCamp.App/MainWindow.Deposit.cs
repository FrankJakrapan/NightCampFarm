using System.Windows;
using System.Windows.Controls;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>ฝากของเข้าคลังลุงโกโก้ตามที่เลือก รวมชิ้นที่ล็อกในเกม (แท็บกระเป๋าและคลัง)</summary>
public partial class MainWindow
{
    readonly HashSet<long> _put = [];
    string? _putOwner, _putNote;
    bool _putTrip;

    List<DepositPick> PutPicks => _bag is not { } b ? [] :
        [.. b.Items.Where(i => _put.Contains(i.U) && DepositPick.Can(i)).Select(DepositPick.Of), .. b.Materials.Where(m => _put.Contains(m.U) && DepositPick.Can(m)).Select(DepositPick.Of)];

    /// <summary>ของที่เลือกไว้แต่ไม่อยู่ในกระเป๋าแล้ว (ฝาก/ขาย/ใช้ไปแล้ว) เอาออก · คนละตัวละคร = ล้างทั้งหมด</summary>
    void PrunePut()
    {
        if (_putOwner != _bag?.Character) { _put.Clear(); _pick.Clear(); _putNote = null; }
        _putOwner = _bag?.Character;
        var can = PutPicks.Select(p => p.U).ToHashSet();
        _put.RemoveWhere(u => !can.Contains(u));
        var tick = _bag is not { } b ? [] : b.Items.Where(i => CanLock(i) && !CanSell(i)).Select(i => i.U).Concat(b.Materials.Where(m => CanLock(m) && !CanSell(m)).Select(m => m.U)).ToHashSet();
        _pick.IntersectWith(tick);
    }

    /// <summary>ปุ่ม 📦 ในแถว: เลือก/เลิกเลือกฝาก · ชิ้นที่จะฝากไม่อยู่ในลิสต์ขาย</summary>
    void BagPut_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BagRow { CanPut: true } row) return;
        SetPut([row], !row.PutOn);
    }

    /// <summary>เลือกฝากทุกชิ้นที่แสดงอยู่ (เว้นที่ติ๊กขายไว้) · เลือกครบแล้วกดอีกครั้ง = เลิกเลือก</summary>
    void PutAll_Click(object sender, RoutedEventArgs e)
    {
        var rows = (LstBag.ItemsSource as List<BagRow> ?? []).Where(r => r.CanPut && !r.Sold && !_sellList.Has(r.U)).ToList();
        if (rows.Count == 0) { TxtBagState.Text = "ไม่มีของในกระเป๋าที่ฝากได้ในรายการนี้"; return; }
        SetPut(rows, !rows.All(r => r.PutOn));
    }

    void SetPut(IReadOnlyList<BagRow> rows, bool on)
    {
        foreach (var r in rows)
        {
            if (on) _put.Add(r.U); else _put.Remove(r.U);
            r.PutOn = on;
        }
        _putNote = null;
        if (on && rows.Select(r => r.U).Where(_sellList.Has).ToList() is { Count: > 0 } selling) Unpick(selling);
        ShowPutBar();
    }

    void PutClear_Click(object sender, RoutedEventArgs e)
    {
        _put.Clear();
        _putNote = null;
        SyncPutRows();
    }

    /// <summary>ติ๊กขายชิ้นที่เลือกฝากไว้ = เปลี่ยนใจไปขาย</summary>
    void SyncPutRows()
    {
        _put.RemoveWhere(_sellList.Has);
        foreach (var r in LstBag.ItemsSource as List<BagRow> ?? [])
            if (r.PutOn != _put.Contains(r.U)) r.PutOn = !r.PutOn;
        ShowPutBar();
    }

    void ShowPutBar()
    {
        var picks = PutPicks;
        int gear = picks.Count(p => !p.Material), mats = picks.Count - gear;
        PutBar.Visibility = picks.Count > 0 || _putNote != null ? Visibility.Visible : Visibility.Collapsed;
        BtnPutClear.Visibility = BtnPutNow.Visibility = picks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnPutNow.IsEnabled = BtnPutAll.IsEnabled = !_bagBusy;
        if (_bag is not { } b) return;
        int locked = b.Items.Count(i => i.Kept && _put.Contains(i.U)) + b.Materials.Count(m => m.Locked && _put.Contains(m.U));
        TxtPutSum.Text = picks.Count == 0 ? "ฝากของเข้าคลัง" : "เลือกไว้ฝาก " + string.Join(" · ", new[] { gear > 0 ? $"อุปกรณ์ {gear} ชิ้น" : null, mats > 0 ? $"วัสดุและของอื่น {mats} ชนิด (ทั้งกอง)" : null, locked > 0 ? $"ล็อกอยู่ {locked} รายการ ฝากได้เลย ไม่ต้องปลดล็อก" : null }.Where(x => x != null));
        int free = Math.Max(0, b.StoreCap - b.StoreUsed);
        TxtPutState.Text = _putNote ?? (b.StoreCap > 0 && gear > free ? $"คลังว่าง {free} ช่อง · อุปกรณ์จะเข้าไม่ครบ" : gear > 0 && b.StoreCap > 0 ? $"คลังว่าง {free} ช่อง (ตอนที่ตรวจล่าสุด)" : "ตัวละครจะไปหาลุงโกโก้ที่แคมป์แล้วฝากให้");
    }

    async void PutNow_Click(object sender, RoutedEventArgs e)
    {
        if (_bagBusy || PutPicks is not { Count: > 0 } picks) return;
        _putNote = null;
        await StoreTripAsync(picks);
    }

    /// <summary>ไปหาลุงโกโก้: ฝากของที่เลือก (null = ตรวจคลังอย่างเดียว) แล้วอ่านของใหม่ · กำลังฟาร์มอยู่ = engine พาไปแล้วกลับมาฟาร์มต่อเอง</summary>
    async Task StoreTripAsync(IReadOnlyList<DepositPick>? put)
    {
        _putTrip = put != null;
        var doing = "กำลังพาตัวละครไปหาลุงโกโก้เพื่อ" + (put == null ? "ตรวจคลัง" : $"ฝากของ {put.Count} รายการ");
        if (Farming)
        {
            BagBusy(true);
            _storeWait = true;
            TxtBagState.Text = doing + " เสร็จแล้วจะกลับไปฟาร์มต่อ...";
            _engine!.RequestStoreCheck(true, put);
            ShowSellBar();
            return;
        }
        var said = await ErrandAsync(doing, async (game, ct) =>
        {
            TxtBagState.Text = doing + "...";
            var r = await game.ExecuteAsync(new CheckStoreCmd(_settings.CampMap, put), ct);
            if (r.Bag is not { } bag) return StoreFailed(r);
            await StoreDoneAsync(game, bag, r.Deposit, ct);
            return null;
        });
        if (said == null) return;
        TxtBagState.Text = said;
        if (put != null) { _putNote ??= said; ShowPutBar(); }
    }

    string StoreFailed(CommandResult r) => (_putTrip ? "ฝากของไม่สำเร็จ: " : "ตรวจคลังไม่สำเร็จ: ") + Why(r);

    Task StoreDoneAsync(CdpGame game, BagSnapshot bag, DepositResult? done, CancellationToken ct)
    {
        if (done != null) _putNote = done.Text;
        return TakeBagAsync(game, bag, null, ct);
    }
}
