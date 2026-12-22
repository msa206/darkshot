using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>A small always-on-top window that never takes the keyboard and never shows up in a screenshot.</summary>
public abstract class FloatingWindow : Window
{
    protected FloatingWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    protected IntPtr Handle => new WindowInteropHelper(this).Handle;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.AddExStyle(Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>Shows the window on a monitor. <paramref name="place"/> gets the window's size in pixels and says where it goes.</summary>
    protected void ShowOn(MonitorInfo monitor, Func<Size, Point> place)
    {
        Opacity = 0;
        Show();
        // Move to the monitor first: that's what makes WPF use its scaling, and only then is the size right.
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, monitor.WorkArea.X, monitor.WorkArea.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        UpdateLayout();
        var at = place(new Size(ActualWidth * monitor.Scale, ActualHeight * monitor.Scale));
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, (int)at.X, (int)at.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }
}

/// <summary>A short message in the corner. There's only ever one.</summary>
public sealed class Toast : FloatingWindow
{
    private static Toast? _current;
    private readonly DispatcherTimer _timer;

    private Toast(string title, string? detail, Color? swatch, string? file, bool problem)
    {
        var text = new StackPanel { MaxWidth = 360 };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = problem ? Theme.Warning : Theme.Text });
        if (!string.IsNullOrEmpty(detail))
            text.Children.Add(new TextBlock { Text = detail, Foreground = Theme.Muted, FontSize = 12, Margin = new(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 66, TextTrimming = TextTrimming.CharacterEllipsis });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (swatch is { } color)
            row.Children.Add(new Rectangle { Width = 22, Height = 22, RadiusX = 5, RadiusY = 5, Fill = new SolidColorBrush(color), Stroke = Theme.Line, Margin = new(0, 0, 12, 0) });
        row.Children.Add(text);

        Content = new FloatingPanel { Child = row, Padding = new(16, 11, 18, 13), Margin = new(16), Cursor = file == null ? Cursors.Arrow : Cursors.Hand };
        MouseLeftButtonUp += (_, _) =>
        {
            Close();
            if (file != null) Process.Start("explorer.exe", $"/select,\"{file}\"");
        };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(problem ? 7 : 2.4) };
        _timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        Closed += (_, _) => { _timer.Stop(); if (_current == this) _current = null; };
    }

    internal static Toast ForTest(string title, string? detail = null, Color? swatch = null, bool problem = false) => new(title, detail, swatch, null, problem);

    /// <param name="file">Clicking the message shows this file in its folder.</param>
    /// <param name="problem">Stays longer and stands out.</param>
    public static void Show(string title, string? detail = null, Color? swatch = null, string? file = null, bool problem = false)
    {
        _current?.Close();
        _current = new Toast(title, detail, swatch, file, problem);
        var monitor = MonitorInfo.UnderCursor();
        _current.ShowOn(monitor, size => new(monitor.WorkArea.Right - size.Width, monitor.WorkArea.Bottom - size.Height));
        _current._timer.Start();
    }
}

/// <summary>Shown during a scrolling capture: a frame around the area, and a pill that says what to do and how tall the picture is.</summary>
public sealed class ScrollHud
{
    private const string Start = "Scroll down inside the frame";
    private readonly AreaFrame _frame;
    private readonly AreaPill _pill;
    private readonly int _startHeight;

    // As wide as the longest message, so the button stays where it is.
    private readonly TextBlock _text = new() { Text = Start, VerticalAlignment = VerticalAlignment.Center, Width = 225, Margin = new(10, 0, 8, 1) };

    public ScrollHud(PxRect area, MonitorInfo monitor, Action done)
    {
        _startHeight = area.Height;
        _frame = new AreaFrame(area);
        _pill = new AreaPill(area, monitor, _text, AreaPill.Button("Done (Enter)", done));
    }

    /// <param name="lost">The page went by too fast to follow.</param>
    public void Update(int height, bool lost)
    {
        _text.Text = lost ? "Too fast. Scroll back up a little" : height <= _startHeight ? Start : $"Keep scrolling. {height:N0} px so far";
        _text.Foreground = lost ? Theme.Warning : Theme.Text;
        _frame.Paint(lost ? Theme.Warning : Theme.Accent);
    }

