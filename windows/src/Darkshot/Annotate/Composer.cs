using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

public static class Composer
{
    private const int TileHeight = 2048;

    /// <summary>
    /// Cuts the area out of the picture and draws the annotations on it. Pixels without an annotation
    /// are copied as they are, never redrawn, so they stay exact.
    /// </summary>
    public static PixelBuffer Compose(PixelBuffer source, PxRect area, IReadOnlyList<Annotation> annotations)
    {
        var result = source.Crop(area);
        if (annotations.Count == 0) return result;

        var over = new uint[result.Width * Math.Min(TileHeight, result.Height)];
        for (int top = 0; top < result.Height; top += TileHeight) // long scrolling captures are drawn in slices
        {
            int height = Math.Min(TileHeight, result.Height - top);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-area.X, -(area.Y + top)));
                foreach (var annotation in annotations) annotation.Draw(dc);
            }
            var tile = new RenderTargetBitmap(result.Width, height, 96, 96, PixelFormats.Pbgra32);
            tile.Render(visual);
            tile.CopyPixels(over, result.Width * 4, 0);
            for (int y = 0; y < height; y++) Blend(over.AsSpan(y * result.Width, result.Width), result.Row(top + y));
        }
        return result;
    }

    /// <summary>Lays premultiplied pixels over opaque ones.</summary>
    private static void Blend(ReadOnlySpan<uint> over, Span<uint> under)
    {
        for (int x = 0; x < under.Length; x++)
        {
            uint o = over[x], alpha = o >> 24;
            if (alpha == 0) continue;
            if (alpha == 255) { under[x] = o; continue; }
            uint u = under[x], keep = 255 - alpha;
            uint r = ((o >> 16) & 255) + (((u >> 16) & 255) * keep + 127) / 255;
            uint g = ((o >> 8) & 255) + (((u >> 8) & 255) * keep + 127) / 255;
            uint b = (o & 255) + ((u & 255) * keep + 127) / 255;
            under[x] = 0xFF000000 | Math.Min(r, 255) << 16 | Math.Min(g, 255) << 8 | Math.Min(b, 255);
        }
    }
}
