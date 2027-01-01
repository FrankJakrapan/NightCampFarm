namespace NightCamp.Core;

/// <summary>
/// การ์ดวิชามอนที่เรียนแล้ว 1 ใบ · Used = แต้มที่ได้จากการกดใช้วันนี้ (ขึ้นวันใหม่แล้ว = 0)
/// NextAt = แต้มสะสมที่จะขึ้นเลเวลถัดไป (null = เลเวลสูงสุด) · Passive = ใส่ช่องพาสซีฟอยู่
/// </summary>
public sealed record ArtCard(string Id, string Name, string Mon, string Element, int Level, int Points, int? NextAt, int Used, bool Passive = false, string Does = "",
    double Power = 1, double Cd = 0, IReadOnlyList<ArtPerk>? Perks = null, IReadOnlyList<ArtPassive>? Passives = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Max => NextAt == null;

    /// <summary>รหัสรูปการ์ดในโฟลเดอร์ icons</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string IconKey => "art:" + Id;

    /// <summary>ความสามารถตอนกดใช้ ที่เลเวลตอนนี้</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string PressText => string.Join(" · ", new[] { Does, Power > 1.001 ? $"แรงขึ้น {Math.Round((Power - 1) * 100)}% จากเลเวล" : "", Cd > 0 ? $"คูลดาวน์ {Cd:0.#} วิ" : "" }.Where(x => x.Length > 0));

    /// <summary>ผลเสริมของท่ากด: ที่ได้แล้ว และขั้นถัดไป</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string PerkText => string.Join(" · ", (Perks ?? []).Where(p => p.On).Select(p => p.Text)
        .Concat((Perks ?? []).Where(p => !p.On).Take(1).Select(p => $"Lv {p.At} จะได้: {p.Text}")));
}

/// <summary>ผลเสริมของท่ากดที่ได้เมื่อถึงเลเวล At</summary>
public sealed record ArtPerk(int At, string Text, bool On);

/// <summary>ค่าพาสซีฟ 1 อย่างของการ์ด · Kind = ค่าติดตัว / ลุ้นโอกาส ตามคำในเกม</summary>
public sealed record ArtPassive(string Kind, string Text);

/// <summary>สมุดวิชามอนที่อ่านจากเกม · Slots = การ์ดในปุ่ม 7 และ 8 (null = ว่าง) · Open = ใช้ได้กี่ปุ่ม · UseDay = แต้มจากการกดใช้ต่อใบต่อวัน · Day = วันของเกม (เวลาไทย)</summary>
public sealed record ArtBook(IReadOnlyList<ArtCard> Cards, IReadOnlyList<string?> Slots, int Open, int UseDay, int Day, IReadOnlyList<ArtOwned>? Owned = null);

/// <summary>การ์ดวิชามอนที่เป็นของอยู่ในตัวและคลัง (ยังไม่ได้กดใช้) · Card.Level = 0 เมื่อยังไม่ได้เรียนวิชานี้</summary>
public sealed record ArtOwned(ArtCard Card, int Bag, int Store, bool Boss = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Total => Bag + Store;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Learned => Card.Level > 0;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Where => string.Join(" · ", new[] { Bag > 0 ? $"ในตัว {Bag:N0}" : "", Store > 0 ? $"ในคลัง {Store:N0}" : "" }.Where(x => x.Length > 0));

    [System.Text.Json.Serialization.JsonIgnore]
    public string Status => !Learned ? "ยังไม่ได้เรียน" : Card.Max ? $"เรียนแล้ว Lv {Card.Level} (สูงสุด)" : $"เรียนแล้ว Lv {Card.Level}";

    /// <summary>ทุกคำของการ์ดใบนี้ ไว้ค้นหา</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Words => string.Join(" ", new[] { Card.Mon, Card.Name, "ธาตุ" + Card.Element, Boss ? "บอส" : "", Card.PressText, string.Join(" ", (Card.Perks ?? []).Select(p => p.Text)) }
        .Concat((Card.Passives ?? []).Select(p => p.Kind + " " + p.Text)));
}

