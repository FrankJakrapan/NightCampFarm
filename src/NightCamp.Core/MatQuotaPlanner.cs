namespace NightCamp.Core;

/// <summary>
/// วางแผนการขายวัสดุตามโควต้า % ราคา การตรวจความอิ่มตัวของแมป (ขายถึง % + เก็บเข้าคลังครบจำนวน)
/// และการหาแมปฟาร์มเงินต่อเมื่อแมปหลักและแมปสำรองเต็มโควต้าแล้ว
/// </summary>
public static class MatQuotaPlanner
{
    /// <summary>
    /// จำนวนขายต่อวันสูงสุดต่อ 1 ชนิด ก่อนราคาลุงโกโก้จะต่ำกว่า <paramref name="minPercent"/>%
    /// (อ้างอิงสูตรเกม NC.Econ.flow: 400 ชิ้นแรกได้ 100% จากนั้นลด 1% ทุก 50 ชิ้น และตันต่ำสุด 40% ที่ 3,400 ชิ้น)
    /// </summary>
    public static int DailyQuota(int minPercent)
    {
        int p = Math.Clamp(minPercent, 40, 100);
        return p >= 100 ? 400 : 400 + ((100 - p) * 50);
    }

    /// <summary>จำนวนชิ้นเป้าหมายในคลัง+ตัว ต่อ 1 ชนิด (อัตโนมัติ = โควต้า 1 วันเต็ม หรือใช้ค่าที่ผู้ใช้ตั้งเอง)</summary>
    public static int StoreCap(AppSettings s) =>
        s.MatQuotaStoreAuto ? DailyQuota(s.MatQuotaMinPercent) : Math.Clamp(s.MatQuotaStoreCap, 0, 100_000);

    /// <summary>วัสดุที่ผู้ใช้ตั้งไม่ขาย: ลิสต์ที่เก็บไว้ หรือวัสดุคราฟผ้าคลุม (ถ้าเปิดไว้)</summary>
    public static bool IsKept(string id, AppSettings s, MatEconomySnapshot? econ) =>
        s.KeepMaterialIds.Contains(id) || s.KeepCraftMats && econ?.CraftMatIds?.Contains(id) == true;

    /// <summary>วัตถุดิบหลักที่ใช้วัดความอิ่มตัวของแมป (ไม่รวมชนิดที่ตั้งไม่ขาย · เน้นของดรอปหลักระดับบนของแมป เพื่อไม่ให้ของรองดรอปช้าดึงจนของหลักล้นคลัง)</summary>
    public static IReadOnlyList<MapMatDrop> TrackedDrops(MapInfo info, AppSettings s, MatEconomySnapshot? econ = null)
    {
        if (info.MatDrops is not { Count: > 0 } drops) return [];
        var list = drops.Where(d => !IsKept(d.Id, s, econ)).ToList();
        var core = list.Where(d => d.Core).ToList();
        var pool = core.Count > 0 ? core : list;
        if (pool.Count <= 1) return pool;
        double topRate = pool.Max(d => d.RatePerKill);
        return topRate > 0 ? pool.Where(d => d.RatePerKill >= topRate * 0.85).ToList() : pool;
    }

    /// <summary>วัตถุดิบชนิดนี้ครบโควต้าวัน (ขายถึง % แล้ว และมีในคลัง+ตัวครบเพดานแล้ว) หรือยัง</summary>
    public static bool IsDropSaturated(MapMatDrop drop, AppSettings s, MatEconomySnapshot econ)
    {
        int daily = DailyQuota(s.MatQuotaMinPercent);
        int cap = StoreCap(s);
        int sold = econ.SoldCount(drop.Id);
        int have = econ.BagCounts.GetValueOrDefault(drop.Id) + econ.StoreCounts.GetValueOrDefault(drop.Id);
        return sold >= daily && have >= cap;
    }

