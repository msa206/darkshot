namespace Darkshot;

/// <summary>
/// Joins pictures of a scrolling page into one tall picture.
///
/// Each frame is cut into a grid: one cell per pixel row, in a few dozen side-by-side strips. Comparing cells
/// between two frames shows how far the page moved, and it works strip by strip so that things that don't scroll
/// along (a sidebar, a chat bubble, the scroll bar) can't confuse it.
///
/// Rows are taken from the middle of each frame, never the bottom. That keeps sticky headers, sticky footers and
/// chat bubbles out of the result, and gives images that load late a moment to appear.
/// </summary>
public sealed class Stitcher
{
    public enum Step { Moved, Still, Lost }

    private readonly int _width, _height, _strips, _usableWidth;
    private readonly double _scale;
    private readonly List<uint[]> _slices = [];
    private Frame? _last;

    /// <summary>Cells that stayed put the last time the page moved: headers, sidebars, chat bubbles.</summary>
    private bool[] _stuck;

    /// <summary>How often each column, counted from the right edge, moved against the page. That's how a scroll bar gives itself away.</summary>
    private readonly int[] _offbeat;
    private int _moves;

    /// <summary>Between these rows the page is visible. Above is a sticky header, below a sticky footer.</summary>
    private int _top, _bottom;

    /// <summary>The row of the last frame up to which the result is complete. Can be past the frame after scrolling back up.</summary>
    private int _done;

    /// <param name="scale">The monitor's scaling, to know how wide a scroll bar is.</param>
    public Stitcher(int width, int height, double scale)
    {
        (_width, _height, _scale) = (width, height, scale);
        _usableWidth = width - Math.Min((int)(22 * scale), width / 8); // a scroll bar moves the wrong way
        _strips = Math.Clamp(_usableWidth / 48, 4, 32);
        _stuck = new bool[height * _strips];
        _bottom = height;
        _offbeat = new int[width - _usableWidth];
    }

    /// <summary>Rows collected so far, counting the part of the last frame that will be added at the end.</summary>
    public int Height { get; private set; }

    /// <summary>How far the page moved between the last two frames.</summary>
    public int LastShift { get; private set; }

    public bool HasMoved { get; private set; }

    /// <param name="expected">How far the page should have moved, if known. Only used when the two frames share nothing but empty space.</param>
    public Step Add(PixelBuffer picture, int expected = 0)
    {
        var next = new Frame(picture, _strips, _usableWidth);
        if (_last == null)
        {
            _last = next;
            _done = _height / 2;
            Take(next, 0, _done);
            return Step.Still;
        }

        if (FindShift(_last, next, expected) is not { } shift) return Step.Lost;
        if (shift == 0)
        {
            _last = next; // same place, but maybe an image finished loading
            return Step.Still;
        }

        // Everything up to _done is in the result already. In the new frame that spot is `shift` rows higher.
        // If that puts it behind a sticky header, take the hidden rows from the old frame first.
        FindEdges(_last, next, shift);
        WatchScrollBar(_last.Picture, next.Picture, shift);
        int shadow = _top > 0 ? (int)(12 * _scale) : 0; // a sticky header often casts one on the page below it
        int hidden = _top + shadow - (_done - shift);
        if (hidden > 0 && _done < _height)
        {
            int upTo = Math.Min(_done + hidden, _height);
            Take(_last, _done, upTo);
            _done = upTo;
        }
        _done -= shift;
        _stuck = FindStuck(_last, next, shift);
        _last = next;
        if (_done < _height / 2)
        {
            Take(next, Math.Max(0, _done), _height / 2);
            _done = _height / 2;
        }
        (LastShift, HasMoved) = (shift, true);
        Height = _slices.Sum(s => s.Length / _width) + Math.Max(0, _height - _done);
        return Step.Moved;
    }

