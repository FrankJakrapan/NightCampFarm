using System.Text.Json;
using System.Text.Json.Nodes;
using NightCamp.Cdp;
using NightCamp.Core;

namespace NightCamp.Tests;

public sealed class StopCancelsPendingClickTests
{
    /// <summary>CDP stub: every element lookup returns a point, every check passes; records mouse presses.</summary>
    sealed class StubCdp : ICdp
    {
        public int MousePresses;
        /// <summary>หน้าต่างเกมถูกย่อ · RestoreWorks = สั่งเปิดกลับแล้วเปิดได้จริง</summary>
        public bool Minimized, RestoreWorks = true;
        public int Restores;
        public Task<JsonElement> SendAsync(string method, object? p, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string json = method switch
            {
                "Browser.getWindowForTarget" => Minimized ? """{"windowId":1,"bounds":{"windowState":"minimized"}}""" : """{"windowId":1,"bounds":{"windowState":"normal"}}""",
                "Browser.setWindowBounds" => Restore(),
                "Input.dispatchMouseEvent" => Record(p),
                "Runtime.evaluate" => Eval(JsonSerializer.SerializeToElement(p).GetProperty("expression").GetString()!),
                _ => "{}",
            };
            return Task.FromResult(JsonDocument.Parse(json).RootElement.Clone());
        }

        string Record(object? p)
        {
            if (JsonSerializer.SerializeToElement(p).GetProperty("type").GetString() == "mousePressed") MousePresses++;
            return "{}";
        }

        string Restore()
        {
            Restores++;
            if (RestoreWorks) Minimized = false;
            return "{}";
        }

        string Eval(string expr) =>
            expr == "document.visibilityState" ? $$$"""{"result":{"type":"string","value":"{{{(Minimized ? "hidden" : "visible")}}}"}}"""
            : expr.StartsWith("location.href")
                ? $$$"""{"result":{"type":"string","value":"https://play.nightcamp.app/|{{{(Minimized ? "hidden" : "visible")}}}|1280"}}"""
                : """{"result":{"type":"string","value":"{\"x\":100,\"y\":100}"}}""";
    }

    [Fact]
    public async Task MinimizedGameWindow_IsRestoredBeforeClicking()
    {
        // เจ้าของ 16 ธ.ค. 2026: ย่อหน้าต่างเกมแล้วแอปหยุดกด ตัวละครฟาร์มจนกระเป๋าหนัก 90% แล้วตาย
        var cdp = new StubCdp { Minimized = true };
        var game = new CdpGame(cdp, new AppSettings()) { StepDelay = TimeSpan.FromSeconds(10) };
        using var cts = new CancellationTokenSource();
        var task = game.ExecuteAsync(new SelectServerCmd("Stardust"), cts.Token);
        for (int i = 0; i < 400 && cdp.MousePresses == 0 && !task.IsCompleted; i++) await Task.Delay(25);
        cts.Cancel(); // ตัวจำลองตอบได้แค่การกดครั้งแรก
        try { await task; } catch (OperationCanceledException) { }
        Assert.Equal(1, cdp.Restores);
        Assert.False(cdp.Minimized);
        Assert.Equal(1, cdp.MousePresses);
    }

    [Fact]
    public async Task MinimizedGameWindow_CannotRestore_NeverClicks()
    {
        var cdp = new StubCdp { Minimized = true, RestoreWorks = false };
        var game = new CdpGame(cdp, new AppSettings()) { StepDelay = TimeSpan.FromMilliseconds(10) };
        var r = await game.ExecuteAsync(new SelectServerCmd("Stardust"), CancellationToken.None);
        Assert.False(r.Ok);
        Assert.Contains("ถูกย่อ", r.Detail);
        Assert.Equal(0, cdp.MousePresses);
    }

    [Theory]
    [InlineData("08:00", "00:00", "07:59", false)]
    [InlineData("08:00", "00:00", "08:00", true)]
    [InlineData("08:00", "00:00", "23:59", true)]
    [InlineData("08:00", "00:00", "00:00", false)]
    [InlineData("22:00", "06:00", "02:30", true)]
    [InlineData("22:00", "06:00", "12:00", false)]
    [InlineData("8", "17:30", "17:29", true)]
    [InlineData("10:00", "10:00", "03:00", true)]   // เท่ากัน = ทั้งวัน
    [InlineData("xx", "00:00", "03:00", true)]      // อ่านไม่ได้ = ไม่จำกัด
    public void BossHours_WindowWrapsMidnight(string from, string to, string now, bool allow)
    {
        var s = new AppSettings { BossHoursOn = true, BossHoursFrom = from, BossHoursTo = to };
        Assert.Equal(allow, s.BossHoursAllow(TimeSpan.Parse(now)));
        s.BossHoursOn = false;
        Assert.True(s.BossHoursAllow(TimeSpan.Parse(now)));
    }

