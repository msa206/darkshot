using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot;

/// <summary>What something is drawn with. The size goes from 1 to 20, and each kind of drawing makes its own pixels out of it.</summary>
/// <param name="Scale">The scaling of the monitor it's drawn on, so a "4" looks the same on every monitor.</param>
public readonly record struct Ink(Color Color, int Size, double Scale)
{
    public double Line => Size * Scale;
    public double Marker => (Size * 4 + 4) * Scale;
    public double Text => (10 + Size * 2.5) * Scale;
    public double Step => (8 + Size * 1.5) * Scale;
    public double Stamp => (9 + Size * 2) * Scale;
}

/// <summary>Anything that shows up on top of the picture.</summary>
public abstract class Drawable
{
    public abstract void Draw(DrawingContext dc);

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

    /// <summary>How far a point is from the line between two others.</summary>
    protected static double Distance(Point p, Point from, Point to)
    {
        var line = to - from;
        double along = line.LengthSquared == 0 ? 0 : Math.Clamp((p - from) * line / line.LengthSquared, 0, 1);
        return (p - (from + line * along)).Length;
    }
}

/// <summary>
/// One thing drawn on a screenshot. Coordinates are picture pixels, and the screen preview and the
/// saved file both go through Draw, so what you see is what you get. Once it's finished it never
/// changes: moving or resizing it makes a new one, so undo can keep the old one.
/// </summary>
public abstract class Annotation : Drawable
{
    /// <summary>The mouse moved while drawing. <paramref name="straight"/> is Shift: snap to a tidy angle or a square.</summary>
    public virtual void DragTo(Point p, bool straight) { }

    /// <summary>True when there's nothing worth keeping, like a click without a drag.</summary>
    public virtual bool IsEmpty => false;

    /// <summary>Its color and size, or null when it has neither.</summary>
    public virtual Ink? Ink => null;

    /// <summary>False when the color is part of what it is, like a green check.</summary>
    public virtual bool HasColor => Ink != null;

    /// <summary>The same thing in another color or size.</summary>
    public virtual Annotation With(Ink ink) => this;

    public abstract Annotation MovedBy(Vector by);

    /// <summary>The space it takes up, give or take the thickness of a straight line.</summary>
    public abstract Rect Bounds { get; }

    /// <summary>True when a press here grabs it. <paramref name="reach"/> is how close is close enough for a thin line.</summary>
    public abstract bool Contains(Point p, double reach);

    /// <summary>The points that change its shape, and which way each one goes. Inside means any way.</summary>
    public virtual IReadOnlyList<(Point At, Grip Grip)> Handles => [];

    /// <summary>The same thing after dragging one of its handles to a point.</summary>
    public virtual Annotation Reshaped(int handle, Point p, bool straight) => this;
}

/// <summary>Anything defined by where the drag started and where it is now.</summary>
public abstract class TwoPointAnnotation(Point start, Point end) : Annotation
{
    public Point Start { get; } = start;
    public Point End { get; private set; } = end;
    public override bool IsEmpty => (End - Start).Length < 3;
    public override Rect Bounds => new(Start, End);

    /// <summary>The same thing somewhere else.</summary>
    protected abstract TwoPointAnnotation Between(Point start, Point end);

    /// <summary>Where the end goes when it has to be tidy.</summary>
    protected abstract Point Snap(Point from, Point to);

    public override void DragTo(Point p, bool straight) => End = straight ? Snap(Start, p) : p;
    public override Annotation MovedBy(Vector by) => Between(Start + by, End + by);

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

/// <summary>Two ends that can each be dragged somewhere else.</summary>
public abstract class StraightAnnotation(Point start, Point end, Ink ink) : TwoPointAnnotation(start, end)
{
    protected Ink Style => ink;
    public override Ink? Ink => ink;
    public override IReadOnlyList<(Point At, Grip Grip)> Handles => [(Start, Grip.Inside), (End, Grip.Inside)];
    public override bool Contains(Point p, double reach) => Distance(p, Start, End) <= ink.Line / 2 + reach;
    protected override Point Snap(Point from, Point to) => SnapAngle(from, to);