    /// <summary>Adds the rest of the last frame and returns the whole picture, without the scroll bar if there was one.</summary>
    public PixelBuffer Finish()
    {
        if (_last == null) throw new InvalidOperationException("No frames were added.");
        if (_done < _height) Take(_last, Math.Max(0, _done), _height);
        _done = _height;
        var result = new PixelBuffer(_width, _slices.Sum(s => s.Length / _width));
        int at = 0;
        foreach (uint[] slice in _slices)
        {
            slice.CopyTo(result.Data, at);
            at += slice.Length;
        }
        int bar = ScrollBarWidth();
        return bar == 0 ? result : result.Crop(result.Bounds with { Width = _width - bar });
    }

    private void WatchScrollBar(PixelBuffer a, PixelBuffer b, int shift)
    {
        _moves++;
        for (int c = 0; c < _offbeat.Length; c++)
        {
            int x = _width - 1 - c;
            bool moved = false, offShift = false;
            for (int y = _top; y < _bottom && !moved; y++) moved = a[x, y] != b[x, y];
            for (int y = Math.Max(_top, _top - shift), end = Math.Min(_bottom, _bottom - shift); moved && y < end && !offShift; y++) offShift = a[x, y + shift] != b[x, y];
            if (offShift) _offbeat[c]++; // it moves, but not along with the page
        }
    }

    private int ScrollBarWidth()
    {
        bool IsBar(int c) => _offbeat[c] * 10 >= _moves * 6;
        int from = 0;
        while (from < _offbeat.Length / 2 && !IsBar(from)) from++;
        if (_moves < 2 || !IsBar(from)) return 0;
        int to = from;
        while (to < _offbeat.Length && IsBar(to)) to++;
        if (to == _offbeat.Length) return 0; // the whole edge is busy, with a video or so, and that's not a scroll bar
        // The bar slides in a track of one solid color, which goes too.
        for (int limit = Math.Min(_offbeat.Length, (int)(17 * _scale)); to < limit && IsOneColor(_last!.Picture, _width - 1 - to); to++) { }
        return to;
    }

    private static bool IsOneColor(PixelBuffer picture, int x)
    {
        for (int y = 1; y < picture.Height; y++) if (picture[x, y] != picture[x, 0]) return false;
        return true;
    }

    private void Take(Frame frame, int from, int to)
    {
        if (to > from) _slices.Add(frame.Picture.Data.AsSpan(from * _width, (to - from) * _width).ToArray());
    }

    /// <summary>How many rows the page moved up from <paramref name="a"/> to <paramref name="b"/>, or null when they don't seem related.</summary>
    private int? FindShift(Frame a, Frame b, int expected)
    {
        int changed = 0, unchanged = 0;
        for (int i = 0; i < a.Hash.Length; i++)
        {
            if (a.Flat[i] && b.Flat[i]) continue;
            if (a.Hash[i] != b.Hash[i]) changed++;
            else if (!_stuck[i]) unchanged++;
        }
        if (changed == 0) return 0;

        // Rows that appear exactly once in both frames are landmarks: each one votes for a distance. A word that
        // happens to be in the same place twice votes too, so the top few are compared by what else they explain.
        var (votes, stayed) = CountLandmarks(a, b);
        int[] popular = [.. Enumerable.Range(0, votes.Length).Where(v => votes[v] > 0).OrderByDescending(v => votes[v]).Take(8)];
        int most = popular.Length > 0 ? votes[popular[0]] : 0;
        int best = 0, bestMoved = 0;
        foreach (int distance in popular.Select(v => v - _height))
        {
            var (moved, total) = CountMoved(a, b, distance);
            bool clear = votes[distance + _height] >= 8 && votes[distance + _height] == most;
            if (moved > bestMoved && moved >= 6 && moved >= total * (clear ? 0.2 : 0.35) && !IsContradicted(a, b, distance, moved)) (best, bestMoved) = (distance, moved);
        }
        if (bestMoved > 0) return best;

        // Nothing moved, but something changed where it is: a spinner, a blinking caret, an image that finished loading.
        if (stayed >= 8 && stayed >= 3 * most || unchanged >= changed) return 0;

        // No landmarks, for example a table of identical rows. Try every distance and prefer the usual one.
        for (int d = 1 - _height; d < _height; d++)
        {
            if (d == 0) continue;
            int moved = CountMoved(a, b, d).Moved;
            if (moved > bestMoved || moved == bestMoved && moved > 0 && Math.Abs(d - LastShift) < Math.Abs(best - LastShift)) (best, bestMoved) = (d, moved);
        }
        if (bestMoved >= 6 && bestMoved >= CountMoved(a, b, best).Checked * 0.35) return best;

        return FindRoughShift(a, b) ?? (expected != 0 && IsOverlapEmpty(a, b, expected) ? expected : null);
    }

