using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Darkshot;

public enum OverlayMode { Screenshot, GrabText, PickColor, Ruler, Record }

public enum OverlayAction { Cancel, Copy, Save, CopyPath, GrabText, Scroll, Record, PickColor, Measure }

/// <param name="Area">The selection, in picture coordinates.</param>
/// <param name="Value">The color or the measurement, for the modes that produce text.</param>
public sealed record OverlayResult(OverlayAction Action, PxRect Area, IReadOnlyList<Annotation> Annotations, string? Value = null);

/// <summary>
/// Everything you see after pressing the hotkey: the frozen screen, the selection, the toolbars, the color picker
/// and the ruler. It only reports what was chosen; copying and saving happen elsewhere. One unit is one physical
/// pixel of the frozen picture, whatever the scaling of the monitors.
/// </summary>
public sealed class OverlayView : Canvas
{
    private enum Drag { None, Select, Adjust, Draw, Measure }

    private static readonly Size Unlimited = new(double.PositiveInfinity, double.PositiveInfinity);

    private readonly ScreenShot _shot;
    private readonly SelectionLayer _selectionLayer = new();
    private readonly RulerLayer _rulerLayer = new();
    private readonly AnnotationCanvas _annotations;
    private readonly Magnifier _magnifier;
    private readonly ToolStrip _tools;
    private readonly ActionStrip _actions;
    private readonly FloatingPanel _paletteFrame;
    private readonly ColorPalette _palette = new(withSize: true);
    private readonly FloatingPanel _hint = new() { IsHitTestVisible = false, Padding = new(14, 8, 14, 9) };
    private readonly Tips _tips;

    private Drag _drag;
    private Grip _grip;
    private PxPoint _cursor, _anchor;
    private PxRect _areaAtPress;
    private PxRect? _measured;
    private int _tolerance = 24;
    private bool _overToolbar;
    private OverlayMode? _beforeColor; // where C goes back to, or null when the overlay opened as the color picker