    /// <summary>วัตถุดิบชนิดนี้เก็บเกินเพดานแล้ว (ขายครบโควต้า + เก็บถึง 110% ของเพดาน เพื่อกันของล้นคลัง)</summary>
    public static bool IsDropOverflowing(MapMatDrop drop, AppSettings s, MatEconomySnapshot econ)
    {
        int daily = DailyQuota(s.MatQuotaMinPercent);
        int cap = StoreCap(s);
        if (cap <= 0) return false;
        int overflow = (int)((cap * 11L + 9) / 10);
        int sold = econ.SoldCount(drop.Id);
        int have = econ.BagCounts.GetValueOrDefault(drop.Id) + econ.StoreCounts.GetValueOrDefault(drop.Id);
        return sold >= daily && have >= overflow;
    }

    /// <summary>แมปนี้อิ่มตัวแล้ว (วัตถุดิบหลัก ≥ 85% ของตัวสูงสุดครบทุกตัว หรือมีตัวใดตัวหนึ่งเกินเพดาน 110% แล้ว)</summary>
    public static bool IsMapSaturated(MapInfo? info, AppSettings s, MatEconomySnapshot econ)
    {
        if (info == null) return false;
        var tracked = TrackedDrops(info, s, econ);
        if (tracked.Count == 0) return false;
        return tracked.All(d => IsDropSaturated(d, s, econ))
            || tracked.Any(d => IsDropOverflowing(d, s, econ));
    }

    /// <summary>ข้อความสรุปความคืบหน้าของวัตถุดิบหลักในแมป (เน้นโชว์ตัวที่ยังไม่เต็มก่อน เพื่อไม่ให้ดูเหมือนเต็มแล้วแต่ไม่ย้าย)</summary>
    public static string? ProgressSummary(MapInfo? info, AppSettings s, MatEconomySnapshot econ)
    {
        if (info == null) return null;
        var tracked = TrackedDrops(info, s, econ);
        if (tracked.Count == 0) return null;
        int daily = DailyQuota(s.MatQuotaMinPercent);
        int cap = StoreCap(s);
        int done = tracked.Count(d => IsDropSaturated(d, s, econ));
        var pending = tracked
            .Where(d => !IsDropSaturated(d, s, econ))
            .OrderByDescending(d => d.RatePerKill * d.BasePrice)
            .FirstOrDefault();
        var focus = pending ?? tracked.OrderByDescending(d => d.RatePerKill * d.BasePrice).First();
        int sold = econ.SoldCount(focus.Id);
        int have = econ.BagCounts.GetValueOrDefault(focus.Id) + econ.StoreCounts.GetValueOrDefault(focus.Id);
        var tag = tracked.Count > 1 ? $" ({done}/{tracked.Count} ชิ้น)" : "";
        var prefix = pending != null && done > 0 ? "รอ " : "";
        return $"{prefix}{focus.Name}: ขาย {sold:N0}/{daily:N0} · เก็บ {have:N0}/{cap:N0}{tag}";
    }

    /// <summary>
    /// คะแนนความคุ้มค่าของแมปสำหรับโหมดคุมโควต้า (จำนวนมอนที่เกิด × มูลค่าคาดหวังของวัตถุดิบที่ยังไม่เต็มโควต้า)
    /// ยิ่งขายไม่ถึง % ได้ 1.0 · เกิน % แล้วแต่คลังยังไม่เต็มได้น้ำหนัก 0.55 ตามสัดส่วนที่ยังว่าง · เต็มแล้วได้ 0
    /// </summary>
    public static double ScoreMap(MapInfo info, AppSettings s, MatEconomySnapshot econ)
    {
        if (info.Spawns <= 0 || info.MatDrops is not { Count: > 0 }) return 0;
        int daily = DailyQuota(s.MatQuotaMinPercent);
        int cap = StoreCap(s);
        double evPerKill = 0;
        foreach (var d in info.MatDrops)
        {
            if (IsKept(d.Id, s, econ)) continue;
            int sold = econ.SoldCount(d.Id);
            int have = econ.BagCounts.GetValueOrDefault(d.Id) + econ.StoreCounts.GetValueOrDefault(d.Id);
            double weight;
            if (sold < daily) weight = 1.0;
            else if (cap > 0 && have < cap) weight = 0.55 * (cap - have) / cap;
            else weight = 0.0;
            evPerKill += d.RatePerKill * d.BasePrice * weight;
        }
        return info.Spawns * evPerKill;
    }

