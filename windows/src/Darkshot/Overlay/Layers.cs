using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

internal static class Drawing
{
    /// <summary>White-on-dark label.</summary>
    public static void Pill(DrawingContext dc, FormattedText text, Point topLeft, double scale)
    {
        var rect = new Rect(Math.Round(topLeft.X), Math.Round(topLeft.Y), Math.Ceiling(text.Width + 16 * scale), Math.Ceiling(text.Height + 7 * scale));
        dc.DrawRoundedRectangle(Theme.Surface, null, rect, 6 * scale, 6 * scale);
        dc.DrawText(text, new Point(rect.X + 8 * scale, rect.Y + 3 * scale));
    }
}

/// <summary>
/// Darkens everything outside the selection and draws its frame, handles and size. Before there's a selection, it lights
/// up the window that a click would take.
/// </summary>
public sealed class SelectionLayer : FrameworkElement
{
    private static readonly Brush Dim = Theme.Brush(0, 0, 0, 0x78), LightDim = Theme.Brush(0, 0, 0, 0x48);
    private static readonly Brush Shade = Theme.Brush(0, 0, 0, 0x90);

    private PxRect? _area;
    private double _scale = 1;
    private bool _handles;

    public SelectionLayer() => IsHitTestVisible = false;

    /// <summary>The window that a click would take.</summary>
    public PxRect? Pointed { get; private set; }

    public void Show(PxRect? area, double scale, bool handles, PxRect? pointed)
    {
        (_area, _scale, _handles, Pointed) = (area, scale, handles, pointed);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = Math.Max(1, Math.Round(_scale));
        if (_area is not { } a)
        {
            if (Pointed is not { } window) { dc.DrawRectangle(LightDim, null, new Rect(RenderSize)); return; }
            DimAround(dc, LightDim, window);
            // Inside the window, because many fill the whole screen.
            dc.DrawRectangle(null, Theme.Pen(Theme.Accent, 2 * t), Rect.Inflate(window.ToRect(), -t, -t));
            return;
        }

        DimAround(dc, Dim, a);
        // The frame sits just outside, so every selected pixel stays visible.
        var frame = new Rect(a.X - t / 2, a.Y - t / 2, a.Width + t, a.Height + t);
        dc.DrawRectangle(null, Theme.Pen(Theme.Accent, t), frame);
        frame.Inflate(t, t);
        dc.DrawRectangle(null, Theme.Pen(Shade, t), frame);

        if (_handles)
        {
            double r = 4.5 * _scale, midX = a.X + a.Width / 2.0, midY = a.Y + a.Height / 2.0;
            var ring = Theme.Pen(Theme.Surface, 1.5 * _scale);
            bool wide = a.Width > 40 * _scale, tall = a.Height > 40 * _scale;
            foreach (double x in (double[])[a.X, midX, a.Right])
                foreach (double y in (double[])[a.Y, midY, a.Bottom])
                {
                    if (x == midX && (y == midY || !wide) || y == midY && !tall) continue;
                    dc.DrawEllipse(Theme.Accent, ring, new Point(x, y), r, r);
                }
        }

        var label = Theme.Label($"{a.Width} × {a.Height}", 12.5 * _scale, Theme.Text, bold: true);
        double width = label.Width + 16 * _scale, height = label.Height + 7 * _scale, gap = 9 * _scale;
        bool above = a.Y - gap - height >= 0;
        // On a selection narrower than the label, grow to the left: the toolbar is on the right.
        double left = Math.Max(0, Math.Min(a.X, a.Right - width));
        Drawing.Pill(dc, label, above ? new Point(left, a.Y - gap - height) : new Point(a.X + gap, a.Y + gap), _scale);
    }

    private void DimAround(DrawingContext dc, Brush dim, PxRect a)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        dc.DrawRectangle(dim, null, new Rect(0, 0, w, a.Y));
        dc.DrawRectangle(dim, null, new Rect(0, a.Bottom, w, Math.Max(0, h - a.Bottom)));
        dc.DrawRectangle(dim, null, new Rect(0, a.Y, a.X, a.Height));
        dc.DrawRectangle(dim, null, new Rect(a.Right, a.Y, Math.Max(0, w - a.Right), a.Height));
    }
}

