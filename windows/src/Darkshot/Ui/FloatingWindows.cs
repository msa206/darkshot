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

/// <summary>Shown during a scrolling capture: a frame around the area, and a pill with the height so far and Stop.</summary>
public sealed class ScrollHud
{
    private readonly Frame _frame;
    private readonly Pill _pill;

    public ScrollHud(PxRect area, MonitorInfo monitor, Action stop)
    {
        _frame = new Frame(area);
        _pill = new Pill(area, monitor, stop);
    }

    public void Update(int height) => _pill.Text.Text = $"{height:N0} px";

    public void Close()
    {
        _frame.Close();
        _pill.Close();
    }

    private sealed class Pill : FloatingWindow
    {
        public readonly TextBlock Text = new() { Text = "Scrolling", Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, MinWidth = 70, Margin = new(10, 0, 8, 1) };

        public Pill(PxRect area, MonitorInfo monitor, Action stop)
        {
            var button = new Button { Content = "Stop (Esc)", Focusable = false };
            button.Click += (_, _) => stop();
            Content = new FloatingPanel { Margin = new(14), Padding = new(6), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Text, button } } };
            ShowOn(monitor, size =>
            {
                double x = area.X + (area.Width - size.Width) / 2, y = area.Bottom;
                if (y + size.Height > monitor.WorkArea.Bottom) y = area.Y - size.Height;
                if (y < monitor.WorkArea.Y) y = monitor.WorkArea.Bottom - size.Height;
                return new(Math.Clamp(x, monitor.WorkArea.X, Math.Max(monitor.WorkArea.X, monitor.WorkArea.Right - size.Width)), y);
            });
        }
    }

    private sealed class Frame : FloatingWindow
    {
        private const int Thickness = 3;

        public Frame(PxRect area)
        {
            SizeToContent = SizeToContent.Manual;
            IsHitTestVisible = false;
            var border = new Border { BorderBrush = Theme.Accent, CornerRadius = new(2) };
            Content = border;
            Show();
            Native.AddExStyle(Handle, Native.WS_EX_TRANSPARENT); // clicks and scrolling go through it
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, area.X - Thickness, area.Y - Thickness, area.Width + Thickness * 2, area.Height + Thickness * 2, Native.SWP_NOACTIVATE);
            border.BorderThickness = new(Thickness / VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
    }
}