    private bool IsOverlapEmpty(Frame a, Frame b, int shift)
    {
        for (int y = Math.Max(_top, _top - shift), end = Math.Min(_bottom, _bottom - shift); y < end; y++)
            for (int s = 0; s < _strips; s++)
            {
                int now = y * _strips + s, before = now + shift * _strips;
                if (!b.Flat[now] && a.Hash[now] != b.Hash[now] || !a.Flat[before] && a.Hash[before] != b.Hash[before]) return false;
            }
        return true;
    }

    /// <returns>Votes per distance, where index 0 is a full frame up, and how many landmarks didn't move at all.</returns>
    private (int[] Votes, int Stayed) CountLandmarks(Frame a, Frame b)
    {
        const int nowhere = -1, repeated = -2;
        var votes = new int[_height * 2 + 1];
        int stayed = 0;
        var seen = new Dictionary<ulong, (int InA, int InB)>();
        for (int s = 0; s < _strips; s++)
        {
            seen.Clear();
            for (int y = 0; y < _height; y++)
            {
                int i = y * _strips + s;
                if (!a.Flat[i]) seen[a.Hash[i]] = (seen.ContainsKey(a.Hash[i]) ? repeated : y, nowhere);
            }
            for (int y = 0; y < _height; y++)
            {
                int i = y * _strips + s;
                if (!b.Flat[i] && seen.TryGetValue(b.Hash[i], out var at)) seen[b.Hash[i]] = (at.InA, at.InB == nowhere ? y : repeated);
            }
            foreach (var (inA, inB) in seen.Values)
            {
                if (inA < 0 || inB < 0) continue;
                if (inA != inB) votes[inA - inB + _height]++;
                else if (!_stuck[inA * _strips + s]) stayed++;
            }
        }
        return (votes, stayed);
    }

    /// <summary>Of the cells that changed in place, how many are explained by the page moving this far.</summary>
    private (int Moved, int Checked) CountMoved(Frame a, Frame b, int shift)
    {
        int moved = 0, total = 0;
        for (int y = Math.Max(_top, _top - shift), end = Math.Min(_bottom, _bottom - shift); y < end; y++)
            for (int s = 0; s < _strips; s++)
            {
                int i = y * _strips + s;
                if (b.Flat[i] || a.Hash[i] == b.Hash[i]) continue;
                total++;
                if (a.Hash[i + shift * _strips] == b.Hash[i]) moved++;
            }
        return (moved, total);
    }

    /// <summary>
    /// True when more of the page stayed where it was than moved, so only a part of it moved, like a news ticker.
    /// Needs to know what's stuck to the window, so it can't tell until the page has moved once.
    /// </summary>
    private bool IsContradicted(Frame a, Frame b, int shift, int moved)
    {
        if (!HasMoved) return false;
        int stayed = 0;
        for (int y = Math.Max(0, -shift), end = Math.Min(_height, _height - shift); y < end; y++)
            for (int s = 0; s < _strips; s++)
            {
                int i = y * _strips + s;
                if (!b.Flat[i] && !_stuck[i] && a.Hash[i] == b.Hash[i] && a.Hash[i + shift * _strips] != b.Hash[i]) stayed++;
            }
        return stayed > moved;
    }

    /// <summary>Cells that look the same in both frames although the page moved under them.</summary>
    private bool[] FindStuck(Frame a, Frame b, int shift)
    {
        var stuck = new bool[a.Hash.Length];
        for (int i = 0, move = shift * _strips; i < stuck.Length; i++)
            stuck[i] = !b.Flat[i] && a.Hash[i] == b.Hash[i] && (i + move < 0 || i + move >= stuck.Length || a.Hash[i + move] != b.Hash[i]);
        return stuck;
    }

