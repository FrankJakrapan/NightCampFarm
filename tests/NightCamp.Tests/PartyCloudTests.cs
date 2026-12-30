using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Tests;

public sealed class PartyCloudTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    /// <summary>เซิร์ฟเวอร์จำลอง กติกาเดียวกับ server/party/src/index.js</summary>
    sealed class FakeRoom(ManualClock clock) : HttpMessageHandler
    {
        public readonly Dictionary<string, (string Body, DateTimeOffset At)> Rooms = [];
        public HttpStatusCode? Fail; public bool Down; public int Puts, Gets;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            Assert.Equal("/v1/room", q.RequestUri!.AbsolutePath);
            Assert.Equal("", q.RequestUri.Query + q.RequestUri.Fragment); // รหัสห้ามไปอยู่ในที่อยู่
            if (q.Method == HttpMethod.Put) Puts++; else Gets++;
            if (Down) throw new HttpRequestException("down");
            if (Fail is { } f) return new(f);
            var key = q.Headers.Authorization!.Parameter!;
            if (q.Method == HttpMethod.Put)
            {
                var code = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("duo-room:" + key))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
                Rooms[code] = (await q.Content!.ReadAsStringAsync(ct), clock.UtcNow);
                return new(HttpStatusCode.OK);
            }
            return Rooms.TryGetValue(key, out var r)
                ? new(HttpStatusCode.OK) { Content = new StringContent($"{{\"state\":{r.Body},\"ageMs\":{(long)(clock.UtcNow - r.At).TotalMilliseconds}}}") }
                : new(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"no_state\"}") };
        }
    }

    static PartyLeaderState State(DateTimeOffset at, string ch = "35", string map = "ทุ่งหิน") =>
        new("แมวส้ม", ch, new MapRef { Region = "ที่ราบสูง", Name = map, Id = "m1" }, map, "m1", true, false, false, true, at);

    static (PartyCloud Lead, PartyCloud Follow, FakeRoom Room, AppSettings Fs) Pair(ManualClock c, ManualClock? followerClock = null)
    {
        var room = new FakeRoom(c);
        var key = PartyCloud.NewLeaderKey();
        var ls = new AppSettings { PartySync = PartySyncMode.Leader, PartyCloudOn = true, PartyCloudServer = "party.example.dev", PartyCloudKey = key };
        var fs = new AppSettings { PartySync = PartySyncMode.Follower, PartyCloudOn = true, PartyCloudInvite = PartyCloud.InviteOf("party.example.dev", key)! };
        return (new(ls, c, room), new(fs, followerClock ?? c, room), room, fs);
    }

    [Fact]
    public async Task Follower_SeesLeader_EvenWhenClocksDiffer_AndSendsAreThrottled()
    {
        var c = new ManualClock(T0); var other = new ManualClock(T0.AddHours(-2)); // นาฬิกาเครื่องเพื่อนช้าไป 2 ชั่วโมง
        var (lead, follow, room, _) = Pair(c, other);
        Assert.False(follow.Answered);
        await follow.StepAsync(default);
        Assert.True(follow.Answered);
        Assert.Null(follow.GetLeader(other.UtcNow));

        lead.Publish(State(c.UtcNow)); await lead.StepAsync(default);
        c.Advance(TimeSpan.FromSeconds(5)); lead.Publish(State(c.UtcNow)); await lead.StepAsync(default);
        Assert.Equal(1, room.Puts); // เหมือนเดิม ยังไม่ครบ 30 วิ
        lead.Publish(State(c.UtcNow, "36", "ถ้ำลึก")); await lead.StepAsync(default);
        Assert.Equal(2, room.Puts); // ย้ายแมป: ส่งทันที
        c.Advance(PartyCloud.Heartbeat); await lead.StepAsync(default);
        Assert.Equal(2, room.Puts); // บอทไม่ได้รายงานใหม่ (ค้าง/พัก): ไม่ส่งซ้ำว่ายังอยู่
        lead.Publish(State(c.UtcNow, "36", "ถ้ำลึก")); await lead.StepAsync(default);
        Assert.Equal(3, room.Puts);

        await follow.StepAsync(default);
        Assert.Null(follow.GetLeader(other.UtcNow)); // ยังไม่ครบ 10 วิ
        other.Advance(PartyCloud.PollEvery); await follow.StepAsync(default);
        var got = follow.GetLeader(other.UtcNow)!;
        Assert.Equal(("แมวส้ม", "36", "ถ้ำลึก", "ที่ราบสูง", "m1"), (got.Character, got.Channel, got.TargetMap!.Name, got.TargetMap.Region, got.TargetMap.Id));
        // ส่งแค่สถานะ ไม่มีค่าอื่นหลุดไป
        Assert.Equal(["character", "channel", "target", "map", "mapId", "farming", "atCamp", "boss", "running"], JsonDocument.Parse(room.Rooms.Values.Single().Body).RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task LeaderSilentOrStopped_NotFollowed_ButOutageKeepsLastKnown()
    {
        var c = new ManualClock(T0); var (lead, follow, room, fs) = Pair(c);
        lead.Publish(State(c.UtcNow)); await lead.StepAsync(default); await follow.StepAsync(default);
        room.Down = true;
        for (int i = 0; i < 10; i++) { c.Advance(TimeSpan.FromMinutes(1)); await follow.StepAsync(default); }
        Assert.NotNull(follow.GetLeader(c.UtcNow)); // เซิร์ฟเวอร์ล่ม: ฟาร์มแมปล่าสุดต่อ
        Assert.Contains("ต่อเซิร์ฟเวอร์ห้องไม่ได้", follow.Status);
        int gets = room.Gets; c.Advance(TimeSpan.FromSeconds(10)); await follow.StepAsync(default);
        Assert.Equal(gets, room.Gets); // ล่มอยู่ เว้น 30 วิ
        room.Down = false; c.Advance(TimeSpan.FromMinutes(1)); await follow.StepAsync(default);
        Assert.Null(follow.GetLeader(c.UtcNow)); // กลับมาแล้วเห็นว่าหัวตี้เงียบเกิน 3 นาที

        lead.Publish(State(c.UtcNow)); await lead.StepAsync(default);
        c.Advance(PartyCloud.PollEvery); await follow.StepAsync(default);
        Assert.NotNull(follow.GetLeader(c.UtcNow));
        lead.MarkStopped(c.UtcNow); await lead.DisposeAsync(); // กดหยุด: ส่งบอกก่อนปิด
        c.Advance(PartyCloud.PollEvery); await follow.StepAsync(default);
        Assert.Null(follow.GetLeader(c.UtcNow));

        fs.PartyCloudInvite = "https://party.example.dev/#สั้นไป"; await follow.StepAsync(default);
        Assert.Contains("รหัส", follow.Status);
        fs.PartyCloudOn = false; await follow.StepAsync(default);
        Assert.False(follow.On); Assert.Equal("", follow.Status);
    }

    [Fact]
    public async Task Invite_ParsesOnlySafeAddresses_AndTestExplains()
    {
        var key = PartyCloud.NewLeaderKey(); var invite = PartyCloud.InviteOf(" party.example.dev/ ", key)!;
        Assert.StartsWith("https://party.example.dev/#", invite);
        Assert.DoesNotContain(key, invite); // รหัสหัวตี้ไม่หลุดไปกับรหัสที่ส่งให้เพื่อน
        Assert.NotNull(PartyCloud.ParseInvite(" " + invite + "\n"));
        Assert.Null(PartyCloud.ParseInvite(invite.Replace("https", "http")));
        Assert.Null(PartyCloud.ParseInvite(invite.Replace("https", "ftp")));
        Assert.Null(PartyCloud.ParseInvite("https://a:b@party.example.dev/#" + invite.Split('#')[1]));
        Assert.Null(PartyCloud.ParseInvite(null)); Assert.Null(PartyCloud.InviteOf("", key)); Assert.Null(PartyCloud.InviteOf("party.example.dev", ""));
        Assert.NotNull(PartyCloud.ServerOf("http://127.0.0.1:8787"));

        var c = new ManualClock(T0); var room = new FakeRoom(c);
        Assert.True((await PartyCloud.TestAsync(invite, default, room)).Ok);
        room.Fail = HttpStatusCode.TooManyRequests;
        var (ok, text) = await PartyCloud.TestAsync(invite, default, room);
        Assert.False(ok); Assert.Contains("โควตา", text);
        Assert.False((await PartyCloud.TestAsync("มั่ว", default, room)).Ok);
    }

    [Fact]
    public async Task Engine_FollowsLeaderOnOtherComputer_AndWaitsForFirstAnswerWithoutWarping()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ncm-pc-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(dir);
        try
        {
            var c = new ManualClock(T0); var (lead, follow, room, fs) = Pair(c);
            fs.CharacterName = "JuuJuu"; fs.LevelRangeOn = false; fs.MainMap = new() { Region = "เมือง", Name = "คนละแมป" };
            var w = new FakeWorld(c) { Selected = 0, Map = FakeWorld.Backup1, Level = 92, Channel = 35, InParty = true, Book = [new("ที่ราบสูง", FakeWorld.Main, 90, 99) { Spawns = 41 }, new("ที่ราบสูง", FakeWorld.Backup1, 90, 99) { Spawns = 30 }] };
            var e = new Engine(w, c, fs, new StateStore(Path.Combine(dir, "s.json")), new EventLog(Path.Combine(dir, "l"), c, fs.Log, "l")) { PartySync = new PartySyncStore(Path.Combine(dir, "p.json")), PartyCloud = follow };
            for (int i = 0; i < 3; i++) { c.Advance(TimeSpan.FromSeconds(5)); await e.TickAsync(default); }
            Assert.Equal(FakeWorld.Backup1, w.Map); // ยังไม่ได้คำตอบแรก: ไม่วาร์ป

            var at = State(c.UtcNow, "35", FakeWorld.Main) with { TargetMap = new MapRef { Region = "ที่ราบสูง", Name = FakeWorld.Main } };
            lead.Publish(at); await lead.StepAsync(default); await follow.StepAsync(default);
            for (int i = 0; i < 6; i++) { c.Advance(TimeSpan.FromSeconds(5)); await e.TickAsync(default); }
            Assert.Equal(FakeWorld.Main, w.Map);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