    public OverlayView(ScreenShot shot, OverlayMode mode, Color ink)
    {
        _shot = shot;
        (Width, Height) = (shot.Pixels.Width, shot.Pixels.Height);
        Background = Brushes.Black;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;

        foreach (var monitor in shot.Monitors) // one image per monitor keeps each within what the graphics card can hold
        {
            var image = new Image
            {
                Source = shot.Pixels.ToBitmap(monitor.Bounds),
                Width = monitor.Bounds.Width, Height = monitor.Bounds.Height, Stretch = Stretch.Fill, IsHitTestVisible = false,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Place(image, monitor.Bounds.X, monitor.Bounds.Y);
            Children.Add(image);
        }

        _annotations = new AnnotationCanvas(shot.Pixels, ink);
        _magnifier = new Magnifier(shot.Pixels);
        _tools = new ToolStrip(_annotations, Orientation.Vertical);
        _actions = new ActionStrip(OverlayAction.Scroll, OverlayAction.Record, OverlayAction.GrabText, OverlayAction.CopyPath, OverlayAction.Save, OverlayAction.Copy, OverlayAction.Cancel);
        _paletteFrame = new FloatingPanel { Child = _palette, Padding = new(8), Visibility = Visibility.Collapsed };
        foreach (var layer in (FrameworkElement[])[_annotations, _selectionLayer, _rulerLayer])
        {
            (layer.Width, layer.Height) = (Width, Height);
            Children.Add(layer);
        }
        foreach (var floating in (FrameworkElement[])[_hint, _tools, _actions, _paletteFrame, _magnifier]) Children.Add(floating);
        _tips = new Tips(this, p => (MonitorAt(p).Bounds.ToRect(), MonitorAt(p).Scale));
        _tips.Watch(_tools.Buttons, beside: true);
        _tips.Watch(_actions.Buttons, beside: false);

        _actions.Chosen += Choose;
        _tools.PaletteToggled += () => TogglePalette();
        _annotations.Changed += () =>
        {
            _palette.Show(_annotations.Color, _annotations.Size);
            if (_tools.Visibility == Visibility.Visible) PlaceStrips(); // the stamps make the toolbar longer
            UpdateCursor();
        };
        _annotations.TextClosed += () => Focus();
        _palette.ColorChosen += c => _annotations.Color = c;
        _palette.SizeChosen += s => _annotations.Size = s;
        _palette.HexDone += () => Focus();
        _palette.Show(_annotations.Color, _annotations.Size);

        Native.GetCursorPos(out var mouse);
        _cursor = ToPixel(new(mouse.X - shot.Origin.X, mouse.Y - shot.Origin.Y));
        SetMode(mode);
    }

    public event Action<OverlayResult>? Finished;

    /// <summary>Goes back to a screenshot that was finished before: the same selection, with its drawings.</summary>
    public void Restore(PxRect area, IReadOnlyList<Annotation> items)
    {
        Area = area;
        _annotations.Load(items);
        SetMode(OverlayMode.Screenshot);
    }

    /// <summary>For a screen's own hotkey: selects that whole monitor, counted from the left and starting at 1.</summary>
    public void SelectScreen(int number)
    {
        if (MonitorInfo.LeftToRight(_shot.Monitors).ElementAtOrDefault(number - 1) is not { } monitor) return;
        if (Mode != OverlayMode.Screenshot) SetMode(OverlayMode.Screenshot);
        Select(monitor.Bounds);
    }

    private void Select(PxRect area)
    {
        Area = area;
        if (WhenSelected is { } action) { Finish(action); return; }
        _hint.Visibility = Visibility.Collapsed;
        Refresh();
    }

    public OverlayMode Mode { get; private set; }
    public PxRect? Area { get; private set; }

    /// <summary>What happens as soon as something is selected, in the modes that don't wait for more.</summary>
    private OverlayAction? WhenSelected => Mode switch { OverlayMode.GrabText => OverlayAction.GrabText, OverlayMode.Record => OverlayAction.Record, _ => null };

    public ScreenShot Shot => _shot;

    internal AnnotationCanvas Annotations => _annotations;
    internal Tips Tips => _tips;
    internal ToolStrip Tools => _tools;
    internal ActionStrip Actions => _actions;
    internal PxRect? PointedWindow => _selectionLayer.Pointed;
    internal bool ShowsMagnifier => _magnifier.Visibility == Visibility.Visible;

    public void SetMode(OverlayMode mode)
    {
        _annotations.CommitText();
        _annotations.CancelDraft();
        Mode = mode;
        if (mode != OverlayMode.PickColor) _beforeColor = mode;
        _drag = Drag.None;
        _measured = null;
        if (mode == OverlayMode.Screenshot && Area != null) _hint.Visibility = Visibility.Collapsed; else ShowHint();
        Refresh();
        if (mode == OverlayMode.Record && Area != null) Finish(OverlayAction.Record); // the recording hotkey, with the area already selected
    }

    // ---- Mouse ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _overToolbar = _drag == Drag.None && OverToolbar(e.OriginalSource);
        if (_overToolbar) { _annotations.Pointer = null; return; }
        PointerMove(e.GetPosition(this), Keyboard.Modifiers);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (OverToolbar(e.OriginalSource)) return;
        CaptureMouse();
        PointerDown(e.GetPosition(this), e.ClickCount);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        PointerUp(e.GetPosition(this), Keyboard.Modifiers);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => RightClick(e.GetPosition(this));

    protected override void OnMouseWheel(MouseWheelEventArgs e) => Wheel(Math.Sign(e.Delta));

    private bool OverToolbar(object source)
    {
        for (var d = source as DependencyObject; d != null && d != this; d = VisualTreeHelper.GetParent(d))
            if (d == _tools || d == _actions || d == _paletteFrame || d is TextBox) return true;
        return false;
    }

    internal void PointerDown(Point p, int clicks = 1)
    {
        _anchor = _cursor = ToPixel(p);
        _tips.Hide();
        _hint.Visibility = Visibility.Collapsed;
        TogglePalette(false);
        if (_annotations.IsTyping) { _annotations.CommitText(); return; }

        if (Mode == OverlayMode.PickColor)
        {
            Finish(OverlayAction.PickColor, Theme.Hex(_shot.Pixels.ColorAt(_cursor.X, _cursor.Y)));
            return;
        }
        if (Mode == OverlayMode.Ruler) { _drag = Drag.Measure; return; }

        _grip = Area is { } area && Mode == OverlayMode.Screenshot ? Selection.HitTest(area, p, 7 * ScaleAt(p)) : Grip.None;
        bool drawing = Area != null && _annotations.Tool != Tool.None;
        bool onEdge = _grip is not (Grip.None or Grip.Inside);
        UpdatePointer();
        if (_annotations.PointedItem != null)
        {
            _annotations.PointerDown(Center(_cursor), clicks);
            _drag = _annotations.IsTyping ? Drag.None : Drag.Draw;
        }
        else if (onEdge || _grip == Grip.Inside && !drawing)
        {
            if (!onEdge && clicks == 2) { Choose(OverlayAction.Copy); return; }
            _annotations.Selected = null;
            (_drag, _areaAtPress) = (Drag.Adjust, Area!.Value);
        }
        else if (drawing)
        {
            bool single = _annotations.Tool is Tool.Text or Tool.Step or Tool.Stamp; // placed with a click, not a drag
            if (single && _grip != Grip.Inside) return; // it would land outside the picture
            _annotations.UiScale = ScaleAt(p);
            _annotations.PointerDown(Center(_cursor));
            _drag = single ? Drag.None : Drag.Draw;
        }
        else _drag = Drag.Select;
        Refresh();
    }

    internal void PointerMove(Point p, ModifierKeys keys = ModifierKeys.None)
    {
        _cursor = ToPixel(p);
        int dx = _cursor.X - _anchor.X, dy = _cursor.Y - _anchor.Y;
        switch (_drag)
        {
            // A new selection starts after a real drag. Once started, it may shrink back to a few pixels.
            case Drag.Select when Dragged || Area is { } started && started.Contains(_anchor):
                Area = PxRect.Spanning(_anchor, _cursor);
                break;
            case Drag.Adjust:
                Area = Selection.Adjust(_areaAtPress, _grip, dx, dy, _shot.Pixels.Bounds);
                break;
            case Drag.Draw:
                _annotations.PointerMove(Center(_cursor), keys.HasFlag(ModifierKeys.Shift));
                UpdateCursor();
                return;
        }
        Refresh();
    }

    internal void PointerUp(Point p, ModifierKeys keys = ModifierKeys.None)
    {
        _cursor = ToPixel(p);
        var ended = _drag;
        _drag = Drag.None;
        switch (ended)
        {
            case Drag.Draw:
                _annotations.PointerUp(Center(_cursor), keys.HasFlag(ModifierKeys.Shift));
                break;
            case Drag.Select when !Dragged: // a click takes the window under it, or clears the selection
                Area = Area == null ? WindowHere : null;
                if (Area == null) { ShowHint(); break; }
                if (WhenSelected is { } action) { Finish(action); return; }
                break;
            case Drag.Select when WhenSelected is { } next:
                Finish(next);
                return;
            case Drag.Measure when Dragged:
                _measured = PxRect.Spanning(_anchor, _cursor);
                break;
            case Drag.Measure:
                Finish(OverlayAction.Measure, SizeText(_measured ?? MeasureHere()));
                return;
        }
        Refresh();
    }

    internal void Wheel(int direction)
    {
        if (Mode == OverlayMode.Ruler) { _tolerance = Math.Clamp(_tolerance + direction * 4, 0, 120); Refresh(); }
        else if (Area != null && _annotations.HasSize) _annotations.Size += direction;
    }

    /// <summary>Right click: erase the drawing under the mouse. Anywhere else it's a step back.</summary>
    internal void RightClick(Point p)
    {
        if (_drag == Drag.None && !_overToolbar) { _cursor = ToPixel(p); Refresh(); }
        if (_annotations.EraseItem()) Refresh(); else StepBack();
    }

    /// <summary>Put the tool away, let go of the selected drawing, then clear the selection, then close.</summary>
    internal void StepBack()
    {
        if (_annotations.IsTyping) _annotations.CommitText();
        else if (_annotations.Tool != Tool.None) _annotations.Tool = Tool.None;
        else if (_annotations.Selected != null) _annotations.Selected = null;
        else if (_measured != null) { _measured = null; Refresh(); }
        else if (Area != null && Mode == OverlayMode.Screenshot) { Area = null; ShowHint(); Refresh(); }
        else Finish(OverlayAction.Cancel);
    }

    // ---- Keyboard ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Shortcuts.HandleTyping(e, _annotations)) return;
        e.Handled = KeyPress(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, e.IsRepeat);
    }

