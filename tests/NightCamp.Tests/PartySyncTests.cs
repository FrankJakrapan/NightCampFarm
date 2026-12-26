using NightCamp.Core;

namespace NightCamp.Tests;

public sealed class PartySyncTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 24, 15, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public async Task Leader_PublishesMapAndQuotaRotation_FollowerFollowsViaFriendWarpAndChannel()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-ps-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var sync = new PartySyncStore(Path.Combine(dir, "party-sync.json"));
            var book = new List<MapInfo>
            {
                new("ที่ราบสูง", FakeWorld.Main, 90, 99) { Spawns = 41, MatDrops = [new("mat_main", "กรงเล็บ", 20, 0.3, true)] },
                new("ที่ราบสูง", FakeWorld.Backup1, 90, 99) { Spawns = 30, MatDrops = [new("mat_bak1", "เกล็ด", 22, 0.3, true)] },
            };

            var w1 = new FakeWorld(clock)
            {
                Selected = 2, // Rush Bullet
                Level = 99,
                Channel = 35,
                InParty = true,
                Book = book,
                MatEcon = new MatEconomySnapshot(1, 1,
                    new Dictionary<string, int>(),
                    new Dictionary<string, int> { ["mat_main"] = 20, ["mat_bak1"] = 22 },
                    new Dictionary<string, int> { ["mat_main"] = 20, ["mat_bak1"] = 22 },
                    new Dictionary<string, int>(), new Dictionary<string, int>()),
            };
            var s1 = new AppSettings
            {
                CharacterName = "Rush Bullet",
                MainMap = new() { Region = "ที่ราบสูง", Name = FakeWorld.Main },
                BackupEnabled = true,
                BackupMaps = [new() { Region = "ที่ราบสูง", Name = FakeWorld.Backup1 }],
                PartySync = PartySyncMode.Leader,
                LevelRangeOn = false,
                MatQuotaOn = true,
                MatQuotaMinPercent = 80,
                MatQuotaRotateMap = true,
            };
            var e1 = new Engine(w1, clock, s1, new StateStore(Path.Combine(dir, "s1.json")), new EventLog(Path.Combine(dir, "l1"), clock, s1.Log, "l1")) { PartySync = sync };

            var w2 = new FakeWorld(clock)
            {
                Selected = 0, // JuuJuu
                Map = FakeWorld.Camp,
                AutoOn = false,
                Level = 92,
                Channel = 35,
                InParty = true,
                Book = book,
                MatEcon = new MatEconomySnapshot(1, 1,
                    new Dictionary<string, int> { ["mat_main"] = 1400 },
                    new Dictionary<string, int> { ["mat_main"] = 16 },
                    new Dictionary<string, int> { ["mat_main"] = 20 },
                    new Dictionary<string, int>(), new Dictionary<string, int>()),
            };
            var s2 = new AppSettings
            {
                CharacterName = "JuuJuu",
                MainMap = new() { Region = "เมือง", Name = "คนละแมป" },
                PartySync = PartySyncMode.Follower,
                PartyLeaderName = "Rush Bullet",
                PartyWarpViaFriend = true,
                PartyFollowChannel = true,
                LevelRangeOn = false,
                MatQuotaOn = true, // เต็มโควต้าแล้วห้ามย้ายแมปหนีหัวตี้เอง
                MatQuotaMinPercent = 80,
                MatQuotaRotateMap = true,
            };
            var e2 = new Engine(w2, clock, s2, new StateStore(Path.Combine(dir, "s2.json")), new EventLog(Path.Combine(dir, "l2"), clock, s2.Log, "l2")) { PartySync = sync };

            // 1) Leader ออกไปฟาร์มแมปหลัก, Follower กดวาร์ปหน้าเพื่อนตามไปถึงแมปเดียวกัน
            for (int i = 0; i < 4; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await e1.TickAsync(CancellationToken.None); }
            for (int i = 0; i < 4; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await e2.TickAsync(CancellationToken.None); }
            Assert.Equal(FakeWorld.Main, w1.Map);
            Assert.Equal(FakeWorld.Main, w2.Map);
            Assert.True(w2.FriendWarps >= 1);

            // 2) Leader เต็มโควต้าแล้วย้ายไป Backup1 และเปลี่ยน CH -> Follower ตามไปทั้งแมปและ CH (โดยไม่ย้ายเองแม้โควต้าตัวเองเต็มก่อน)
            w1.MatEcon = w1.MatEcon with
            {
                SoldToday = new Dictionary<string, int> { ["mat_main"] = 1400 },
                MarketPrices = new Dictionary<string, int> { ["mat_main"] = 16, ["mat_bak1"] = 22 },
                StoreCounts = new Dictionary<string, int> { ["mat_main"] = 1400 },
            };
            w1.Channel = 88;
            clock.Advance(TimeSpan.FromSeconds(35));
            await e1.TickAsync(CancellationToken.None);
            await e1.TickAsync(CancellationToken.None);
            Assert.Equal(FakeWorld.Backup1, e1.CurrentTarget.Name);

            for (int i = 0; i < 4; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await e2.TickAsync(CancellationToken.None); }
            Assert.Equal(FakeWorld.Backup1, w2.Map);
            Assert.Equal(88, w2.Channel);

            // 3) ถ้าย้ายด้วยหน้าเพื่อนไม่ได้ -> Fallback ไปย้าย CH + วาร์ปแมปปกติได้เองไม่ค้าง
            w1.Channel = 42;
            w2.FriendWarpError = "ปุ่มวาร์ปใช้งานไม่ได้";
            clock.Advance(TimeSpan.FromSeconds(10));
            await e1.TickAsync(CancellationToken.None);
            for (int i = 0; i < 20; i++)
            {
                clock.Advance(TimeSpan.FromSeconds(5));
                await e2.TickAsync(CancellationToken.None);
                if (w2.Channel == 42 && w2.Map == FakeWorld.Backup1) break;
            }
            Assert.Equal(42, w2.Channel);
            Assert.Equal(FakeWorld.Backup1, w2.Map);

            // 4) Leader กดหยุด -> Follower ไม่ยืนฟาร์มโดดเดี่ยว กลับแคมป์รอ
            e1.Shutdown("กดหยุด");
            clock.Advance(TimeSpan.FromSeconds(10));
            for (int i = 0; i < 3; i++) { clock.Advance(TimeSpan.FromSeconds(5)); await e2.TickAsync(CancellationToken.None); }
            Assert.Equal(FakeWorld.Camp, w2.Map);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void PartyRules_LabelsMatchInGamePartyWindow()
    {
        Assert.Equal("ใครเจอคนนั้นได้", PartyRules.LootLabel("f"));
        Assert.Equal("ผลัดกันรับ", PartyRules.LootLabel("t"));
        Assert.Equal("สุ่มให้สมาชิก", PartyRules.LootLabel("r"));
        Assert.Equal("หัวตี้เก็บ", PartyRules.LootLabel("l"));
        Assert.Equal("ต่างคนต่างได้", PartyRules.ExpLabel("o"));
        Assert.Equal("แบ่งเท่ากัน", PartyRules.ExpLabel("e"));
        Assert.Equal("แยกตี", PartyRules.GroupLabel("s"));
        Assert.Equal("เกาะกลุ่ม", PartyRules.GroupLabel("g"));
        Assert.Equal("ทันที", PartyRules.WaitLabel(6));
        Assert.Equal("3 นาที", PartyRules.WaitLabel(180));
        Assert.Equal("5 นาที", PartyRules.WaitLabel(300));
    }

    [Fact]
    public async Task FriendWarp_WhenCommandStallsOrFails_FallsBackToNormalTravelWithoutStuckCooldown()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-fw-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(T0);
            var w2 = new FakeWorld(clock) { Selected = 1, Map = FakeWorld.Main, Channel = 39 }; // Z3ez ใน FakeWorld
            w2.FriendWarpError = "กดวาร์ปหน้าเพื่อนแล้วแต่ยังอยู่ที่ ห้องสูบน้ำเหมืองท่วม";
            var store = new PartySyncStore(Path.Combine(dir, "party-sync.json"));
            store.PublishLeader(new PartyLeaderState(
                Character: "Rush Bullet",
                Channel: "39",
                TargetMap: new() { Region = "เหมือง", Name = FakeWorld.Backup1 },
                CurrentMap: FakeWorld.Backup1,
                CurrentMapId: "bak1",
                Farming: true,
                AtCamp: false,
                BossHunting: false,
                Running: true,
                UpdatedUtc: T0));

            var s2 = new AppSettings
            {
                CharacterSlot = 2,
                MainMap = new() { Region = "เหมือง", Name = FakeWorld.Main },
                PartySync = PartySyncMode.Follower,
                PartyLeaderName = "Rush Bullet",
                PartyWarpViaFriend = true,
                PartyFollowChannel = true,
                LevelRangeOn = false,
            };
            var e2 = new Engine(w2, clock, s2, new StateStore(Path.Combine(dir, "s2.json")), new EventLog(Path.Combine(dir, "l2"), clock, s2.Log, "boot"))
            {
                PartySync = store,
            };

            for (int i = 0; i < 20; i++)
            {
                clock.Advance(TimeSpan.FromSeconds(5));
                store.PublishLeader(new PartyLeaderState(
                    Character: "Rush Bullet",
                    Channel: "39",
                    TargetMap: new() { Region = "เหมือง", Name = FakeWorld.Backup1 },
                    CurrentMap: FakeWorld.Backup1,
                    CurrentMapId: "bak1",
                    Farming: true,
                    AtCamp: false,
                    BossHunting: false,
                    Running: true,
                    UpdatedUtc: clock.UtcNow));
                await e2.TickAsync(CancellationToken.None);
                if (w2.Map == FakeWorld.Backup1) break;
            }
            Assert.Equal(FakeWorld.Backup1, w2.Map);
            Assert.Null(e2.State.CooldownUntilUtc);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void GoldTradeRequest_PersistsExpiresAndClearsProperly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-gt-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "party-sync.json");
            var store = new PartySyncStore(path);
            var req = new GoldTradeRequest("Z3ez", "Rush Bullet", 150_000, "81", true, T0);
            store.PublishTradeRequest(req);

            var reader = new PartySyncStore(path);
            Assert.NotNull(reader.GetTradeRequest("Rush Bullet", T0 + TimeSpan.FromSeconds(30)));
            Assert.Null(reader.GetTradeRequest("OtherChar", T0 + TimeSpan.FromSeconds(30)));
            Assert.Null(reader.GetTradeRequest("Rush Bullet", T0 + TimeSpan.FromMinutes(3)));

            reader.ClearTradeRequest("Z3ez");
            var reader2 = new PartySyncStore(path);
            Assert.Null(reader2.GetTradeRequest("Rush Bullet", T0 + TimeSpan.FromSeconds(30)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void NewAutomationFeatures_AreOffByDefault()
    {
        var s = new AppSettings();
        Assert.False(s.PartyAutoRejoin);
        Assert.False(s.GoldTradeOn);
        Assert.False(s.VaultDepositOn);
    }
}