    public override Annotation Reshaped(int handle, Point p, bool straight) => handle == 0
        ? Between(straight ? Snap(End, p) : p, End)
        : Between(Start, straight ? Snap(Start, p) : p);
}

/// <summary>Four sides and four corners that can be dragged.</summary>
public abstract class RectangleAnnotation(Point start, Point end) : TwoPointAnnotation(start, end)
{
    private static readonly Grip[] Grips =
        [Grip.Left | Grip.Top, Grip.Top, Grip.Right | Grip.Top, Grip.Right, Grip.Right | Grip.Bottom, Grip.Bottom, Grip.Left | Grip.Bottom, Grip.Left];

    public override IReadOnlyList<(Point At, Grip Grip)> Handles => [.. Grips.Select(g => (Corner(g), g))];
    protected override Point Snap(Point from, Point to) => SnapSquare(from, to);

    /// <summary>The point on the outline that a grip holds.</summary>
    private Point Corner(Grip grip)
    {
        var box = Bounds;
        return new(
            grip.HasFlag(Grip.Left) ? box.Left : grip.HasFlag(Grip.Right) ? box.Right : (box.Left + box.Right) / 2,
            grip.HasFlag(Grip.Top) ? box.Top : grip.HasFlag(Grip.Bottom) ? box.Bottom : (box.Top + box.Bottom) / 2);
    }

    public override Annotation Reshaped(int handle, Point p, bool straight)
    {
        var grip = Grips[handle];
        bool sideways = (grip & (Grip.Left | Grip.Right)) != 0, upright = (grip & (Grip.Top | Grip.Bottom)) != 0;
        var across = Corner(Grips[(handle + 4) % 8]); // the one that stays where it is
        if (sideways && upright) return Between(across, straight ? Snap(across, p) : p);
        var box = Bounds;
        return sideways ? Between(new(across.X, box.Top), new(p.X, box.Bottom)) : Between(new(box.Left, across.Y), new(box.Right, p.Y));
    }
}

public sealed class LineAnnotation(Point start, Point end, Ink ink) : StraightAnnotation(start, end, ink)
{
    public override Annotation With(Ink other) => new LineAnnotation(Start, End, other);
    protected override TwoPointAnnotation Between(Point start, Point end) => new LineAnnotation(start, end, Style);
    public override void Draw(DrawingContext dc) => dc.DrawLine(Stroke(Solid(Style.Color), Style.Line), Start, End);
}

public sealed class ArrowAnnotation(Point start, Point end, Ink ink) : StraightAnnotation(start, end, ink)
{
    private double Head => Math.Min(Style.Line * 3.2 + 6, (End - Start).Length);

    public override Annotation With(Ink other) => new ArrowAnnotation(Start, End, other);
    protected override TwoPointAnnotation Between(Point start, Point end) => new ArrowAnnotation(start, end, Style);

    public override bool Contains(Point p, double reach)
    {
        if (base.Contains(p, reach)) return true;
        var along = End - Start;
        if (along.Length < 1) return false;
        along.Normalize();
        return (p - (End - along * Head / 2)).Length <= Head / 2; // the head is wider than the line
    }

