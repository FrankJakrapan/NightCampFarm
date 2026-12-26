using System.Globalization;

namespace NightCamp.Core;

/// <summary>คำนวณชุดสีทั้งหมดของแอปจากสีหลักแค่ 2 สี (สีพื้นหลัง + สีเน้น) พร้อมตัวเลือกจับคู่แนะนำ</summary>
public static class ThemePalette
{
    public const string DefaultDarkBase = "#11151C";
    public const string DefaultDarkAccent = "#FF9A52";
    public const string DefaultLightBase = "#F4F5F8";
    public const string DefaultLightAccent = "#F58A42";

    public readonly record struct Rgb(byte R, byte G, byte B)
    {
        public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    }

    public readonly record struct PresetPair(string Name, string BaseHex, string AccentHex);

    public static readonly IReadOnlyList<PresetPair> Presets =
    [
        new("มืด (ดำ + ส้ม · ค่าเริ่มต้น)", DefaultDarkBase, DefaultDarkAccent),
        new("สว่าง (ขาว + ส้ม)", DefaultLightBase, DefaultLightAccent),
        new("ดำสนิท + ฟ้า", "#0A0D12", "#4DA3FF"),
        new("กรมท่า + ทอง", "#0F172A", "#F5B942"),
        new("ม่วงเข้ม + ชมพู", "#171226", "#F472B6"),
        new("เขียวเข้ม + มิ้นท์", "#0E1C17", "#34D399"),
        new("ครีมอุ่น + ส้มเข้ม", "#FAF6EE", "#D9661E"),
    ];

    public static readonly IReadOnlyList<(string Name, string Hex)> BaseSwatches =
    [
        ("ดำเทา (เริ่มต้น)", "#11151C"),
        ("ดำสนิท", "#0A0D12"),
        ("กรมท่า", "#0F172A"),
        ("ม่วงเข้ม", "#171226"),
        ("เขียวเข้ม", "#0E1C17"),
        ("แดงเข้ม", "#1F1216"),
        ("น้ำตาลเข้ม", "#1C1510"),
        ("เทาขาว (สว่าง)", "#F4F5F8"),
        ("ขาวสะอาด", "#FFFFFF"),
        ("ครีมอุ่น", "#FAF6EE"),
        ("ฟ้าอ่อน", "#EEF4FC"),
    ];

    public static readonly IReadOnlyList<(string Name, string Hex)> AccentSwatches =
    [
        ("ส้มกองไฟ (เริ่มต้น)", "#FF9A52"),
        ("ทอง", "#F5B942"),
        ("ฟ้าคราม", "#4DA3FF"),
        ("เขียวมิ้นท์", "#34D399"),
        ("ม่วง", "#A78BFA"),
        ("ชมพู", "#F472B6"),
        ("แดง", "#F87171"),
        ("เขียวไลม์", "#84CC16"),
        ("ขาวเงิน", "#CBD5E1"),
    ];

