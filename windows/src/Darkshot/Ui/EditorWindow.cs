using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Darkshot;

/// <summary>
/// The same tools and shortcuts in a window, for a picture that can't be shown where it was taken: a scrolling capture is
/// too tall, and the monitors may have changed before a screenshot is opened again.
/// </summary>
public sealed class EditorWindow : Window
{
    private const int TileHeight = 2048;

    private readonly PixelBuffer _picture;
    private readonly AnnotationCanvas _annotations;
    private readonly ToolStrip _tools;
    private readonly ActionStrip _actions = new(OverlayAction.GrabText, OverlayAction.CopyPath, OverlayAction.Save, OverlayAction.Copy);
    private readonly ColorPalette _palette = new(withSize: true);
    private readonly FloatingPanel _paletteFrame;
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Grid _page = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
    private readonly Canvas _floating = new();
    private double _zoom = 1;
    private bool _finished;

    /// <param name="items">What's already drawn on it.</param>
    public EditorWindow(PixelBuffer picture, Color ink, IReadOnlyList<Annotation>? items = null)
    {
        _picture = picture;
        Title = $"Screenshot, {picture.Width} × {picture.Height}";
        Background = Theme.Brush(0x12, 0x13, 0x15);
        (MinWidth, MinHeight) = (940, 360); // room for the toolbar with the stamps open
        FontFamily = Theme.Font;
        Foreground = Theme.Text;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Focusable = true;

        var tiles = new StackPanel(); // in slices, because graphics cards have a maximum picture height
        for (int y = 0; y < picture.Height; y += TileHeight)
        {
            var part = new PxRect(0, y, picture.Width, Math.Min(TileHeight, picture.Height - y));
            tiles.Children.Add(new Image { Source = picture.ToBitmap(part), Width = part.Width, Height = part.Height, Stretch = Stretch.Fill });
        }
        _annotations = new AnnotationCanvas(picture, ink) { Width = picture.Width, Height = picture.Height, ClipToBounds = true };
        (_page.Width, _page.Height) = (picture.Width, picture.Height);
        if (items != null) _annotations.Load(items);
        _page.Children.Add(tiles);
        _page.Children.Add(_annotations);
        _scroller.Content = _page;

        _tools = new ToolStrip(_annotations, Orientation.Horizontal);
        _paletteFrame = new FloatingPanel { Child = _palette, Padding = new(8), Visibility = Visibility.Collapsed };
        _floating.Children.Add(_paletteFrame);
        var tips = new Tips(_floating, _ => (new Rect(_floating.RenderSize), 1));
        tips.Watch([.. _tools.Buttons, .. _actions.Buttons], beside: false);

        foreach (FloatingPanel strip in (FloatingPanel[])[_tools, _actions]) strip.Effect = null; // they sit in a bar here, not on the picture
        _actions.HorizontalAlignment = HorizontalAlignment.Right;
        _tools.HorizontalAlignment = HorizontalAlignment.Left;
        var bar = new Grid { Margin = new(12), Children = { _tools, _actions } };
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(bar);
        layout.Children.Add(_scroller);
        Content = new Grid { Children = { layout, _floating } };

        _actions.Chosen += Choose;
        _tools.PaletteToggled += () => TogglePalette(_paletteFrame.Visibility != Visibility.Visible);
        _annotations.Changed += () => { _palette.Show(_annotations.Color, _annotations.Size); UpdateCursor(); };
        _annotations.TextClosed += () => Focus();
        _palette.ColorChosen += c => _annotations.Color = c;
        _palette.SizeChosen += s => _annotations.Size = s;
        _palette.HexDone += () => Focus();
        _palette.Show(_annotations.Color, _annotations.Size);

        _page.MouseLeftButtonDown += OnPress;
        _page.MouseMove += (_, e) =>
        {
            if (!_page.IsMouseCaptured) { Point(e.GetPosition(_page)); return; }
            _annotations.PointerMove(e.GetPosition(_page), ShiftHeld);
            UpdateCursor();
        };
        _page.MouseLeave += (_, _) => Point(null);
        _page.MouseRightButtonUp += (_, e) => { Point(e.GetPosition(_page)); _annotations.EraseItem(); };
        _page.MouseLeftButtonUp += (_, e) =>
        {
            if (!_page.IsMouseCaptured) return;
            _page.ReleaseMouseCapture();
            _annotations.PointerUp(e.GetPosition(_page), ShiftHeld);
            Point(_page.IsMouseOver ? e.GetPosition(_page) : null);
        };
        _scroller.PreviewMouseWheel += OnWheel;
        _scroller.PreviewMouseDown += (_, _) => TogglePalette(false);
        Loaded += (_, _) => { FitWidth(); Focus(); };
    }

