using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

/// <summary>
/// One thing drawn on a screenshot. Coordinates are picture pixels, and the screen preview and the
/// saved file both go through <see cref="Draw"/>, so what you see is what you get.
/// </summary>
public abstract class Annotation
{
    public abstract void Draw(DrawingContext dc);

    /// <summary>The mouse moved while drawing. <paramref name="straight"/> is Shift: snap to a tidy angle or a square.</summary>
    public virtual void DragTo(Point p, bool straight) { }

    /// <summary>True when there's nothing worth keeping, like a click without a drag.</summary>
    public virtual bool IsEmpty => false;

    protected static SolidColorBrush Solid(Color c, double opacity = 1)
    {
        var brush = new SolidColorBrush(c) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    protected static Pen Stroke(Brush brush, double width, PenLineCap cap = PenLineCap.Round)
    {
        var pen = new Pen(brush, width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>Black or white, whichever reads better on this color.</summary>
    public static Color ReadableOn(Color c) =>
        0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150 ? Color.FromRgb(0x14, 0x14, 0x16) : Colors.White;
}

/// <summary>Anything defined by where the drag started and where it is now.</summary>
public abstract class TwoPointAnnotation(Point start) : Annotation
{
    public Point Start { get; } = start;
    public Point End { get; protected set; } = start;
    public override bool IsEmpty => (End - Start).Length < 3;

    protected static Point SnapAngle(Point from, Point to)
    {
        var v = to - from;
        double step = Math.PI / 4, angle = Math.Round(Math.Atan2(v.Y, v.X) / step) * step;
        var along = new Vector(Math.Cos(angle), Math.Sin(angle));
        return from + along * (v.X * along.X + v.Y * along.Y);
    }

    protected static Point SnapSquare(Point from, Point to)
    {
        var v = to - from;
        double side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
        return new(from.X + (v.X < 0 ? -side : side), from.Y + (v.Y < 0 ? -side : side));
    }
}

public sealed class LineAnnotation(Point start, Color color, double width) : TwoPointAnnotation(start)
{
    public override void DragTo(Point p, bool straight) => End = straight ? SnapAngle(Start, p) : p;
    public override void Draw(DrawingContext dc) => dc.DrawLine(Stroke(Solid(color), width), Start, End);
}

public sealed class ArrowAnnotation(Point start, Color color, double width) : TwoPointAnnotation(start)
{
    public override void DragTo(Point p, bool straight) => End = straight ? SnapAngle(Start, p) : p;

    public override void Draw(DrawingContext dc)
    {
        var along = End - Start;
        double length = along.Length;
        if (length < 1) return;
        along /= length;
        var across = new Vector(-along.Y, along.X);
        double head = Math.Min(width * 3.2 + 6, length), half = head * 0.46;

        var brush = Solid(color);
        var neck = End - along * head * 0.72; // the notch at the back of the head
        dc.DrawLine(Stroke(brush, width), Start, neck);

        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(End, true, true);
            g.LineTo(End - along * head + across * half, true, true);
            g.LineTo(neck, true, true);
            g.LineTo(End - along * head - across * half, true, true);
        }
        shape.Freeze();
        dc.DrawGeometry(brush, Stroke(brush, Math.Max(1, width * 0.35)), shape);
    }
}

public sealed class BoxAnnotation(Point start, Color color, double width) : TwoPointAnnotation(start)
{
    public override void DragTo(Point p, bool straight) => End = straight ? SnapSquare(Start, p) : p;

    public override void Draw(DrawingContext dc)
    {
        // Odd widths are centered on a pixel and even widths between two, which keeps the edges sharp.
        double shift = Math.Round(width) % 2 == 0 ? 0 : 0.5, corner = Math.Min(width, 5);
        var rect = new Rect(
            new Point(Math.Floor(Start.X) + shift, Math.Floor(Start.Y) + shift),
            new Point(Math.Floor(End.X) + shift, Math.Floor(End.Y) + shift));
        dc.DrawRoundedRectangle(null, Stroke(Solid(color), Math.Round(width)), rect, corner, corner);
    }
}

/// <summary>Freehand: the pen, and the see-through highlighter.</summary>
public sealed class StrokeAnnotation : Annotation
{
    public const double HighlighterOpacity = 0.42;

    private readonly List<Point> _points;
    private readonly Pen _pen;
    private readonly double? _steady; // the monitor's scaling, when the line gets stabilized

    private StrokeAnnotation(Point start, Pen pen, double? steady = null) => (_points, _pen, _steady) = ([start], pen, steady);

    public static StrokeAnnotation Pen(Point start, Color color, double width, double scale) => new(start, Stroke(Solid(color), width), scale);
    public static StrokeAnnotation Highlighter(Point start, Color color, double width) =>
        new(start, Stroke(Solid(color, HighlighterOpacity), width, PenLineCap.Flat));

    /// <summary>The line as it's drawn.</summary>
    internal IReadOnlyList<Point> Line => _steady is { } scale ? Stabilizer.Smooth(_points, scale) : _points;

    public override bool IsEmpty => _points.Count < 2 && _pen.StartLineCap == PenLineCap.Flat;

    public override void DragTo(Point p, bool straight)
    {
        if (straight)
        {
            var v = p - _points[0];
            var end = Math.Abs(v.X) >= Math.Abs(v.Y) ? new Point(p.X, _points[0].Y) : new Point(_points[0].X, p.Y);
            if (_points.Count > 1) _points.RemoveRange(1, _points.Count - 1);
            _points.Add(end);
        }
        else if ((p - _points[^1]).Length >= 1.5) _points.Add(p);
    }

    public override void Draw(DrawingContext dc)
    {
        if (_points.Count == 1)
        {
            double half = _pen.Thickness / 2;
            if (_pen.StartLineCap == PenLineCap.Flat) dc.DrawRectangle(_pen.Brush, null, new Rect(_points[0].X - half, _points[0].Y - half, half * 2, half * 2));
            else dc.DrawEllipse(_pen.Brush, null, _points[0], half, half);
            return;
        }
        var line = Line;
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(line[0], false, false);
            for (int i = 1; i < line.Count - 1; i++) // curve through the midpoints, so there are no corners between points
                g.QuadraticBezierTo(line[i], line[i] + (line[i + 1] - line[i]) / 2, true, true);
            g.LineTo(line[^1], true, true);
        }
        path.Freeze();
        dc.DrawGeometry(null, _pen, path);
    }
}

public sealed class TextAnnotation(Point origin, string text, Color color, double size) : Annotation
{
    public static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public override bool IsEmpty => string.IsNullOrWhiteSpace(text);

