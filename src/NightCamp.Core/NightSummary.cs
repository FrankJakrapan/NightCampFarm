using System.Text;
using System.Text.Json.Nodes;

namespace NightCamp.Core;

/// <summary>ตายหนึ่งครั้ง · By = ชื่อตัวที่ตีเราตาย (null = ไม่รู้) · Cause = สาเหตุที่แอปบันทึก · Boss = บอสที่กำลังล่าอยู่</summary>
public sealed record DeathNote(DateTimeOffset At, string? Map, string? By, int? ByLv, string? ByKind, string? Cause, string? Boss)
{
    public string Killer => By == null ? "ไม่ทราบว่าโดนตัวอะไร"
        : (ByKind switch { "boss" => "บอส ", "elite" => "มอนพิเศษ ", _ => "" }) + By + (ByLv is { } lv ? $" (Lv {lv})" : "");
    /// <summary>บรรทัดเดียวในหน้าสรุป: ที่ไหน + รายละเอียดที่ช่วยแก้ปัญหา (กระเป๋าหนัก AUTO ไม่ติด กำลังล่าบอส)</summary>
    public string Where => string.Join(" · ", new[] { Map, Boss != null ? $"ตอนล่าบอส {Boss}" : Cause?.StartsWith("สู้แพ้", StringComparison.Ordinal) == true ? null : Cause }
        .Where(x => !string.IsNullOrEmpty(x)));
}

/// <summary>Morning report built from the JSONL log of one session.</summary>
public sealed class NightSummary
{
    public string SessionId { get; init; } = "";
    public DateTimeOffset? Start { get; init; }
    public DateTimeOffset? End { get; init; }
    public Dictionary<string, TimeSpan> FarmByMap { get; init; } = [];
    public TimeSpan Disconnected { get; init; }
    public TimeSpan Unclear { get; init; }
    public int RecoverOk { get; init; }
    public int RecoverFail { get; init; }
    public string? LastStep { get; init; }
    public string? LastFailure { get; init; }
    public List<(DateTimeOffset ordered, DateTimeOffset? confirmed)> MainReturns { get; init; } = [];
    public List<DateTimeOffset> BackupStarts { get; init; } = [];