public enum ArtShow { All, Bag, Store, New }

/// <summary>รายการการ์ดในตัวและคลัง: กรอง ค้นหา และเรียง</summary>
public static class ArtShelf
{
    public static bool In(ArtOwned c, ArtShow show) => show switch { ArtShow.Bag => c.Bag > 0, ArtShow.Store => c.Store > 0, ArtShow.New => !c.Learned, _ => true };

    /// <summary>ค้นหลายคำได้ ต้องเจอทุกคำ · เรียงการ์ดบอสก่อน แล้วตามชื่อมอน</summary>
    public static List<ArtOwned> Find(IEnumerable<ArtOwned> all, ArtShow show, string? search)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. all.Where(c => c.Total > 0 && In(c, show) && words.All(w => c.Words.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => c.Boss).ThenBy(c => c.Card.Mon, StringComparer.Ordinal).ThenBy(c => c.Card.Id, StringComparer.Ordinal)];
    }
}

/// <summary>เลือกการ์ดใส่ปุ่ม 7 / 8: เก็บแต้มรายวันทีละใบจนครบทุกใบ แล้วใส่การ์ดประจำ</summary>
public static class ArtPlan
{
    /// <summary>การ์ดที่ยังเก็บแต้มวันนี้ได้ (ไม่รวมการ์ดประจำ การ์ดในช่องพาสซีฟ และใบที่เลือกไม่เก็บ) เรียงแต้มมากก่อน</summary>
    public static List<ArtCard> Todo(ArtBook book, IReadOnlyList<string> main, IReadOnlyCollection<string> skip) =>
        [.. book.Cards.Where(c => !c.Max && !c.Passive && c.Used < book.UseDay && !main.Contains(c.Id) && !skip.Contains(c.Id))
            .OrderByDescending(c => c.Points).ThenBy(c => c.Id, StringComparer.Ordinal)];

    /// <summary>
    /// การ์ดที่ควรอยู่ในแต่ละปุ่ม · null = ปล่อยไว้ตามเดิม · "" = ถอดออกให้ปุ่มว่าง · mainOnly = ใช้การ์ดประจำเลย
    /// การ์ดเลเวลสูงสุดที่ไม่ได้ตั้งเป็นการ์ดประจำไม่ค้างในปุ่ม: ใส่ใบที่ยังไม่เต็มแทน ไม่มีเลยก็ถอด
    /// </summary>
    public static string?[] Want(ArtBook book, IReadOnlyList<string> main, IReadOnlyCollection<string> skip, bool mainOnly)
    {
        var want = new string?[Math.Min(book.Open, book.Slots.Count)];
        var todo = mainOnly ? [] : Todo(book, main, skip);
        // ใบที่ใส่อยู่และยังไม่ครบ อยู่ปุ่มเดิมต่อ จะได้ไม่สลับไปมา
        for (int i = 0; i < want.Length; i++)
            if (todo.FirstOrDefault(c => c.Id == book.Slots[i]) is { } on) { want[i] = on.Id; todo.Remove(on); }
        for (int i = 0; i < want.Length; i++)
        {
            if (want[i] != null) continue;
            if (todo.Count > 0) { want[i] = todo[0].Id; todo.RemoveAt(0); }
            // การ์ดประจำที่ตัวละครนี้ไม่มี หรือใส่ช่องพาสซีฟไว้ = ไม่ยุ่งกับปุ่มนั้น
            else if (i < main.Count && book.Cards.Any(c => c.Id == main[i] && !c.Passive)) want[i] = main[i];
        }
        // ใช้การ์ดประจำอยู่ (ล่าบอส/ทดสอบแมป) ไม่ยุ่ง: ปุ่มที่ไม่ได้ตั้งไว้ใช้ใบที่ใส่อยู่
        for (int i = 0; !mainOnly && i < want.Length; i++)
        {
            if (want[i] != null || !book.Cards.Any(c => c.Id == book.Slots[i] && c.Max && !main.Contains(c.Id))) continue;
            want[i] = book.Cards.Where(c => !c.Max && !c.Passive && !skip.Contains(c.Id) && !want.Contains(c.Id) && !book.Slots.Contains(c.Id))
                .OrderByDescending(c => c.Points).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault()?.Id ?? "";
        }
        return want;
    }

