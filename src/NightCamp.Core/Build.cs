namespace NightCamp.Core;

/// <summary>Base = แต้มที่ลงเอง · Total = รวมของสวมใส่และบัฟ (ตัวที่เกมเทียบกับเพดาน) · Cost = แต้มที่ใช้เพิ่มอีก 1</summary>
public sealed record BuildStat(string Id, string Name, int Base, double Total, int Cost);
/// <summary>Need = เลเวลสกิลที่ช่องนี้เปิด · Rune = ชื่อรูนที่ใส่อยู่ (null = ว่าง) · Cost = เหรียญค่าถอดที่เกมคิด</summary>
public sealed record RuneSlot(int Need, string? Rune, string? Kind = null, int Tier = 0, double Cost = 0)
{
    public string? IconKey => Kind == null ? null : RunePiece.KeyOf(Kind, Tier);
}
/// <summary>ถอดรูนเดิมแล้วใส่ใหม่ ที่ผู้เล่นกดยืนยันแล้ว · Cost = ค่าถอดที่ยืนยัน เกมคิดแพงกว่านี้ = ไม่ถอด</summary>
public sealed record RuneSwap(string Skill, string SkillName, int Slot, string Old, RunePiece Piece, double Cost);
public sealed record SkillNeed(string Id, int Level);
public sealed record BuildSkill(string Id, string Name, string Group, int Level, int Max, IReadOnlyList<SkillNeed> Needs, bool AnyNeed, IReadOnlyList<RuneSlot> Slots, IReadOnlyList<string> Fits)
{
    public string IconKey => "skill:" + Id;
}
/// <summary>รูนหนึ่งเม็ดในถุงรูน · เรียงดีสุดก่อนตามที่เกมเรียง</summary>
public sealed record RunePiece(long Id, string Kind, int Tier, string Name, string Words, string Grade, bool Bound, string Base = "")
{
    public string MarketKey => KeyOf(Kind, Tier);
    public static string KeyOf(string kind, int tier) => $"rune:bl_rune_{kind}_{Math.Max(1, tier)}";
}
public sealed record RuneKind(string Id, string Name);

public sealed record BuildSnapshot(DateTimeOffset AtUtc, string? Character, string Job, int Level, int JobLevel, double? StatCap, int StatLeft, int SkillLeft,
    IReadOnlyList<BuildStat> Stats, IReadOnlyList<BuildSkill> Skills, IReadOnlyList<RuneKind> Kinds, IReadOnlyList<RunePiece> Runes, double? Coins = null)
{
    public BuildSkill? Skill(string id) => Skills.FirstOrDefault(s => s.Id == id);
    /// <summary>รูปที่หน้าสกิลใช้: ทุกสกิล รูนที่ใส่อยู่ และรูนทุกชนิดที่เลือกได้</summary>
    public IEnumerable<string> IconKeys => Skills.Select(s => s.IconKey).Concat(Skills.SelectMany(s => s.Slots).Select(x => x.IconKey).OfType<string>()).Concat(Kinds.Select(k => RunePiece.KeyOf(k.Id, 1))).Distinct();
    /// <summary>สกิลแยกตามคลาส ตามลำดับในเกม · "ทั่วไป" อยู่ท้าย</summary>
    public IReadOnlyList<IGrouping<string, BuildSkill>> Classes => [.. Skills.GroupBy(s => s.Group).OrderBy(g => g.Key == "ทั่วไป")];
    /// <summary>สกิลที่ต้องเรียนก่อนครบแล้วไหม</summary>
    public bool Met(BuildSkill s) => s.Needs.Count == 0 || (s.AnyNeed ? s.Needs.Any(Has) : s.Needs.All(Has));
    bool Has(SkillNeed n) => (Skill(n.Id)?.Level ?? 0) >= n.Level;
}

public sealed class SkillGoal { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public int Level { get; set; } }
public sealed class RuneWish { public string Skill { get; set; } = ""; public string SkillName { get; set; } = ""; public int Slot { get; set; } public string Kind { get; set; } = ""; public string KindName { get; set; } = ""; }