    public override void Draw(DrawingContext dc) =>
        dc.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, Solid(color), 1), origin);
}

/// <summary>
/// Something placed with a click, which can be dragged somewhere else or erased: a numbered step or a stamp. It never
/// changes: moving it makes a new one, so undo can keep the old one.
/// </summary>
public abstract class PlacedAnnotation : Annotation
{
    public abstract Point Center { get; }
    public abstract bool Contains(Point p);
    public abstract PlacedAnnotation MovedTo(Point p);
}

/// <summary>A numbered bubble.</summary>
public sealed class StepAnnotation(Point center, int number, Color color, double radius) : PlacedAnnotation
{
    public override Point Center => center;
    public int Number => number;

    public override bool Contains(Point p) => (p - center).Length <= radius * 1.06; // with the white edge
    public override StepAnnotation MovedTo(Point p) => new(p, number, color, radius);
    public StepAnnotation Renumbered(int other) => new(center, other, color, radius);

    public override void Draw(DrawingContext dc)
    {
        var ink = ReadableOn(color);
        dc.DrawEllipse(Solid(color), Stroke(Solid(Colors.White), Math.Max(1.5, radius * 0.11)), center, radius, radius);
        var label = new FormattedText(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, TextAnnotation.Face, radius * (number < 10 ? 1.25 : number < 100 ? 1.05 : 0.8), Solid(ink), 1);
        dc.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
    }
}

public enum Stamp { Check, Cross, Warning, Question, Star, Pointer }

/// <summary>A ready-made mark, each in its own color: a check, a cross, a warning, a question, a star, or a mouse pointer.</summary>
public sealed class StampAnnotation(Point center, Stamp stamp, double radius) : PlacedAnnotation
{
    public static readonly IReadOnlyList<(Stamp Stamp, string Name)> All =
        [(Stamp.Check, "Check"), (Stamp.Cross, "Cross"), (Stamp.Warning, "Warning"), (Stamp.Question, "Question"), (Stamp.Star, "Star"), (Stamp.Pointer, "Mouse pointer")];