    public static bool Matches(ArtBook book, IReadOnlyList<string?> want) =>
        want.Select((w, i) => w == null || (book.Slots[i] ?? "") == w).All(x => x);
}

/// <summary>แถวในหน้าสมุดวิชามอน · CanPick = ติ๊กเก็บแต้มได้ (การ์ดประจำ ช่องพาสซีฟ และเลเวลสูงสุดไม่ต้องติ๊ก) · Slot = ปุ่มที่ใส่อยู่ (7 / 8)</summary>
public sealed record ArtRow(ArtCard Card, bool CanPick, bool Picked, int? Slot, string Level, string Today, string Status, bool Done);

public static class ArtToday
{
    public static (string Head, List<ArtRow> Rows) Of(RunState? st, IReadOnlyList<string> main, IReadOnlyCollection<string> skip, DateTimeOffset now)
    {
        if (st?.Arts is not { } book) return ("ยังไม่ได้อ่านสมุดจากเกม · กด ▶ เริ่มฟาร์ม แล้วการ์ดจะขึ้นเอง", []);
        if (book.Cards.Count == 0) return ("ตัวละครนี้ยังไม่ได้เรียนการ์ดวิชามอน", []);
        // อ่านไว้เมื่อวาน = แต้มของวันนี้เริ่มนับใหม่แล้ว
        if (book.Day != DayOf(now)) book = book with { Cards = [.. book.Cards.Select(c => c with { Used = 0 })] };
        var stalled = book.Day == DayOf(now) ? st.ArtStalled : [];
        List<ArtRow> rows = [];
        foreach (var c in book.Cards)
        {
            int at = book.Slots.ToList().IndexOf(c.Id), home = main.ToList().IndexOf(c.Id);
            bool can = !c.Max && !c.Passive && home < 0, picked = can && !skip.Contains(c.Id), done = !c.Max && c.Used >= book.UseDay;
            var status = home >= 0 ? $"การ์ดประจำ ปุ่ม {7 + home}" : c.Passive ? "อยู่ช่องพาสซีฟ" : c.Max ? "เลเวลสูงสุดแล้ว" : !picked ? "ไม่เก็บ"
                : done ? "ครบแล้ววันนี้" : stalled.Contains(c.Id) ? "กดแล้วแต้มไม่ขึ้น พักถึงพรุ่งนี้" : at >= 0 ? "ใส่อยู่" : "รอคิว";
            rows.Add(new(c, can, picked, at >= 0 ? 7 + at : null, c.NextAt is { } n ? $"Lv {c.Level} · {c.Points}/{n} แต้ม" : $"Lv {c.Level}",
                c.Max ? "–" : $"{Math.Min(c.Used, book.UseDay)}/{book.UseDay}", status, done || c.Max));
        }
        var mine = rows.Where(r => r.Picked).ToList();
        var head = mine.Count == 0 ? $"การ์ดที่เรียนแล้ว {rows.Count} ใบ · ไม่มีใบที่ต้องเก็บแต้ม"
            : $"วันนี้เก็บครบแล้ว {mine.Count(r => r.Done)} จาก {mine.Count} ใบ";
        return (head, [.. rows.OrderByDescending(r => r.Slot != null).ThenBy(r => r.Slot).ThenByDescending(r => r.Picked && !r.Done).ThenByDescending(r => r.Card.Points).ThenBy(r => r.Card.Id, StringComparer.Ordinal)]);
    }

    static int DayOf(DateTimeOffset now) => now.ToOffset(TimeSpan.FromHours(7)) is var d ? d.Year * 10000 + d.Month * 100 + d.Day : 0;
}
