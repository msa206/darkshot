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

    /// <summary>How the screen hotkeys count: from the left, and from the top for monitors in the same column.</summary>
    public static IEnumerable<MonitorInfo> LeftToRight(IEnumerable<MonitorInfo> monitors) => monitors.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y);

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

    /// <summary>The windows that were open, in picture coordinates, the one in front first.</summary>
    public IReadOnlyList<PxRect> Windows { get; init; } = [];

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
            Windows = OpenWindows(PxRect.FromEdges(left, top, right, bottom)),
            Monitors = [.. monitors.Select(m => m with { Bounds = m.Bounds.Offset(-left, -top), WorkArea = m.WorkArea.Offset(-left, -top) })],
        };
    }

    /// <summary>The windows someone can see on the desktop, taskbar included, without their shadows.</summary>
    private static unsafe List<PxRect> OpenWindows(PxRect desktop)
    {
        var found = new List<PxRect>();
        var name = new char[64];
        Native.EnumWindows((window, _) =>
        {
            if (!Native.IsWindowVisible(window) || Native.IsIconic(window)) return true;
            if (Native.DwmGetWindowAttribute(window, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true; // on another desktop, or asleep
            if ((Native.GetWindowLong(window, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) != 0) return true; // clicks go through it, like a game overlay
            if (Native.GetWindowDisplayAffinity(window, out uint affinity) && affinity != 0) return true; // not in the picture, like our own messages
            if (new string(name, 0, Native.GetClassName(window, name, name.Length)) is "Progman" or "WorkerW") return true; // the wallpaper
            if (Native.DwmGetWindowAttribute(window, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, sizeof(Native.RECT)) != 0) return true;
            var area = PxRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom).Intersect(desktop);
            if (area.Width >= 16 && area.Height >= 16) found.Add(area.Offset(-desktop.X, -desktop.Y));
            return true;
        }, 0);
        return found;
    }

    /// <summary>Copies part of the live screen. The area is in desktop coordinates.</summary>
    /// <param name="withMouse">Also draws the mouse pointer, which Windows leaves out.</param>
    public static unsafe PixelBuffer Grab(PxRect area, bool withMouse = false)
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
            if (copied && withMouse) DrawMouse(memory, area);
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

    private static void DrawMouse(IntPtr picture, PxRect area)
    {
        var mouse = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref mouse) || mouse.flags != Native.CURSOR_SHOWING || !Native.GetIconInfo(mouse.hCursor, out var icon)) return;
        Native.DrawIconEx(picture, mouse.ptScreenPos.X - icon.xHotspot - area.X, mouse.ptScreenPos.Y - icon.yHotspot - area.Y, mouse.hCursor, 0, 0, 0, 0, Native.DI_NORMAL);
        Native.DeleteObject(icon.hbmMask); // these two are copies, made just for us
        if (icon.hbmColor != 0) Native.DeleteObject(icon.hbmColor);
    }
}
