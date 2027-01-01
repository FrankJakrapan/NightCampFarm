namespace NightCamp.Core;

/// <summary>
/// สมุดวิชามอน: สลับการ์ดในปุ่ม 7 / 8 ให้ได้แต้มจากการกดใช้ครบเพดานของวันทุกใบ แล้วใส่การ์ดประจำ
/// ล่าบอส (ถ้าติ๊กไว้) และทดสอบแมปใช้การ์ดประจำ
/// </summary>
public sealed partial class Engine
{
    /// <summary>ฟาร์มอยู่นานเท่านี้แล้วแต้มไม่ขึ้นเลย = พักใบนั้นไว้จนขึ้นวันใหม่ ให้ใบอื่นได้เก็บ</summary>
    static readonly TimeSpan ArtStallTime = TimeSpan.FromMinutes(10);

    DateTimeOffset? _artReadAt, _artTriedAt, _artTickAt;
    int _artTries;
    string? _artNote;
    bool _artRefresh = true;
    readonly Dictionary<string, (int Used, TimeSpan Idle)> _artGain = [];

    public void RequestArtRefresh() => _artRefresh = true;

    void ForgetArts()
    {
        _artReadAt = _artTriedAt = _artTickAt = null;
        _artTries = 0; _artNote = null; _artRefresh = true;
        _artGain.Clear();
    }

    async Task<TickReport?> MaybeSwapArtsAsync(Observation o, DateTimeOffset now, CancellationToken ct)
    {
        if (State.Pending != null) return null;
        var gap = TimeSpan.FromSeconds(_s.ArtRotateOn ? 10 : 60);
        if (_artRefresh || _artReadAt is not { } r || now - r >= gap)
        {
            _artReadAt = now;
            _artRefresh = false;
            if (await _game.ReadArtBookAsync(ct) is not { } got) return null;
            if (State.Arts?.Day != got.Day) { State.ArtStalled = []; _artGain.Clear(); }
            State.Arts = got;
            State.ArtsUtc = now;
        }
        else if (!_s.ArtRotateOn) return null;
        if (!_s.ArtRotateOn || State.ArtsUtc == null || State.Arts is not { } book || book.Cards.Count == 0) return null;

        bool mainOnly = _s.ArtBossMain && _boss != null || State.TestQueue != null;
        IReadOnlyList<string> main = [_s.ArtMain7, _s.ArtMain8];
        var skip = _s.ArtSkip.Concat(State.ArtStalled).ToHashSet();
        var todo = mainOnly ? [] : ArtPlan.Todo(book, main, skip);
        var training = book.Slots.Take(book.Open).Where(id => todo.Any(c => c.Id == id)).Select(id => id!).ToList();

        // กดใช้เฉพาะตอน AUTO กำลังฟาร์มอยู่ · บางการ์ด (ฟื้นเลือด โล่) AUTO ในเกมเก็บไว้กดเฉพาะตอนจำเป็น แต้มจะไม่ขึ้น
        var step = _artTickAt is { } t && now - t < TimeSpan.FromMinutes(1) ? now - t : TimeSpan.Zero;
        _artTickAt = now;
        if (training.Count > 0 && o.AutoOn && o.MapName != null && !IsCamp(o.MapName))
        {
            await _game.ExecuteAsync(new PressArtsCmd(training), ct);
            foreach (var id in training)
            {
                int used = book.Cards.First(c => c.Id == id).Used;
                var idle = _artGain.TryGetValue(id, out var g) && g.Used == used ? g.Idle + step : TimeSpan.Zero;
                _artGain[id] = (used, idle);
                if (idle < ArtStallTime) continue;
                State.ArtStalled = [.. State.ArtStalled, id];
                skip.Add(id);
                _log.Write("art_stall", new { art = id, used, map = o.MapName });
            }
        }

        var want = ArtPlan.Want(book, main, skip, mainOnly);
        if (ArtPlan.Matches(book, want)) { _artTries = 0; return null; }
        // เกมไม่ให้สลับหลายครั้ง: เว้นนานขึ้น
        if (_artTriedAt is { } at && now - at < TimeSpan.FromSeconds(_artTries < 5 ? 10 : 60)) return null;
        _artTriedAt = now;
        _artTries++;
        var res = await _game.ExecuteAsync(new SetArtsCmd(want), ct);
        var names = string.Join(" · ", want.Select((id, i) => id == null || (book.Slots[i] ?? "") == id ? null : $"ปุ่ม {7 + i} " + (id.Length == 0 ? "ถอดการ์ดเลเวลเต็ม" : book.Cards.First(c => c.Id == id).Mon)).OfType<string>());
        if (res.Ok || _artNote != res.Detail)
            _log.Write("art_swap", new { slot7 = want.ElementAtOrDefault(0), slot8 = want.ElementAtOrDefault(1), left = todo.Count, main = mainOnly || todo.Count == 0, ok = res.Ok, detail = res.Detail, map = o.MapName });
        _artNote = res.Ok ? null : res.Detail;
        _artRefresh = true; // ดูจากเกมอีกรอบว่าติดจริง
        return res.Ok ? Report(o, "สลับการ์ดวิชามอน: " + names, new SetArtsCmd(want)) : null;
    }
}