/// <summary>Zoomed-in pixels around the cursor, with the color under the crosshair, and the size while measuring.</summary>
public sealed class Magnifier : FrameworkElement
{
    private const int Cells = 15;
    private static readonly Brush Cross = Theme.Brush(0x3D, 0xDC, 0x97, 0x59);

    private readonly PixelBuffer _picture;
    private PxPoint _at;
    private double _scale = 1;
    private string? _measured;

    public Magnifier(PixelBuffer picture)
    {
        _picture = picture;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public static Size SizeAt(double scale)
    {
        double side = CellAt(scale) * Cells + PadAt(scale) * 2;
        return new(side, Math.Round(side + 42 * scale));
    }

    private static double CellAt(double scale) => Math.Round(8 * scale);
    private static double PadAt(double scale) => Math.Round(5 * scale);

    /// <param name="measured">The size while measuring, or null in the color picker, which shows the color big instead.</param>
    public void Show(PxPoint at, double scale, string? measured)
    {
        (_at, _scale, _measured) = (at, scale, measured);
        (Width, Height) = (SizeAt(scale).Width, SizeAt(scale).Height);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double s = _scale, cell = CellAt(s), pad = PadAt(s), side = cell * Cells;
        dc.DrawRoundedRectangle(Theme.Surface, Theme.Pen(Theme.Line, 1), new Rect(0.5, 0.5, Width - 1, Height - 1), 9 * s, 9 * s);

        var zoom = new Rect(pad, pad, side, side);
        dc.PushClip(new RectangleGeometry(zoom, 5 * s, 5 * s));
        dc.DrawImage(Around(_at), zoom);
        int mid = Cells / 2;
        var center = new Rect(pad + mid * cell, pad + mid * cell, cell, cell);
        dc.DrawRectangle(Cross, null, new Rect(center.X, zoom.Y, cell, mid * cell));
        dc.DrawRectangle(Cross, null, new Rect(center.X, center.Bottom, cell, mid * cell));
        dc.DrawRectangle(Cross, null, new Rect(zoom.X, center.Y, mid * cell, cell));
        dc.DrawRectangle(Cross, null, new Rect(center.Right, center.Y, mid * cell, cell));
        dc.DrawRectangle(null, Theme.Pen(Brushes.Black, 1), Rect.Inflate(center, 1.5, 1.5));
        dc.DrawRectangle(null, Theme.Pen(Brushes.White, 1), Rect.Inflate(center, 0.5, 0.5));
        dc.Pop();

        double x = pad + 4 * s, y = zoom.Bottom + 3 * s, line2 = y + 19 * s;
        var color = _picture.ColorAt(_at.X, _at.Y);
        var swatch = new SolidColorBrush(color);
        dc.DrawText(Theme.Label(_measured ?? Theme.Hex(color), 13.5 * s, Theme.Text, bold: true), new Point(x, y));
        if (_measured == null)
        {
            dc.DrawText(Theme.Label($"{color.R}, {color.G}, {color.B}", 11.5 * s, Theme.Muted), new Point(x, line2));
            dc.DrawRoundedRectangle(swatch, Theme.Pen(Theme.Line, 1), new Rect(zoom.Right - 32 * s, y + 4 * s, 28 * s, 28 * s), 5 * s, 5 * s);
        }
        else
        {
            dc.DrawRoundedRectangle(swatch, Theme.Pen(Theme.Line, 1), new Rect(x, line2 + 3.5 * s, 10 * s, 10 * s), 2 * s, 2 * s);
            dc.DrawText(Theme.Label(Theme.Hex(color), 11.5 * s, Theme.Muted), new Point(x + 16 * s, line2));
        }
    }

    private BitmapSource Around(PxPoint at)
    {
        var small = new PixelBuffer(Cells, Cells);
        for (int y = 0; y < Cells; y++)
            for (int x = 0; x < Cells; x++)
            {
                var p = new PxPoint(at.X + x - Cells / 2, at.Y + y - Cells / 2);
                small.Data[y * Cells + x] = _picture.Bounds.Contains(p) ? _picture[p.X, p.Y] : 0x101012;
            }
        return small.ToBitmap();
    }
}

/// <summary>Finds how far the color under a pixel reaches before it changes. That's how the ruler measures gaps and boxes.</summary>
public static class EdgeFinder
{
    /// <param name="tolerance">The biggest difference per color channel, 0 to 255, that still counts as the same color.</param>
    /// <returns>The run of similar pixels left and right of the pixel, and above and below it.</returns>
    public static PxRect Measure(PixelBuffer picture, PxPoint at, PxRect limits, int tolerance)
    {
        uint start = picture[at.X, at.Y];
        bool Same(int x, int y)
        {
            uint p = picture[x, y];
            return Math.Abs((int)(p >> 16) - (int)(start >> 16)) <= tolerance
                && Math.Abs((int)((p >> 8) & 255) - (int)((start >> 8) & 255)) <= tolerance
                && Math.Abs((int)(p & 255) - (int)(start & 255)) <= tolerance;
        }

        int left = at.X, right = at.X, top = at.Y, bottom = at.Y;
        while (left > limits.X && Same(left - 1, at.Y)) left--;
        while (right < limits.Right - 1 && Same(right + 1, at.Y)) right++;
        while (top > limits.Y && Same(at.X, top - 1)) top--;
        while (bottom < limits.Bottom - 1 && Same(at.X, bottom + 1)) bottom++;
        return PxRect.FromEdges(left, top, right + 1, bottom + 1);
    }
}

/// <summary>The ruler: a live cross that stops at edges, or a box once you drag.</summary>
public sealed class RulerLayer : FrameworkElement
{
    private static readonly Brush Fill = Theme.Brush(0x3D, 0xDC, 0x97, 0x2E), Outline = Theme.Brush(0, 0, 0, 0xA0);

