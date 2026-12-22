using System.Windows;
using System.Windows.Input;

namespace Darkshot;

/// <summary>One physical pixel.</summary>
public readonly record struct PxPoint(int X, int Y);

/// <summary>A rectangle in physical pixels. Right and Bottom are the first pixel outside it.</summary>
public readonly record struct PxRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>The smallest rectangle that includes both pixels.</summary>
    public static PxRect Spanning(PxPoint a, PxPoint b)
    {
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new(x, y, Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);
    }

    public static PxRect FromEdges(int left, int top, int right, int bottom) => new(left, top, right - left, bottom - top);

    public bool Contains(PxPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public PxRect Intersect(PxRect o)
    {
        int l = Math.Max(X, o.X), t = Math.Max(Y, o.Y);
        return new(l, t, Math.Max(0, Math.Min(Right, o.Right) - l), Math.Max(0, Math.Min(Bottom, o.Bottom) - t));
    }

    public PxRect Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    public Rect ToRect() => new(X, Y, Math.Max(0, Width), Math.Max(0, Height));
}

/// <summary>Which part of the selection the mouse is holding.</summary>
[Flags]
public enum Grip { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, Inside = 16 }

public static class Selection
{
    /// <summary>What a press at this point would grab. Edges win over the inside, corners win over edges.</summary>
    public static Grip HitTest(PxRect area, Point p, double reach)
    {
        // The selection always keeps a grabbable middle, however small it is.
        double inX = Math.Min(reach, area.Width / 4.0), inY = Math.Min(reach, area.Height / 4.0);
        if (p.X < area.X - reach || p.X > area.Right + reach || p.Y < area.Y - reach || p.Y > area.Bottom + reach)
            return Grip.None;

        var grip = Grip.None;
        if (p.X <= area.X + inX) grip |= Grip.Left;
        else if (p.X >= area.Right - inX) grip |= Grip.Right;
        if (p.Y <= area.Y + inY) grip |= Grip.Top;
        else if (p.Y >= area.Bottom - inY) grip |= Grip.Bottom;
        return grip == Grip.None ? Grip.Inside : grip;
    }

    /// <summary>The mouse cursor over a grip. Inside means it goes any way.</summary>
    public static Cursor CursorFor(Grip grip) => grip switch
    {
        Grip.Left or Grip.Right => Cursors.SizeWE,
        Grip.Top or Grip.Bottom => Cursors.SizeNS,
        Grip.Left | Grip.Top or Grip.Right | Grip.Bottom => Cursors.SizeNWSE,
        Grip.Right | Grip.Top or Grip.Left | Grip.Bottom => Cursors.SizeNESW,
        _ => Cursors.SizeAll,
    };

    /// <summary>The selection after dragging a grip by (dx, dy). Dragging an edge past the opposite one flips it.</summary>
    public static PxRect Adjust(PxRect start, Grip grip, int dx, int dy, PxRect limits)
    {
        if (grip == Grip.Inside)
        {
            int x = Math.Clamp(start.X + dx, limits.X, Math.Max(limits.X, limits.Right - start.Width));
            int y = Math.Clamp(start.Y + dy, limits.Y, Math.Max(limits.Y, limits.Bottom - start.Height));
            return start with { X = x, Y = y };
        }

        int l = start.X, t = start.Y, r = start.Right, b = start.Bottom;
        if (grip.HasFlag(Grip.Left)) l = Math.Clamp(l + dx, limits.X, limits.Right);
        if (grip.HasFlag(Grip.Right)) r = Math.Clamp(r + dx, limits.X, limits.Right);
        if (grip.HasFlag(Grip.Top)) t = Math.Clamp(t + dy, limits.Y, limits.Bottom);
        if (grip.HasFlag(Grip.Bottom)) b = Math.Clamp(b + dy, limits.Y, limits.Bottom);
        if (l > r) (l, r) = (r, l);
        if (t > b) (t, b) = (b, t);
        if (l == r) { if (r < limits.Right) r++; else l--; }
        if (t == b) { if (b < limits.Bottom) b++; else t--; }
        return PxRect.FromEdges(l, t, r, b);
    }
}

/// <summary>
/// Where the two toolbars go: tools to the right of the selection and actions below it, moving to the
/// other side or inside the selection when the monitor runs out of room. They never cover each other.
/// </summary>
public static class StripPlacement
{
    public static (Point Tools, Point Actions) Place(PxRect area, PxRect monitor, Size tools, Size actions, double gap)
    {
        // Only the part of the selection on this monitor matters.
        var a = area.Intersect(monitor);
        if (a.IsEmpty) a = area;

        double ty = Clamp(a.Bottom - tools.Height, monitor.Y + gap, monitor.Bottom - gap - tools.Height);
        double tx = a.Right + gap;
        if (tx + tools.Width > monitor.Right) tx = a.X - gap - tools.Width;
        if (tx < monitor.X) tx = a.Right - gap - tools.Width;
        tx = Clamp(tx, monitor.X + gap, monitor.Right - gap - tools.Width);

        double ax = Clamp(a.Right - actions.Width, monitor.X + gap, monitor.Right - gap - actions.Width);
        double ay = a.Bottom + gap;
        if (ay + actions.Height > monitor.Bottom) ay = a.Y - gap - actions.Height;
        if (ay < monitor.Y) ay = a.Bottom - gap - actions.Height;
        ay = Clamp(ay, monitor.Y + gap, monitor.Bottom - gap - actions.Height);

        var toolsRect = new Rect(tx, ty, tools.Width, tools.Height);
        var actionsRect = new Rect(ax, ay, actions.Width, actions.Height);
        if (toolsRect.IntersectsWith(actionsRect))
        {
            // First choice: lift the tools above the actions. Otherwise slide the actions aside.
            double lifted = ay - gap - tools.Height;
            if (lifted >= monitor.Y) ty = lifted;
            else if (tx - gap - actions.Width >= monitor.X) ax = tx - gap - actions.Width;
            else ax = Math.Min(tx + tools.Width + gap, monitor.Right - actions.Width);
        }
        return (new Point(Math.Round(tx), Math.Round(ty)), new Point(Math.Round(ax), Math.Round(ay)));
    }

    private static double Clamp(double v, double min, double max) => max < min ? min : Math.Clamp(v, min, max);
}