    [Fact]
    public void ClickDelay_IsRandomInsideTheSetRange()
    {
        // เว้นระหว่างกดสุ่มใหม่ทุกครั้งในช่วงที่ตั้ง ไม่เท่ากันเป๊ะ
        var s = new AppSettings();
        Assert.True(s.ClickDelayMinSec < s.ClickDelayMaxSec && s.MapDelayMinSec < s.MapDelayMaxSec);
        var xs = Enumerable.Range(0, 200).Select(_ => CdpGame.RandomBetween(0.5, 1.0).TotalSeconds).ToList();
        Assert.All(xs, x => Assert.InRange(x, 0.5, 1.0));
        Assert.True(xs.Distinct().Count() > 100);
        Assert.InRange(CdpGame.RandomBetween(1.6, 1.0).TotalSeconds, 1.0, 1.6); // ใส่สลับกันก็ยังอยู่ในช่วง
        Assert.Equal(0.8, CdpGame.RandomBetween(0.8, 0.8).TotalSeconds, 6);
    }

    [Fact]
    public void ExpText_MaxLevel_IsReadAsMax()
    {
        // เลเวล 99: ช่อง EXP ในเกมขึ้น "EXP MAX" (เจ้าของ 15 ธ.ค. 2026: หน้าสรุปอ่านเงินไม่ได้ทั้งวัน)
        Assert.True(CdpGame.ExpMax("EXP MAX"));
        Assert.False(CdpGame.ExpMax("EXP 45.67%"));
        Assert.False(CdpGame.ExpMax(null));
        Assert.Equal(45.67, CdpGame.Exp("EXP 45.67%"));
        Assert.Null(CdpGame.Exp("EXP MAX"));
        Assert.Contains("EXP MAX", new Observation { Screen = GameScreen.InGame, ExpPercent = 100, ExpMax = true }.Describe());
    }

    [Fact]
    public async Task CancelDuringStepDelay_SecondClickIsNeverSent()
    {
        var cdp = new StubCdp();
        // รอให้กดครั้งแรกจริงก่อนค่อยยกเลิก ไม่เดาเวลา (เครื่อง CI ช้า) · รอระหว่างกดนาน 10 วิ ครั้งที่สองจึงไม่มีทางทันก่อนยกเลิก
        var game = new CdpGame(cdp, new AppSettings()) { StepDelay = TimeSpan.FromSeconds(10) };
        using var cts = new CancellationTokenSource();
        var task = game.ExecuteAsync(new SelectServerCmd("Stardust"), cts.Token); // click card, wait, click "enter"
        for (int i = 0; i < 400 && cdp.MousePresses == 0 && !task.IsCompleted; i++) await Task.Delay(25);
        Assert.Equal(1, cdp.MousePresses);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(1, cdp.MousePresses);
    }

    sealed class SlowGame : IGame
    {
        public int Clicks;
        /// <summary>คำสั่งแรกเริ่มรอกดแล้ว: เทสกดหยุดหลังจุดนี้ ไม่เดาเวลาเอง (เดิมรอ 300 มิลลิวิ เครื่อง CI ช้าเลยพังบางครั้ง)</summary>
        public readonly TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Observation> ObserveAsync(CancellationToken ct) =>
            Task.FromResult(new Observation { Screen = GameScreen.InGame, MapName = "ลานกองไฟ", AutoOn = false, Hp = 1, Level = 70 });