    internal bool KeyPress(Key key, ModifierKeys mods, bool isRepeat = false)
    {
        const ModifierKeys none = ModifierKeys.None, ctrl = ModifierKeys.Control;
        if (key == Key.Escape)
        {
            if (_paletteFrame.Visibility == Visibility.Visible) TogglePalette(false);
            else if (_drag == Drag.Draw) { _annotations.CancelDraft(); _drag = Drag.None; Refresh(); }
            else if (_annotations.Selected != null) _annotations.Selected = null;
            else Finish(OverlayAction.Cancel);
            return true;
        }
        if (key is Key.Left or Key.Right or Key.Up or Key.Down) { Nudge(key, mods); return true; }
        if (key == Key.C && mods == none)
        {
            if (isRepeat) return true; // holding it down would flip back and forth
            if (Mode != OverlayMode.PickColor) SetMode(OverlayMode.PickColor);
            else if (_beforeColor is { } before) SetMode(before);
            return true;
        }
        if (key == Key.M && mods == none) { SetMode(OverlayMode.Ruler); return true; }
        if (Mode == OverlayMode.Ruler && key == Key.C && mods == ctrl) { Finish(OverlayAction.Measure, SizeText(_measured ?? MeasureHere())); return true; }
        if (Mode is OverlayMode.PickColor or OverlayMode.Ruler) return false;

        if (key == Key.A && mods == ctrl)
        {
            var monitor = MonitorAt(Center(_cursor)).Bounds;
            Select(Area == monitor ? _shot.Pixels.Bounds : monitor); // press again for all monitors
            return true;
        }
        if (Area == null) return false;

        if (key == Key.S && mods == none) { Choose(OverlayAction.Scroll); return true; }
        if (key == Key.F && mods == none) { Choose(OverlayAction.Record); return true; }
        if (Shortcuts.ActionFor(key, mods) is { } action) { Choose(action); return true; }
        return Shortcuts.Edit(key, mods, _tools, _annotations, isRepeat);
    }

