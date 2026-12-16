using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Darkshot;

/// <param name="Scale">1.0 at 100%, 1.5 at 150% and so on.</param>
public sealed record MonitorInfo(PxRect Bounds, PxRect WorkArea, double Scale, bool IsPrimary)
{
    /// <summary>All monitors, in desktop coordinates.</summary>
    public static IReadOnlyList<MonitorInfo> All()
    {
        var found = new List<MonitorInfo>();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
            if (Native.GetMonitorInfo(monitor, ref info))
            {
                double scale = Native.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
                found.Add(new(ToPx(info.rcMonitor), ToPx(info.rcWork), scale, (info.dwFlags & 1) != 0));
            }
            return true;
        }, 0);
        return found;

        static PxRect ToPx(Native.RECT r) => PxRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
    }

    public static MonitorInfo UnderCursor()
    {
        var all = All();
        Native.GetCursorPos(out var p);
        return all.FirstOrDefault(m => m.Bounds.Contains(new(p.X, p.Y))) ?? all.FirstOrDefault(m => m.IsPrimary) ?? all[0];
    }
}

/// <summary>A frozen picture of every monitor at once.</summary>
public sealed class ScreenShot
{
    public required PixelBuffer Pixels { get; init; }

    /// <summary>Where the picture's top-left pixel sits on the desktop. Negative when a monitor is left of the main one.</summary>
    public required PxPoint Origin { get; init; }

    /// <summary>The monitors, in picture coordinates.</summary>
    public required IReadOnlyList<MonitorInfo> Monitors { get; init; }

    public static ScreenShot Take()
    {
        var monitors = MonitorInfo.All();
        if (monitors.Count == 0) throw new InvalidOperationException("Windows reports no monitors.");
        int left = monitors.Min(m => m.Bounds.X), top = monitors.Min(m => m.Bounds.Y);
        int right = monitors.Max(m => m.Bounds.Right), bottom = monitors.Max(m => m.Bounds.Bottom);
        return new()
        {
            Pixels = Grab(PxRect.FromEdges(left, top, right, bottom)),
            Origin = new(left, top),
            Monitors = [.. monitors.Select(m => m with { Bounds = m.Bounds.Offset(-left, -top), WorkArea = m.WorkArea.Offset(-left, -top) })],
        };
    }

    /// <summary>Copies part of the live screen. The area is in desktop coordinates.</summary>
    public static unsafe PixelBuffer Grab(PxRect area)
    {
        var info = new Native.BITMAPINFOHEADER
        {
            biSize = sizeof(Native.BITMAPINFOHEADER),
            biWidth = area.Width,
            biHeight = -area.Height, // negative means top row first
            biPlanes = 1,
            biBitCount = 32,
        };
        IntPtr screen = Native.GetDC(0), memory = Native.CreateCompatibleDC(screen), bitmap = 0;
        try
        {
            bitmap = Native.CreateDIBSection(memory, ref info, 0, out IntPtr bits, 0, 0);
            if (bitmap == 0) throw new Win32Exception();
            IntPtr previous = Native.SelectObject(memory, bitmap);
            bool copied = Native.BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, Native.SRCCOPY);
            int error = Marshal.GetLastWin32Error();
            Native.GdiFlush();
            Native.SelectObject(memory, previous);
            if (!copied) throw new Win32Exception(error);

            var result = new PixelBuffer(area.Width, area.Height);
            new ReadOnlySpan<uint>((void*)bits, result.Data.Length).CopyTo(result.Data);
            return result;
        }
        finally
        {
            if (bitmap != 0) Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            _ = Native.ReleaseDC(0, screen);
        }
    }
}
