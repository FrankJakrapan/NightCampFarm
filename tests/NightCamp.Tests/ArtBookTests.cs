using NightCamp.Core;
using Xunit;

namespace NightCamp.Tests;

public sealed class ArtBookTests : IDisposable
{
    readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero));
    readonly FakeWorld _w;
    readonly AppSettings _s = new() { TimeZoneId = "UTC", MainMap = new MapRef { Region = "แดนใต้สีแดง", Name = FakeWorld.Main }, BackupMaps = TestMaps.Backups, AutoPickMap = true, MaxDeaths = 2 };
    readonly string _dir = Directory.CreateTempSubdirectory("ncm-art").FullName;

    public ArtBookTests() => _w = new FakeWorld(_clock);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static ArtCard Card(string id, int points = 0, int used = 0, bool passive = false, bool max = false) =>
        new(id, "วิชา " + id, "มอน " + id, "ไฟ", 1, points, max ? null : 1000, used, passive);
    static ArtBook Book(string? s7, string? s8, int open, params ArtCard[] cards) => new(cards, [s7, s8], open, 30, 20261227);

    [Fact]
    public void Want_TrainsUnfinishedCards_KeepsTheOnesInPlace_ThenTheMainCards()
    {
        string[] main = ["m1", "m2"];
        var cards = new[] { Card("m1"), Card("m2"), Card("a", 10), Card("b", 90), Card("c", 50), Card("full", 99, 30), Card("top", 900, max: true), Card("pas", 80, passive: true), Card("no", 95) };
        // แต้มมากก่อน · ไม่เอาใบที่ครบ เต็มเลเวล อยู่ช่องพาสซีฟ หรือเลือกข้าม
        Assert.Equal((string?[])["b", "c"], ArtPlan.Want(Book("m1", "m2", 2, cards), main, ["no"], false));
        // ใบที่ใส่อยู่ยังไม่ครบ = อยู่ปุ่มเดิม
        Assert.Equal((string?[])["b", "a"], ArtPlan.Want(Book("full", "a", 2, cards), main, ["no"], false));
        Assert.Equal((string?[])["b"], ArtPlan.Want(Book("m1", null, 1, cards), main, ["no"], false));
        Assert.Equal((string?[])["m1", "m2"], ArtPlan.Want(Book("b", "a", 2, cards), main, [], true));
        // เหลือใบเดียว: อีกปุ่มใช้การ์ดประจำ
        Assert.Equal((string?[])["a", "m2"], ArtPlan.Want(Book("a", "full", 2, cards), main, ["no", "b", "c"], false));
        // การ์ดประจำที่ไม่มีหรืออยู่ช่องพาสซีฟ = ไม่ยุ่งกับปุ่มนั้น
        Assert.Equal((string?[])[null, null], ArtPlan.Want(Book("full", null, 2, cards), ["หาย", "pas"], ["no", "a", "b", "c", "m1", "m2"], false));
    }

    [Fact]
    public void Shelf_FiltersByPlace_AndSearchesNamesAndAbilities()
    {
        ArtCard C(string id, int level, string does, params ArtPassive[] pas) => new(id, "วิชา " + id, "มอน " + id, "ไฟ", level, 0, 25, 0, Does: does, Passives: pas);
        ArtOwned[] all = [new(C("b", 0, "ฟื้นเลือด 8%"), 2, 0), new(C("a", 3, "ตีรอบตัว", new ArtPassive("ลุ้นโอกาส", "ตีติดพิษ")), 1, 4), new(C("z", 0, "ฟันแรง"), 0, 1, Boss: true), new(C("gone", 0, ""), 0, 0)];
        string[] Ids(ArtShow show, string? find = null) => [.. ArtShelf.Find(all, show, find).Select(c => c.Card.Id)];
        Assert.Equal(["z", "a", "b"], Ids(ArtShow.All)); // การ์ดบอสก่อน แล้วตามชื่อ
        Assert.Equal(["a", "b"], Ids(ArtShow.Bag));
        Assert.Equal(["z", "a"], Ids(ArtShow.Store));
        Assert.Equal(["z", "b"], Ids(ArtShow.New));
        Assert.Equal(["a"], Ids(ArtShow.All, "พิษ"));
        Assert.Equal(["b"], Ids(ArtShow.All, " ธาตุไฟ  ฟื้นเลือด "));
        Assert.Empty(Ids(ArtShow.Store, "ฟื้นเลือด"));
        Assert.Equal(("ในตัว 1 · ในคลัง 4", "เรียนแล้ว Lv 3", "ยังไม่ได้เรียน"), (all[1].Where, all[1].Status, all[0].Status));
        // เก็บลงไฟล์สถานะแล้วอ่านกลับได้ครบ · ไฟล์จากแอปรุ่นก่อนไม่มีรายการนี้
        var back = System.Text.Json.JsonSerializer.Deserialize<ArtBook>(System.Text.Json.JsonSerializer.Serialize(Book(null, null, 2) with { Owned = all }))!;
        Assert.Equal((4, "ตีติดพิษ"), (back.Owned!.Count, back.Owned[1].Card.Passives![0].Text));
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<ArtBook>("""{"Cards":[],"Slots":[null,null],"Open":2,"UseDay":30,"Day":1}""")!.Owned);
    }

    [Fact]
    public void Want_TakesOutMaxedCards_UnlessTheyAreMainCards()
    {
        var cards = new[] { Card("top", 900, max: true), Card("top2", 900, max: true), Card("done", 40, 30), Card("done2", 10, 30), Card("a", 5) };
        // มีใบให้เก็บแต้ม = เข้าแทน · อีกปุ่มใช้ใบที่ยังไม่เต็มแม้วันนี้ครบแล้ว
        Assert.Equal((string?[])["a", "done"], ArtPlan.Want(Book("top", "top2", 2, cards), ["", ""], [], false));
        // ไม่มีใบอื่นเลย = ถอดให้ว่าง
        Assert.Equal((string?[])["", null], ArtPlan.Want(Book("top", "done", 2, cards), ["", ""], ["done2", "a"], false));
        // ตั้งเป็นการ์ดประจำไว้ = ใส่ต่อได้ · ตอนใช้การ์ดประจำ (ล่าบอส) ไม่ยุ่งกับปุ่มที่ไม่ได้ตั้ง
        Assert.Equal((string?[])["top", null], ArtPlan.Want(Book("top", "done", 2, cards), ["top", ""], ["a"], false));
        Assert.Equal((string?[])[null, null], ArtPlan.Want(Book("top", "top2", 2, cards), ["", ""], [], true));
        Assert.True(ArtPlan.Matches(Book(null, "done", 2, cards), ["", null]));
        Assert.False(ArtPlan.Matches(Book("top", null, 2, cards), ["", null]));
    }

    [Fact]
    public void Load_KeepsPartyBossOff_UntilItIsReleased()
    {
        var path = Path.GetTempFileName();
        try
        {
            new AppSettings { PartyBossHunt = true }.Save(path);
            Assert.False(AppSettings.Load(path).PartyBossHunt);
        }
        finally { File.Delete(path); }
    }

    Engine NewEngine(EventLog log) => new(_w, _clock, _s, new StateStore(Path.Combine(_dir, "state.json")), log);
    EventLog NewLog() => new(Path.Combine(_dir, "logs"), _clock, _s.Log, "boot");
    async Task Run(Engine e, double minutes)
    {
        var end = _clock.UtcNow.AddMinutes(minutes);
        while (_clock.UtcNow < end) { await e.TickAsync(CancellationToken.None); _clock.Advance(TimeSpan.FromSeconds(_s.TickSeconds)); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)] // เกมไม่ให้สลับช่วงแรก: ลองใหม่จนได้
    public async Task Engine_FinishesEveryCard_ThenWearsTheMainCards(int fails)
    {
        (_s.ArtRotateOn, _s.ArtMain7, _s.ArtMain8) = (true, "m1", "m2");
        _w.Arts = Book("m1", "m2", 2, Card("m1"), Card("m2"), Card("a", used: 20), Card("b", used: 25), Card("c", used: 28));
        _w.ArtSwapFails = fails;
        using var log = NewLog();
        await Run(NewEngine(log), 30);
        Assert.Equal(["m1", "m2"], _w.Arts.Slots);
        Assert.All(_w.Arts.Cards, c => Assert.Equal(c.Id[0] == 'm' ? 0 : 30, c.Used));
    }

    [Fact]
    public async Task Engine_SetsAsideACardThatNeverGains()
    {
        (_s.ArtRotateOn, _s.ArtMain7) = (true, "m1");
        _w.Arts = Book("m1", null, 1, Card("m1"), Card("dead", 50), Card("a", used: 25));
        _w.ArtDead.Add("dead");
        using var log = NewLog();
        var e = NewEngine(log);
        await Run(e, 5);
        Assert.Equal("dead", _w.Arts.Slots[0]);
        await Run(e, 25);
        Assert.Equal(["dead"], e.State.ArtStalled);
        Assert.Equal((30, "m1"), (_w.Arts.Cards.First(c => c.Id == "a").Used, _w.Arts.Slots[0]));
        // ขึ้นวันใหม่: กลับมาลองใหม่
        _w.Arts = _w.Arts with { Day = 20261228, Cards = [.. _w.Arts.Cards.Select(c => c with { Used = 0 })] };
        await Run(e, 2);
        Assert.Empty(e.State.ArtStalled);
        Assert.Equal("dead", _w.Arts.Slots[0]);
    }

    [Fact]
    public async Task Engine_Off_ReadsButNeverTouchesTheSlots()
    {
        _w.Arts = Book("a", null, 2, Card("a"), Card("b"));
        using var log = NewLog();
        var e = NewEngine(log);
        await Run(e, 5);
        Assert.Equal(2, e.State.Arts!.Cards.Count);
        Assert.DoesNotContain(_w.Commands, c => c.cmd is SetArtsCmd or PressArtsCmd);
    }

    [Fact]
    public void Card_TellsWhatItGives_PressedAndPassive_AndSurvivesSaving()
    {
        var c = Card("a") with { Does = "พุ่งชน 100% ATK/MATK", Power = 1.15, Cd = 12, Perks = [new(3, "กระเด็นไกลขึ้น", true), new(6, "มึน 0.5 วิ", false), new(10, "ระเบิด", false)],
            Passives = [new("ค่าติดตัว", "ดาเมจธาตุไฟ +7%"), new("ลุ้นโอกาส", "ตีคริ 30% · ฟื้น HP 3%")] };
        Assert.Equal("พุ่งชน 100% ATK/MATK · แรงขึ้น 15% จากเลเวล · คูลดาวน์ 12 วิ", c.PressText);
        Assert.Equal("กระเด็นไกลขึ้น · Lv 6 จะได้: มึน 0.5 วิ", c.PerkText);
        var back = System.Text.Json.JsonSerializer.Deserialize<ArtCard>(System.Text.Json.JsonSerializer.Serialize(c))!;
        Assert.Equal((c.PressText, c.PerkText, 2), (back.PressText, back.PerkText, back.Passives!.Count));
        // สมุดที่เวอร์ชันก่อนบันทึกไว้ไม่มีค่าพวกนี้
        var old = System.Text.Json.JsonSerializer.Deserialize<ArtCard>("""{"Id":"a","Name":"n","Mon":"m","Element":"ไฟ","Level":1,"Points":0,"NextAt":25,"Used":0}""")!;
        Assert.Equal(("", ""), (old.PressText, old.PerkText));
    }

    [Fact]
    public void Today_CountsPickedCards_AndStartsOverOnANewDay()
    {
        var st = new RunState { Arts = Book("a", null, 2, Card("a", used: 12), Card("b", used: 30), Card("m1"), Card("top", max: true), Card("skip")) };
        var day = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var (head, rows) = ArtToday.Of(st, ["m1", ""], ["skip"], day);
        Assert.Equal("วันนี้เก็บครบแล้ว 1 จาก 2 ใบ", head);
        Assert.Equal(["ใส่อยู่", "การ์ดประจำ ปุ่ม 7", "ไม่เก็บ"], new[] { "a", "m1", "skip" }.Select(id => rows.First(r => r.Card.Id == id).Status));
        // 17:00 UTC = เที่ยงคืนเวลาไทย
        Assert.Equal("วันนี้เก็บครบแล้ว 0 จาก 2 ใบ", ArtToday.Of(st, ["m1", ""], ["skip"], day.AddHours(7)).Head);
    }
}