/// <summary>แผนอัปของตัวละครหนึ่งตัว</summary>
public sealed class BuildPlan
{
    public bool StatAuto { get; set; }
    /// <summary>สเตตัสที่จะอัป เรียงตามลำดับ · ตัวแรกชนเพดานแล้วค่อยไปตัวถัดไป</summary>
    public List<string> StatOrder { get; set; } = [];
    public bool SkillAuto { get; set; }
    public List<SkillGoal> SkillQueue { get; set; } = [];
    public bool RuneAuto { get; set; }
    public List<RuneWish> Runes { get; set; } = [];

    public const int StatMax = 99;
    public static bool AtCap(BuildSnapshot b, BuildStat s) => s.Base >= StatMax || b.StatCap is not { } cap || s.Total + 1 > cap;

    /// <summary>สเตตัสที่จะอัปต่อ: ตัวแรกในลำดับที่ยังไม่ชนเพดาน · แต้มไม่พอ = รอเก็บให้ตัวนั้น ไม่ข้ามไปลงตัวอื่น · อ่านเพดานไม่ได้ = ไม่อัป</summary>
    public BuildStat? NextStat(BuildSnapshot b)
    {
        var next = StatOrder.Select(id => b.Stats.FirstOrDefault(s => s.Id == id)).FirstOrDefault(s => s != null && !AtCap(b, s));
        return next != null && next.Cost <= b.StatLeft ? next : null;
    }

    /// <summary>สกิลที่จะอัปต่อ: ตัวแรกในคิวที่ยังไม่ถึงเลเวลที่ตั้ง · ยังเรียนไม่ได้เพราะขาดสกิลก่อนหน้า = ข้ามไปตัวถัดไปก่อน</summary>
    public BuildSkill? NextSkill(BuildSnapshot b) => b.SkillLeft <= 0 ? null
        : SkillQueue.Select(g => (g, s: b.Skill(g.Id))).FirstOrDefault(x => x.s != null && x.s.Level < Math.Min(x.g.Level, x.s.Max) && b.Met(x.s)).s;

    /// <summary>รูนที่จะใส่ต่อ: เฉพาะช่องที่เปิดแล้วและว่าง · ไม่ถอดของเดิม (ถอดเสียเหรียญ) · ขั้นสูงสุดก่อน</summary>
    public (RuneWish Wish, RunePiece Piece)? NextRune(BuildSnapshot b)
    {
        foreach (var w in Runes)
            if (b.Skill(w.Skill) is { } s && w.Slot >= 0 && w.Slot < s.Slots.Count && s.Level >= s.Slots[w.Slot].Need && s.Slots[w.Slot].Rune == null && s.Fits.Contains(w.Kind)
                && b.Runes.Where(r => r.Kind == w.Kind).OrderByDescending(r => r.Tier).FirstOrDefault() is { } p) return (w, p);
        return null;
    }

    /// <summary>ช่องที่มีรูนอยู่แล้วแต่เลือกชนิดอื่นไว้ หรือมีขั้นสูงกว่าในถุง: ต้องเสียเหรียญถอดก่อน · ทำเฉพาะตอนผู้เล่นกดยืนยัน ไม่ทำเอง</summary>
    public List<RuneSwap> Swaps(BuildSnapshot b)
    {
        var list = new List<RuneSwap>();
        var used = new HashSet<long>();
        foreach (var w in Runes)
            if (b.Skill(w.Skill) is { } s && w.Slot >= 0 && w.Slot < s.Slots.Count && s.Slots[w.Slot] is { Rune: { } old } at && s.Level >= at.Need && s.Fits.Contains(w.Kind)
                && b.Runes.Where(r => r.Kind == w.Kind && !used.Contains(r.Id)).OrderByDescending(r => r.Tier).FirstOrDefault() is { } p && (at.Kind != w.Kind || p.Tier > at.Tier))
            {
                used.Add(p.Id);
                list.Add(new(s.Id, s.Name, w.Slot, old, p, at.Cost));
            }
        return list;
    }

