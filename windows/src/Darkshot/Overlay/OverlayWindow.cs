using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Darkshot;

/// <summary>One borderless window over every monitor, showing an <see cref="OverlayView"/> pixel for pixel.</summary>
public sealed class OverlayWindow : Window
{
    private readonly ScreenShot _shot;

    public OverlayWindow(OverlayView view)
    {
        (View, _shot) = (view, view.Shot);
        Title = "Darkshot overlay";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (0, 0, 100, 100); // the real size is set in pixels below
        Content = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { view } };
    }

    public OverlayView View { get; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this);
        Native.AddExStyle(source.Handle, Native.WS_EX_TOOLWINDOW); // keeps it out of Alt+Tab
        Native.SetFlag(source.Handle, Native.DWMWA_TRANSITIONS_FORCEDISABLED, true);
        Native.SetFlag(source.Handle, Native.DWMWA_CLOAK, true); // invisible until the first frame is drawn, so nothing flashes
        source.AddHook(WndProc);
        Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, _shot.Origin.X, _shot.Origin.Y, _shot.Pixels.Width, _shot.Pixels.Height, Native.SWP_NOACTIVATE);

        // WPF scales the whole window by one monitor's setting. Undo that, so one unit is one pixel everywhere.
        var device = source.CompositionTarget.TransformToDevice;
        View.LayoutTransform = new ScaleTransform(1 / device.M11, 1 / device.M22);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        // "Rendered" only means WPF has sent the frame off. The graphics card can need a few hundred milliseconds more the
        // first time. WPF doesn't start a new frame before the last one is on screen, so wait for a couple of those.
        int frames = 0;
        CompositionTarget.Rendering += OnFrame;

        void OnFrame(object? sender, EventArgs args)
        {
            if (++frames < 3 && IsVisible) return;
            CompositionTarget.Rendering -= OnFrame;
            if (!IsVisible) return;
            Native.SetFlag(new WindowInteropHelper(this).Handle, Native.DWMWA_CLOAK, false);
            TakeFocus();
        }
    }

    public void TakeFocus()
    {
        Activate();
        View.Focus();
        Keyboard.Focus(View);
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == Native.WM_DPICHANGED) handled = true; // the window spans monitors, so no single scaling applies
        return 0;
    }
}
