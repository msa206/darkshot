using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkshot;

/// <summary>
/// Makes an animated GIF while the pictures come in, so a long recording doesn't need the memory for all of them. Each frame
/// only holds the pixels that changed, with up to 255 colors picked for just those pixels.
/// </summary>
public sealed class GifWriter
{
    /// <summary>Pixels this close to what's already there stay. It's too little to see, and videos flicker by it all the time.</summary>
    private const int Tolerance = 2;

    /// <summary>In hundredths of a second. Browsers slow down anything shorter.</summary>
    private const int ShortestFrame = 2;

    private const uint Unchanged = 0xFF000000;

    private readonly int _width, _height;
    private readonly MemoryStream _file = new();
    private readonly GifPalette _palette = new();
    private readonly LzwPacker _packer = new();
    private readonly uint[] _shown, _changes;
    private readonly byte[] _indexes;
    private int _frameStart;
    private long _delayAt = -1; // where the last frame's duration goes, once the next one says how long it was

    public GifWriter(int width, int height)
    {
        (_width, _height) = (width, height);
        _shown = new uint[width * height];
        _changes = new uint[width * height];
        _indexes = new byte[width * height];

        _file.Write("GIF89a"u8);
        Number(width);
        Number(height);
        _file.Write([0x70, 0, 0]); // no shared colors, every frame brings its own
        _file.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]); // plays forever
    }

    public int Frames { get; private set; }

    /// <summary>The size of the file so far, in bytes.</summary>
    public long Length => _file.Length;

    /// <param name="at">When the picture was taken, counted from the start.</param>
    public void Add(PixelBuffer picture, TimeSpan at)
    {
        if ((picture.Width, picture.Height) != (_width, _height)) throw new ArgumentException("Every frame has to be the same size.", nameof(picture));
        int now = Hundredths(at);
        if (Frames > 0 && now - _frameStart < ShortestFrame) return; // the next picture will have these changes too
        var area = Frames == 0 ? picture.Bounds : FindChanges(picture);
        if (area.Width == 0) return; // the last frame just stays a bit longer

        CollectChanges(picture, area);
        EndFrame(now);
        WriteFrame(area);
        _frameStart = now;
        Frames++;
    }

    /// <param name="at">When the recording ended. The last frame stays until then.</param>
    public byte[] Finish(TimeSpan at)
    {
        EndFrame(Hundredths(at));
        _file.WriteByte(0x3B);
        return _file.ToArray();
    }

    // Always rounded from the start, so the rounding never adds up and the GIF plays at the right speed.
    private static int Hundredths(TimeSpan at) => (int)Math.Round(at.TotalSeconds * 100);

    /// <summary>The smallest box around everything that looks different now.</summary>
    private PxRect FindChanges(PixelBuffer picture)
    {
        int left = _width, right = 0, top = -1, bottom = 0;
        for (int y = 0; y < _height; y++)
        {
            ReadOnlySpan<uint> now = picture.Row(y), shown = _shown.AsSpan(y * _width, _width);
            int same = now.CommonPrefixLength(shown);
            if (same == _width) continue;
            int first = same;
            while (first < _width && LooksSame(now[first], shown[first])) first++;
            if (first == _width) continue;
            int last = _width - 1;
            while (LooksSame(now[last], shown[last])) last--;
            (left, right) = (Math.Min(left, first), Math.Max(right, last + 1));
            if (top < 0) top = y;
            bottom = y + 1;
        }
        return top < 0 ? default : PxRect.FromEdges(left, top, right, bottom);
    }

    private static bool LooksSame(uint a, uint b)
    {
        if (((a ^ b) & 0xFFFFFF) == 0) return true;
        return Near(a >> 16, b >> 16) && Near(a >> 8, b >> 8) && Near(a, b);

        static bool Near(uint a, uint b) => (uint)((int)(a & 0xFF) - (int)(b & 0xFF) + Tolerance) <= 2 * Tolerance;
    }

    private void CollectChanges(PixelBuffer picture, PxRect area)
    {
        int i = 0;
        for (int y = area.Y; y < area.Bottom; y++)
        {
            var now = picture.Row(y).Slice(area.X, area.Width);
            var shown = _shown.AsSpan(y * _width + area.X, area.Width);
            for (int x = 0; x < now.Length; x++)
            {
                bool same = Frames > 0 && LooksSame(now[x], shown[x]);
                if (!same) shown[x] = now[x] & 0xFFFFFF;
                _changes[i++] = same ? Unchanged : shown[x];
            }
        }
    }

    private void WriteFrame(PxRect area)
    {
        int count = area.Width * area.Height;
        var indexes = _indexes.AsSpan(0, count);
        int colors = _palette.Fit(_changes.AsSpan(0, count), Unchanged, indexes);
        int bits = Math.Max(2, BitOperations.Log2((uint)colors) + 1); // room for one more, which means "unchanged"

        _file.Write([0x21, 0xF9, 4, 0b0101]); // the frame stays when the next one comes, and it has see-through pixels
        _delayAt = _file.Position;
        Number(0);
        _file.Write([(byte)colors, 0]);

        _file.WriteByte(0x2C);
        Number(area.X);
        Number(area.Y);
        Number(area.Width);
        Number(area.Height);
        _file.WriteByte((byte)(0x80 | bits - 1));
        Span<byte> table = stackalloc byte[3 << bits];
        table.Clear();
        for (int i = 0; i < colors; i++)
        {
            uint c = _palette.Colors[i];
            (table[i * 3], table[i * 3 + 1], table[i * 3 + 2]) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }
        _file.Write(table);
        _packer.Write(_file, indexes, bits);
    }

    private void EndFrame(int now)
    {
        if (_delayAt < 0) return;
        _file.Position = _delayAt;
        Number(Math.Clamp(now - _frameStart, ShortestFrame, ushort.MaxValue));
        _file.Position = _file.Length;
        _delayAt = -1;
    }

    private void Number(int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        _file.Write(bytes);
    }
}