    /// <summary>
    /// Arrows move the selected drawing or else the selection, with Shift they resize the selection, and with Ctrl they
    /// go 10 pixels at a time.
    /// </summary>
    private void Nudge(Key key, ModifierKeys mods)
    {
        int step = mods.HasFlag(ModifierKeys.Control) ? 10 : 1;
        int dx = key == Key.Left ? -step : key == Key.Right ? step : 0, dy = key == Key.Up ? -step : key == Key.Down ? step : 0;
        if (_drag == Drag.None && Mode == OverlayMode.Screenshot && !mods.HasFlag(ModifierKeys.Shift) && _annotations.Nudge(dx, dy)) return;
        if (Area is { } area && _drag == Drag.None && Mode == OverlayMode.Screenshot)
        {
            var grip = !mods.HasFlag(ModifierKeys.Shift) ? Grip.Inside : dx != 0 ? Grip.Right : Grip.Bottom;
            Area = Selection.Adjust(area, grip, dx, dy, _shot.Pixels.Bounds);
            Refresh();
        }
        else Native.SetCursorPos(_cursor.X + dx + _shot.Origin.X, _cursor.Y + dy + _shot.Origin.Y); // aim by single pixels
    }

    // ---- Finishing ----

    private void Choose(OverlayAction action)
    {
        if (action != OverlayAction.Cancel && Area == null) return;
        _annotations.CommitText();
        Finish(action);
    }

    private void Finish(OverlayAction action, string? value = null)
    {
        _tips.Hide();
        TogglePalette(false);
        Finished?.Invoke(new(action, (Area ?? default).Intersect(_shot.Pixels.Bounds), [.. _annotations.Items], value));
    }

    // ---- Showing the state ----

    private void Refresh()
    {
        var here = MonitorAt(Center(_cursor));
        bool shooting = Mode is OverlayMode.Screenshot or OverlayMode.GrabText or OverlayMode.Record;
        bool ready = Mode == OverlayMode.Screenshot && Area != null && _drag != Drag.Select;

        _selectionLayer.Show(Area, Area is { } a ? MonitorOf(a).Scale : here.Scale, ready, _overToolbar ? null : WindowHere);
        _annotations.Clip = Area is { } clip ? new RectangleGeometry(clip.ToRect()) : Geometry.Empty;
        _selectionLayer.Visibility = _annotations.Visibility = shooting ? Visibility.Visible : Visibility.Collapsed;

        bool strips = ready && _drag != Drag.Adjust;
        _tools.Visibility = _actions.Visibility = strips ? Visibility.Visible : Visibility.Collapsed;
        if (strips) PlaceStrips(); else TogglePalette(false);

        bool measuring = _drag == Drag.Measure && Dragged;
        _rulerLayer.Visibility = Mode == OverlayMode.Ruler ? Visibility.Visible : Visibility.Collapsed;
        if (Mode == OverlayMode.Ruler)
        {
            if (measuring) _measured = null;
            if (_measured is { } kept) _rulerLayer.Show(kept, new(kept.Right - 1, kept.Bottom - 1), box: true, label: true, MonitorOf(kept));
            else if (measuring) _rulerLayer.Show(PxRect.Spanning(_anchor, _cursor), _cursor, box: true, label: false, here);
            else _rulerLayer.Show(MeasureHere(), _cursor, box: false, label: true, here);
        }

        // The magnifier is for exact pixels. While taking a screenshot it's only in the way.
        bool aiming = Mode == OverlayMode.PickColor || measuring;
        _magnifier.Visibility = aiming ? Visibility.Visible : Visibility.Collapsed;
        if (aiming) PlaceMagnifier(here, measuring ? PxRect.Spanning(_anchor, _cursor) : null);
        if (_hint.Visibility == Visibility.Visible) PlaceHint(here);
        UpdatePointer();
        UpdateCursor();
    }