        public async Task<CommandResult> ExecuteAsync(GameCommand command, CancellationToken ct)
        {
            Waiting.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), ct); // the click is "waiting" · ไม่ถูกยกเลิก = เทสช้า 30 วิ แล้วพัง
            Clicks++;
            return CommandResult.Success();
        }

        public Task<MapAdvice?> ReadMapAdviceAsync(MapRef target, CancellationToken ct) => Task.FromResult<MapAdvice?>(null);
    }

    [Fact]
    public async Task RunnerStop_CancelsClickWaitingInsideTick()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-stop-" + Guid.NewGuid().ToString("N")[..6]);
        var clock = new SystemClock();
        var s = new AppSettings { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, CampIdleGraceSeconds = 0, RouteIdleGraceSeconds = 0, AutoPickMap = false, UsePremiumShop = true, ManageGameAuto = false };
        var game = new SlowGame();
        using var log = new EventLog(dir, clock, s.Log, "t");
        var engine = new Engine(game, clock, s, new StateStore(Path.Combine(dir, "state.json")), log);
        var runner = new Runner(engine, clock, s);
        runner.Start();
        await game.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await runner.StopAsync(); // รอรอบที่ทำอยู่จบแล้ว: ถ้ายังกดได้ Clicks จะขึ้นก่อนบรรทัดถัดไป
        Assert.Equal(0, game.Clicks);
        Assert.Contains(EventLog.ReadAll(dir), e => e["type"]!.ToString() == "action_cancelled");
        Directory.Delete(dir, true);
    }
}

