using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>A toolbar button. It never takes the keyboard, so shortcuts keep working after a click.</summary>
public sealed class IconButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(Geometry), typeof(IconButton));
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(IconButton));
    public static readonly DependencyProperty IsPrimaryProperty = DependencyProperty.Register(nameof(IsPrimary), typeof(bool), typeof(IconButton));

    public IconButton(string label, string keys, Geometry? icon)
    {
        (Label, Keys, Icon) = (label, keys, icon);
        AutomationProperties.SetName(this, label);
    }

    public string Label { get; }
    public string Keys { get; }
    public Geometry? Icon { get => (Geometry?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public bool IsPrimary { get => (bool)GetValue(IsPrimaryProperty); set => SetValue(IsPrimaryProperty, value); }
}

/// <summary>The dark rounded panel everything floats on.</summary>
public class FloatingPanel : Border
{
    public FloatingPanel()
    {
        Background = Theme.Surface;
        BorderBrush = Theme.Line;
        BorderThickness = new(1);
        CornerRadius = new(10);
        Padding = new(4);
        Cursor = Cursors.Arrow;
        Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.45 };
        TextElement.SetFontFamily(this, Theme.Font);
        TextElement.SetForeground(this, Theme.Text);
        TextElement.SetFontSize(this, 13);
    }

    protected static FrameworkElement Separator(Orientation strip) => strip == Orientation.Horizontal
        ? new Rectangle { Width = 1, Fill = Theme.Line, Margin = new(4, 6, 4, 6) }
        : new Rectangle { Height = 1, Fill = Theme.Line, Margin = new(6, 4, 6, 4) };
}

/// <summary>Drawing tools, color and size, undo and redo. Without a drawing tool, what's already drawn can be changed.</summary>
public sealed class ToolStrip : FloatingPanel
{
    public static readonly IReadOnlyList<(Tool Tool, string Label, Key Key, Geometry Icon)> Tools =
    [
        (Tool.None, "Move and change", Key.V, Icons.Select),
        (Tool.Arrow, "Arrow", Key.A, Icons.Arrow), (Tool.Box, "Box", Key.R, Icons.Box),
        (Tool.Line, "Line", Key.L, Icons.Line), (Tool.Pen, "Pen", Key.P, Icons.Pen),
        (Tool.Highlighter, "Highlighter", Key.H, Icons.Highlighter), (Tool.Text, "Text", Key.T, Icons.Text),
        (Tool.Step, "Numbered steps", Key.N, Icons.Step), (Tool.Stamp, "Stamps", Key.I, Icons.Stamp),
        (Tool.Pixelate, "Pixelate", Key.B, Icons.Pixelate),
    ];

    private readonly AnnotationCanvas _canvas;
    private readonly Dictionary<Tool, IconButton> _buttons = [];
    private readonly Dictionary<Stamp, IconButton> _stamps = [];
    private readonly StackPanel _stampRow;
    private readonly IconButton _undo = new("Undo", "Ctrl Z", Icons.Undo), _redo = new("Redo", "Ctrl Y", Icons.Redo);
    private readonly Ellipse _dot = new();

    public ToolStrip(AnnotationCanvas canvas, Orientation orientation)
    {
        _canvas = canvas;
        var stack = new StackPanel { Orientation = orientation };
        foreach (var (tool, label, key, icon) in Tools)
        {
            var button = new IconButton(label, key.ToString(), icon);
            button.Click += (_, _) => Toggle(tool);
            _buttons[tool] = button;
            stack.Children.Add(button);
        }

        // The stamps to choose from, right after their button while it's on.
        _stampRow = new StackPanel { Orientation = orientation };
        foreach (var (stamp, name) in StampAnnotation.All)
        {
            var picture = new DrawingGroup();
            using (var dc = picture.Open()) new StampAnnotation(stamp == Stamp.Pointer ? new(6.5, 0) : new(12, 12), stamp, new(default, 4, 10 / 17.0)).Draw(dc); // 10 pixels around the middle
            var button = new IconButton(name, (_stamps.Count + 1).ToString(), null)
            {
                Content = new Image { Source = new DrawingImage(picture), Width = 20, Height = 20 },
            };
            button.Click += (_, _) => _canvas.Stamp = stamp;
            _stamps[stamp] = button;
            _stampRow.Children.Add(button);
        }
        var drawer = new Border { Background = Theme.Hover, CornerRadius = new(8), Child = _stampRow, Margin = new(1) };
        stack.Children.Insert(stack.Children.IndexOf(_buttons[Tool.Stamp]) + 1, drawer);
        _stampRow.Tag = drawer;
        stack.Children.Add(Separator(orientation));
        Swatch = new IconButton("Color and size", "Scroll to resize", null)
        {
            Content = new Grid { Children = { new Ellipse { Width = 22, Height = 22, Stroke = Theme.Line, StrokeThickness = 1.5 }, _dot } },
        };
        Swatch.Click += (_, _) => PaletteToggled?.Invoke();
        stack.Children.Add(Swatch);
        stack.Children.Add(Separator(orientation));
        _undo.Click += (_, _) => _canvas.Undo();
        _redo.Click += (_, _) => _canvas.Redo();
        stack.Children.Add(_undo);
        stack.Children.Add(_redo);
        Child = stack;
        _canvas.Changed += Refresh;
        Refresh();
    }