    /// <summary>Tells the drawing where the mouse is, as long as a click would land in it.</summary>
    private void UpdatePointer()
    {
        var p = Center(_cursor);
        bool isIn = Mode == OverlayMode.Screenshot && _drag == Drag.None && !_overToolbar && !_annotations.IsTyping
            && Area is { } area && Selection.HitTest(area, p, 7 * ScaleAt(p)) == Grip.Inside;
        if (isIn) _annotations.UiScale = ScaleAt(p);
        _annotations.Pointer = isIn ? p : null;
    }

    private void PlaceStrips()
    {
        var area = Area!.Value;
        var monitor = MonitorOf(area);
        _tools.LayoutTransform = _actions.LayoutTransform = new ScaleTransform(monitor.Scale, monitor.Scale);
        _tools.Measure(Unlimited);
        _actions.Measure(Unlimited);
        var (tools, actions) = StripPlacement.Place(area, monitor.Bounds, _tools.DesiredSize, _actions.DesiredSize, 10 * monitor.Scale);
        Place(_tools, tools.X, tools.Y);
        Place(_actions, actions.X, actions.Y);
    }

    private void PlaceMagnifier(MonitorInfo monitor, PxRect? measured)
    {
        _magnifier.Show(_cursor, monitor.Scale, measured is { } m ? $"{m.Width} × {m.Height}" : null);
        var box = Magnifier.SizeAt(monitor.Scale);
        double gap = 22 * monitor.Scale;
        double x = _cursor.X + gap + box.Width <= monitor.Bounds.Right ? _cursor.X + gap : _cursor.X - gap - box.Width;
        double y = _cursor.Y + gap + box.Height <= monitor.Bounds.Bottom ? _cursor.Y + gap : _cursor.Y - gap - box.Height;
        Place(_magnifier, Math.Round(x), Math.Round(y));
    }

    internal void TogglePalette(bool? open = null)
    {
        bool isOpen = _paletteFrame.Visibility == Visibility.Visible, show = open ?? !isOpen;
        if (show == isOpen) return;
        if (!show)
        {
            _paletteFrame.Visibility = Visibility.Collapsed;
            if (!_annotations.IsTyping) Focus();
            return;
        }
        _tips.Hide();
        UpdateLayout();
        var monitor = MonitorOf(Area!.Value);
        _paletteFrame.LayoutTransform = new ScaleTransform(monitor.Scale, monitor.Scale);
        _paletteFrame.Visibility = Visibility.Visible;
        _paletteFrame.Measure(Unlimited);
        var size = _paletteFrame.DesiredSize;
        double gap = 8 * monitor.Scale;
        var swatch = _tools.Swatch.TransformToAncestor(this).TransformBounds(new Rect(_tools.Swatch.RenderSize));
        double left = GetLeft(_tools), right = left + _tools.DesiredSize.Width;
        double x = right + gap + size.Width <= monitor.Bounds.Right ? right + gap : left - gap - size.Width;
        double top = monitor.Bounds.Y + gap, bottom = Math.Max(top, monitor.Bounds.Bottom - gap - size.Height);
        Place(_paletteFrame, Math.Round(x), Math.Round(Math.Clamp(swatch.Top + (swatch.Height - size.Height) / 2, top, bottom)));
    }