    public override void Draw(DrawingContext dc)
    {
        var along = End - Start;
        if (along.Length < 1) return;
        along.Normalize();
        var across = new Vector(-along.Y, along.X);
        double head = Head, half = head * 0.46, width = Style.Line;

        var brush = Solid(Style.Color);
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

public sealed class BoxAnnotation(Point start, Point end, Ink ink) : RectangleAnnotation(start, end)
{
    public override Ink? Ink => ink;
    public override Annotation With(Ink other) => new BoxAnnotation(Start, End, other);
    protected override TwoPointAnnotation Between(Point start, Point end) => new BoxAnnotation(start, end, ink);

    /// <summary>Only its outline. What's inside the box can still be grabbed.</summary>
    public override bool Contains(Point p, double reach)
    {
        var box = Bounds;
        Point[] corners = [box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft];
        return Enumerable.Range(0, 4).Min(i => Distance(p, corners[i], corners[(i + 1) % 4])) <= ink.Line / 2 + reach;
    }

    public override void Draw(DrawingContext dc)
    {
        // Odd widths are centered on a pixel and even widths between two, which keeps the edges sharp.
        double width = ink.Line, shift = Math.Round(width) % 2 == 0 ? 0 : 0.5, corner = Math.Min(width, 5);
        var rect = new Rect(
            new Point(Math.Floor(Start.X) + shift, Math.Floor(Start.Y) + shift),
            new Point(Math.Floor(End.X) + shift, Math.Floor(End.Y) + shift));
        dc.DrawRoundedRectangle(null, Stroke(Solid(ink.Color), Math.Round(width)), rect, corner, corner);
    }
}

/// <summary>Freehand: the pen, and the see-through highlighter.</summary>
public sealed class StrokeAnnotation : Annotation
{
    public const double HighlighterOpacity = 0.42;

    private readonly List<Point> _points;
    private readonly Ink _ink;
    private readonly bool _isMarker;
    private readonly Pen _pen;
    private IReadOnlyList<Point>? _line;

    private StrokeAnnotation(List<Point> points, Ink ink, bool isMarker)
    {
        (_points, _ink, _isMarker) = (points, ink, isMarker);
        _pen = isMarker ? Stroke(Solid(ink.Color, HighlighterOpacity), ink.Marker, PenLineCap.Flat) : Stroke(Solid(ink.Color), ink.Line);
    }

    public static StrokeAnnotation Pen(Point start, Ink ink) => new([start], ink, false);
    public static StrokeAnnotation Highlighter(Point start, Ink ink) => new([start], ink, true);

    /// <summary>The line as it's drawn: the pen's is steadier than the hand was.</summary>
    internal IReadOnlyList<Point> Line => _line ??= _isMarker ? _points : Stabilizer.Smooth(_points, _ink.Scale);

    public override Ink? Ink => _ink;
    public override Annotation With(Ink ink) => new StrokeAnnotation(_points, ink, _isMarker) { _line = _line };
    public override Annotation MovedBy(Vector by) => new StrokeAnnotation([.. _points.Select(p => p + by)], _ink, _isMarker) { _line = _line?.Select(p => p + by).ToList() };

    public override Rect Bounds
    {
        get
        {
            var bounds = new Rect(_points[0], _points[0]);
            foreach (var p in _points) bounds.Union(p);
            bounds.Inflate(_pen.Thickness / 2, _pen.Thickness / 2);
            return bounds;
        }
    }

    public override bool Contains(Point p, double reach)
    {
        if (!Rect.Inflate(Bounds, reach, reach).Contains(p)) return false;
        double near = _pen.Thickness / 2 + reach;
        var line = Line;
        for (int i = 1; i < line.Count; i++) if (Distance(p, line[i - 1], line[i]) <= near) return true;
        return line.Count == 1 && (p - line[0]).Length <= near;
    }

    public override bool IsEmpty => _points.Count < 2 && _isMarker;

    public override void DragTo(Point p, bool straight)
    {
        _line = null;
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
            if (_isMarker) dc.DrawRectangle(_pen.Brush, null, new Rect(_points[0].X - half, _points[0].Y - half, half * 2, half * 2));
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

public sealed class TextAnnotation(Point origin, string text, Ink ink) : Annotation
{
    public static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>Its top left corner.</summary>
    public Point Origin => origin;
    public string Text => text;

    private FormattedText Letters => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, ink.Text, Solid(ink.Color), 1);

    public override bool IsEmpty => string.IsNullOrWhiteSpace(text);
    public override Ink? Ink => ink;
    public override Annotation With(Ink other) => new TextAnnotation(origin, text, other);
    public override Annotation MovedBy(Vector by) => new TextAnnotation(origin + by, text, ink);
    public override bool Contains(Point p, double reach) => Rect.Inflate(Bounds, reach, reach).Contains(p);
    public override void Draw(DrawingContext dc) => dc.DrawText(Letters, origin);

    public override Rect Bounds
    {
        get
        {
            var letters = Letters;
            return new(origin, new Size(letters.Width, letters.Height));
        }
    }
}

/// <summary>Something placed with a click: a numbered step or a stamp.</summary>
public abstract class PlacedAnnotation(Point center) : Annotation
{
    public Point Center => center;

    /// <summary>The space a circle around the center takes up.</summary>
    protected Rect Around(double radius) => new(center.X - radius, center.Y - radius, radius * 2, radius * 2);
}

/// <summary>A numbered bubble.</summary>
public sealed class StepAnnotation(Point center, int number, Ink ink) : PlacedAnnotation(center)
{
    public int Number => number;

    public override Ink? Ink => ink;
    public override Annotation With(Ink other) => new StepAnnotation(Center, number, other);
    public override Annotation MovedBy(Vector by) => new StepAnnotation(Center + by, number, ink);
    public override Rect Bounds => Around(ink.Step);
    public override bool Contains(Point p, double reach) => (p - Center).Length <= ink.Step * 1.06; // with the white edge
    public StepAnnotation Renumbered(int other) => new(Center, other, ink);

    public override void Draw(DrawingContext dc)
    {
        double radius = ink.Step;
        dc.DrawEllipse(Solid(ink.Color), Stroke(Solid(Colors.White), Math.Max(1.5, radius * 0.11)), Center, radius, radius);
        var label = new FormattedText(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, TextAnnotation.Face, radius * (number < 10 ? 1.25 : number < 100 ? 1.05 : 0.8), Solid(ReadableOn(ink.Color)), 1);
        dc.DrawText(label, new Point(Center.X - label.Width / 2, Center.Y - label.Height / 2));
    }
}

public enum Stamp { Check, Cross, Warning, Question, Star, Pointer }

/// <summary>A ready-made mark, each in its own color: a check, a cross, a warning, a question, a star, or a mouse pointer.</summary>
public sealed class StampAnnotation(Point center, Stamp stamp, Ink ink) : PlacedAnnotation(center)
{
    public static readonly IReadOnlyList<(Stamp Stamp, string Name)> All =
        [(Stamp.Check, "Check"), (Stamp.Cross, "Cross"), (Stamp.Warning, "Warning"), (Stamp.Question, "Question"), (Stamp.Star, "Star"), (Stamp.Pointer, "Mouse pointer")];

    // The pointer's outline, with its tip at 0,0, on a grid 20 high.
    private static readonly Point[] Arrow = [new(0, 0), new(0, 17), new(4.5, 13), new(7.5, 20), new(10.2, 18.9), new(7.3, 12.1), new(12.8, 12.1)];

    public Stamp Stamp => stamp;

    public override Ink? Ink => ink;
    public override bool HasColor => false;
    public override Annotation With(Ink other) => new StampAnnotation(Center, stamp, other);
    public override Annotation MovedBy(Vector by) => new StampAnnotation(Center + by, stamp, ink);

    /// <summary>The pointer is placed by its tip, so it points at where you clicked.</summary>
    public override Rect Bounds => stamp == Stamp.Pointer ? new(Center, new Size(1.3 * ink.Stamp, 2 * ink.Stamp)) : Around(ink.Stamp);

    public override bool Contains(Point p, double reach) => stamp == Stamp.Pointer
        ? Rect.Inflate(Bounds, 3, 3).Contains(p)
        : (p - Center).Length <= ink.Stamp * 1.06;

    public override void Draw(DrawingContext dc)
    {
        double r = ink.Stamp, edge = Math.Max(1.5, r * 0.11);
        var white = Solid(Colors.White);
        switch (stamp)
        {
            case Stamp.Pointer:
                dc.DrawGeometry(white, Stroke(Solid(Color.FromRgb(0x14, 0x14, 0x16)), Math.Max(1, r * 0.1)), Shape(Arrow.Select(a => Center + (Vector)a * (r / 10))));
                return;
            case Stamp.Star:
                var points = Enumerable.Range(0, 10).Select(i =>
                {
                    double angle = -Math.PI / 2 + i * Math.PI / 5, reach = i % 2 == 0 ? r * 1.08 : r * 0.47;
                    return Center + new Vector(Math.Cos(angle), Math.Sin(angle)) * reach;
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
        dc.DrawEllipse(Solid(color), Stroke(white, edge), Center, r, r);
        var mark = Stroke(white, r * 0.2);
        Point At(double x, double y) => Center + new Vector(x, y) * r;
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
                dc.DrawText(label, new Point(Center.X - label.Width / 2, Center.Y - label.Height / 2));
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
public sealed class BrushTip(Point center, double width, Color color, bool isHighlighter, double scale, bool isDrawing = false) : Drawable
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

/// <summary>
/// What's around the selected drawing: a dot at each point that changes its shape, or a dashed frame when there are none.
/// Never part of the picture.
/// </summary>
public sealed class SelectionMarks(Annotation item, double scale) : Drawable
{
    public override void Draw(DrawingContext dc)
    {
        var dark = Solid(Color.FromRgb(0x1B, 0x1C, 0x20));
        foreach (var (at, _) in item.Handles) dc.DrawEllipse(Solid(Colors.White), Stroke(dark, 1.5 * scale), at, 4.5 * scale, 4.5 * scale);
        if (item.Handles.Count > 0) return;

        var frame = Rect.Inflate(item.Bounds, 5 * scale, 5 * scale);
        dc.DrawRoundedRectangle(null, Stroke(dark, 3 * scale), frame, 3 * scale, 3 * scale);
        var dashes = new Pen(Solid(Colors.White), scale) { DashStyle = new DashStyle([4, 3], 0), DashCap = PenLineCap.Flat };
        dashes.Freeze();
        dc.DrawRoundedRectangle(null, dashes, frame, 3 * scale, 3 * scale);
    }
}

/// <summary>Covers an area with big blocks so private details can't be read.</summary>
/// <param name="source">The picture it's on, or null while the picture is put away. See <see cref="On"/>.</param>
/// <param name="seed">Makes the same blocks again, so they don't change while it's moved.</param>
public sealed class PixelateAnnotation(PixelBuffer? source, Point start, Point end, int block, int? seed = null) : RectangleAnnotation(start, end)
{
    private readonly int _seed = seed ?? Random.Shared.Next();
    private PxRect _area;
    private BitmapSource? _mosaic;

    private PxRect Area => source == null ? default : PxRect.Spanning(Pixel(Start), Pixel(End)).Intersect(source.Bounds);

    public override bool IsEmpty => Area is { Width: < 3 } or { Height: < 3 };
    public override bool Contains(Point p, double reach) => Bounds.Contains(p);
    protected override TwoPointAnnotation Between(Point start, Point end) => new PixelateAnnotation(source, start, end, block, _seed);

    /// <summary>The same blocks on another picture, or on none, so the picture's memory can be freed.</summary>
    public PixelateAnnotation On(PixelBuffer? picture) => new(picture, Start, End, block, _seed);

    private static PxPoint Pixel(Point p) => new((int)Math.Floor(p.X), (int)Math.Floor(p.Y));

    public override void Draw(DrawingContext dc)
    {
        var area = Area;
        if (area != _area) (_area, _mosaic) = (area, area.IsEmpty ? null : Blocks(source!, area, block, _seed).ToBitmap());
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
