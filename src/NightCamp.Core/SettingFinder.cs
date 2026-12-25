namespace NightCamp.Core;

/// <summary>ค่าหนึ่งช่องในหน้าจอ: ชื่อที่เห็น อยู่หน้าไหน และคำอธิบายข้าง ๆ (ไว้ค้น)</summary>
public sealed record SettingEntry(string Name, string Path, string More = "");

/// <summary>ช่อง "ค้นหาการตั้งค่า" บนแถบบน: พิมพ์คำที่จำได้ แล้วไปที่ช่องนั้นเลย</summary>
public static class SettingFinder
{
    // คำที่คนเรียกกัน ไม่ตรงกับคำบนจอ
    static readonly (string Say, string Mean)[] Alias =
        [("ยาเลือด", "ยาแดง"), ("ยามานา", "ยาฟ้า"), ("เลือด", "hp"), ("มานา", "sp"), ("แมพ", "แมป"), ("วาป", "วาร์ป"), ("ออโต้", "auto"), ("เบราเซอร์", "เบราว์เซอร์"), ("บราวเซอร์", "เบราว์เซอร์")];

    static string Plain(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var (say, mean) in Alias) s = s.Replace(say, mean);
        return s;
    }

    /// <summary>ลำดับใน all ของช่องที่ตรง ที่น่าจะใช่ที่สุดก่อน (ชื่อสั้นกว่า = ตรงกว่า) · ทุกคำที่พิมพ์ต้องเจอในชื่อ หน้า หรือคำอธิบาย</summary>
    public static List<int> Find(IReadOnlyList<SettingEntry> all, string query, int max = 8)
    {
        var words = Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var hits = new List<(int Rank, int At)>();
        for (int i = 0; i < all.Count; i++)
        {
            string name = Plain(all[i].Name), path = Plain(all[i].Path), more = Plain(all[i].More);
            int rank = 0;
            foreach (var w in words)
            {
                int r = name.StartsWith(w) ? 0 : name.Contains(w) ? 1 : more.Contains(w) ? 3 : path.Contains(w) ? 4 : -1;
                if (r < 0) { rank = -1; break; }
                rank += r;
            }
            if (rank >= 0) hits.Add((rank, i));
        }
        return [.. hits.OrderBy(h => h.Rank).ThenBy(h => all[h.At].Name.Length).ThenBy(h => h.At).Take(max).Select(h => h.At)];
    }
}