/// <summary>Picks the colors for a frame, and says which one each pixel gets.</summary>
internal sealed class GifPalette
{
    public const int MaxColors = 255;

    private const int Bins = 1 << 18; // similar colors are counted together, 64 steps each of red, green and blue

    private struct Bin { public int Count, Red, Green, Blue; }

    private readonly record struct Box(int Start, int End, double Spread, int Channel, float Middle);

    private readonly uint[] _exact = new uint[1024];
    private readonly byte[] _exactIndex = new byte[1024];
    private readonly Bin[] _bins = new Bin[Bins];
    private readonly short[] _nearest = new short[Bins];
    private int[] _used = new int[4096];
    private int _usedCount;

    // The colors once more, by channel, to compare a pixel with eight of them at a time.
    private readonly int[] _red = new int[MaxColors + 1], _green = new int[MaxColors + 1], _blue = new int[MaxColors + 1];

    public uint[] Colors { get; } = new uint[MaxColors];

    /// <returns>How many colors there are. That's also the index that <paramref name="skip"/> gets.</returns>
    public int Fit(ReadOnlySpan<uint> pixels, uint skip, Span<byte> indexes)
    {
        int count = FitExactly(pixels, skip, indexes);
        return count >= 0 ? count : FitClosely(pixels, skip, indexes);
    }

