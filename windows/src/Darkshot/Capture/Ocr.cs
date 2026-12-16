using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Darkshot;

/// <summary>Reads the text in a picture with the engine built into Windows. Nothing leaves the computer.</summary>
public static class Ocr
{
    private const int Margin = 24, SliceHeight = 1600;

    /// <summary>A piece of text and where it is. One line of a paragraph, or one cell of a table.</summary>
    internal readonly record struct Piece(string Text, double Left, double Top, double Height)
    {
        public double Middle => Top + Height / 2;
    }

    /// <returns>The text, one line per line in the picture. Table cells are separated by tabs. Empty when there is no text.</returns>
    public static async Task<string> ReadAsync(PixelBuffer picture)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(e => e != null)
            ?? throw new InvalidOperationException("Windows has no text recognition language installed. Add one in Settings, Time & language, Language & region.");

        var lines = new List<string>();
        foreach (var slice in Slices(picture))
        {
            var prepared = await Task.Run(() => Prepare(picture, slice));
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                MemoryMarshal.AsBytes(prepared.Data.AsSpan()).ToArray().AsBuffer(),
                BitmapPixelFormat.Bgra8, prepared.Width, prepared.Height, BitmapAlphaMode.Ignore);
            var found = (await engine.RecognizeAsync(bitmap)).Lines;
            lines.AddRange(Arrange([.. found.Where(l => l.Words.Count > 0).Select(l =>
            {
                double top = l.Words.Min(w => w.BoundingRect.Top);
                return new Piece(l.Text, l.Words.Min(w => w.BoundingRect.Left), top, l.Words.Max(w => w.BoundingRect.Bottom) - top);
            })]));
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// The engine reads a table one column at a time. Short pieces that sit side by side are put back in rows, so
    /// they paste into a spreadsheet. Two columns of a newspaper are long lines, and those stay in the engine's order.
    /// </summary>
    internal static IEnumerable<string> Arrange(IReadOnlyList<Piece> pieces)
    {
        var rows = new List<List<Piece>>();
        foreach (var piece in pieces.OrderBy(p => p.Middle))
        {
            if (rows.Count > 0 && piece.Middle - rows[^1].Average(p => p.Middle) < Math.Min(piece.Height, rows[^1][0].Height) * 0.45) rows[^1].Add(piece);
            else rows.Add([piece]);
        }
        int sideBySide = rows.Where(r => r.Count > 1).Sum(r => r.Count);
        bool isTable = sideBySide * 2 > pieces.Count && pieces.Select(p => p.Text.Length).Order().ElementAt(pieces.Count / 2) <= 25;
        return isTable ? rows.Select(r => string.Join('\t', r.OrderBy(p => p.Left).Select(p => p.Text))) : pieces.Select(p => p.Text);
    }

    /// <summary>Long pictures are read in parts, cut at an empty row so no line of text is split.</summary>
    internal static IEnumerable<PxRect> Slices(PixelBuffer picture)
    {
        int top = 0;
        while (picture.Height - top > SliceHeight * 5 / 4)
        {
            int cut = top + SliceHeight;
            for (int y = cut; y > top + SliceHeight / 2; y--)
                if (!picture.Row(y).ContainsAnyExcept(picture.Row(y)[0])) { cut = y; break; }
            yield return new(0, top, picture.Width, cut - top);
            top = cut;
        }
        yield return new(0, top, picture.Width, picture.Height - top);
    }

    /// <summary>
    /// The engine is trained on print-sized text and misses letters close to the edge,
    /// so small pictures are enlarged and everything gets a margin in its own background color.
    /// </summary>
    internal static PixelBuffer Prepare(PixelBuffer picture, PxRect part)
    {
        int limit = (int)OcrEngine.MaxImageDimension - Margin * 2, longest = Math.Max(part.Width, part.Height);
        double zoom = Math.Min(longest < 1300 ? 3 : 2, (double)limit / longest);
        int w = Math.Max(1, (int)(part.Width * zoom)), h = Math.Max(1, (int)(part.Height * zoom));
        var result = new PixelBuffer(w + Margin * 2, h + Margin * 2);
        Array.Fill(result.Data, picture[part.X, part.Y]);

        Parallel.For(0, h, y =>
        {
            double sy = Math.Clamp((y + 0.5) / zoom - 0.5, 0, part.Height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, part.Height - 1);
            int fy = (int)((sy - y0) * 256);
            var above = picture.Row(part.Y + y0).Slice(part.X, part.Width);
            var below = picture.Row(part.Y + y1).Slice(part.X, part.Width);
            var row = result.Row(y + Margin).Slice(Margin, w);
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp((x + 0.5) / zoom - 0.5, 0, part.Width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, part.Width - 1);
                int fx = (int)((sx - x0) * 256);
                row[x] = Mix(Mix(above[x0], above[x1], fx), Mix(below[x0], below[x1], fx), fy);
            }
        });
        return result;
    }

    /// <summary>Blends two colors, with <paramref name="t"/> from 0 to 256.</summary>
    private static uint Mix(uint a, uint b, int t)
    {
        uint u = (uint)t, k = 256 - u;
        uint rb = ((a & 0xFF00FF) * k + (b & 0xFF00FF) * u) >> 8 & 0xFF00FF;
        uint g = ((a & 0x00FF00) * k + (b & 0x00FF00) * u) >> 8 & 0x00FF00;
        return rb | g;
    }
}