    private PxRect _span;
    private PxPoint _at;
    private bool _box, _label;
    private double _scale = 1;
    private Rect _monitor;

    public RulerLayer() => IsHitTestVisible = false;

    public void Show(PxRect span, PxPoint at, bool box, bool label, MonitorInfo monitor)
    {
        (_span, _at, _box, _label, _scale, _monitor) = (span, at, box, label, monitor.Scale, monitor.Bounds.ToRect());
        InvalidateVisual();
    }

    /// <summary>"300 × 180 px", with the scaled size too when the monitor isn't at 100%, because that's the number CSS uses.</summary>
    public static string Describe(PxRect span, double scale)
    {
        string text = $"{span.Width} × {span.Height} px";
        return scale == 1 ? text : $"{text}   ({span.Width / scale:0.#} × {span.Height / scale:0.#} at {scale * 100:0}%)";
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_span.IsEmpty) return;
        var a = _span;
        double s = Math.Max(1, Math.Round(_scale));
        if (_box)
        {
            var rect = new Rect(a.X + s / 2, a.Y + s / 2, Math.Max(0, a.Width - s), Math.Max(0, a.Height - s));
            dc.DrawRectangle(Fill, Theme.Pen(Outline, s * 3), rect);
            dc.DrawRectangle(null, Theme.Pen(Theme.Accent, s), rect);
        }
        else
        {
            double x = _at.X + 0.5, y = _at.Y + 0.5, cap = 5 * _scale;
            foreach (var pen in (Pen[])[Theme.Pen(Outline, s * 3), Theme.Pen(Theme.Accent, s)])
            {
                dc.DrawLine(pen, new(a.X, y), new(a.Right, y));
                dc.DrawLine(pen, new(x, a.Y), new(x, a.Bottom));
                dc.DrawLine(pen, new(a.X + s / 2, y - cap), new(a.X + s / 2, y + cap));
                dc.DrawLine(pen, new(a.Right - s / 2, y - cap), new(a.Right - s / 2, y + cap));
                dc.DrawLine(pen, new(x - cap, a.Y + s / 2), new(x + cap, a.Y + s / 2));
                dc.DrawLine(pen, new(x - cap, a.Bottom - s / 2), new(x + cap, a.Bottom - s / 2));
            }
        }
        if (!_label) return;

        var label = Theme.Label(Describe(a, _scale), 13 * _scale, Theme.Text, bold: true);
        double w = label.Width + 16 * _scale, h = label.Height + 7 * _scale, gap = 14 * _scale;
        double lx = _at.X + gap + w <= _monitor.Right ? _at.X + gap : _at.X - gap - w;
        double ly = _at.Y + gap + h <= _monitor.Bottom ? _at.Y + gap : _at.Y - gap - h;
        Drawing.Pill(dc, label, new Point(lx, ly), _scale);
    }
}
