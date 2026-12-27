using System.Text.RegularExpressions;

namespace NightCamp.Core;

/// <summary>ของแนบหนึ่งอย่าง · Kind = gold / gems / item</summary>
public sealed record MailPart(string Name, long Count, string Kind = "item")
{
    public string Text => Kind == "gold" ? $"{Count:N0} เหรียญ" : Kind == "gems" ? $"{Count:N0} เพชร" : $"{Name} ×{Count:N0}";
}

/// <summary>จดหมายหนึ่งฉบับในกล่องของเกม · Timed = ของที่เริ่มนับเวลาทันทีที่รับ (ให้ผู้เล่นกดรับเองในเกม)</summary>
public sealed record MailLetter(string Id, string Title, string Text, DateTimeOffset? At, DateTimeOffset? Expires, string State, bool Claimable, bool Timed, bool Bound, string? OtherHero, IReadOnlyList<MailPart> Parts)
{
    public bool Claimed => State == "claimed";
    /// <summary>แอปกดรับให้ได้</summary>
    public bool CanClaim => Claimable && !Timed && OtherHero == null;

    /// <summary>หัวเรื่องแบบไม่มีตัวเลข: ฉบับที่ต่างกันแค่อันดับหรือจำนวนอยู่กลุ่มเดียวกัน</summary>
    public string Source => Regex.Replace(Title, @"\d[\d,.:/]*", "#").Trim();
}

/// <summary>จดหมายจากที่เดียวกัน · Parts = ของแนบรวมของฉบับที่ยังไม่รับ · Timed = ฉบับที่ต้องรับเองในเกม</summary>
public sealed record MailGroup(string Title, int Count, IReadOnlyList<string> OpenIds, IReadOnlyList<MailPart> Parts, int Timed = 0);

public sealed record MailSnapshot(DateTimeOffset AtUtc, string? Character, IReadOnlyList<MailLetter> Letters)
{
    /// <summary>จำนวนที่หน้าจดหมายของเกมบอกว่าเก็บได้</summary>
    public const int Cap = 200;

    public IReadOnlyList<MailLetter> Open => [.. Letters.Where(l => l.CanClaim)];
    /// <summary>ลบได้โดยไม่เสียของ: รับแล้ว หรืออ่านแล้วและไม่มีของแนบ</summary>
    public IReadOnlyList<MailLetter> Done => [.. Letters.Where(l => l.OtherHero == null && (l.Claimed || l.State == "read" && l.Parts.Count == 0))];
    /// <summary>ของแนบทั้งหมดที่ยังไม่รับ เหรียญก่อน เพชร แล้วของที่ได้มากสุด</summary>
    public IReadOnlyList<MailPart> Rewards => Sum(Open);
    public DateTimeOffset? NextExpiry => Open.Where(l => l.Expires != null).Min(l => l.Expires);

    public IReadOnlyList<MailGroup> Groups =>
    [
        .. Letters.Where(l => l.OtherHero == null).GroupBy(l => l.Source).Select(g =>
        {
            var open = g.Where(l => l.CanClaim).ToList();
            return new MailGroup(g.Select(l => l.Title).Distinct().Count() == 1 ? g.First().Title : g.Key.Replace("#", "…"), g.Count(), [.. open.Select(l => l.Id)], Sum(open), g.Count(l => l.Claimable && l.Timed));
        }).OrderByDescending(g => g.OpenIds.Count).ThenByDescending(g => g.Count),
    ];

    static IReadOnlyList<MailPart> Sum(IEnumerable<MailLetter> letters) =>
        [.. letters.SelectMany(l => l.Parts).GroupBy(p => (p.Kind, p.Name)).Select(g => new MailPart(g.Key.Name, g.Sum(p => p.Count), g.Key.Kind))
            .OrderBy(p => p.Kind switch { "gold" => 0, "gems" => 1, _ => 2 }).ThenByDescending(p => p.Count)];

    public static string PartsText(IReadOnlyList<MailPart> parts, int max = 6) =>
        parts.Count == 0 ? "ไม่มีของแนบ" : string.Join(" · ", parts.Take(max).Select(p => p.Text)) + (parts.Count > max ? $" · อีก {parts.Count - max} อย่าง" : "");
}

/// <summary>ผลของการเปิดกล่องจดหมายหนึ่งครั้ง · Note = คำที่เกมบอก เช่น เหตุที่ข้ามบางฉบับ</summary>
public sealed record MailResult(MailSnapshot Box, IReadOnlyList<string> Claimed, int Deleted, IReadOnlyList<MailPart> Got, string? Note);

/// <summary>เปิดกล่องจดหมายในเกม อ่าน แล้วรับตามที่สั่ง</summary>
/// <param name="Claim">เลขฉบับที่จะรับ · null = ไม่รับ เว้นแต่ All</param>
/// <param name="FullAt">รับ (และลบ) เฉพาะเมื่อในกล่องมีถึงจำนวนนี้ · 0 = ไม่ดู</param>
/// <param name="DeleteDone">ลบฉบับที่รับของแล้ว หรืออ่านแล้วและไม่มีของแนบ ให้กล่องว่างลงจริง</param>
public sealed record MailCmd(IReadOnlyList<string>? Claim = null, bool All = false, int FullAt = 0, bool DeleteDone = false)
    : GameCommand(FullAt > 0 ? "ตรวจกล่องจดหมาย" : All || Claim != null ? "รับของจากจดหมาย" : DeleteDone ? "ลบจดหมายที่อ่านและรับแล้ว" : "อ่านกล่องจดหมาย");