    public static bool TryParseHex(string? text, out Rgb rgb)
    {
        rgb = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        else if (s.Length == 8) // AARRGGBB -> RRGGBB
            s = s[2..];
        if (s.Length != 6) return false;
        if (!byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)) return false;
        if (!byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)) return false;
        if (!byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) return false;
        rgb = new(r, g, b);
        return true;
    }

    public static string NormalizeHex(string? text, string fallback) =>
        TryParseHex(text, out var rgb) ? rgb.Hex : fallback;

    public static double Luminance(Rgb c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    public static bool IsLight(Rgb c) => Luminance(c) >= 0.36;

    public static Rgb Mix(Rgb a, Rgb b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    /// <summary>สร้างชุดสีทั้งหมดสำหรับ ResourceDictionary จากสีพื้นหลัง + สีเน้น</summary>
    public static Dictionary<string, string> Build(string baseHex, string accentHex)
    {
        var bg = TryParseHex(baseHex, out var bRgb) ? bRgb : new Rgb(0x11, 0x15, 0x1C);
        var ac = TryParseHex(accentHex, out var aRgb) ? aRgb : new Rgb(0xFF, 0x9A, 0x52);
        var white = new Rgb(0xFF, 0xFF, 0xFF);
        var black = new Rgb(0x00, 0x00, 0x00);
        bool light = IsLight(bg);

        Rgb windowBg = bg;
        Rgb headerBg, cardBg, inputBg, segBg, navHover, headerBorder, cardBorder, secondaryBg, track, ink, muted, inputBorder, switchOff, coal, gameTile;
        if (light)
        {
            headerBg = cardBg = Mix(bg, white, 0.74);
            inputBg = Mix(bg, white, 0.56);
            segBg = secondaryBg = navHover = Mix(bg, black, 0.065);
            headerBorder = cardBorder = track = Mix(bg, black, 0.12);
            ink = new(0x1B, 0x21, 0x30);
            muted = Mix(ink, bg, 0.40);
            inputBorder = switchOff = Mix(ink, bg, 0.55);
            coal = new(0x6B, 0x76, 0x89);
            gameTile = new(0x23, 0x2A, 0x38);
        }
        else
        {
            headerBg = Mix(bg, white, 0.045);
            cardBg = Mix(bg, white, 0.075);
            inputBg = Luminance(bg) < 0.008 ? Mix(bg, white, 0.04) : Mix(bg, black, 0.14);
            segBg = Luminance(bg) < 0.008 ? Mix(bg, white, 0.03) : Mix(bg, black, 0.18);
            navHover = Mix(bg, white, 0.115);
            headerBorder = Mix(bg, white, 0.105);
            cardBorder = track = secondaryBg = Mix(bg, white, 0.145);
            ink = new(0xED, 0xF0, 0xF5);
            muted = Mix(ink, bg, 0.34);
            inputBorder = Mix(ink, bg, 0.56);
            switchOff = coal = Mix(ink, bg, 0.62);
            gameTile = Mix(bg, white, 0.10);
        }

        Rgb accentFg = Luminance(ac) >= 0.28 ? new Rgb(0x1E, 0x14, 0x04) : white;
        Rgb navSelBg = Mix(bg, ac, light ? 0.18 : 0.24);
        Rgb navSelFg = light ? Mix(ac, new Rgb(0x10, 0x10, 0x14), 0.38) : Mix(ac, white, 0.38);
        Rgb ember = light ? Mix(ac, black, 0.20) : Mix(ac, white, 0.28);
        Rgb emberDeep = Mix(ac, black, 0.16);

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowBg"] = windowBg.Hex,
            ["HeaderBg"] = headerBg.Hex,
            ["HeaderBorder"] = headerBorder.Hex,
            ["CardBg"] = cardBg.Hex,
            ["CardBorder"] = cardBorder.Hex,
            ["PaneBg"] = cardBg.Hex,
            ["InputBg"] = inputBg.Hex,
            ["InputBorder"] = inputBorder.Hex,
            ["Ink"] = ink.Hex,
            ["Muted"] = muted.Hex,
            ["NavHover"] = navHover.Hex,
            ["NavSelectedBg"] = navSelBg.Hex,
            ["NavSelectedFg"] = navSelFg.Hex,
            ["SecondaryBtnBg"] = secondaryBg.Hex,
            ["SecondaryBtnFg"] = ink.Hex,
            ["SegBg"] = segBg.Hex,
            ["SwitchOff"] = switchOff.Hex,
            ["Accent"] = ac.Hex,
            ["AccentFg"] = accentFg.Hex,
            ["Fire"] = ac.Hex,
            ["Ember"] = ember.Hex,
            ["EmberDeep"] = emberDeep.Hex,
            ["Coal"] = coal.Hex,
            ["Neutral"] = coal.Hex,
            ["Track"] = track.Hex,
            ["NightBg"] = cardBg.Hex,
            ["TitleInk"] = navSelFg.Hex,
            ["HeaderInk"] = ink.Hex,
            ["HeaderMuted"] = muted.Hex,
            ["GameTile"] = gameTile.Hex,
            ["CheckBoxCheckBackgroundFillChecked"] = ac.Hex,
            ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = ac.Hex,
            ["CheckBoxCheckBackgroundFillCheckedPressed"] = ac.Hex,
            ["CheckBoxCheckBackgroundStrokeChecked"] = ac.Hex,
            ["CheckBoxCheckBackgroundStrokeCheckedPointerOver"] = ac.Hex,
            ["CheckBoxCheckBackgroundStrokeCheckedPressed"] = ac.Hex,
            ["CheckBoxCheckGlyphForegroundChecked"] = accentFg.Hex,
            ["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = accentFg.Hex,
            ["CheckBoxCheckGlyphForegroundCheckedPressed"] = accentFg.Hex,
        };
    }
}