    /// <summary>For apps that redraw text slightly differently at every position: compare brightness instead of exact pixels.</summary>
    private int? FindRoughShift(Frame a, Frame b)
    {
        double bestError = double.MaxValue, sum = 0;
        int best = 0, tried = 0, reach = _height - Math.Max(24, _height / 6);
        for (int d = -reach; d <= reach; d++)
        {
            double error = 0;
            int count = 0;
            for (int y = Math.Max(0, -d), end = Math.Min(_height, _height - d); y < end; y++)
                for (int s = 0; s < _strips; s++)
                {
                    int i = y * _strips + s;
                    if (b.Flat[i] && a.Flat[i + d * _strips] || a.Hash[i] == b.Hash[i]) continue;
                    error += Math.Min(40, Math.Abs(a.Light[i + d * _strips] - b.Light[i]));
                    count++;
                }
            if (count < 40) continue;
            error /= count;
            sum += error;
            tried++;
            if (error < bestError) (bestError, best) = (error, d);
        }
        return tried > 0 && bestError < 3 && bestError * 3 < sum / tried ? best : null;
    }

    /// <summary>Finds the sticky header and footer: the rows at the top and bottom that didn't change although the page moved.</summary>
    private void FindEdges(Frame a, Frame b, int shift)
    {
        // Only strips where the page visibly moves count. The others are sidebars or empty.
        var moving = new bool[_strips];
        for (int y = Math.Max(0, -shift), end = Math.Min(_height, _height - shift); y < end; y++)
            for (int s = 0; s < _strips; s++)
            {
                int i = y * _strips + s;
                if (!b.Flat[i] && a.Hash[i] != b.Hash[i] && a.Hash[i + shift * _strips] == b.Hash[i]) moving[s] = true;
            }

        // One changed cell in a row is allowed, for things like a progress bar in the header.
        bool Same(int y) => Enumerable.Range(0, _strips).Count(s => moving[s] && a.Hash[y * _strips + s] != b.Hash[y * _strips + s]) <= 1;
        bool HasContent(int y) => Enumerable.Range(0, _strips).Any(s => !b.Flat[y * _strips + s] && a.Hash[y * _strips + s] == b.Hash[y * _strips + s]);

        // An empty margin is the same in both frames too, so it only counts with something in it.
        int top = 0, bottom = _height;
        while (top < _height / 2 && Same(top)) top++;
        while (bottom > _height / 2 && Same(bottom - 1)) bottom--;
        _top = Enumerable.Range(0, top).Any(HasContent) ? top : 0;
        _bottom = Enumerable.Range(bottom, _height - bottom).Any(HasContent) ? bottom : _height;
    }

    /// <summary>A picture with a fingerprint of every cell.</summary>
    private sealed class Frame
    {
        public readonly PixelBuffer Picture;
        public readonly ulong[] Hash;

        /// <summary>The cell is one solid color, so it says nothing about movement.</summary>
        public readonly bool[] Flat;

        /// <summary>Average brightness, 0 to 255.</summary>
        public readonly float[] Light;

        public Frame(PixelBuffer picture, int strips, int usableWidth)
        {
            Picture = picture;
            int cells = picture.Height * strips;
            (Hash, Flat, Light) = (new ulong[cells], new bool[cells], new float[cells]);
            Parallel.For(0, picture.Height, y =>
            {
                var row = picture.Row(y);
                for (int s = 0; s < strips; s++)
                {
                    var cell = row[(usableWidth * s / strips)..(usableWidth * (s + 1) / strips)];
                    uint first = cell[0] & 0xFFFFFF;
                    ulong hash = 14695981039346656037;
                    bool flat = true;
                    long light = 0;
                    foreach (uint raw in cell)
                    {
                        uint p = raw & 0xFFFFFF;
                        hash = (hash ^ p) * 1099511628211;
                        flat &= p == first;
                        light += (p >> 16) + 2 * ((p >> 8) & 255) + (p & 255);
                    }
                    int i = y * strips + s;
                    (Hash[i], Flat[i], Light[i]) = (hash, flat, light / 4f / cell.Length);
                }
            });
        }
    }
}
