namespace NightCamp.Core;

/// <summary>ข้อมูลหน้าต่างปาร์ตี้ (P) และเพื่อนจากในเกม (อ่าน/สั่งผ่าน CDP)</summary>
public sealed record PartySnapshot(
    bool Online,
    bool InParty,
    string? PartyId,
    bool IsLeader,
    string SelfPeer,
    string SelfName,
    int SelfLevel,
    string Loot,
    string Exp,
    string Group,
    int WaitSeconds,
    string? EvenWhy,
    IReadOnlyList<PartyMemberInfo> Members,
    IReadOnlyList<PartyCandidateInfo> Candidates,
    PartyIncomingInfo? Incoming,
    IReadOnlyList<string> RecentLogs);

public sealed record PartyMemberInfo(
    string Peer,
    string Name,
    int Level,
    string Job,
    string JobName,
    string MapId,
    string MapName,
    int HpPct,
    bool IsLeader,
    bool IsMe,
    bool Online,
    bool Dead);

public sealed record PartyCandidateInfo(
    string Id,
    string Name,
    int Level,
    string JobName,
    string MapName,
    string Channel,
    bool Online,
    bool IsFriend,
    bool InSameMap,
    string ActionKind,
    string ActionLabel,
    bool CanInvite,
    string? DisabledReason);

public sealed record PartyIncomingInfo(
    string Kind,
    string FromName,
    string? PartyId,
    string Summary);

/// <summary>ค่ากติกาปาร์ตี้ตามหน้า P ของ Night Camp</summary>
public static class PartyRules
{
    public static readonly (string Code, string Label)[] LootModes =
    [
        ("f", "ใครเจอคนนั้นได้"),
        ("t", "ผลัดกันรับ"),
        ("r", "สุ่มให้สมาชิก"),
        ("l", "หัวตี้เก็บ"),
    ];

    public static readonly (string Code, string Label)[] ExpModes =
    [
        ("o", "ต่างคนต่างได้"),
        ("e", "แบ่งเท่ากัน"),
    ];

    public static readonly (string Code, string Label)[] GroupModes =
    [
        ("s", "แยกตี"),
        ("g", "เกาะกลุ่ม"),
    ];

    public static readonly (int Seconds, string Label)[] WaitModes =
    [
        (6, "ทันที"),
        (60, "1 นาที"),
        (120, "2 นาที"),
        (180, "3 นาที"),
        (240, "4 นาที"),
        (300, "5 นาที"),
    ];

    public static string LootLabel(string code) => LootModes.FirstOrDefault(x => x.Code == code).Label ?? code;
    public static string ExpLabel(string code) => ExpModes.FirstOrDefault(x => x.Code == code).Label ?? code;
    public static string GroupLabel(string code) => GroupModes.FirstOrDefault(x => x.Code == code).Label ?? code;
    public static string WaitLabel(int sec) => WaitModes.FirstOrDefault(x => x.Seconds == sec).Label ?? $"{sec} วิ";
}