public sealed class StoreAndLogTests
{
    [Fact]
    public void StateStore_RoundTripsAndOnlyWritesOnChange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-st-" + Guid.NewGuid().ToString("N")[..6]);
        var store = new StateStore(Path.Combine(dir, "state.json"));
        var s = new RunState { Goal = FarmGoal.Backup, BackupDeadlineUtc = DateTimeOffset.Parse("2026-12-09T00:15:00Z") };
        Assert.True(store.SaveIfChanged(s));
        Assert.False(store.SaveIfChanged(s));
        var back = store.Load()!;
        Assert.Equal(FarmGoal.Backup, back.Goal);
        Assert.Equal(s.BackupDeadlineUtc, back.BackupDeadlineUtc);
        Assert.False(File.Exists(store.Path + ".tmp"));
        File.WriteAllText(store.Path, "{broken");
        Assert.Null(store.Load()); // corrupt file is set aside, not trusted
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Log_DeletesFilesOlderThanMaxDays()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-lg-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        var old = Path.Combine(dir, "nightcamp-20261120-000000.jsonl");
        File.WriteAllText(old, "{}\n");
        File.SetLastWriteTimeUtc(old, new DateTime(2026, 11, 20));
        var clock = new ManualClock(DateTimeOffset.Parse("2026-12-08T23:00:00Z"));
        using (var log = new EventLog(dir, clock, new LogOptions(), "x")) log.Write("hello");
        Assert.False(File.Exists(old));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Summary_ExampleFromBrief()
    {
        // backup confirmed 23:40, dropped 23:52, farming again 23:53, return ordered 00:15, main confirmed 00:17.
        static JsonObject E(string t, string type, string? map = null) =>
            new() { ["t"] = $"2026-12-{(t.StartsWith("00") ? "09" : "08")}T{t}:00Z", ["sid"] = "s", ["type"] = type, ["map"] = map };
        var ev = new[]
        {
            E("23:30", "session_start"),
            E("23:40", "farm_confirmed", "เหมืองลึกผลึกส้ม"), E("23:40", "backup_timer", "เหมืองลึกผลึกส้ม"),
            E("23:52", "disconnected"), E("23:53", "reconnected"),
            E("23:53", "farm_confirmed", "เหมืองลึกผลึกส้ม"),
            E("00:15", "goal"), E("00:15", "farm_end", "เหมืองลึกผลึกส้ม"), E("00:15", "main_return_ordered"),
            E("00:17", "farm_confirmed", "ห้องสูบน้ำเหมืองท่วม"), E("00:17", "main_confirmed", "ห้องสูบน้ำเหมืองท่วม"),
            E("00:30", "session_pause"),
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(TimeSpan.FromMinutes(34), sum.FarmByMap["เหมืองลึกผลึกส้ม"]); // 12 + 22, the dropped minute excluded
        Assert.Equal(TimeSpan.FromMinutes(13), sum.FarmByMap["ห้องสูบน้ำเหมืองท่วม"]);
        Assert.Equal(TimeSpan.FromMinutes(1), sum.Disconnected);
        Assert.Single(sum.MainReturns);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T00:17:00Z"), sum.MainReturns[0].confirmed);
        var text = sum.ToThaiText(TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"));
        Assert.Contains("สั่งกลับแมปหลัก 09/12 07:15", text);
    }

    [Fact]
    public void Summary_GoldGainedAndSold()
    {
        static JsonObject P(string t, long? gold) => new() { ["t"] = $"2026-12-12T{t}:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 91, ["exp"] = 10.0, ["gold"] = gold };
        var ev = new[]
        {
            P("01:00", null), P("01:05", 1_000_000),
            new JsonObject { ["t"] = "2026-12-12T01:30:00Z", ["sid"] = "s", ["type"] = "shop_trip", ["detail"] = "ต้ม red_l +40 จ่าย 760 · ขายอุปกรณ์ 46 ชิ้น วัตถุดิบ 17 ชนิด ได้ 80,595 · ซื้อ ไม่ได้ซื้อ, ขนนก +20 (มี 20) จ่าย 16,000" },
            new JsonObject { ["t"] = "2026-12-12T02:30:00Z", ["sid"] = "s", ["type"] = "shop_trip", ["detail"] = "ไม่มีของต้องขาย" },
            P("03:00", 1_064_000),
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(64_000, sum.GoldGained);
        Assert.Equal(80_595, sum.Sold);
        Assert.Equal(16_760, sum.ShopPotionsSpent);
        Assert.Equal(80_760, sum.GoldEarned);   // un-netted: 80,595 sold + 165 drop/other
        Assert.Equal(16_760, sum.GoldSpent);    // un-netted: 16,760 potions/items
        Assert.Equal(165, sum.DropOrOtherGold);
        Assert.Equal(2, sum.ShopTrips);
        Assert.Contains("สุทธิ +64,000", sum.ToThaiText(TimeZoneInfo.Utc));
    }

    [Fact]
    public void Summary_SeparatesWarpAndPickSold_AndIgnoresZeroGoldGlitch()
    {
        static JsonObject P(string t, long gold) =>
            new() { ["t"] = $"2026-12-12T{t}:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 50, ["exp"] = 10.0, ["gold"] = gold };
        var ev = new[]
        {
            P("01:00", 100_000),
            P("01:05", 0), // transient HUD read glitch during loading
            new JsonObject { ["t"] = "2026-12-12T01:10:00Z", ["sid"] = "s", ["type"] = "warp", ["to"] = "แมปหลัก", ["cost"] = 500 },
            new JsonObject { ["t"] = "2026-12-12T01:20:00Z", ["sid"] = "s", ["type"] = "sell_picks", ["sold"] = 2, ["gold"] = 12_000 },
            new JsonObject { ["t"] = "2026-12-12T01:30:00Z", ["sid"] = "s", ["type"] = "shop_trip", ["sold"] = 30_000, ["paid_potions"] = 5_000, ["paid_repair"] = 1_500 },
            P("01:40", 137_000), // rawDelta = +37,000; knownNet = (30,000 + 12,000) - (5,000 + 1,500 + 500) = +35,000 -> drop/other = +2,000
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(44_000, sum.GoldEarned);       // 30,000 + 12,000 + 2,000
        Assert.Equal(7_000, sum.GoldSpent);         // 5,000 + 1,500 + 500
        Assert.Equal(37_000, sum.GoldGained);       // 137,000 - 100,000
        Assert.Equal(30_000, sum.Sold);
        Assert.Equal(12_000, sum.PickSold);
        Assert.Equal(2_000, sum.DropOrOtherGold);
        Assert.Equal(5_000, sum.ShopPotionsSpent);
        Assert.Equal(1_500, sum.RepairSpent);
        Assert.Equal(500, sum.WarpSpent);
        Assert.Equal(0, sum.OtherSpent);
        Assert.Contains("ค่าวาร์ป -500", sum.ToThaiText(TimeZoneInfo.Utc));
    }

    [Fact]
    public void Summary_GoldEarnedSpentRemaining_And_KillsPerHour()
    {
        static JsonObject P(string t, long gold, long kills) =>
            new() { ["t"] = $"2026-12-12T{t}:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 50, ["exp"] = 20.0, ["gold"] = gold, ["kills"] = kills };
        var ev = new[]
        {
            new JsonObject { ["t"] = "2026-12-12T00:00:00Z", ["sid"] = "s", ["type"] = "farm_confirmed", ["map"] = "แมปทดสอบ" },
            P("00:00", 100_000, 1000),
            P("00:30", 140_000, 1300),
            P("01:00", 125_000, 1500),
            P("02:00", 175_000, 1800),
            new JsonObject { ["t"] = "2026-12-12T02:00:00Z", ["sid"] = "s", ["type"] = "farm_end", ["map"] = "แมปทดสอบ" },
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(90_000, sum.GoldEarned);   // +40,000 + 50,000
        Assert.Equal(15_000, sum.GoldSpent);    // -15,000
        Assert.Equal(175_000, sum.LastGold);
        Assert.Equal(75_000, sum.GoldGained);   // 175,000 - 100,000
        Assert.Equal(800, sum.Kills);           // 1800 - 1000
        Assert.Equal(400.0, sum.KillsPerHour!.Value, 1); // 800 kills / 2 hours
        var txt = sum.ToThaiText(TimeZoneInfo.Utc);
        Assert.Contains("ได้ +90,000", txt);
        Assert.Contains("ใช้ -15,000", txt);
        Assert.Contains("เหลือ 175,000", txt);
        Assert.Contains("ฆ่ามอน 800 ตัว (400 ตัว/ชม.)", txt);
    }

    [Fact]
    public void Summary_MailClaimAndVaultDeposit_NotCountedAsLost_AndNetIncludesVault()
    {
        static JsonObject P(string t, long gold, long? kills = null, long? vaultGold = null)
        {
            var o = new JsonObject { ["t"] = $"2026-12-23T{t}:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = gold };
            if (kills is { } k) o["kills"] = k;
            if (vaultGold is { } v) o["vault_gold"] = v;
            return o;
        }
        var ev = new[]
        {
            P("01:00", 100_000, 1000, 5_000_000),
            new JsonObject { ["t"] = "2026-12-23T01:05:00Z", ["sid"] = "s", ["type"] = "mail_claim", ["key"] = "mail:market:1", ["gold"] = 1_195_999, ["market_gold"] = 1_195_999, ["other_gold"] = 0, ["letters"] = 1 },
            // duplicate key should be ignored
            new JsonObject { ["t"] = "2026-12-23T01:05:05Z", ["sid"] = "s", ["type"] = "mail_claim", ["key"] = "mail:market:1", ["gold"] = 1_195_999, ["market_gold"] = 1_195_999, ["other_gold"] = 0, ["letters"] = 1 },
            new JsonObject { ["t"] = "2026-12-23T01:06:00Z", ["sid"] = "s", ["type"] = "vault_coin", ["key"] = "v:1", ["op"] = "in", ["coins"] = 1_200_000, ["vault_coins"] = 6_200_000, ["hero"] = "Rush Bullet" },
            P("01:15", 95_999, 1050, 6_200_000),
            // withdraw 500,000 from vault should NOT inflate earned income
            new JsonObject { ["t"] = "2026-12-23T01:20:00Z", ["sid"] = "s", ["type"] = "vault_coin", ["key"] = "v:2", ["op"] = "out", ["coins"] = 500_000, ["vault_coins"] = 5_700_000, ["hero"] = "Rush Bullet" },
            P("01:30", 595_999, 1100, 5_700_000),
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(1_195_999, sum.MailMarketGold);
        Assert.Equal(0, sum.MailOtherGold);
        Assert.Equal(1_195_999, sum.GoldEarned);
        Assert.Equal(0, sum.DropOrOtherGold);
        Assert.Equal(0, sum.GoldSpent);
        Assert.Equal(1_200_000, sum.VaultDeposited);
        Assert.Equal(500_000, sum.VaultWithdrawn);
        Assert.Equal(700_000, sum.VaultNet);
        Assert.Equal(5_700_000, sum.LastVaultGold);
        Assert.Equal(1_195_999, sum.GoldGained); // (595,999 - 100,000) + 700,000 = 1,195,999
        var txt = sum.ToThaiText(TimeZoneInfo.Utc);
        Assert.Contains("จดหมายตลาด +1,195,999", txt);
        Assert.Contains("ฝาก 1,200,000", txt);
        Assert.Contains("ถอน 500,000", txt);
        Assert.Contains("คลังร่วม 5,700,000", txt);
    }

    [Fact]
    public void Summary_DepositAllToZeroGold_IsNotIgnoredAsGlitch_AndKeepsKills()
    {
        var ev = new[]
        {
            new JsonObject { ["t"] = "2026-12-23T01:00:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 100_000, ["kills"] = 100 },
            new JsonObject { ["t"] = "2026-12-23T01:05:00Z", ["sid"] = "s", ["type"] = "vault_coin", ["key"] = "v:all", ["op"] = "in", ["coins"] = 100_000, ["vault_coins"] = 100_000 },
            new JsonObject { ["t"] = "2026-12-23T01:15:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 0, ["kills"] = 150, ["vault_gold"] = 100_000 },
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(0, sum.LastGold);
        Assert.Equal(100_000, sum.VaultDeposited);
        Assert.Equal(0, sum.GoldSpent);
        Assert.Equal(0, sum.GoldGained);
        Assert.Equal(50, sum.Kills);
    }

    [Fact]
    public void Summary_TrailingVaultDepositWithoutProgress_DoesNotDoubleCount()
    {
        var ev = new[]
        {
            new JsonObject { ["t"] = "2026-12-23T01:00:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 200_000 },
            new JsonObject { ["t"] = "2026-12-23T01:05:00Z", ["sid"] = "s", ["type"] = "vault_coin", ["key"] = "v:tail", ["op"] = "in", ["coins"] = 150_000, ["vault_coins"] = 150_000 },
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(200_000, sum.LastGold);
        Assert.Equal(150_000, sum.VaultDeposited);
        Assert.Equal(0, sum.SettledVaultNet);
        Assert.Equal(0, sum.GoldGained);
    }

    [Fact]
    public void Summary_BreaksDownBrewBuyFeathersRepairAndMarketDeposit_AndIgnoresLegacyRepairPercent()
    {
        var ev = new[]
        {
            new JsonObject { ["t"] = "2026-12-23T01:00:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 100_000 },
            // legacy bug: paid_repair=82 came from "ซ่อมของ 82% → 100%" without "จ่าย"
            new JsonObject { ["t"] = "2026-12-23T01:05:00Z", ["sid"] = "s", ["type"] = "shop_trip", ["detail"] = "ต้ม red_l +10 จ่าย 190 · ขายอุปกรณ์ 5 ชิ้น ได้ 5,000 · ซื้อ ไม่ได้ซื้อ · ซ่อมของ 82% → 100%", ["sold"] = 5_000, ["paid_potions"] = 190, ["paid_repair"] = 82 },
            new JsonObject { ["t"] = "2026-12-23T01:10:00Z", ["sid"] = "s", ["type"] = "market_post", ["deposit"] = 2_000 },
            new JsonObject { ["t"] = "2026-12-23T01:15:00Z", ["sid"] = "s", ["type"] = "shop_trip", ["detail"] = "ต้ม red_l +20 จ่าย 380 · ขายอุปกรณ์ 10 ชิ้น ได้ 10,000 · ซื้อ blue_l +10 จ่าย 1,200, ขนนก +2 จ่าย 1,600 · ซ่อมของ 70% → 100% จ่าย 450", ["sold"] = 10_000, ["paid_brew"] = 380, ["paid_buy"] = 1_200, ["paid_feathers"] = 1_600, ["paid_repair"] = 450 },
            new JsonObject { ["t"] = "2026-12-23T01:20:00Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 109_180 },
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(570, sum.BrewSpent);
        Assert.Equal(1_200, sum.BuyPotionsSpent);
        Assert.Equal(1_600, sum.FeathersSpent);
        Assert.Equal(450, sum.RepairSpent);
        Assert.Equal(2_000, sum.MarketDepositSpent);
        Assert.Equal(0, sum.OtherSpent);
        Assert.Equal(15_000, sum.Sold);
        Assert.Equal(5_820, sum.GoldSpent);
        Assert.Equal(9_180, sum.GoldGained);
        var txt = sum.ToThaiText(TimeZoneInfo.Utc);
        Assert.Contains("ต้มยา -570", txt);
        Assert.Contains("ซื้อยา -1,200", txt);
        Assert.Contains("ขนนกไออุ่น -1,600", txt);
        Assert.Contains("ซ่อมอุปกรณ์ -450", txt);
        Assert.Contains("มัดจำตลาดกลาง -2,000", txt);
    }

    [Fact]
    public void Summary_PendingMailClaimBeforeNextProgress_ReflectsInGoldGainedAndLastGold()
    {
        var ev = new[]
        {
            new JsonObject { ["t"] = "2026-12-23T14:05:46Z", ["sid"] = "s", ["type"] = "progress", ["lv"] = 99, ["exp"] = 100.0, ["gold"] = 132_209 },
            new JsonObject { ["t"] = "2026-12-23T14:08:42Z", ["sid"] = "s", ["type"] = "mail_claim", ["key"] = "mailall:1:63:1448328", ["gold"] = 1_448_328, ["market_gold"] = 1_195_999, ["other_gold"] = 252_329, ["letters"] = 63 },
            new JsonObject { ["t"] = "2026-12-23T14:08:50Z", ["sid"] = "s", ["type"] = "warp", ["cost"] = 3_494 },
        };
        var sum = NightSummary.Build(ev, "s");
        Assert.Equal(1_448_328, sum.GoldEarned);
        Assert.Equal(3_494, sum.GoldSpent);
        Assert.Equal(1_577_043, sum.LastGold);
        Assert.Equal(1_444_834, sum.GoldGained);
    }

    [Fact]
    public async Task Engine_DuplicateMoneyEventsAcrossRestart_And_PreSessionEvents_AreSkipped()
    {
        var t0 = new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeSpan.FromHours(7));
        var dir = Path.Combine(Path.GetTempPath(), "ncm-dupe-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var clock = new ManualClock(t0);
            var s = new AppSettings { MainMap = new() { Region = "เมือง", Name = FakeWorld.Main } };
            var statePath = Path.Combine(dir, "state.json");
            var logDir = Path.Combine(dir, "logs");

            var world1 = new FakeWorld(clock);
            var store1 = new StateStore(statePath);
            var e1 = new Engine(world1, clock, s, store1, new EventLog(logDir, clock, s.Log, "boot"));
            // สร้างอีเวนต์ในเซสชันแรก + อีเวนต์เก่าก่อนเริ่มเซสชัน
            var obsField = new Observation
            {
                Screen = GameScreen.InGame, MapName = FakeWorld.Main, CharName = "Rush Bullet", Level = 99, Hp = 1000, HpMax = 1000, Gold = 100_000, AutoOn = true,
                MailClaims =
                [
                    new("mail:old_pre", 999_000, 999_000, 0, 1, t0.AddHours(-2).ToUnixTimeMilliseconds()),
                    new("mail:cur_ok", 500_000, 500_000, 0, 1, t0.AddSeconds(10).ToUnixTimeMilliseconds()),
                ],
                VaultMoves =
                [
                    new("v:cur_ok", "coinsIn", 200_000, 200_000, "Rush Bullet", t0.AddSeconds(10).ToUnixTimeMilliseconds()),
                ],
            };
            // จำลอง ObserveAsync ส่งคืนค่าชุดเดียวกันทั้งสองรอบ (ก่อนและหลังปิด-เปิดแอปใหม่)
            var obsGame = new FixedObsGame(world1, obsField);
            var e1b = new Engine(obsGame, clock, s, new StateStore(statePath), new EventLog(logDir, clock, s.Log, "boot"));
            await e1b.TickAsync(CancellationToken.None);

            // เปิด Engine รอบที่ 2 ด้วย state.json เดิม แต่เบราว์เซอร์ยังส่งคีย์เก่ากลับมาอีก
            var clock2 = new ManualClock(t0.AddMinutes(30));
            var e2 = new Engine(obsGame, clock2, s, new StateStore(statePath), new EventLog(logDir, clock2, s.Log, "boot"));
            await e2.TickAsync(CancellationToken.None);

            var events = EventLog.ReadAll(logDir).ToList();
            Assert.Single(events, ev => ev["type"]?.GetValue<string>() == "mail_claim");
            Assert.Equal(500_000, events.First(ev => ev["type"]?.GetValue<string>() == "mail_claim")["gold"]?.GetValue<long>());
            Assert.Single(events, ev => ev["type"]?.GetValue<string>() == "vault_coin");
        }
        finally { Directory.Delete(dir, true); }
    }

    sealed class FixedObsGame(IGame inner, Observation fixedObs) : IGame
    {
        public Task<Observation> ObserveAsync(CancellationToken ct) => Task.FromResult(fixedObs);
        public Task<CommandResult> ExecuteAsync(GameCommand command, CancellationToken ct) => inner.ExecuteAsync(command, ct);
        public Task<MapAdvice?> ReadMapAdviceAsync(MapRef target, CancellationToken ct) => inner.ReadMapAdviceAsync(target, ct);
    }
}

public sealed class ServerMaintenanceTests
{
    const string AllDown = "Nightfall ใหม่ ปิดปรับปรุง Moonlight ใหม่ ปิดปรับปรุง Stardust ใหม่ ปิดปรับปรุง เล่นล่าสุด Sunflare แนะนำ ปิดปรับปรุง เซิร์ฟเวอร์นี้ปิดปรับปรุงอยู่ รีเฟรช เข้าเกม";
    const string OnlyOthersDown = "Nightfall ใหม่ ปิดปรับปรุง Moonlight ใหม่ Stardust ใหม่ เล่นล่าสุด Sunflare แนะนำ ปิดปรับปรุง รีเฟรช เข้าเกม";
    const string LastRowOpen = "Nightfall ใหม่ ปิดปรับปรุง Stardust ใหม่ เล่นล่าสุด เซิร์ฟเวอร์นี้ปิดปรับปรุงอยู่ รีเฟรช เข้าเกม";

    [Fact] public void OurServerTagged_IsDown() => Assert.True(CdpGame.ServerUnderMaintenance(AllDown, "Stardust"));
    [Fact] public void OtherServersTagged_OursOpen() => Assert.False(CdpGame.ServerUnderMaintenance(OnlyOthersDown, "Stardust"));
    [Fact] public void SelectedServerNotice_NotCountedForUs() => Assert.False(CdpGame.ServerUnderMaintenance(LastRowOpen, "Stardust"));
    [Fact] public void CaseInsensitive() => Assert.True(CdpGame.ServerUnderMaintenance(AllDown, "stardust"));

    // เกม Season 2 (16 ธ.ค. 2026): หน้าการ์ดโปสเตอร์ ป้าย (ใหม่/แนะนำ/เล่นล่าสุด) มาก่อนชื่อ
    const string CardsOursOpen = "ใหม่ Nightfall ลื่นไหล 79 ms ยังไม่เคยเข้า ใหม่ Moonlight ลื่นไหล 88 ms ยังไม่เคยเข้า ใหม่ เล่นล่าสุด Stardust กำลังเช็ก… ยังไม่มีตัวละคร แนะนำ Sunflare ปิดปรับปรุง ยังไม่เคยเข้า";
    const string CardsOursDown = "ใหม่ Nightfall ลื่นไหล 79 ms ยังไม่เคยเข้า ใหม่ เล่นล่าสุด Stardust ปิดปรับปรุง Z3nz Lv 1 · อีก 2 ตัว แนะนำ Sunflare ลื่นไหล 75 ms";
    [Fact] public void Cards_NextServerDown_OursOpen() => Assert.False(CdpGame.ServerUnderMaintenance(CardsOursOpen, "Stardust"));
    [Fact] public void Cards_OursDown() => Assert.True(CdpGame.ServerUnderMaintenance(CardsOursDown, "Stardust"));
}

public sealed class MacBrowserLauncherTests
{
    [Theory]
    [InlineData("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "chrome")]
    [InlineData("/Applications/Chromium.app/Contents/MacOS/Chromium", "chrome")]
    [InlineData("/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge", "edge")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "chrome")]
    [InlineData("/usr/bin/google-chrome-stable", "chrome")]
    public void KindOf_DetectsMacAndOtherBrowsers(string path, string expected) =>
        Assert.Equal(expected, EdgeLauncher.KindOf(path));

    [Fact]
    public void ProfileOf_HandlesMacPathsWithSpaces_UnquotedAndQuoted()
    {
        const string macPath = "/Users/dev/Library/Application Support/NightCampFarm/data/ChromeProfile";
        var unquoted = $"\"/Applications/Google Chrome.app/Contents/MacOS/Google Chrome\" --remote-debugging-port=9340 --user-data-dir={macPath} --no-first-run --lang=th";
        var quoted = $"--remote-debugging-port=9340 \"--user-data-dir={macPath}\" --no-first-run";
        var tail = $"--remote-debugging-port=9340 --user-data-dir={macPath}";
        Assert.Equal(macPath, EdgeLauncher.ProfileOf(unquoted));
        Assert.Equal(macPath, EdgeLauncher.ProfileOf(quoted));
        Assert.Equal(macPath, EdgeLauncher.ProfileOf(tail));
    }
}
