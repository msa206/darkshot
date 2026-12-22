using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

/// <summary>
/// A picture as plain pixels: 0xXXRRGGBB, left to right, top to bottom. The top byte is ignored,
/// because screen captures leave it empty.
/// </summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public uint[] Data { get; }

    public PixelBuffer(int width, int height) : this(width, height, GC.AllocateUninitializedArray<uint>(checked(width * height))) { }

    public PixelBuffer(int width, int height, uint[] data)
    {
        if (data.Length != checked(width * height)) throw new ArgumentException("Size doesn't match the data.", nameof(data));
        (Width, Height, Data) = (width, height, data);
    }

    public PxRect Bounds => new(0, 0, Width, Height);

    public Span<uint> Row(int y) => Data.AsSpan(y * Width, Width);

    public uint this[int x, int y] => Data[y * Width + x] & 0xFFFFFF;

    public Color ColorAt(int x, int y)
    {
        uint p = this[x, y];
        return Color.FromRgb((byte)(p >> 16), (byte)(p >> 8), (byte)p);
    }

    public PixelBuffer Crop(PxRect area)
    {
        area = area.Intersect(Bounds);
        var result = new PixelBuffer(area.Width, area.Height);
        for (int y = 0; y < area.Height; y++)
            Row(area.Y + y).Slice(area.X, area.Width).CopyTo(result.Row(y));
        return result;
    }

    /// <summary>A smaller copy. Every new pixel is the average of the ones it covers.</summary>
    public PixelBuffer Shrink(int width, int height)
    {
        if (width > Width || height > Height) throw new ArgumentException("That's bigger, not smaller.");
        var result = new PixelBuffer(width, height);
        var (acrossStart, acrossWeights) = Shares(Width, width);
        var (downStart, downWeights) = Shares(Height, height);
        int perColumn = acrossWeights.Length / width, perRow = downWeights.Length / height;
        Parallel.For(0, height, () => new float[width * 3], (y, _, sums) =>
        {
            Array.Clear(sums);
            for (int j = 0; j < perRow; j++)
            {
                float down = downWeights[y * perRow + j];
                if (down == 0) continue;
                var row = Row(downStart[y] + j);
                for (int x = 0; x < width; x++)
                {
                    float red = 0, green = 0, blue = 0;
                    int from = acrossStart[x], weightsAt = x * perColumn;
                    for (int i = 0; i < perColumn; i++)
                    {
                        float weight = acrossWeights[weightsAt + i];
                        if (weight == 0) continue;
                        uint p = row[from + i];
                        red += weight * (p >> 16 & 0xFF);
                        green += weight * (p >> 8 & 0xFF);
                        blue += weight * (p & 0xFF);
                    }
                    sums[x * 3] += red * down;
                    sums[x * 3 + 1] += green * down;
                    sums[x * 3 + 2] += blue * down;
                }
            }
            var target = result.Row(y);
            for (int x = 0; x < width; x++)
                target[x] = (uint)(sums[x * 3] + 0.5f) << 16 | (uint)(sums[x * 3 + 1] + 0.5f) << 8 | (uint)(sums[x * 3 + 2] + 0.5f);
            return sums;
        }, _ => { });
        return result;

        // For every new pixel: the first old one it covers, and how much of it comes from that one and the next few.
        static (int[] Start, float[] Weights) Shares(int from, int to)
        {
            double size = (double)from / to;
            int most = (int)Math.Ceiling(size) + 1;
            var start = new int[to];
            var weights = new float[to * most];
            for (int i = 0; i < to; i++)
            {
                double left = i * size, right = left + size;
                start[i] = (int)left;
                for (int k = 0; k < most; k++)
                    weights[i * most + k] = start[i] + k >= from ? 0 : (float)(Math.Max(0, Math.Min(right, start[i] + k + 1) - Math.Max(left, start[i] + k)) / size);
            }
            return (start, weights);
        }
    }

    public unsafe BitmapSource ToBitmap(PxRect? part = null)
    {
        var area = part?.Intersect(Bounds) ?? Bounds;
        fixed (uint* start = Data)
        {
            var bitmap = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null,
                (IntPtr)(start + (long)area.Y * Width + area.X), ((area.Height - 1) * Width + area.Width) * 4, Width * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    public static PixelBuffer FromBitmap(BitmapSource bitmap)
    {
        if (bitmap.Format != PixelFormats.Bgr32) bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
        var result = new PixelBuffer(bitmap.PixelWidth, bitmap.PixelHeight);
        bitmap.CopyPixels(result.Data, result.Width * 4, 0);
        return result;
    }
}