    /// <summary>Most of what moves on a screen is text and buttons, with few enough colors to keep every one as it is.</summary>
    /// <returns>-1 when there are too many.</returns>
    private int FitExactly(ReadOnlySpan<uint> pixels, uint skip, Span<byte> indexes)
    {
        Array.Fill(_exact, skip);
        int count = 0;
        uint last = skip;
        byte lastIndex = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            uint p = pixels[i];
            if (p == skip) continue;
            if (p != last)
            {
                uint slot = p * 0x9E3779B1 >> 22;
                while (_exact[slot] != p && _exact[slot] != skip) slot = slot + 1 & 1023;
                if (_exact[slot] == skip)
                {
                    if (count == MaxColors) return -1;
                    Colors[count] = _exact[slot] = p;
                    _exactIndex[slot] = (byte)count++;
                }
                (last, lastIndex) = (p, _exactIndex[slot]);
            }
            indexes[i] = lastIndex;
        }
        for (int i = 0; i < pixels.Length; i++) if (pixels[i] == skip) indexes[i] = (byte)count;
        return count;
    }

    private int FitClosely(ReadOnlySpan<uint> pixels, uint skip, Span<byte> indexes)
    {
        CountColors(pixels, skip);
        int count = Split();
        // Every color moves to the middle of the pixels that are closest to it. Once gets most of the gain.
        MoveToMiddle(count);
        Array.Fill(_nearest, (short)-1);

        for (int i = 0; i < pixels.Length; i++)
        {
            uint p = pixels[i];
            if (p == skip) { indexes[i] = (byte)count; continue; }
            int bin = BinOf(p);
            short nearest = _nearest[bin];
            if (nearest < 0) _nearest[bin] = nearest = (short)Nearest((int)(p >> 16), (int)(p >> 8 & 0xFF), (int)(p & 0xFF), count);
            indexes[i] = (byte)nearest;
        }
        for (int i = 0; i < _usedCount; i++) _bins[_used[i]] = default;
        return count;
    }

    private static int BinOf(uint p) => (int)(p >> 6 & 0x3F000 | p >> 4 & 0xFC0 | p >> 2 & 0x3F);

    private void CountColors(ReadOnlySpan<uint> pixels, uint skip)
    {
        _usedCount = 0;
        foreach (uint p in pixels)
        {
            if (p == skip) continue;
            int at = BinOf(p);
            ref var bin = ref _bins[at];
            if (bin.Count++ == 0)
            {
                if (_usedCount == _used.Length) Array.Resize(ref _used, _used.Length * 2);
                _used[_usedCount++] = at;
            }
            bin.Red += (int)(p >> 16);
            bin.Green += (int)(p >> 8 & 0xFF);
            bin.Blue += (int)(p & 0xFF);
        }
    }

    /// <summary>Starts with one group of all colors and keeps splitting the one with the biggest differences.</summary>
    private int Split()
    {
        var boxes = new PriorityQueue<Box, double>();
        var done = new List<Box>();
        void Add(int start, int end)
        {
            var box = Look(start, end);
            if (box.Spread <= 0) done.Add(box); else boxes.Enqueue(box, -box.Spread);
        }
        Add(0, _usedCount);
        while (boxes.Count > 0 && boxes.Count + done.Count < MaxColors)
        {
            var box = boxes.Dequeue();
            int low = box.Start, high = box.End - 1;
            while (low <= high)
            {
                if (Channel(_bins[_used[low]], box.Channel) <= box.Middle) low++;
                else (_used[low], _used[high]) = (_used[high--], _used[low]);
            }
            if (low == box.Start || low == box.End) { done.Add(box); continue; } // too close to tell apart
            Add(box.Start, low);
            Add(low, box.End);
        }

        int count = 0;
        foreach (var box in done.Concat(boxes.UnorderedItems.Select(i => i.Element)))
        {
            long red = 0, green = 0, blue = 0, total = 0;
            for (int i = box.Start; i < box.End; i++)
            {
                ref var bin = ref _bins[_used[i]];
                (red, green, blue, total) = (red + bin.Red, green + bin.Green, blue + bin.Blue, total + bin.Count);
            }
            SetColor(count++, red, green, blue, total);
        }
        return count;
    }

    private static float Channel(in Bin bin, int channel) => (float)(channel == 0 ? bin.Red : channel == 1 ? bin.Green : bin.Blue) / bin.Count;

    /// <summary>How different the colors in a group are, and where to split them.</summary>
    private Box Look(int start, int end)
    {
        Span<double> sum = stackalloc double[3], squares = stackalloc double[3];
        sum.Clear();
        squares.Clear();
        double total = 0;
        for (int i = start; i < end; i++)
        {
            ref var bin = ref _bins[_used[i]];
            total += bin.Count;
            for (int c = 0; c < 3; c++)
            {
                double value = Channel(bin, c);
                sum[c] += value * bin.Count;
                squares[c] += value * value * bin.Count;
            }
        }
        double most = -1, all = 0;
        int channel = 0;
        for (int c = 0; c < 3; c++)
        {
            double spread = squares[c] - sum[c] * sum[c] / total;
            all += spread;
            if (spread > most) (most, channel) = (spread, c);
        }
        return new(start, end, end - start < 2 ? 0 : all, channel, (float)(sum[channel] / total));
    }

    private void MoveToMiddle(int count)
    {
        Span<long> red = stackalloc long[count], green = stackalloc long[count], blue = stackalloc long[count], total = stackalloc long[count];
        red.Clear();
        green.Clear();
        blue.Clear();
        total.Clear();
        for (int i = 0; i < _usedCount; i++)
        {
            ref var bin = ref _bins[_used[i]];
            int nearest = Nearest(bin.Red / bin.Count, bin.Green / bin.Count, bin.Blue / bin.Count, count);
            red[nearest] += bin.Red;
            green[nearest] += bin.Green;
            blue[nearest] += bin.Blue;
            total[nearest] += bin.Count;
        }
        for (int c = 0; c < count; c++) if (total[c] > 0) SetColor(c, red[c], green[c], blue[c], total[c]);
    }

    private void SetColor(int index, long red, long green, long blue, long count)
    {
        (_red[index], _green[index], _blue[index]) = ((int)((red + count / 2) / count), (int)((green + count / 2) / count), (int)((blue + count / 2) / count));
        Colors[index] = (uint)(_red[index] << 16 | _green[index] << 8 | _blue[index]);
    }

    private int Nearest(int red, int green, int blue, int count)
    {
        int best = 0, i = 0, closest = int.MaxValue;
        Vector<int> r = new(red), g = new(green), b = new(blue);
        for (; i + Vector<int>.Count <= count; i += Vector<int>.Count)
        {
            Vector<int> dr = new Vector<int>(_red, i) - r, dg = new Vector<int>(_green, i) - g, db = new Vector<int>(_blue, i) - b;
            var distance = dr * dr + dg * dg + db * db;
            if (!Vector.LessThanAny(distance, new Vector<int>(closest))) continue;
            for (int k = 0; k < Vector<int>.Count; k++) if (distance[k] < closest) (closest, best) = (distance[k], i + k);
        }
        for (; i < count; i++)
        {
            int dr = _red[i] - red, dg = _green[i] - green, db = _blue[i] - blue, distance = dr * dr + dg * dg + db * db;
            if (distance < closest) (closest, best) = (distance, i);
        }
        return best;
    }
}