    /// <summary>Raised once, when the user is done. Closing the window counts as Cancel.</summary>
    public event Action<OverlayResult>? Finished;

    internal AnnotationCanvas Annotations => _annotations;

    private static bool ShiftHeld => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    /// <summary>The display scaling. At 100% zoom, one picture pixel is one screen pixel.</summary>
    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.SetFlag(new WindowInteropHelper(this).Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, true);
        var monitor = MonitorInfo.UnderCursor();
        double w = monitor.WorkArea.Width / monitor.Scale, h = monitor.WorkArea.Height / monitor.Scale;
        Width = Math.Clamp(_picture.Width / monitor.Scale + 60, Math.Min(940, w), w * 0.9);
        Height = h * 0.88;
    }

    private void FitWidth()
    {
        _zoom = Math.Min(1, Math.Max(0.1, (_scroller.ActualWidth - 24) * Dpi / _picture.Width));
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        _page.LayoutTransform = new ScaleTransform(_zoom / Dpi, _zoom / Dpi);
        _annotations.UiScale = Math.Max(1, Dpi / _zoom); // a "4" stays a 4 on the screen, however far it's zoomed out
        RenderOptions.SetBitmapScalingMode(_page, _zoom == 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
    }

    protected override void OnDpiChanged(DpiScale before, DpiScale now)
    {
        base.OnDpiChanged(before, now);
        ApplyZoom();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), 0.1, 4);
        if (Math.Abs(_zoom - 1) < 0.07) _zoom = 1;
        ApplyZoom();
        e.Handled = true;
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInTextBox(d)) return;
        Focus();
        _page.CaptureMouse();
        _annotations.PointerDown(e.GetPosition(_page), e.ClickCount);
        if (_annotations.IsTyping) _page.ReleaseMouseCapture();
        UpdateCursor();
        e.Handled = true;

        static bool IsInTextBox(DependencyObject? d)
        {
            for (; d is Visual; d = VisualTreeHelper.GetParent(d)) if (d is TextBox) return true;
            return false;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Shortcuts.HandleTyping(e, _annotations)) return;
        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Escape)
        {
            if (_paletteFrame.Visibility == Visibility.Visible) TogglePalette(false);
            else if (_annotations.CancelDraft()) UpdateCursor();
            else if (_annotations.Selected != null) _annotations.Selected = null;
            else Close();
            e.Handled = true;
        }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            int step = mods.HasFlag(ModifierKeys.Control) ? 10 : 1;
            e.Handled = _annotations.Nudge(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0);
        }
        else if (Shortcuts.ActionFor(e.Key, mods) is { } action) { Choose(action); e.Handled = true; }
        else e.Handled = Shortcuts.Edit(e.Key, mods, _tools, _annotations, e.IsRepeat);
    }

    private void TogglePalette(bool show)
    {
        _paletteFrame.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var swatch = _tools.Swatch.TransformToVisual(_floating).TransformBounds(new Rect(_tools.Swatch.RenderSize));
        Canvas.SetLeft(_paletteFrame, swatch.Left - 60);
        Canvas.SetTop(_paletteFrame, swatch.Bottom + 10);
    }

    private void Point(Point? p)
    {
        _annotations.Pointer = p;
        UpdateCursor();
    }

    private void UpdateCursor() => _page.Cursor = _annotations.Tool switch
    {
        _ when _annotations.PointedCursor is { } pointed => pointed,
        _ when _annotations.ReplacesCursor => Cursors.None,
        Tool.None => Cursors.Arrow,
        Tool.Text => Cursors.IBeam,
        _ => Crosshair.At(VisualTreeHelper.GetDpi(this).DpiScaleX),
    };

    private void Choose(OverlayAction action)
    {
        _annotations.CommitText();
        _finished = true;
        Finished?.Invoke(new(action, _picture.Bounds, [.. _annotations.Items]));
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_finished) Finished?.Invoke(new(OverlayAction.Cancel, _picture.Bounds, []));
        _finished = true;
    }
}