    /// <summary>
    /// หาแมปฟาร์มเงินต่อที่ยังไม่เต็มโควต้า ผ่านเกณฑ์เลเวล และได้มูลค่าคาดหวังสูงสุด
    /// </summary>
    public static MapInfo? PickBestMap(
        IReadOnlyList<MapInfo> book,
        AppSettings s,
        MatEconomySnapshot econ,
        int? charLv,
        IReadOnlyDictionary<string, DateTimeOffset> rejectedMaps,
        DateTimeOffset now,
        ISet<string>? excludeNames = null)
    {
        int minMonsterLv = Math.Clamp(s.MatQuotaMinMonsterLv, 1, 999);
        MapInfo? best = null;
        double bestScore = 0;
        foreach (var m in book)
        {
            if (m.Blocked != null || m.LvMax <= 0 || m.Spawns <= 0 || m.MatDrops is not { Count: > 0 }) continue;
            if (string.IsNullOrEmpty(m.Region) || m.Dungeon) continue;
            if (s.CampNames.Contains(m.Name)) continue;
            if (excludeNames != null && excludeNames.Contains(m.Name)) continue;
            if (rejectedMaps.TryGetValue(m.Name, out var until) && now < until) continue;
            if (m.LvMax < minMonsterLv) continue;
            if (s.LevelRangeOn && charLv is { } clv && m.LvMax > clv + s.LevelAbove) continue;
            if (s.ExcludedMobElementOf(m) != null) continue;
            if (IsMapSaturated(m, s, econ)) continue;
            double score = ScoreMap(m, s, econ);
            if (score > bestScore)
            {
                bestScore = score;
                best = m;
            }
        }
        return best;
    }

    /// <summary>จำนวนชิ้นรวมในคลังที่ขึ้นวันใหม่แล้วจริง (soldToday == 0 และราคากลับมา >= base) พร้อมเบิกขาย</summary>
    public static int ResetSellableStorePieces(AppSettings s, MatEconomySnapshot econ)
    {
        if (!s.MatQuotaSellFromStore) return 0;
        int total = 0;
        foreach (var (id, cnt) in econ.StoreCounts)
        {
            if (cnt <= 0 || IsKept(id, s, econ)) continue;
            if (s.KeepBossItems && econ.BossMatIds?.Contains(id) == true) continue;
            if (IsFilteredOutMaterial(id)) continue;
            if (!econ.IsDayReset(id)) continue;
            total += cnt;
        }
        return total;
    }

    /// <summary>จำนวนชิ้นรวมในคลังที่ยังเบิกมาขายวันนี้ได้ตามเกณฑ์ % ราคาที่ตั้ง (ยังขายไม่ครบ DailyQuota)</summary>
    public static int SellableStorePieces(AppSettings s, MatEconomySnapshot econ)
    {
        if (!s.MatQuotaSellFromStore || s.MatQuotaMinPercent <= 0) return 0;
        int daily = DailyQuota(s.MatQuotaMinPercent);
        int total = 0;
        foreach (var (id, cnt) in econ.StoreCounts)
        {
            if (cnt <= 0 || IsKept(id, s, econ)) continue;
            if (s.KeepBossItems && econ.BossMatIds?.Contains(id) == true) continue;
            if (IsFilteredOutMaterial(id)) continue;
            if (!econ.CanSellFromStore(id, s.MatQuotaMinPercent, daily)) continue;
            int bag = econ.BagCounts.GetValueOrDefault(id);
            int allow = Math.Min(cnt, Math.Max(0, daily - econ.SoldCount(id) - bag));
            if (allow > 0) total += allow;
        }
        return total;
    }

    public static bool IsFilteredOutMaterial(string id)
    {
        if (!id.StartsWith("mat_", StringComparison.Ordinal)) return true;
        if (id.Contains("rune", StringComparison.OrdinalIgnoreCase)
            || id.Contains("card", StringComparison.OrdinalIgnoreCase)
            || id.Contains("box", StringComparison.OrdinalIgnoreCase)
            || id.Contains("chest", StringComparison.OrdinalIgnoreCase)) return true;
        return id.StartsWith("mat_opt_stone", StringComparison.Ordinal)
            || id.StartsWith("mat_drill_stone", StringComparison.Ordinal)
            || id.StartsWith("mat_polish", StringComparison.Ordinal);
    }
}