    public (int lv, double exp)? First { get; init; }
    public (int lv, double exp)? Last { get; init; }
    public int Deaths { get; init; }
    /// <summary>ตายแต่ละครั้ง: เมื่อไหร่ ที่ไหน โดนตัวอะไร (เรียงตามเวลา)</summary>
    public List<DeathNote> DeathNotes { get; init; } = [];
    /// <summary>บอสที่ล้มในรอบนี้ ทีละครั้งที่เลขขึ้น (N = ขึ้นกี่ครั้ง ปกติ 1)</summary>
    public List<(DateTimeOffset At, string Name, string? Map, int N)> BossKills { get; init; } = [];
    public int BossKillTotal => BossKills.Sum(k => k.N);
    /// <summary>รวมตามบอส ตัวที่เพิ่งฆ่าล่าสุดก่อน · Times ในกลุ่มเรียงเก่าไปใหม่</summary>
    public IReadOnlyList<(string Name, int Count, IReadOnlyList<(DateTimeOffset At, string? Map)> Times)> BossKillsByName => BossKills
        .GroupBy(k => k.Name).Select(g => (g.Key, g.Sum(k => k.N), (IReadOnlyList<(DateTimeOffset, string?)>)g.Select(k => (k.At, k.Map)).ToList()))
        .OrderByDescending(x => x.Item3.Max(t => t.Item1)).ThenByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
    /// <summary>ตายเพราะตัวไหนกี่ครั้ง มากสุดก่อน · ครั้งที่ไม่รู้ว่าโดนตัวอะไร (log เก่า หรือเกมไม่ได้บอก) รวมไว้ท้ายสุด</summary>
    public IReadOnlyList<(string Killer, bool Known, IReadOnlyList<DeathNote> Notes)> DeathsByKiller => DeathNotes
        .GroupBy(d => d.By).Select(g => (Killer: g.Last().Killer, Known: g.Key != null, Notes: (IReadOnlyList<DeathNote>)g.ToList()))
        .OrderByDescending(x => x.Known).ThenByDescending(x => x.Notes.Count).ThenByDescending(x => x.Notes[^1].At).ToList();
    /// <summary>นับตั้งแต่เวลานี้ เพราะกดรีเซ็ตค่ากลางรอบ · null = นับทั้งรอบ</summary>
    public DateTimeOffset? Since { get; init; }
    public int Potions { get; init; }
    public long? FirstGold { get; init; }
    public long? LastGold { get; init; }
    /// <summary>เหรียญล่าสุดในคลังร่วมไอดี (null = ยังไม่เคยเปิดดูคลังในรอบนี้)</summary>
    public long? LastVaultGold { get; init; }
    /// <summary>เงินที่ได้มาทั้งหมดในรอบนี้ (รวมดรอป ขายของ จดหมาย รางวัล · ไม่นับเงินถอนจากคลัง)</summary>
    public long GoldEarned { get; init; }
    /// <summary>เงินที่ใช้ไปทั้งหมดในรอบนี้ (ซื้อยา ซ่อม วาร์ป เมล็ด ตลาด ฯลฯ · ไม่นับเงินฝากเข้าคลัง)</summary>
    public long GoldSpent { get; init; }
    /// <summary>เงินที่ได้จากการขายของในรอบกลับร้านทั้งหมด (ก่อนหักค่ายา/ซ่อม)</summary>
    public long Sold { get; init; }
    /// <summary>เงินที่ได้จากการขายของที่ติ๊กไว้ (sell_picks)</summary>
    public long PickSold { get; init; }
    /// <summary>เงินที่รับจากจดหมายทั้งหมดในรอบนี้</summary>
    public long MailClaimed => MailMarketGold + MailOtherGold;
    /// <summary>เงินที่รับจากจดหมายขายของในตลาดกลาง</summary>
    public long MailMarketGold { get; init; }
    /// <summary>เงินที่รับจากจดหมายรางวัล/อื่น ๆ</summary>
    public long MailOtherGold { get; init; }
    /// <summary>เงินที่ฝากเข้าคลังร่วมไอดี (โอนย้าย ไม่นับเป็นรายจ่าย/หาย)</summary>
    public long VaultDeposited { get; init; }
    /// <summary>เงินที่ถอนจากคลังร่วมไอดี (โอนย้าย ไม่นับเป็นรายรับ)</summary>
    public long VaultWithdrawn { get; init; }
    /// <summary>สุทธิการโอนเข้าคลังร่วม (+ = ฝากมากกว่าถอน)</summary>
    public long VaultNet => VaultDeposited - VaultWithdrawn;
    /// <summary>สุทธิการโอนเข้าคลังร่วมเฉพาะที่กระทบยอดกับ progress ล่าสุดแล้ว (กันนับซ้ำตอนมี vault_coin ค้างท้าย log)</summary>
    public long SettledVaultNet { get; init; }
    /// <summary>เงินที่ได้จากดรอปมอน / รางวัลในเกม (นอกเหนือจากการขายและจดหมาย)</summary>
    public long DropOrOtherGold => Math.Max(0, GoldEarned - Sold - PickSold - MailClaimed);
    /// <summary>ค่าต้มยาเอง (วัตถุดิบ)</summary>
    public long BrewSpent { get; init; }
    /// <summary>ค่าซื้อยาจากร้านลุงโกโก้</summary>
    public long BuyPotionsSpent { get; init; }
    /// <summary>ค่าซื้อขนนกไออุ่น</summary>
    public long FeathersSpent { get; init; }
    /// <summary>ค่ายาและไอเทมที่ซื้อ/ต้มจากร้านลุงโกโก้รวม</summary>
    public long ShopPotionsSpent => BrewSpent + BuyPotionsSpent + FeathersSpent;
    /// <summary>ค่าซ่อมอุปกรณ์</summary>
    public long RepairSpent { get; init; }
    /// <summary>ค่าวาร์ปทั้งหมด (แยกชัดเจนจากค่าใช้จ่ายอื่น)</summary>
    public long WarpSpent { get; init; }
    /// <summary>ค่ามัดจำวางขายในตลาดกลาง (2%)</summary>
    public long MarketDepositSpent { get; init; }
    /// <summary>ค่าซื้อเมล็ดผัก/วัตถุดิบอาชีพเสริม</summary>
    public long LifeBuySpent { get; init; }
    /// <summary>รายจ่ายในเกมนอกระบบแอป (ซื้อของเอง/บริจาคกิลด์/ชุบ/ฯลฯ)</summary>
    /// <summary>เงินที่เกมหักตอนตาย · log ไม่มียอดตรง ๆ คิดจากเงินที่ลดโดยไม่มีรายการอื่นในช่วงที่มีการตาย</summary>
    public long DeathSpent { get; init; }
    public long OtherSpent => Math.Max(0, GoldSpent - ShopPotionsSpent - RepairSpent - WarpSpent - MarketDepositSpent - LifeBuySpent - DeathSpent);
    public int ShopTrips { get; init; }
    public long? Kills { get; init; }
    public double? KillsPerHour => Kills is { } k && (FarmTotal.TotalHours > 0 ? FarmTotal.TotalHours : ((End ?? Start ?? default) - (Start ?? default)).TotalHours) is > 0 and var hrs ? k / hrs : null;
    public long? GoldGained => FirstGold is { } a && LastGold is { } b ? (b - a) + SettledVaultNet : null;
    public TimeSpan FarmTotal => FarmByMap.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b);

    /// <summary>Latest session in the log directory (or a given one).</summary>
    public static NightSummary? FromDirectory(string dir, string? sessionId = null, DateTimeOffset? since = null)
    {
        var all = EventLog.ReadAll(dir).ToList();
        sessionId ??= all.LastOrDefault()?["sid"]?.GetValue<string>();
        if (sessionId == null) return null;
        return Build(all.Where(e => e["sid"]?.GetValue<string>() == sessionId), sessionId, since);
    }

    /// <summary>since = นับตั้งแต่เวลานี้ (รีเซ็ตค่า) · เหตุการณ์ก่อนหน้ายังอ่าน เพื่อรู้ว่าตอนรีเซ็ตฟาร์มแมปไหน เลเวล เงิน และจำนวนมอนเท่าไหร่</summary>
    public static NightSummary Build(IEnumerable<JsonObject> events, string sessionId, DateTimeOffset? since = null)
    {
        var list = events.OrderBy(e => T(e)).ToList();
        if (list.Count == 0 || since <= T(list[0])) since = null; // รอบนี้เริ่มหลังกดรีเซ็ต = นับทั้งรอบ
        var farm = new Dictionary<string, TimeSpan>();
        string? farmMap = null;
        DateTimeOffset farmSince = default;
        DateTimeOffset? discSince = null;
        TimeSpan disc = TimeSpan.Zero;
        int ok = 0, fail = 0;
        string? lastStep = null, lastFail = null;
        var returns = new List<(DateTimeOffset, DateTimeOffset?)>();
        var backups = new List<DateTimeOffset>();
        (int, double)? first = null, last = null;
        int deaths = 0, potions = 0, trips = 0;
        var deathNotes = new List<DeathNote>();
        var bossKills = new List<(DateTimeOffset, string, string?, int)>();
        long? firstGold = null, lastGold = null, prevGold = null, prevKills = null, lastVaultGold = null;
        long earned = 0, spent = 0, sold = 0, pickSold = 0, mailMarket = 0, mailOther = 0, vaultIn = 0, vaultOut = 0;
        long brewSpent = 0, buyPotionsSpent = 0, feathersSpent = 0, repairSpent = 0, warpSpent = 0, marketDepositSpent = 0, lifeBuySpent = 0, killsTotal = 0;
        long pendingShopSold = 0, pendingShopPaid = 0, pendingPickSold = 0, pendingWarpCost = 0;
        long pendingMailGold = 0, pendingVaultIn = 0, pendingVaultOut = 0;
        var seenVaultKeys = new HashSet<string>();
        var seenMailKeys = new HashSet<string>();
        bool hasKills = false;
        long deathSpent = 0;
        int unpaidDeaths = 0; // ตายแล้วแต่ยังไม่เห็นยอดเงินรอบใหม่

        void CloseFarm(DateTimeOffset at)
        {
            if (farmMap == null) return;
            farm[farmMap] = farm.GetValueOrDefault(farmMap) + (at - farmSince);
            farmMap = null;
        }

        // รีเซ็ตกลางรอบ: ตัวนับกลับเป็น 0 แต่จำสถานะตอนนั้นไว้ (ฟาร์มอยู่แมปไหน หลุดอยู่ไหม เลเวล/เงิน/มอนที่ฆ่า ณ ตอนนั้น = จุดเริ่มนับใหม่)
        void Reset(DateTimeOffset at)
        {
            farm.Clear();
            farmSince = at;
            if (discSince != null) discSince = at;
            disc = TimeSpan.Zero;
            ok = fail = deaths = potions = trips = 0;
            lastStep = lastFail = null;
            returns.Clear(); backups.Clear(); deathNotes.Clear(); bossKills.Clear();
            first = last;
            // ขาย/จ่าย/โอนก่อนรีเซ็ตที่ยอดเงินยังไม่ขยับตาม: คิดเข้ายอดตั้งต้นเลย ไม่งั้นจะไปโผล่เป็นรายรับ-รายจ่ายหลังรีเซ็ต
            if (prevGold is { } g)
                prevGold = Math.Max(0, g + pendingShopSold + pendingPickSold + pendingMailGold + pendingVaultOut - pendingShopPaid - pendingWarpCost - pendingVaultIn);
            firstGold = lastGold = prevGold;
            earned = spent = sold = pickSold = mailMarket = mailOther = vaultIn = vaultOut = 0;
            brewSpent = buyPotionsSpent = feathersSpent = repairSpent = warpSpent = marketDepositSpent = lifeBuySpent = killsTotal = 0;
            pendingShopSold = pendingShopPaid = pendingPickSold = pendingWarpCost = pendingMailGold = pendingVaultIn = pendingVaultOut = 0;
            deathSpent = 0; unpaidDeaths = 0;
        }

        bool reset = since == null;
        foreach (var e in list)
        {
            var t = T(e);
            if (!reset && t >= since!.Value) { Reset(since.Value); reset = true; }
            var type = S(e, "type");
            switch (type)
            {
                case "farm_confirmed":
                    CloseFarm(t);
                    farmMap = S(e, "map");
                    farmSince = t;
                    break;
                case "farm_end":
                    CloseFarm(t);
                    break;
                case "disconnected":
                    CloseFarm(t);
                    discSince ??= t;
                    break;
                case "reconnected":
                    if (discSince is { } d) { disc += t - d; discSince = null; }
                    break;
                case "result":
                    ok++;
                    lastStep = S(e, "step");
                    break;
                case "recover_fail":
                    fail++;
                    lastStep = S(e, "step");
                    lastFail = $"{S(e, "title")}: {S(e, "reason")}";
                    break;
                case "action":
                    lastStep = S(e, "step");
                    break;
                case "progress":
                    if (int.TryParse(S(e, "lv"), out var lv) && double.TryParse(S(e, "exp"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var xp))
                    {
                        first ??= (lv, xp);
                        last = (lv, xp);
                    }
                    if (LongField(e, "vault_gold") is { } vg)
                        lastVaultGold = vg;
                    if (long.TryParse(S(e, "gold"), out var gold))
                    {
                        // กันค่า 0 ชั่วคราวตอนเปลี่ยนหน้า/โหลด (เช่น 100,000 -> 0 -> 100,000) ไม่ให้บวกรายรับ-รายจ่ายหลอก
                        // แต่ถ้ามีฝากเข้าคลังรอกระทบยอดอยู่ ยอมรับค่า 0 ได้ (ฝากเงินหมดตัวจริง)
                        if (!(gold == 0 && prevGold is > 0 && pendingVaultIn <= 0))
                        {
                            firstGold ??= gold;
                            if (prevGold is { } pg)
                            {
                                var rawDelta = gold - pg;
                                // เกมหักราว 1% ของเงินในตัวต่อการตาย · เพดาน 2% กันรายจ่ายอื่นในช่วงเดียวกันถูกนับเป็นค่าตาย
                                void TakeDeathLoss(long lost)
                                {
                                    if (unpaidDeaths > 0) deathSpent += Math.Min(lost, pg / 50 * unpaidDeaths);
                                }
                                var knownNet = (pendingShopSold + pendingPickSold + pendingMailGold + pendingVaultOut)
                                             - (pendingShopPaid + pendingWarpCost + pendingVaultIn);
                                if (pendingShopSold > 0 || pendingShopPaid > 0 || pendingPickSold > 0 || pendingWarpCost > 0
                                    || pendingMailGold > 0 || pendingVaultIn > 0 || pendingVaultOut > 0)
                                {
                                    // แยกยอดขาย/ซื้อ/ซ่อม/วาร์ป/จดหมาย/โอนคลังเต็มจำนวนไม่ให้หักกลบกันเอง
                                    earned += pendingShopSold + pendingPickSold + pendingMailGold;
                                    spent += pendingShopPaid + pendingWarpCost;
                                    var otherDelta = rawDelta - knownNet;
                                    if (otherDelta > 0) earned += otherDelta;
                                    else if (otherDelta < 0) { spent += -otherDelta; TakeDeathLoss(-otherDelta); }
                                    pendingShopSold = 0; pendingShopPaid = 0; pendingPickSold = 0; pendingWarpCost = 0;
                                    pendingMailGold = 0; pendingVaultIn = 0; pendingVaultOut = 0;
                                }
                                else
                                {
                                    if (rawDelta > 0) earned += rawDelta;
                                    else if (rawDelta < 0) { spent += -rawDelta; TakeDeathLoss(-rawDelta); }
                                }
                            }
                            prevGold = gold;
                            lastGold = gold;
                            unpaidDeaths = 0;
                        }
                    }
                    if (long.TryParse(S(e, "kills"), out var kl))
                    {
                        hasKills = true;
                        if (prevKills is { } pk && kl > pk) killsTotal += kl - pk;
                        prevKills = kl;
                    }
                    break;
                case "shop_trip":
                    trips++;
                    var det = S(e, "detail");
                    var sAmt = LongField(e, "sold") ?? SoldIn(det);
                    var rAmt = LongField(e, "paid_repair") ?? RepairIn(det);
                    // กันบั๊ก log เก่าที่เคยเก็บ % ความทน (เช่น "ซ่อมของ 82% → 100%") เป็น paid_repair: 82
                    if (rAmt > 0 && LongField(e, "paid_brew") == null && det != null && det.Contains($"ซ่อมของ {rAmt}%") && RepairIn(det) == 0) rAmt = 0;
                    long bAmt, uAmt, fAmt, pAmt;
                    if (LongField(e, "paid_brew") is { } eb)
                    {
                        bAmt = eb;
                        uAmt = LongField(e, "paid_buy") ?? 0;
                        fAmt = LongField(e, "paid_feathers") ?? 0;
                        pAmt = bAmt + uAmt + fAmt;
                    }
                    else
                    {
                        pAmt = LongField(e, "paid_potions") ?? Math.Max(0, PaidIn(det) - RepairIn(det));
                        bAmt = BrewIn(det);
                        fAmt = FeathersIn(det);
                        uAmt = Math.Max(0, pAmt - bAmt - fAmt);
                    }
                    sold += sAmt;
                    brewSpent += bAmt;
                    buyPotionsSpent += uAmt;
                    feathersSpent += fAmt;
                    repairSpent += rAmt;
                    pendingShopSold += sAmt;
                    pendingShopPaid += pAmt + rAmt;
                    break;
                case "market_post":
                    if (LongField(e, "deposit") is { } dep && dep > 0)
                    {
                        marketDepositSpent += dep;
                        pendingShopPaid += dep;
                    }
                    break;
                case "sell_picks":
                    var pkAmt = LongField(e, "gold") ?? SoldIn(S(e, "detail"));
                    pickSold += pkAmt;
                    pendingPickSold += pkAmt;
                    break;
                case "mail_claim":
                    var mKey = S(e, "key");
                    if (!string.IsNullOrEmpty(mKey) && !seenMailKeys.Add(mKey)) break;
                    var mGold = LongField(e, "gold") ?? 0;
                    var mMkt = LongField(e, "market_gold") ?? 0;
                    var mOth = LongField(e, "other_gold") ?? Math.Max(0, mGold - mMkt);
                    if (mGold <= 0) mGold = mMkt + mOth;
                    if (mGold > 0)
                    {
                        mailMarket += mMkt;
                        mailOther += mOth;
                        pendingMailGold += mGold;
                    }
                    break;
                case "vault_coin":
                    var vKey = S(e, "key");
                    if (!string.IsNullOrEmpty(vKey) && !seenVaultKeys.Add(vKey)) break;
                    if (LongField(e, "vault_coins") is { } vc && vc >= 0) lastVaultGold = vc;
                    var vAmt = LongField(e, "coins") ?? 0;
                    if (vAmt > 0)
                    {
                        var vOp = S(e, "op");
                        if (vOp == "in") { vaultIn += vAmt; pendingVaultIn += vAmt; }
                        else if (vOp == "out") { vaultOut += vAmt; pendingVaultOut += vAmt; }
                    }
                    break;
                case "warp":
                    if (LongField(e, "cost") is { } wc && wc > 0)
                    {
                        warpSpent += wc;
                        pendingWarpCost += wc;
                    }
                    break;
                case "season_life":
                    if (S(e, "action") == "travel_spot" && WarpCostIn(S(e, "detail")) is > 0 and var lwc)
                    {
                        warpSpent += lwc;
                        pendingWarpCost += lwc;
                    }
                    else if (LongField(e, "cost") is > 0 and var lbc)
                    {
                        lifeBuySpent += lbc;
                        pendingShopPaid += lbc;
                    }
                    break;
                case "dead":
                    deaths++;
                    unpaidDeaths++;
                    deathNotes.Add(new DeathNote(t, e["map"]?.ToString(), e["by"]?.ToString() is { Length: > 0 } by ? by : null,
                        int.TryParse(e["by_lv"]?.ToString(), out var byLv) ? byLv : null, e["by_kind"]?.ToString(), e["cause"]?.ToString(), e["boss"]?.ToString()));
                    break;
                case "boss_kill":
                    bossKills.Add((t, e["name"]?.ToString() ?? S(e, "boss") ?? "?", e["map"]?.ToString(), int.TryParse(S(e, "n"), out var bn) ? bn : 1));
                    break;
                case "potion":
                    potions++;
                    break;
                case "backup_timer":
                    backups.Add(t);
                    break;
                case "main_return_ordered":
                    returns.Add((t, null));
                    break;
                case "main_confirmed":
                    if (returns.Count > 0 && returns[^1].Item2 == null) returns[^1] = (returns[^1].Item1, t);
                    break;
            }
        }

        if (!reset) Reset(since!.Value); // ยังไม่มีอะไรเกิดขึ้นหลังรีเซ็ต
        var start = since ?? (list.Count > 0 ? T(list[0]) : null);
        var end = list.Count > 0 ? T(list[^1]) : (DateTimeOffset?)null;
        if (end < start) end = start;
        if (end is { } en)
        {
            CloseFarm(en);
            if (discSince is { } d) disc += en - d;
        }
        var total = start is { } s && end is { } e2 ? e2 - s : TimeSpan.Zero;
        var farmTotal = farm.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b);
        var unclear = total - farmTotal - disc;
        if (unclear < TimeSpan.Zero) unclear = TimeSpan.Zero;

        // ถ้ารอบจบหลัง shop_trip/warp/mail_claim โดยยังไม่มี progress ปิดท้าย
        // ให้ทบยอดรายรับ-รายจ่ายที่รู้แน่ชัดเข้า earned/spent และ lastGold ด้วย (ไม่รวม vault ซึ่งหักไว้ใน SettledVaultNet แล้ว)
        long pendingIncomeNet = (pendingShopSold + pendingPickSold + pendingMailGold) - (pendingShopPaid + pendingWarpCost);
        if (pendingShopSold > 0 || pendingShopPaid > 0 || pendingPickSold > 0 || pendingWarpCost > 0 || pendingMailGold > 0)
        {
            earned += pendingShopSold + pendingPickSold + pendingMailGold;
            spent += pendingShopPaid + pendingWarpCost;
            if (lastGold is { } lg) lastGold = Math.Max(0, lg + pendingIncomeNet);
        }
        return new NightSummary
        {
            SessionId = sessionId,
            Since = since,
            Start = start,
            End = end,
            FarmByMap = farm,
            Disconnected = disc,
            Unclear = unclear,
            RecoverOk = ok,
            RecoverFail = fail,
            LastStep = lastStep,
            LastFailure = lastFail,
            MainReturns = returns,
            BackupStarts = backups,
            First = first,
            Last = last,
            Deaths = deaths,
            DeathNotes = deathNotes,
            BossKills = bossKills,
            Potions = potions,
            FirstGold = firstGold,
            LastGold = lastGold,
            LastVaultGold = lastVaultGold,
            GoldEarned = earned,
            GoldSpent = spent,
            Sold = sold,
            PickSold = pickSold,
            MailMarketGold = mailMarket,
            MailOtherGold = mailOther,
            VaultDeposited = vaultIn,
            VaultWithdrawn = vaultOut,
            SettledVaultNet = (vaultIn - pendingVaultIn) - (vaultOut - pendingVaultOut),
            BrewSpent = brewSpent,
            BuyPotionsSpent = buyPotionsSpent,
            FeathersSpent = feathersSpent,
            RepairSpent = repairSpent,
            WarpSpent = warpSpent,
            DeathSpent = deathSpent,
            MarketDepositSpent = marketDepositSpent,
            LifeBuySpent = lifeBuySpent,
            ShopTrips = trips,
            Kills = hasKills ? killsTotal : null,
        };
    }

    public string ToThaiText(TimeZoneInfo tz)
    {
        string L(DateTimeOffset? t) => t is { } v ? TimeZoneInfo.ConvertTime(v, tz).ToString("dd/MM HH:mm") : "-";
        static string D(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} ชม. {t.Minutes} นาที" : $"{(int)t.TotalMinutes} นาที";
        var sb = new StringBuilder();
        sb.AppendLine($"รอบ {SessionId}" + (Since != null ? " (นับตั้งแต่กดรีเซ็ตค่า)" : ""));
        sb.AppendLine($"เริ่ม {L(Start)}  ถึง {L(End)}  ({D((End ?? default) - (Start ?? default))})");
        if (First is { } f && Last is { } l)
        {
            // EXP is % of the current level: gained = whole levels + difference in %.
            var gained = (l.lv - f.lv) * 100 + (l.exp - f.exp);
            sb.AppendLine($"เลเวล {f.lv} ({f.exp:0.00}%) → {l.lv} ({l.exp:0.00}%) · เพิ่ม {l.lv - f.lv} เลเวล (รวมประมาณ {gained:0.0}% ของเลเวล)");
        }
        if (GoldGained is { } gg)
        {
            var vaultTail = LastVaultGold is { } vg2 ? $" (คลังร่วม {vg2:N0})" : "";
            sb.AppendLine($"เงินในตัว {FirstGold:N0} → {LastGold:N0} · ได้ +{GoldEarned:N0} · ใช้ -{GoldSpent:N0} · สุทธิ {(gg >= 0 ? "+" : "")}{gg:N0} · เหลือ {LastGold:N0}{vaultTail}");
            if (GoldEarned > 0)
            {
                var ins = new List<string>();
                if (Sold > 0) ins.Add($"ขายร้าน +{Sold:N0}");
                if (PickSold > 0) ins.Add($"ขายที่ติ๊ก +{PickSold:N0}");
                if (MailMarketGold > 0) ins.Add($"จดหมายตลาด +{MailMarketGold:N0}");
                if (MailOtherGold > 0) ins.Add($"จดหมายรางวัล/อื่น ๆ +{MailOtherGold:N0}");
                if (DropOrOtherGold > 0) ins.Add($"ดรอปจากมอน/ในเกม +{DropOrOtherGold:N0}");
                sb.AppendLine("  • รายรับ: " + string.Join(" · ", ins));
            }
            if (GoldSpent > 0)
            {
                var outs = new List<string>();
                if (BrewSpent > 0) outs.Add($"ต้มยา -{BrewSpent:N0}");
                if (BuyPotionsSpent > 0) outs.Add($"ซื้อยา -{BuyPotionsSpent:N0}");
                if (FeathersSpent > 0) outs.Add($"ขนนกไออุ่น -{FeathersSpent:N0}");
                if (RepairSpent > 0) outs.Add($"ซ่อมอุปกรณ์ -{RepairSpent:N0}");
                if (WarpSpent > 0) outs.Add($"ค่าวาร์ป -{WarpSpent:N0}");
                if (DeathSpent > 0) outs.Add($"เสียตอนตาย -{DeathSpent:N0}");
                if (MarketDepositSpent > 0) outs.Add($"มัดจำตลาดกลาง -{MarketDepositSpent:N0}");
                if (LifeBuySpent > 0) outs.Add($"อาชีพเสริม -{LifeBuySpent:N0}");
                if (OtherSpent > 0) outs.Add($"ใช้จ่ายในเกมนอกระบบแอป -{OtherSpent:N0}");
                sb.AppendLine("  • รายจ่าย: " + string.Join(" · ", outs));
            }
            if (VaultDeposited > 0 || VaultWithdrawn > 0)
                sb.AppendLine($"  • ฝากเข้าคลังร่วม (ไม่นับเป็นรายจ่าย): ฝาก {VaultDeposited:N0}"
                    + (VaultWithdrawn > 0 ? $" · ถอน {VaultWithdrawn:N0}" : ""));
        }
        if (Kills is { } km)
            sb.AppendLine($"ฆ่ามอน {km:N0} ตัว" + (KillsPerHour is { } kph ? $" ({kph:N0} ตัว/ชม.)" : ""));
        sb.AppendLine($"ตาย {Deaths} ครั้ง · แอปกินยาแดงให้ {Potions} ครั้ง");
        foreach (var k in DeathsByKiller) sb.AppendLine($"  • {k.Killer}: {k.Notes.Count} ครั้ง ({string.Join(", ", k.Notes.Select(d => TimeZoneInfo.ConvertTime(d.At, tz).ToString("HH:mm")))})");
        if (BossKills.Count > 0) sb.AppendLine($"ล้มบอส {BossKillTotal} ครั้ง: {string.Join(" · ", BossKillsByName.Select(k => $"{k.Name} {k.Count}"))}");
        sb.AppendLine($"ฟาร์มที่ยืนยันได้รวม {D(FarmTotal)}");
        foreach (var kv in FarmByMap.OrderByDescending(k => k.Value))
            sb.AppendLine($"  • {kv.Key}: {D(kv.Value)}");
        sb.AppendLine($"หลุดจากเกม {D(Disconnected)} · สถานะไม่ชัด/เดินทาง/รอ {D(Unclear)}");
        sb.AppendLine($"กู้สำเร็จ {RecoverOk} ครั้ง · ล้มเหลว {RecoverFail} ครั้ง");
        foreach (var b in BackupStarts) sb.AppendLine($"เริ่มนับรอบสำรอง {L(b)}");
        foreach (var (o, c) in MainReturns)
            sb.AppendLine($"สั่งกลับแมปหลัก {L(o)} · ยืนยันฟาร์มหลัก {(c is null ? "ยังไม่ยืนยัน" : L(c))}");
        sb.AppendLine($"ขั้นล่าสุด: {LastStep ?? "-"}");
        if (LastFailure != null) sb.AppendLine($"ล้มเหลวล่าสุด: {LastFailure}");
        return sb.ToString();
    }

    /// <summary>ยอดขายจากข้อความ shop_trip เช่น "ขายอุปกรณ์ 46 ชิ้น วัตถุดิบ 17 ชนิด ได้ 80,595"</summary>
    internal static long SoldIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ขาย[^·]*?ได้ ([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    internal static long PaidIn(string? detail)
    {
        if (detail == null) return 0;
        long sum = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(detail, @"จ่าย ([\d,]+)"))
            if (long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v)) sum += v;
        return sum;
    }

    internal static long BrewIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ต้ม [^·]*?จ่าย ([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    internal static long FeathersIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ขนนก[^·]*?จ่าย ([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    internal static long RepairIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"ซ่อม[^·]*?จ่าย ([\d,]+)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    internal static long WarpCostIn(string? detail)
    {
        if (detail == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"\(([\d,]+)\s*เหรียญ\)");
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var v) ? v : 0;
    }

    static long? LongField(JsonObject e, string k) =>
        long.TryParse(S(e, k), out var v) ? v : null;

    static DateTimeOffset T(JsonObject e) => DateTimeOffset.Parse(e["t"]!.GetValue<string>());
    static string? S(JsonObject e, string k) => e[k]?.ToString();
}
