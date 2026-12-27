using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>แท็บจดหมาย: สรุปตามที่มา ฉบับที่ลบได้ และรับเองเมื่อใกล้เต็ม</summary>
public sealed class MailTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-mail-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 13, 11, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups, AutoPickMap = false, MinRedPotions = 40, RedReserveLarge = 0, CharacterName = "Rush Bullet", CharacterSlot = 0 };

    public MailTests()
    {
        Directory.CreateDirectory(_dir);
        _w = new FakeWorld(_clock);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    static MailLetter L(string id, string title, string state = "unread", bool open = true, bool timed = false, string? other = null, params MailPart[] parts) =>
        new(id, title, "", null, null, state, open, timed, false, other, parts);
    static MailPart Gold(long n) => new("gold", n, "gold");
    static MailSnapshot Box(params MailLetter[] l) => new(default, "Rush Bullet", l);

    [Fact]
    public void Groups_SameSourceTogether_SumsOnlyUnclaimed()
    {
        var box = Box(L("1", "ขายของในตลาดกลาง", parts: Gold(100)), L("2", "ขายของในตลาดกลาง", parts: Gold(250)), L("3", "ขายของในตลาดกลาง", "claimed", false, parts: Gold(999)),
            L("4", "รางวัลอันดับ 12", parts: new MailPart("หีบ", 1)), L("5", "รางวัลอันดับ 7", parts: new MailPart("หีบ", 2)));
        var market = box.Groups.Single(g => g.Title == "ขายของในตลาดกลาง");
        Assert.Equal(3, market.Count);
        Assert.Equal(["1", "2"], market.OpenIds);
        Assert.Equal("350 เหรียญ", MailSnapshot.PartsText(market.Parts));
        var rank = box.Groups.Single(g => g.Title == "รางวัลอันดับ …");
        Assert.Equal("หีบ ×3", MailSnapshot.PartsText(rank.Parts));
        Assert.Equal("350 เหรียญ · หีบ ×3", MailSnapshot.PartsText(box.Rewards));
    }

    [Fact]
    public void Done_NeverIncludesUnreadOrLettersThatStillHoldSomething()
    {
        var box = Box(L("claimed", "a", "claimed", false, parts: Gold(1)), L("readNews", "b", "read", false), L("unreadNews", "c", "unread", false),
            L("readGift", "d", "read", parts: Gold(1)), L("held", "e", "held", false, parts: Gold(1)), L("other", "f", "claimed", false, other: "อีกตัว"));
        Assert.Equal(["claimed", "readNews"], box.Done.Select(l => l.Id));
    }

    [Fact]
    public void TimedAndOtherHeroLetters_AreLeftForThePlayer()
    {
        var box = Box(L("1", "ร้าน", timed: true, parts: new MailPart("บัตร", 1)), L("2", "ร้าน", other: "อีกตัว"), L("3", "ร้าน", parts: Gold(5)));
        Assert.Equal("3", Assert.Single(box.Open).Id);
    }

    [Theory]
    [InlineData(false, 5, true, 0)]   // ปิดไว้
    [InlineData(true, 0, false, 0)]   // ไม่มีให้รับ และไม่ได้ให้ลบ
    [InlineData(true, 5, true, 3)]    // ทุก 30 นาที
    [InlineData(true, 0, true, 1)]    // เหลือแต่ฉบับที่ลบได้: ทุก 2 ชั่วโมง
    [InlineData(true, 190, true, 7)]  // เกินเกณฑ์แล้วยังรับไม่หมด: ทุก 10 นาที
    public async Task Auto_ChecksTheBoxAtTheRightPace(bool on, int open, bool delete, int times)
    {
        _s.MailAuto = on; _s.MailAutoDelete = delete; _s.MailAutoAt = 150;
        _w.MailOpen = open;
        _w.Screen = GameScreen.InGame; _w.Map = TestMaps.Main.Name; _w.AutoOn = true;
        using var log = new EventLog(Path.Combine(_dir, "logs"), _clock, _s.Log, "test");
        var e = new Engine(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log);
        int told = 0;
        e.MailRead += _ => told++;
        var end = _clock.UtcNow + TimeSpan.FromMinutes(65);
        while (_clock.UtcNow < end) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(5)); }
        var sent = _w.Commands.Select(c => c.cmd).OfType<MailCmd>().ToList();
        Assert.Equal(times, sent.Count);
        Assert.Equal(times, told);
        Assert.All(sent, c => Assert.True(c is { All: true, FullAt: 150 } && c.DeleteDone == delete));
    }
}