    /// <summary>Opens the palette. The owner places it, because only the owner knows where there's room.</summary>
    public event Action? PaletteToggled;

    public IconButton Swatch { get; }
    public IEnumerable<IconButton> Buttons => [.. _buttons.Values, .. _stamps.Values, Swatch, _undo, _redo];

    public void Toggle(Tool tool) => _canvas.Tool = _canvas.Tool == tool ? Tool.None : tool;

    private void Refresh()
    {
        foreach (var (tool, button) in _buttons) button.IsActive = tool == _canvas.Tool;
        foreach (var (stamp, button) in _stamps) button.IsActive = stamp == _canvas.Stamp;
        ((Border)_stampRow.Tag).Visibility = _canvas.Tool == Tool.Stamp ? Visibility.Visible : Visibility.Collapsed;
        _dot.Fill = new SolidColorBrush(_canvas.Color);
        _dot.Width = _dot.Height = 8 + _canvas.Size * 0.5;
        _undo.IsEnabled = _canvas.CanUndo;
        _redo.IsEnabled = _canvas.CanRedo;
    }
}

/// <summary>What to do with the finished picture.</summary>
public sealed class ActionStrip : FloatingPanel
{
    public ActionStrip(params OverlayAction[] actions)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var action in actions)
        {
            var (label, keys, icon) = action switch
            {
                OverlayAction.Scroll => ("Scrolling capture", "S", Icons.Scroll),
                OverlayAction.Record => ("Record a GIF", "F", Icons.Record),
                OverlayAction.GrabText => ("Copy the text in it", "G", Icons.GrabText),
                OverlayAction.CopyPath => ("Save and copy file path", "Ctrl Shift C", Icons.Path),
                OverlayAction.Save => ("Save", "Ctrl S", Icons.Save),
                OverlayAction.Copy => ("Copy", "Ctrl C", Icons.Copy),
                OverlayAction.Cancel => ("Close", "Esc", Icons.Close),
                _ => throw new ArgumentOutOfRangeException(nameof(actions)),
            };
            var button = new IconButton(label, keys, icon);
            if (action == OverlayAction.Copy)
            {
                button.IsPrimary = true;
                button.Content = "Copy";
                button.Width = 78;
            }
            if (action == OverlayAction.CopyPath && stack.Children.Count > 0) stack.Children.Add(Separator(Orientation.Horizontal));
            button.Click += (_, _) => Chosen?.Invoke(action);
            Buttons.Add(button);
            stack.Children.Add(button);
        }
        Child = stack;
    }

    public event Action<OverlayAction>? Chosen;
    public List<IconButton> Buttons { get; } = [];
}