    private void ShowHint()
    {
        (string Keys, string Text)[] hints = Mode switch
        {
            OverlayMode.Screenshot => [("Drag", "select"), ("Click", "take a window"), ("Ctrl A", "whole screen"), ("C", "pick a color"), ("M", "measure"), ("Esc", "close")],
            OverlayMode.GrabText => [("Drag", "over the text to copy it"), ("Click", "all the text in a window"), ("Esc", "close")],
            OverlayMode.Record => [("Drag", "over what to record"), ("Click", "record a window"), ("Ctrl A", "whole screen"), ("Esc", "close")],
            OverlayMode.PickColor when _beforeColor != null => [("Click", "copy the color"), ("C", "go back"), ("Esc", "close")],
            OverlayMode.PickColor => [("Click", "copy the color"), ("Esc", "close")],
            _ => [("Click", "copy the size"), ("Drag", "measure a box"), ("Scroll", "edge sensitivity"), ("Esc", "close")],
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (keys, text) in hints)
        {
            row.Children.Add(new TextBlock { Text = keys, FontWeight = FontWeights.SemiBold, Margin = new(row.Children.Count == 0 ? 0 : 18, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = text, Foreground = Theme.Muted });
        }
        _hint.Child = row;
        _hint.Visibility = Visibility.Visible;
    }

    /// <summary>The hint is on the monitor you're on, at the bottom, and jumps to the top when the mouse comes near.</summary>
    private void PlaceHint(MonitorInfo monitor)
    {
        _hint.LayoutTransform = new ScaleTransform(monitor.Scale, monitor.Scale);
        _hint.Measure(Unlimited);
        var size = _hint.DesiredSize;
        double margin = 28 * monitor.Scale;
        bool top = _cursor.Y > monitor.Bounds.Y + monitor.Bounds.Height * 0.7;
        double y = top ? monitor.WorkArea.Y + margin : monitor.WorkArea.Bottom - margin - size.Height;
        Place(_hint, Math.Round(monitor.Bounds.X + (monitor.Bounds.Width - size.Width) / 2), Math.Round(y));
    }

    private void UpdateCursor()
    {
        if (_annotations.PointedCursor is { } pointed) { Cursor = pointed; return; }
        if (_annotations.ReplacesCursor) { Cursor = Cursors.None; return; }
        if (Mode != OverlayMode.Screenshot || Area is not { } area || _drag is Drag.Select or Drag.Draw) { Cursor = Crosshair.At(ScaleAt(Center(_cursor))); return; }
        var grip = _drag == Drag.Adjust ? _grip : Selection.HitTest(area, Center(_cursor), 7 * ScaleAt(Center(_cursor)));
        Cursor = grip switch
        {
            Grip.Inside when _annotations.Tool == Tool.Text => Cursors.IBeam,
            Grip.Inside when _annotations.Tool != Tool.None => Crosshair.At(ScaleAt(Center(_cursor))),
            Grip.None => Crosshair.At(ScaleAt(Center(_cursor))),
            _ => Selection.CursorFor(grip),
        };
    }

    // ---- Helpers ----

    private bool Dragged => Math.Max(Math.Abs(_cursor.X - _anchor.X), Math.Abs(_cursor.Y - _anchor.Y)) >= 4;

    /// <summary>The window that a click would take.</summary>
    private PxRect? WindowHere
    {
        get
        {
            if (Area != null || Mode is not (OverlayMode.Screenshot or OverlayMode.GrabText or OverlayMode.Record)) return null;
            foreach (var window in _shot.Windows) if (window.Contains(_cursor)) return window;
            return null;
        }
    }

    private PxRect MeasureHere() => EdgeFinder.Measure(_shot.Pixels, _cursor, MonitorAt(Center(_cursor)).Bounds, _tolerance);

    private static string SizeText(PxRect r) => $"{r.Width} x {r.Height}";

    private PxPoint ToPixel(Point p) => new(
        Math.Clamp((int)Math.Floor(p.X + 0.01), 0, _shot.Pixels.Width - 1),
        Math.Clamp((int)Math.Floor(p.Y + 0.01), 0, _shot.Pixels.Height - 1));

    private static Point Center(PxPoint p) => new(p.X + 0.5, p.Y + 0.5);

    private double ScaleAt(Point p) => MonitorAt(p).Scale;

    private MonitorInfo MonitorAt(Point p) =>
        _shot.Monitors.FirstOrDefault(m => m.Bounds.ToRect().Contains(p)) ?? _shot.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _shot.Monitors[0];

    /// <summary>The monitor that holds most of the area.</summary>
    private MonitorInfo MonitorOf(PxRect area) =>
        _shot.Monitors.MaxBy(m => { var i = m.Bounds.Intersect(area); return (long)i.Width * i.Height; })!;

    private static void Place(UIElement element, double x, double y)
    {
        SetLeft(element, x);
        SetTop(element, y);
    }
}