    /// <summary>เพิ่มเป้าสกิลท้ายคิว พร้อมสกิลที่ต้องเรียนก่อนนำหน้า · มีอยู่แล้ว = แก้เลเวล</summary>
    public void AddSkill(BuildSnapshot b, string id, int level) => Add(b, id, level, []);
    void Add(BuildSnapshot b, string id, int level, HashSet<string> path)
    {
        if (b.Skill(id) is not { } s || !path.Add(id)) return;
        if (!b.Met(s) && !(s.AnyNeed && s.Needs.Any(n => SkillQueue.Any(g => g.Id == n.Id && g.Level >= n.Level))))
            foreach (var n in s.AnyNeed ? s.Needs.Take(1) : s.Needs)
                if ((b.Skill(n.Id)?.Level ?? 0) < n.Level && SkillQueue.FirstOrDefault(g => g.Id == n.Id) is var had && (had == null || had.Level < n.Level)) Add(b, n.Id, n.Level, path);
        path.Remove(id);
        level = Math.Clamp(level, 1, s.Max);
        if (SkillQueue.FirstOrDefault(g => g.Id == id) is { } old) old.Level = path.Count > 0 ? Math.Max(old.Level, level) : level;
        else SkillQueue.Add(new() { Id = id, Name = s.Name, Level = level });
    }
}

/// <summary>อ่านสเตตัส สกิล และรูน แล้วอัปตามแผน (null = อ่านอย่างเดียว)</summary>
public sealed record BuildCmd(BuildPlan? Plan = null, bool Stats = false, bool Skills = false, bool Runes = false, IReadOnlyList<RuneSwap>? Swaps = null)
    : GameCommand(Swaps != null ? "เปลี่ยนรูนในสกิล" : Stats ? "อัปสเตตัส" : Skills ? "อัปสกิล" : Runes ? "ใส่รูนในสกิล" : "อ่านสเตตัสและสกิล");
public sealed record BuildResult(BuildSnapshot Now, IReadOnlyList<string> Done, string? Note);

public sealed partial class Engine
{
    DateTimeOffset? _buildAt;
    (int?, int?) _buildSeen;
    int _buildMiss;
    /// <summary>อ่านหรืออัปสเตตัส/สกิลแล้ว (มาจากเธรดของ engine)</summary>
    public event Action<BuildResult>? BuildRead;

    /// <summary>เลเวลหรือเลเวลอาชีพขึ้น = ดูทันที · นอกนั้นทุก 10 นาที (ได้รูนใหม่ ถอดของสวมใส่) · กดไม่ผ่านติดกัน = เว้นนานขึ้น</summary>
    async Task<TickReport?> MaybeBuildAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (State.Character is not { } who || !_s.BuildPlans.TryGetValue(who, out var plan) || !CalmForWindows(o)) return null;
        bool stats = plan.StatAuto && plan.StatOrder.Count > 0, skills = plan.SkillAuto && plan.SkillQueue.Count > 0, runes = plan.RuneAuto && plan.Runes.Count > 0;
        if (!stats && !skills && !runes) return null;
        var seen = (o.Level, o.JobLevel);
        bool grew = seen != _buildSeen && _buildMiss == 0;
        if (!grew && _buildAt is { } last && now - last < TimeSpan.FromMinutes(Math.Min(120, 10 << Math.Min(_buildMiss, 4)))) return null;
        _buildAt = now; _buildSeen = seen;
        var cmd = new BuildCmd(plan, stats, skills, runes);
        var res = await _game.ExecuteAsync(cmd, ct);
        _buildMiss = res.Build is { } b && (b.Note == null || b.Done.Count > 0) ? 0 : _buildMiss + 1;
        if (res.Build is not { } got) { _log.Write("build", new { ok = false, detail = res.Detail }); return null; }
        BuildRead?.Invoke(got);
        if (got.Done.Count == 0 && got.Note == null) return null;
        NoteBuild(_log, got, auto: true);
        return Report(o, got.Done.Count > 0 ? "อัปแล้ว: " + string.Join(" · ", got.Done) : $"อัปตามแผนไม่ได้: {got.Note} · ลองใหม่ทีหลัง", cmd);
    }

    public static void NoteBuild(EventLog log, BuildResult b, bool auto) => log.Write("build", new { ok = true, auto, done = b.Done, note = b.Note, stat_left = b.Now.StatLeft, skill_left = b.Now.SkillLeft });
}