    // The pointer's outline, with its tip at 0,0, on a grid 20 high.
    private static readonly Point[] Arrow = [new(0, 0), new(0, 17), new(4.5, 13), new(7.5, 20), new(10.2, 18.9), new(7.3, 12.1), new(12.8, 12.1)];

    public override Point Center => center;
    public Stamp Stamp => stamp;

    /// <summary>The pointer is placed by its tip, so it points at where you clicked.</summary>
    public override bool Contains(Point p) => stamp == Stamp.Pointer
        ? new Rect(center.X - 3, center.Y - 3, 13 * radius / 10 + 6, 2 * radius + 6).Contains(p)
        : (p - center).Length <= radius * 1.06;

    public override StampAnnotation MovedTo(Point p) => new(p, stamp, radius);

    public override void Draw(DrawingContext dc)
    {
        double r = radius, edge = Math.Max(1.5, r * 0.11);
        var white = Solid(Colors.White);
        switch (stamp)
        {
            case Stamp.Pointer:
                dc.DrawGeometry(white, Stroke(Solid(Color.FromRgb(0x14, 0x14, 0x16)), Math.Max(1, r * 0.1)), Shape(Arrow.Select(a => center + (Vector)a * (r / 10))));
                return;
            case Stamp.Star:
                var points = Enumerable.Range(0, 10).Select(i =>
                {
                    double angle = -Math.PI / 2 + i * Math.PI / 5, reach = i % 2 == 0 ? r * 1.08 : r * 0.47;
                    return center + new Vector(Math.Cos(angle), Math.Sin(angle)) * reach;
                });
                dc.DrawGeometry(Solid(Color.FromRgb(0xFF, 0xC2, 0x1A)), Stroke(white, edge), Shape(points));
                return;
        }

        var color = stamp switch
        {
            Stamp.Check => Color.FromRgb(0x22, 0xA5, 0x4B),
            Stamp.Cross => Color.FromRgb(0xE5, 0x30, 0x2A),
            Stamp.Warning => Color.FromRgb(0xFF, 0x9F, 0x0A),
            _ => Color.FromRgb(0x0A, 0x7A, 0xF0),
        };
        dc.DrawEllipse(Solid(color), Stroke(white, edge), center, r, r);
        var mark = Stroke(white, r * 0.2);
        Point At(double x, double y) => center + new Vector(x, y) * r;
        switch (stamp)
        {
            case Stamp.Check:
                dc.DrawGeometry(null, mark, Shape([At(-0.42, 0.03), At(-0.13, 0.32), At(0.43, -0.28)], closed: false));
                break;
            case Stamp.Cross:
                dc.DrawLine(mark, At(-0.3, -0.3), At(0.3, 0.3));
                dc.DrawLine(mark, At(0.3, -0.3), At(-0.3, 0.3));
                break;
            case Stamp.Warning:
                dc.DrawLine(mark, At(0, -0.46), At(0, 0.1));
                dc.DrawEllipse(white, null, At(0, 0.43), r * 0.12, r * 0.12);
                break;
            default:
                var label = new FormattedText("?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TextAnnotation.Face, r * 1.35, white, 1);
                dc.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
                break;
        }
    }

    private static StreamGeometry Shape(IEnumerable<Point> points, bool closed = true)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            var list = points.ToList();
            g.BeginFigure(list[0], closed, closed);
            g.PolyLineTo(list.Skip(1).ToList(), true, true);
        }
        shape.Freeze();
        return shape;
    }
}

/// <summary>
/// The mouse pointer for tools that draw lines: a crosshair around a dot as thick as the line, like the brush in a paint
/// app. The highlighter has flat ends, so its dot is a square. Never part of the picture.
/// </summary>
public sealed class BrushTip(Point center, double width, Color color, bool isHighlighter, double scale, bool isDrawing = false) : Annotation
{
    public Point Center => center;
    public double Width => width;

    /// <summary>The same crosshair while the button is down. The line is there instead of the dot.</summary>
    public BrushTip DrawingAt(Point p) => new(p, width, color, isHighlighter, scale, true);

