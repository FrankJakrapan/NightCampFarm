using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>ดันเจี้ยนจำลอง: นับรอบ เตรียมตัว 30 วิ สู้ตอน AUTO เปิด หีบ หมดเวลา และตายในห้อง</summary>
public sealed partial class FakeWorld
{
    public const string FleshMap = "โพรงเนื้อหนาม";
    public DungeonInfo? Dungeon { get; set; }
    public DungeonRoom? Room { get; set; }
    public int Chests { get; private set; }
    /// <summary>ต้องสู้กี่นาทีถึงจะผ่าน · ตายกี่ครั้งต่อจากนี้ (หลังสู้ 1 นาที)</summary>
    public double DungeonMinutes { get; set; } = 6;
    public int DungeonDeaths { get; set; }
    /// <summary>เกมปฏิเสธการเข้าด้วยเหตุผลนี้</summary>
    public string? DungeonRefuses { get; set; }
    /// <summary>กระเป๋าเต็ม: รับของในกล่องรางวัลไม่ได้</summary>
    public bool BagFull { get; set; }
    /// <summary>คำสั่งที่ส่งตอนยืนอยู่ในห้อง</summary>
    public List<GameCommand> RoomCommands { get; } = [];
    double _fought;
    DateTimeOffset _roomSince, _clearedAt;

    public static DungeonInfo NewDay(int level, int tickets = 0, int nmTickets = 0, int box = 0) => new(true, tickets,
        [.. new[] { ("easy", 40, 3), ("normal", 60, 2), ("hard", 80, 1) }.Select(t => new DungeonTierInfo(t.Item1, t.Item2, t.Item3, t.Item3, 0, 3, level < t.Item2, level >= t.Item2, false))],
        true, level < Dungeons.NightmareMinLv, nmTickets, box, 20);

    public Task<DungeonInfo?> ReadDungeonsAsync(CancellationToken ct) => Task.FromResult(Dungeon);

    CommandResult EnterDungeon(EnterDungeonCmd c)
    {
        if (DungeonRefuses is { } no) return CommandResult.Fail(no);
        if (Dungeon is not { } d) return CommandResult.Fail("ยังไม่เปิด");
        if (c.Kind == Dungeons.Nightmare)
        {
            int cost = int.Parse(c.Tier);
            if (d.NightmareTickets < cost) return CommandResult.Fail("ตั๋วไม่พอ");
            if (d.NightmareBox >= d.NightmareBoxLimit) return CommandResult.Fail("กล่องเต็ม");
            Dungeon = d with { NightmareTickets = d.NightmareTickets - cost };
        }
        else
        {
            var t = d.Daily.Single(x => x.Key == c.Tier);
            if (c.UseTicket)
            {
                if (d.DailyTickets == 0 || t.TicketsUsed >= t.TicketMax) return CommandResult.Fail("ตั๋วไม่พอ");
                t = t with { Left = t.Left + 1, TicketsUsed = t.TicketsUsed + 1 };
                d = d with { DailyTickets = d.DailyTickets - 1 };
            }
            if (t.Low || t.Left == 0) return CommandResult.Fail("รอบหมดแล้ว");
            t = t with { Left = t.Left - 1 };
            t = t with { CanEnter = t.Left > 0, CanTicket = t.Left == 0 && t.TicketsUsed < t.TicketMax };
            Dungeon = d with { Daily = [.. d.Daily.Select(x => x.Key == t.Key ? t : x)] };
        }
        EnterRoom(c.Kind, c.Tier);
        return CommandResult.Success();
    }

    public void EnterRoom(string kind, string tier)
    {
        Room = new(kind, tier, Prep: true, LeftSeconds: 900, Need: 10, MaxFalls: kind == Dungeons.Nightmare ? 3 : 0);
        Map = kind == Dungeons.Nightmare ? "งานวัดฝันร้าย" : FleshMap;
        AutoOn = false;
        _fought = 0;
        _roomSince = _clock.UtcNow;
    }

    void LeaveRoom() { Room = null; Map = Camp; AutoOn = false; }

    void SimulateDungeon(DateTimeOffset now, double minutes)
    {
        if (Room is not { } r) return;
        var age = now - _roomSince;
        r = r with { Prep = age < TimeSpan.FromSeconds(30), LeftSeconds = (int)Math.Max(0, 900 - age.TotalSeconds) };
        if (!r.Prep && AutoOn && Screen == GameScreen.InGame && !r.Cleared) _fought += minutes;
        if (DungeonDeaths > 0 && _fought >= 1 && !r.Cleared)
        {
            DungeonDeaths--; Deaths++; _fought = 0; Hp = 0; AutoOn = false; Screen = GameScreen.Dead;
            r = r with { Falls = r.Falls + (r.Kind == Dungeons.Nightmare ? 1 : 0) };
        }
        if (_fought >= DungeonMinutes && !r.Cleared)
        {
            r = r with { Cleared = true, ChestWaits = r.Kind == Dungeons.Daily };
            _clearedAt = now;
            if (r.Kind == Dungeons.Nightmare) Dungeon = Dungeon! with { NightmareBox = Dungeon.NightmareBox + 1 };
        }
        Room = r;
        if (r.Cleared && now - _clearedAt > TimeSpan.FromSeconds(60) || !r.Cleared && r.LeftSeconds == 0) LeaveRoom();
    }
}
