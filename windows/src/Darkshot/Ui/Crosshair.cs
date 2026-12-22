using System.IO;
using System.Windows.Input;

namespace Darkshot;

/// <summary>
/// The crosshair for picking an area. The one that comes with Windows is plain white, so it disappears on white pages.
/// This one is as big, with a dark edge around it that makes it show on anything.
/// </summary>
public static class Crosshair
{
    private static readonly Dictionary<double, Cursor> Made = [];

    /// <summary>The crosshair for a monitor's scale, such as 1.5 for 150%.</summary>
    public static Cursor At(double scale)
    {
        if (!Made.TryGetValue(scale, out var cursor)) Made[scale] = cursor = new Cursor(new MemoryStream(File(scale)));
        return cursor;
    }

    /// <summary>A .cur file with one picture.</summary>
    private static byte[] File(double scale)
    {
        int arm = (int)Math.Round(12 * scale), line = Math.Max(1, (int)Math.Round(scale)), edge = line;
        int middle = arm + edge, size = 2 * middle, maskBytes = (size + 31) / 32 * 4 * size;

        // How far a pixel is from the middle, which is between pixels because the size is even.
        int From(int at) => at < middle ? middle - 1 - at : at - middle;
        bool IsOn(int x, int y, int grow) => Math.Max(From(x), From(y)) < arm + grow && Math.Min(From(x), From(y)) < line + grow;

        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        foreach (int v in (int[])[0, 2, 1]) w.Write((short)v); // a cursor file with one picture
        w.Write((byte)size); w.Write((byte)size); w.Write((short)0);
        w.Write((short)middle); w.Write((short)middle); // the pixel it points at
        w.Write(40 + size * size * 4 + maskBytes); w.Write(22);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32); // the height counts the mask too
        for (int i = 0; i < 6; i++) w.Write(0);
        for (int y = size - 1; y >= 0; y--)
            for (int x = 0; x < size; x++)
                w.Write(IsOn(x, y, 0) ? 0xFFFFFFFF : IsOn(x, y, edge) ? 0xD0000000 : 0u);
        w.Write(new byte[maskBytes]); // see-through parts are in the colors already
        return file.ToArray();
    }
}
