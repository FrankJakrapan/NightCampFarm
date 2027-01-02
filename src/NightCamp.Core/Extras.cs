using System.Reflection;

namespace NightCamp.Core;

// ช่องเสียบส่วนเสริม: โค้ดของส่วนเสริมอยู่คนละ repo ที่นี่มีแค่สัญญาที่ใช้เรียก
// ไฟล์ extras/NightCamp.Login.dll ที่ฝังไว้มีแค่ล็อกอิน ตัวส่วนเสริมโหลดจากเซิร์ฟเวอร์หลังล็อกอิน
// ไม่มีไฟล์นี้ = แอปทำงานครบตามปกติ แค่ไม่มีโปรไฟล์และส่วนเสริม

public enum ExtraKind { Note, Toggle, Text, Secret, Button }

/// <summary>หนึ่งบรรทัดในการ์ดส่วนเสริม</summary>
public sealed record ExtraRow(ExtraKind Kind, string Id, string Label, string? Help = null, bool Enabled = true)
{
    public bool Setting => Extras.IsSetting(Id);
}

/// <summary>ค่าบนจอตอนนี้ (รวมที่ยังไม่บันทึก) · ส่วนเสริมแก้ Values ได้ตอนกดปุ่ม</summary>
public sealed record ExtraView(PartySyncMode Mode, Dictionary<string, string> Values)
{
    public string this[string id] => Values.GetValueOrDefault(id, "");
    public bool On(string id) => this[id] == "1";
}

/// <summary>ผลของปุ่ม · Confirm = ถามก่อนแล้วเรียกซ้ำ · Copy = คัดลอกให้ · Dirty = มีค่าที่ต้องกดบันทึก</summary>
public sealed record ExtraReply(string? Text = null, string? Confirm = null, string? Copy = null, bool Dirty = false);

/// <summary>บัญชีที่เข้าสู่ระบบอยู่ · Name null = ยังไม่ได้เข้า · Rights = สิ่งที่บัญชีนี้เปิดใช้ได้</summary>
public sealed record ExtraProfile(string? Name, bool Ok, string Status, IReadOnlyList<string> Rights);

public interface IExtras
{
    int Api { get; }
    ExtraProfile Profile { get; }
    /// <summary>ช่องเข้าและออกจากระบบ แสดงในโปรไฟล์</summary>
    IReadOnlyList<ExtraRow> ProfileRows(ExtraView view);
    IReadOnlyList<ExtraRow> Rows(ExtraView view);
    Task<ExtraReply> ClickAsync(string id, ExtraView view, bool confirmed, CancellationToken ct);
    /// <summary>เรียกครั้งเดียวต่อการกดเริ่มฟาร์มหนึ่งครั้ง · null = ไม่มีสิทธิ์</summary>
    IPartyExtra? StartParty(AppSettings settings, IClock clock);
}

public sealed record LeaderView(MapRef FarmMap, BossInfo? Boss, MapRef? BossMap, bool BossSeen);

/// <summary>สิ่งที่ลูกตี้ต้องทำแทนการตามหัวตี้แบบปกติ · Boss null = ฟาร์มที่ FarmMap</summary>
public sealed record FollowPlan(MapRef FarmMap, string Text, BossInfo? Boss = null, MapRef? BossMap = null, string? BossText = null);

public interface IPartyExtra : IAsyncDisposable
{
    /// <summary>true = หัวตี้อยู่คนละเครื่อง ใช้สถานะจากส่วนเสริมแทนไฟล์กลาง</summary>
    bool Remote { get; }
    PartyLeaderState? GetLeader(DateTimeOffset now);
    /// <summary>ข้อความตอนยังไม่เห็นหัวตี้ · Hold = อยู่เฉย ๆ ก่อน ยังไม่กลับแคมป์</summary>
    (string Text, bool Hold) Waiting { get; }
    /// <summary>หัวตี้: เติมข้อมูลลงสถานะก่อนส่ง และส่งออกเองถ้าอยู่คนละเครื่อง</summary>
    PartyLeaderState Publish(PartyLeaderState state, LeaderView view);
    /// <summary>ลูกตี้: null = ตามหัวตี้แบบปกติ</summary>
    FollowPlan? Plan(PartyLeaderState leader, DateTimeOffset now);
    void Stopped(DateTimeOffset now);
}

public static class Extras
{
    /// <summary>เพิ่มเลขเมื่อแก้สัญญาข้างบน · ส่วนเสริมที่เลขไม่ตรงจะไม่ถูกโหลด</summary>
    public const int Api = 2;

    /// <summary>ช่องที่ขึ้นต้นด้วย s. เก็บลงค่าตั้งเมื่อกดบันทึก · ช่องอื่นอยู่แค่บนจอ</summary>
    public static bool IsSetting(string id) => id.StartsWith("s.", StringComparison.Ordinal);

    /// <summary>โหลดส่วนเสริมที่ฝังมากับแอป · null = ไม่มี หรือใช้กับแอปรุ่นนี้ไม่ได้</summary>
    public static IExtras? Load(string dataDir)
    {
        using var s = typeof(Extras).Assembly.GetManifestResourceStream("extras.dll");
        if (s == null) return null;
        using var m = new MemoryStream();
        s.CopyTo(m);
        try
        {
            var type = Assembly.Load(m.ToArray()).GetTypes().FirstOrDefault(t => typeof(IExtras).IsAssignableFrom(t) && !t.IsAbstract);
            return type != null && Activator.CreateInstance(type, dataDir) is IExtras { Api: Api } x ? x : null;
        }
        catch (Exception ex) when (ex is BadImageFormatException or TypeLoadException or ReflectionTypeLoadException or MissingMemberException or TargetInvocationException or IOException) { return null; }
    }
}
