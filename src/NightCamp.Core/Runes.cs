namespace NightCamp.Core;

/// <summary>กล่องรูนที่ยังไม่ได้เปิด</summary>
public sealed record RuneBoxCount(string Id, string Name, int Bag, int Store)
{
    public string MarketKey => "mat:" + Id;
    public int Total => Bag + Store;
}
/// <summary>รูนชนิดและขั้นเดียวกันรวมเป็นแถวเดียว (ตลาดกลางขายตามชนิดและขั้น)</summary>
public sealed record RuneGroup(string Key, string Name, int Tier, int Count, int Bound, IReadOnlyList<RunePiece> Pieces);

/// <summary>รูนที่ใส่อยู่ในสกิลจริง · Slot เริ่มที่ 0</summary>
public sealed record WornRune(string Skill, string SkillName, int Slot, RunePiece Piece);

public sealed record RuneSnapshot(DateTimeOffset AtUtc, string? Character, int Cap, IReadOnlyList<RuneBoxCount> Boxes, IReadOnlyList<RunePiece> Pieces,
    IReadOnlyDictionary<string, MarketPrice>? Sold = null, IReadOnlyDictionary<string, MarketAsk>? Asks = null, IReadOnlyList<WornRune>? Worn = null)
{
    public IReadOnlyList<RuneGroup> Groups => [.. Pieces.GroupBy(p => p.MarketKey)
        .Select(g => new RuneGroup(g.Key, g.First().Name, g.First().Tier, g.Count(), g.Count(p => p.Bound), [.. g]))
        .OrderByDescending(g => Price(g.Key) ?? 0).ThenByDescending(g => g.Tier).ThenBy(g => g.Name, StringComparer.Ordinal)];
    /// <summary>รูปที่หน้ารูนใช้ รวมรูนและสกิลที่ใส่อยู่ (ไม่ได้ถามราคาของที่ใส่)</summary>
    public IEnumerable<string> IconKeys => Keys.Concat((Worn ?? []).SelectMany(w => new[] { w.Piece.MarketKey, "skill:" + w.Skill })).Distinct();
    public IEnumerable<string> Keys => Boxes.Select(b => b.MarketKey).Concat(Pieces.Select(p => p.MarketKey)).Distinct();
    /// <summary>ราคาที่ใช้ประเมิน: ราคากลางที่ขายได้จริง 7 วัน · ไม่มีคนซื้อ = ราคาถูกสุดที่วางอยู่</summary>
    public long? Price(string key) => Sold?.GetValueOrDefault(key) is { Median: > 0 } m ? m.Median : Asks?.GetValueOrDefault(key) is { Cheapest: > 0 } a ? a.Cheapest : null;
    /// <summary>มูลค่ารวมโดยประมาณของที่ขายได้ (ไม่นับรูนที่ผูกตัว)</summary>
    public long Worth => Boxes.Sum(b => (Price(b.MarketKey) ?? 0) * b.Total) + Pieces.Where(p => !p.Bound).Sum(p => Price(p.MarketKey) ?? 0);
}

public sealed record RankRow(int Place, string Name, string Job, int Level, long Boss, string Guild, bool Me);
/// <summary>อันดับล่าบอสของเกม (จำนวนบอสที่ล้มในซีซันนี้) · Mine = อันดับและจำนวนของตัวเอง</summary>
public sealed record BossRank(DateTimeOffset AtUtc, int Season, int DaysLeft, IReadOnlyList<RuneKind> Jobs, IReadOnlyList<RankRow> Rows, int? MyPlace, long? MyBoss);
