using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Darkshot;

/// <summary>Colors and fonts. XAML reads these through x:Static, so there's one place to change them.</summary>
public static class Theme
{
    public static readonly SolidColorBrush Surface = Brush(0x1B, 0x1C, 0x20);
    public static readonly SolidColorBrush Raised = Brush(0x26, 0x28, 0x2D);
    public static readonly SolidColorBrush Hover = Brush(0x34, 0x37, 0x3D);
    public static readonly SolidColorBrush Line = Brush(0x3B, 0x3E, 0x45);
    public static readonly SolidColorBrush Text = Brush(0xF1, 0xF2, 0xF4);
    public static readonly SolidColorBrush Muted = Brush(0xA3, 0xA8, 0xB1);
    public static readonly SolidColorBrush Accent = Brush(0x3D, 0xDC, 0x97);
    public static readonly SolidColorBrush AccentHover = Brush(0x62, 0xE8, 0xB0);
    public static readonly SolidColorBrush OnAccent = Brush(0x07, 0x1A, 0x11);
    public static readonly SolidColorBrush Warning = Brush(0xFF, 0xB3, 0x40);
    public static readonly SolidColorBrush Recording = Brush(0xFF, 0x4D, 0x42);

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Typeface Regular = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>The ink colors offered in the toolbar and in Settings.</summary>
    public static readonly IReadOnlyList<(string Name, Color Color)> Inks =
    [
        ("Red", Color.FromRgb(0xFF, 0x3B, 0x30)), ("Orange", Color.FromRgb(0xFF, 0x95, 0x00)),
        ("Yellow", Color.FromRgb(0xFF, 0xE0, 0x00)), ("Green", Color.FromRgb(0x2F, 0xC2, 0x58)),
        ("Blue", Color.FromRgb(0x0A, 0x84, 0xFF)), ("Purple", Color.FromRgb(0xA5, 0x50, 0xE6)),
        ("Pink", Color.FromRgb(0xFF, 0x3D, 0x9A)), ("White", Color.FromRgb(0xFF, 0xFF, 0xFF)),
        ("Gray", Color.FromRgb(0x8E, 0x8E, 0x93)), ("Black", Color.FromRgb(0x14, 0x14, 0x16)),
    ];

    public static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public static Pen Pen(Brush brush, double width)
    {
        var pen = new Pen(brush, width);
        pen.Freeze();
        return pen;
    }

    public static FormattedText Label(string text, double size, Brush brush, bool bold = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? Bold : Regular, size, brush, 1);

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Reads "#1A2B3C", "1a2b3c" or "#abc".</summary>
    public static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        string t = (text ?? "").Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(c => new string(c, 2)));
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return false;
        color = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}