    public override void Draw(DrawingContext dc)
    {
        double half = width / 2;
        if (!isDrawing)
        {
            if (isHighlighter) dc.DrawRectangle(Solid(color, StrokeAnnotation.HighlighterOpacity), null, new Rect(center.X - half, center.Y - half, width, width));
            else dc.DrawEllipse(Solid(color), null, center, half, half);
        }
        var shape = new GeometryGroup();
        foreach (var arm in (Vector[])[new(1, 0), new(-1, 0), new(0, 1), new(0, -1)]) // outside the dot, so thin ones aren't covered
            shape.Children.Add(new LineGeometry(center + arm * (half + 4 * scale), center + arm * (half + 12 * scale)));
        shape.Freeze();
        dc.DrawGeometry(null, Stroke(Solid(Colors.Black, 0.65), 3 * scale, PenLineCap.Square), shape); // dark around light shows on anything
        dc.DrawGeometry(null, Stroke(Solid(Colors.White), scale, PenLineCap.Flat), shape);
    }
}

/// <summary>Covers an area with big blocks so private details can't be read.</summary>
public sealed class PixelateAnnotation(PixelBuffer source, Point start, int block) : TwoPointAnnotation(start)
{
    private readonly int _seed = Random.Shared.Next();
    private PxRect _area;
    private BitmapSource? _mosaic;

    public override bool IsEmpty => _area.Width < 3 || _area.Height < 3;

    public override void DragTo(Point p, bool straight)
    {
        End = straight ? SnapSquare(Start, p) : p;
        var a = new PxPoint((int)Math.Floor(Start.X), (int)Math.Floor(Start.Y));
        var b = new PxPoint((int)Math.Floor(End.X), (int)Math.Floor(End.Y));
        var area = PxRect.Spanning(a, b).Intersect(source.Bounds);
        if (area == _area) return;
        _area = area;
        _mosaic = area.IsEmpty ? null : Blocks(source, area, block, _seed).ToBitmap();
    }

    public override void Draw(DrawingContext dc)
    {
        if (_mosaic != null) dc.DrawImage(_mosaic, _area.ToRect());
    }

    /// <summary>
    /// Looks pixelated, but every block is made up. Real averages can be matched against guesses until the text is
    /// found, even with noise on top. So this never looks inside the area, only at the color around it.
    /// </summary>
    internal static PixelBuffer Blocks(PixelBuffer source, PxRect area, int block, int seed)
    {
        uint around = ColorAround(source, area);
        int red = (int)(around >> 16), green = (int)(around >> 8 & 255), blue = (int)(around & 255);
        int ink = 0.299 * red + 0.587 * green + 0.114 * blue > 128 ? 0 : 255;

        int cols = (area.Width + block - 1) / block, rows = (area.Height + block - 1) / block;
        var colors = new uint[cols * rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                // From the block's own position, so the blocks don't shimmer while you drag.
                double strength = (uint)HashCode.Combine(seed, r, c) / (double)uint.MaxValue * 0.6;
                uint Mix(int from) => (uint)(from + (ink - from) * strength);
                colors[r * cols + c] = 0xFF000000 | Mix(red) << 16 | Mix(green) << 8 | Mix(blue);
            }

        var result = new PixelBuffer(area.Width, area.Height);
        for (int y = 0; y < area.Height; y++)
        {
            var row = result.Row(y);
            for (int x = 0; x < row.Length; x++) row[x] = colors[y / block * cols + x / block];
        }
        return result;
    }

    /// <summary>Roughly the most common color right outside the area, or gray when there's nothing outside it.</summary>
    private static uint ColorAround(PixelBuffer source, PxRect area)
    {
        var outer = PxRect.FromEdges(area.X - 4, area.Y - 4, area.Right + 4, area.Bottom + 4).Intersect(source.Bounds);
        var counts = new Dictionary<uint, int>();
        uint common = 0x808080;
        int most = 0;
        for (int y = outer.Y; y < outer.Bottom; y++)
            for (int x = outer.X; x < outer.Right; x++)
            {
                if (area.Contains(new(x, y))) { x = area.Right - 1; continue; }
                uint color = source[x, y] & 0xF0F0F0 | 0x080808;
                int count = counts[color] = counts.GetValueOrDefault(color) + 1;
                if (count > most) (most, common) = (count, color);
            }
        return common;
    }
}
