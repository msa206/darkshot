using System.Windows;

namespace Darkshot;

/// <summary>
/// Takes the shake out of a hand-drawn line. It starts and ends exactly where the mouse did, so it never lags behind.
/// Distances are for a monitor at 100%.
/// </summary>
public static class Stabilizer
{
    private const double Step = 2;
    private const double Light = 4, Strong = 18; // how far along the line each point is averaged
    private const double Reach = 3; // strong smoothing moves the line at most this far, so corners and letters keep their shape

    public static IReadOnlyList<Point> Smooth(IReadOnlyList<Point> drawn, double scale)
    {
        if (drawn.Count < 3) return drawn;
        double step = Step * scale;
        var points = Space(drawn, step, out double length);
        double most = length / 12 / step; // less on a short line, like a single letter
        if (most < 0.3) return drawn;

        var light = Filter(points, Math.Min(Light / Step, most));
        var strong = Filter(points, Math.Min(Strong / Step, most));
        for (int i = 0; i < light.Length; i++)
        {
            var move = strong[i] - light[i];
            light[i] += move / Math.Pow(1 + Math.Pow(move.Length / (Reach * scale), 4), 0.25);
        }
        return light;
    }

    /// <summary>The same line with its points evenly spaced, because a fast mouse leaves them far apart.</summary>
    private static Point[] Space(IReadOnlyList<Point> drawn, double step, out double length)
    {
        var points = new List<Point> { drawn[0] };
        double walked = 0, next = step;
        for (int i = 1; i < drawn.Count; i++)
        {
            var part = drawn[i] - drawn[i - 1];
            for (; next <= walked + part.Length; next += step) points.Add(drawn[i - 1] + part * ((next - walked) / part.Length));
            walked += part.Length;
        }
        length = walked;
        if (points.Count > 1 && walked - (next - step) < step / 2) points[^1] = drawn[^1]; else points.Add(drawn[^1]);
        return [.. points];
    }

    /// <summary>Averaging alone pulls curves inward. Adding back what a second pass takes away keeps their size.</summary>
    private static Point[] Filter(Point[] points, double sigma)
    {
        var once = Average(points, sigma);
        var twice = Average(once, sigma);
        for (int i = 0; i < once.Length; i++) once[i] += once[i] - twice[i];
        return once;
    }

    /// <summary>A weighted average of each point's neighbors. The line goes on mirrored past its ends, which keeps them in place.</summary>
    private static Point[] Average(Point[] points, double sigma)
    {
        int last = points.Length - 1, reach = Math.Min((int)Math.Ceiling(3 * sigma), last);
        var weights = new double[reach + 1];
        double total = 0;
        for (int i = 0; i <= reach; i++)
        {
            weights[i] = Math.Exp(-0.5 * i * i / (sigma * sigma));
            total += i == 0 ? weights[i] : 2 * weights[i];
        }

        Point At(int i) => i < 0 ? points[0] + (points[0] - points[-i]) : i > last ? points[last] + (points[last] - points[2 * last - i]) : points[i];
        var result = new Point[points.Length];
        for (int i = 0; i <= last; i++)
        {
            double x = points[i].X * weights[0], y = points[i].Y * weights[0];
            for (int j = 1; j <= reach; j++)
            {
                Point a = At(i - j), b = At(i + j);
                x += (a.X + b.X) * weights[j];
                y += (a.Y + b.Y) * weights[j];
            }
            result[i] = new(x / total, y / total);
        }
        return result;
    }
}