    public void Close()
    {
        _frame.Close();
        _pill.Close();
    }
}

/// <summary>Shown while recording a GIF: a frame around the area, and a pill with the time, the size of the file and the buttons.</summary>
public sealed class RecordHud
{
    private readonly AreaFrame _frame;
    private readonly AreaPill _pill;
    private readonly RecordBar _bar;

    /// <param name="keys">What stops it too, for the button.</param>
    public RecordHud(PxRect area, MonitorInfo monitor, string keys, Action stop, Action discard)
    {
        _bar = new RecordBar(keys, stop, discard);
        _frame = new AreaFrame(area);
        _pill = new AreaPill(area, monitor, _bar);
    }

    public void CountDown(int seconds) => _bar.CountDown(seconds);

    public void Update(TimeSpan time, long bytes)
    {
        _bar.Update(time, bytes);
        _frame.Paint(Theme.Recording);
    }

    public void Close()
    {
        _frame.Close();
        _pill.Close();
    }
}

internal sealed class RecordBar : StackPanel
{
    private readonly Ellipse _dot = new() { Width = 10, Height = 10, Fill = Theme.Accent, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 0) };
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, Width = 104, Margin = new(8, 0, 8, 1) };

    public RecordBar(string keys, Action stop, Action discard)
    {
        Orientation = Orientation.Horizontal;
        var stopButton = AreaPill.Button(keys.Length == 0 ? "Stop" : $"Stop ({keys})", stop);
        var discardButton = AreaPill.Button("Discard", discard);
        discardButton.Margin = new(6, 0, 0, 0);
        foreach (var part in (UIElement[])[_dot, _text, stopButton, discardButton]) Children.Add(part);
        CountDown(3);
    }

    public void CountDown(int seconds) => _text.Text = $"Starting in {seconds}";

    public void Update(TimeSpan time, long bytes)
    {
        _text.Text = $"{(int)time.TotalMinutes}:{time.Seconds:00}   {SizeText(bytes)}";
        _dot.Fill = Theme.Recording;
    }

    public static string SizeText(long bytes) => bytes < 1_000_000 ? $"{Math.Max(1, bytes / 1000)} KB" : $"{bytes / 1e6:0.0} MB";
}

/// <summary>A row of text and buttons next to an area of the screen: under it, or else above it, or else inside.</summary>
internal sealed class AreaPill : FloatingWindow
{
    public AreaPill(PxRect area, MonitorInfo monitor, params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in parts) row.Children.Add(part);
        Content = new FloatingPanel { Margin = new(14), Padding = new(6), Child = row };
        ShowOn(monitor, size =>
        {
            double x = area.X + (area.Width - size.Width) / 2, y = area.Bottom;
            if (y + size.Height > monitor.WorkArea.Bottom) y = area.Y - size.Height;
            if (y < monitor.WorkArea.Y) y = monitor.WorkArea.Bottom - size.Height;
            return new(Math.Clamp(x, monitor.WorkArea.X, Math.Max(monitor.WorkArea.X, monitor.WorkArea.Right - size.Width)), y);
        });
    }

    public static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Focusable = false };
        button.Click += (_, _) => click();
        return button;
    }
}

/// <summary>A line around an area of the screen, just outside of it. Clicks and scrolling go through.</summary>
internal sealed class AreaFrame : FloatingWindow
{
    private const int Thickness = 3;
    private readonly Border _border = new() { BorderBrush = Theme.Accent, CornerRadius = new(2) };

    public void Paint(Brush brush) => _border.BorderBrush = brush;

    public AreaFrame(PxRect area)
    {
        SizeToContent = SizeToContent.Manual;
        IsHitTestVisible = false;
        Content = _border;
        Show();
        Native.AddExStyle(Handle, Native.WS_EX_TRANSPARENT);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, area.X - Thickness, area.Y - Thickness, area.Width + Thickness * 2, area.Height + Thickness * 2, Native.SWP_NOACTIVATE);
        _border.BorderThickness = new(Thickness / VisualTreeHelper.GetDpi(this).DpiScaleX);
    }
}
