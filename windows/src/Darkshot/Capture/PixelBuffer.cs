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