/// <summary>GIF's compression: numbers for runs of pixels that came before.</summary>
internal sealed class LzwPacker
{
    private const int MaxCodes = 4096, Slots = 16384;

    private readonly int[] _runs = new int[Slots];
    private readonly short[] _codes = new short[Slots];
    private readonly byte[] _block = new byte[256];
    private Stream _to = Stream.Null;
    private int _filled, _bitCount;
    private uint _bits;

    /// <param name="bits">How many bits the biggest index needs, from 2 to 8.</param>
    public void Write(Stream to, ReadOnlySpan<byte> pixels, int bits)
    {
        (_to, _filled, _bitCount, _bits) = (to, 0, 0, 0);
        to.WriteByte((byte)bits);
        int clear = 1 << bits, size = bits + 1, next = clear + 2;
        Array.Fill(_runs, -1);
        Put(clear, size);
        int run = pixels[0];
        for (int i = 1; i < pixels.Length; i++)
        {
            int longer = run << 8 | pixels[i];
            uint slot = (uint)longer * 0x9E3779B1 >> 18;
            while (_runs[slot] != longer && _runs[slot] >= 0) slot = slot + 1 & Slots - 1;
            if (_runs[slot] == longer) { run = _codes[slot]; continue; }

            Put(run, size);
            if (next == MaxCodes) // full, so start over
            {
                Put(clear, size);
                Array.Fill(_runs, -1);
                (size, next) = (bits + 1, clear + 2);
            }
            else
            {
                if (next == 1 << size) size++;
                (_runs[slot], _codes[slot]) = (longer, (short)next++);
            }
            run = pixels[i];
        }
        Put(run, size);
        if (next == 1 << size && size < 12) size++;
        Put(clear + 1, size); // the end
        if (_bitCount > 0) Put(0, 8 - _bitCount);
        Flush();
        to.WriteByte(0);
    }

    private void Put(int code, int size)
    {
        _bits |= (uint)code << _bitCount;
        for (_bitCount += size; _bitCount >= 8; _bitCount -= 8, _bits >>= 8)
        {
            _block[++_filled] = (byte)_bits;
            if (_filled == 255) Flush();
        }
    }

    private void Flush()
    {
        if (_filled == 0) return;
        _block[0] = (byte)_filled;
        _to.Write(_block, 0, _filled + 1);
        _filled = 0;
    }
}
