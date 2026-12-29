using System.IO;
using System.Text.Json;
using System.Windows;
using NightCamp.Core;

namespace NightCamp.App;

/// <summary>เปลี่ยนตัวละคร: ล้างค่าที่หน้าจอจำไว้ของตัวก่อน แล้วโชว์ของตัวที่เล่นอยู่ (ไฟล์ของแต่ละตัว: StateStore.CharacterDir)</summary>
public partial class MainWindow
{
    string? _charShown;

    static string BagPathOf(string name) => Path.Combine(StateStore.CharacterDir(StatePath, name), "bag.json");

    /// <summary>ทุกรอบตรวจ ก่อนวาดหน้าจอ</summary>
    void FollowCharacter(string? name)
    {
        if (name == null || name == _charShown) return;
        _charShown = name;
        _savedCharLv = _expLv = null;
        _savedSeason = null;
        _savedDungeon = null;
        ForgetMail();
        ForgetPages();
        _seasonShownAt = null;
        _bookShown = null;
        _expSig = _expListSig = null;
        _moneySig = _moneyListSig = null;
        TxtPotion.Text = "รออ่าน HP และ VIT จากเกม";
        TxtExpTest.Text = "";
        TxtExpNow.Text = "";
        TxtMoneyNow.Text = "";
        RenderSeason();
        RenderDungeon();
        RenderArts();
        UpdateNavSummaries();
        if (_bag?.Character != name) SwapBag(name);
    }

    /// <summary>หยุดฟาร์มแล้ว: ค่าที่โชว์ตอนหยุดอ่านจากไฟล์ล่าสุด (เดิมยังเป็นค่าตอนเปิดแอป)</summary>
    void ReloadSaved()
    {
        try
        {
            var st = new StateStore(StatePath).Load();
            FollowCharacter(st?.Character); // กดหยุดทันทีที่เปลี่ยนตัว: หน้าจอยังไม่ทันเห็นตัวใหม่
            _savedCharLv = st?.MapBookLv;
            _savedSeason = st?.Season;
            _savedDungeon = st;
        }
        catch (IOException) { }
        _expFileLoaded = false;
        _expSig = _expListSig = null;
        _moneyFileLoaded = false;
        _moneySig = _moneyListSig = null;
        RenderSeason();
        RenderDungeon();
        RenderArts();
    }

    void SwapBag(string name)
    {
        // ไฟล์จากเวอร์ชันก่อนมีแค่ bag.json: เก็บของตัวก่อนไว้ก่อน
        if (_bag is { } old && !File.Exists(BagPathOf(old.Character))) WriteBag(BagPathOf(old.Character));
        _bag = null;
        LoadBag(BagPathOf(name));
        if (_bag != null) WriteBag(BagPath);
        else
        {
            try { File.Delete(BagPath); } catch (IOException) { }
            TxtBagState.Text = $"{name} · ยังไม่ได้ตรวจสอบของ";
        }
        ShowBag();
    }

    /// <summary>bag.json = ของที่โชว์ตอนเปิดแอป · อีกชุดเก็บแยกตามตัว</summary>
    void SaveBag()
    {
        WriteBag(BagPath);
        if (_bag is { } b) WriteBag(BagPathOf(b.Character));
    }

    void WriteBag(string path)
    {
        if (_bag is not { } b) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new BagFile(b, _market, _marketAt, _asks)));
        }
        catch (IOException) { }
    }

    void LoadBag(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<BagFile>(File.ReadAllText(path)) is { Bag: { } b } f) { _bag = b; _market = f.Market ?? []; _marketAt = f.MarketUtc; _asks = f.Asks ?? []; }
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
    }
}