/// <summary>Color swatches with a box for any other color, and the size slider where it makes sense.</summary>
public sealed class ColorPalette : StackPanel
{
    private readonly List<(Color Color, Border Ring)> _swatches = [];
    private readonly TextBox _hex = new() { MaxLength = 7, Width = 84 };
    private readonly Slider? _size;
    private readonly TextBlock _sizeText = new() { Foreground = Theme.Muted, Width = 18, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private bool _refreshing;

    public ColorPalette(bool withSize)
    {
        var grid = new UniformGrid { Columns = 5, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (name, color) in Theme.Inks)
        {
            var ring = new Border
            {
                Width = 30, Height = 30, CornerRadius = new(15), BorderThickness = new(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(color), Stroke = Theme.Line, StrokeThickness = 1 },
            };
            AutomationProperties.SetName(ring, name);
            ring.MouseLeftButtonDown += (_, e) => { ColorChosen?.Invoke(color); e.Handled = true; };
            _swatches.Add((color, ring));
            grid.Children.Add(ring);
        }
        Children.Add(grid);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(4, 8, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Hex", Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) });
        row.Children.Add(_hex);
        Children.Add(row);
        AutomationProperties.SetName(_hex, "Hex color");
        _hex.TextChanged += (_, _) =>
        {
            // Wait for all six digits: "#abc" on the way to "#abcdef" shouldn't flash another color.
            if (!_refreshing && _hex.Text.TrimStart('#').Length == 6 && Theme.TryParseHex(_hex.Text, out var c)) ColorChosen?.Invoke(c);
        };
        _hex.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            if (e.Key == Key.Enter && Theme.TryParseHex(_hex.Text, out var c)) ColorChosen?.Invoke(c);
            HexDone?.Invoke();
            e.Handled = true;
        };

        if (!withSize) return;
        _size = new Slider { Minimum = AnnotationCanvas.MinSize, Maximum = AnnotationCanvas.MaxSize, IsSnapToTickEnabled = true, TickFrequency = 1, Width = 96, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_size, "Size");
        _size.ValueChanged += (_, _) => { if (!_refreshing) SizeChosen?.Invoke((int)_size.Value); };
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(4, 8, 4, 2) };
        sizeRow.Children.Add(new TextBlock { Text = "Size", Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) });
        sizeRow.Children.Add(_size);
        sizeRow.Children.Add(_sizeText);
        Children.Add(sizeRow);
    }

    public event Action<Color>? ColorChosen;
    public event Action<int>? SizeChosen;

    /// <summary>Enter or Esc in the hex box: the owner can take the keyboard back.</summary>
    public event Action? HexDone;

    public void Show(Color color, int size = AnnotationCanvas.MinSize)
    {
        _refreshing = true;
        foreach (var (c, ring) in _swatches) ring.BorderBrush = c == color ? Theme.Text : Brushes.Transparent;
        if (!_hex.IsKeyboardFocused) _hex.Text = Theme.Hex(color);
        if (_size != null) _size.Value = size;
        _sizeText.Text = size.ToString();
        _refreshing = false;
    }
}

/// <summary>Small labels for the icon buttons, shown after a short hover.</summary>
public sealed class Tips
{
    private readonly Canvas _host;
    private readonly Func<Point, (Rect Bounds, double Scale)> _area;
    private readonly TextBlock _text = new() { Margin = new(6, 2, 6, 3) };
    private readonly FloatingPanel _pill;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private Action? _show;

    public Tips(Canvas host, Func<Point, (Rect, double)> area)
    {
        (_host, _area) = (host, area);
        _pill = new FloatingPanel { Child = _text, CornerRadius = new(6), Padding = new(2), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Panel.SetZIndex(_pill, 100);
        host.Children.Add(_pill);
        _timer.Tick += (_, _) => { _timer.Stop(); _show?.Invoke(); };
    }

    /// <param name="beside">Show the label next to the button instead of under it.</param>
    public void Watch(IEnumerable<IconButton> buttons, bool beside)
    {
        foreach (var button in buttons)
        {
            button.MouseEnter += (_, _) => { _show = () => Show(button, beside); _timer.Start(); };
            button.MouseLeave += (_, _) => Hide();
            button.PreviewMouseDown += (_, _) => Hide();
        }
    }

    public void Hide()
    {
        _timer.Stop();
        _pill.Visibility = Visibility.Collapsed;
    }

    internal void Show(IconButton button, bool beside)
    {
        if (!button.IsVisible) return;
        _text.Inlines.Clear();
        _text.Inlines.Add(button.Label);
        _text.Inlines.Add(new Run("   " + button.Keys) { Foreground = Theme.Muted });

        var at = button.TransformToAncestor(_host).TransformBounds(new Rect(button.RenderSize));
        var (bounds, scale) = _area(at.TopLeft);
        _pill.LayoutTransform = new ScaleTransform(scale, scale);
        _pill.Visibility = Visibility.Visible;
        _pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _pill.DesiredSize;
        double gap = 10 * scale, x, y;
        if (beside)
        {
            x = at.Right + gap + size.Width <= bounds.Right ? at.Right + gap : at.Left - gap - size.Width;
            y = at.Top + (at.Height - size.Height) / 2;
        }
        else
        {
            x = at.Left + (at.Width - size.Width) / 2;
            y = at.Bottom + gap + size.Height <= bounds.Bottom ? at.Bottom + gap : at.Top - gap - size.Height;
        }
        Canvas.SetLeft(_pill, Math.Round(Math.Max(bounds.Left, Math.Min(x, bounds.Right - size.Width))));
        Canvas.SetTop(_pill, Math.Round(Math.Max(bounds.Top, Math.Min(y, bounds.Bottom - size.Height))));
    }
}
