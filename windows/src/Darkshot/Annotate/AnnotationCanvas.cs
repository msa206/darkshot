using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Darkshot;

public enum Tool { None, Arrow, Box, Line, Pen, Highlighter, Text, Step, Stamp, Pixelate }

/// <summary>The drawing surface that sits on top of a picture. One unit is one picture pixel.</summary>
public sealed class AnnotationCanvas : Canvas
{
    public const int MinSize = 1, MaxSize = 20;

    /// <summary>Everything undo brings back.</summary>
    private sealed record State(Annotation[] Items, int? TypedNext);

    private readonly PixelBuffer _picture;
    private readonly List<Annotation> _items = [];
    private readonly Stack<State> _past = new(), _future = new();
    private readonly Layer _layer = new();
    private Annotation? _draft;
    private BrushTip? _aim; // the mouse pointer while drawing
    private Grid? _editorFrame;
    private TextBox? _editor;
    private Color _ink, _marker = Color.FromRgb(0xFF, 0xE0, 0x00);

    private PlacedAnnotation? _held, _heldBefore; // the step or stamp being dragged, where it is now and where it was
    private Point _heldAt;
    private int? _typedNext; // the number typed for the next step, until it's placed
    private (StepAnnotation? Before, StepAnnotation? Now, int Number, long Time)? _typed; // the last digit, in case more follow

    public AnnotationCanvas(PixelBuffer picture, Color color)
    {
        (_picture, _ink) = (picture, color);
        Children.Add(_layer);
    }

    /// <summary>Raised when anything the toolbar shows has changed.</summary>
    public event Action? Changed;

    /// <summary>Raised when the text box closes, so the owner can take the keyboard back.</summary>
    public event Action? TextClosed;

    public IReadOnlyList<Annotation> Items => _items;
    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public bool IsTyping => _editor != null;

    /// <summary>The monitor's scaling, so a "4" looks the same on every monitor.</summary>
    public double UiScale { get; set; } = 1;

    public Tool Tool
    {
        get;
        set
        {
            if (field == value) return;
            CommitText();
            field = value;
            ShowDraft();
            Changed?.Invoke();
        }
    }

    /// <summary>Where the mouse is, or null when a click wouldn't land on the picture. The owner keeps this up to date.</summary>
    public Point? Pointer
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ShowDraft();
        }
    }

    /// <summary>The current color. The highlighter remembers its own, because red ink and yellow marker is what people want.</summary>
    public Color Color
    {
        get => Tool == Tool.Highlighter ? _marker : _ink;
        set
        {
            if (Tool == Tool.Highlighter) _marker = value; else _ink = value;
            StyleEditor();
            ShowDraft();
            Changed?.Invoke();
        }
    }

    public int Size
    {
        get;
        set
        {
            value = Math.Clamp(value, MinSize, MaxSize);
            if (field == value) return;
            field = value;
            StyleEditor();
            ShowDraft();
            Changed?.Invoke();
        }
    } = 4;

    private double LineWidth => Size * UiScale;
    private double MarkerWidth => (Size * 4 + 4) * UiScale;
    private double TextSize => (10 + Size * 2.5) * UiScale;
    private double StepRadius => (8 + Size * 1.5) * UiScale;
    private double StampRadius => (9 + Size * 2) * UiScale;

    /// <summary>The stamp a click places.</summary>
    public Stamp Stamp
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ShowDraft();
            Changed?.Invoke();
        }
    }
    private int BlockSize => (int)Math.Round(14 * UiScale); // always the same, it has nothing to do with the line

    public void PointerDown(Point p)
    {
        if (IsTyping) { CommitText(); return; } // the first click outside only finishes the text
        if (ItemAt(p) is { } item)
        {
            (_held, _heldBefore, _heldAt) = (item, item, p);
            ShowDraft();
            return;
        }

        switch (Tool)
        {
            case Tool.Text: OpenEditor(p); return;
            case Tool.Step:
                Remember();
                _items.Add(new StepAnnotation(p, NextNumber, Color, StepRadius));
                _typedNext = null;
                ShowItems();
                return;
            case Tool.Stamp:
                Add(new StampAnnotation(p, Stamp, StampRadius));
                return;
        }
        _draft = Tool switch
        {
            Tool.Arrow => new ArrowAnnotation(p, Color, LineWidth),
            Tool.Box => new BoxAnnotation(p, Color, LineWidth),
            Tool.Line => new LineAnnotation(p, Color, LineWidth),
            Tool.Pen => StrokeAnnotation.Pen(p, Color, LineWidth, UiScale),
            Tool.Highlighter => StrokeAnnotation.Highlighter(p, Color, MarkerWidth),
            Tool.Pixelate => new PixelateAnnotation(_picture, p, BlockSize),
            _ => null,
        };
        _aim = BrushAt(p)?.DrawingAt(p);
        ShowDraft();
    }

    public void PointerMove(Point p, bool straight)
    {
        if (_held != null) { MoveHeld(p); return; }
        if (_draft == null)
        {
            if (Pointer != null) Pointer = p; // Esc dropped the drawing, and the button is still down
            return;
        }
        _draft.DragTo(p, straight);
        _aim = _aim?.DrawingAt(p);
        ShowDraft();
    }

    public void PointerUp(Point p, bool straight)
    {
        if (_held != null)
        {
            MoveHeld(p);
            _held = null;
            ShowDraft();
            return;
        }
        if (_draft is not { } draft) return;
        draft.DragTo(p, straight);
        CancelDraft();
        if (!draft.IsEmpty) Add(draft);
    }

    /// <summary>Drops what's being drawn, or puts the step being dragged back.</summary>
    public bool CancelDraft()
    {
        if (_held != null)
        {
            bool moved = _held != _heldBefore;
            _held = null;
            if (moved) Restore(_past.Pop()); else ShowDraft();
            return true;
        }
        if (_draft == null) return false;
        _draft = null;
        ShowDraft();
        return true;
    }

    private void Add(Annotation item)
    {
        Remember();
        _items.Add(item);
        ShowItems();
    }

    // ---- Undo ----

    private State Now => new([.. _items], _typedNext);

    /// <summary>Call this before changing the items.</summary>
    private void Remember()
    {
        _past.Push(Now);
        _future.Clear();
        _typed = null;
    }

    private void Restore(State state)
    {
        _items.Clear();
        _items.AddRange(state.Items);
        (_typedNext, _typed, _held) = (state.TypedNext, null, null);
        ShowItems();
    }

    public void Undo()
    {
        if (!_past.TryPop(out var state)) return;
        _future.Push(Now);
        Restore(state);
    }

    public void Redo()
    {
        if (!_future.TryPop(out var state)) return;
        _past.Push(Now);
        Restore(state);
    }

    private void ShowItems()
    {
        _layer.Show(_items);
        ShowDraft();
        Changed?.Invoke();
    }

    /// <summary>What's being drawn, or else the step or stamp that a click would place, or how thick the next line is.</summary>
    private void ShowDraft()
    {
        if (ShowsNextItem) _layer.ShowDraft(0.65, Tool == Tool.Step ? new StepAnnotation(Pointer!.Value, NextNumber, Color, StepRadius) : new StampAnnotation(Pointer!.Value, Stamp, StampRadius));
        else _layer.ShowDraft(1, _draft, Brush);
    }

    /// <summary>The crosshair at the mouse, around a dot as thick as the next line. Not outside the part that shows drawings.</summary>
    internal BrushTip? Brush => _draft == null ? Pointer is { } p ? BrushAt(p) : null : _aim is { } aim && Limits.Contains(aim.Center) ? aim : null;

    private BrushTip? BrushAt(Point p) => Tool switch
    {
        Tool.Arrow or Tool.Box or Tool.Line or Tool.Pen => new(p, LineWidth, Color, false, UiScale),
        Tool.Highlighter => new(p, MarkerWidth, Color, true, UiScale),
        _ => null,
    };

    // ---- Numbered steps and stamps ----

    /// <summary>The step or stamp under the mouse, or the one being dragged. Other tools draw over them instead.</summary>
    public PlacedAnnotation? PointedItem => _held ?? (Pointer is { } p ? ItemAt(p) : null);

    private StepAnnotation? PointedStep => PointedItem as StepAnnotation;

    /// <summary>True while the canvas draws the mouse pointer itself, as the next step or stamp, or the next line's thickness.</summary>
    public bool ReplacesCursor => ShowsNextItem || Brush != null;

    /// <summary>True while the next step or stamp follows the mouse.</summary>
    public bool ShowsNextItem => Tool is Tool.Step or Tool.Stamp && Pointer != null && PointedItem == null;

    /// <summary>The typed number, or else the first one that's free after the last step placed.</summary>
    internal int NextNumber
    {
        get
        {
            if (_typedNext is { } typed) return typed;
            var taken = _items.OfType<StepAnnotation>().Select(s => s.Number).ToList();
            int next = taken.LastOrDefault() + 1;
            while (taken.Contains(next)) next++;
            return next;
        }
    }

    /// <summary>With no tool, steps and stamps can be moved. With one of them, only that kind.</summary>
    private PlacedAnnotation? ItemAt(Point p) => Tool switch
    {
        Tool.None => _items.OfType<PlacedAnnotation>().LastOrDefault(s => s.Contains(p)),
        Tool.Step => _items.OfType<StepAnnotation>().LastOrDefault(s => s.Contains(p)),
        Tool.Stamp => _items.OfType<StampAnnotation>().LastOrDefault(s => s.Contains(p)),
        _ => null,
    };

    /// <summary>The part that shows drawings.</summary>
    private Rect Limits => Clip?.Bounds ?? new Rect(0, 0, _picture.Width, _picture.Height);

    private void MoveHeld(Point p)
    {
        var by = p - _heldAt;
        if (_held == _heldBefore)
        {
            if (by.Length < 3 * UiScale) return; // a click that slipped a little
            Remember();
        }
        var limits = Limits;
        var to = _heldBefore!.Center + by;
        var moved = _heldBefore.MovedTo(new(Math.Clamp(to.X, limits.Left, limits.Right), Math.Clamp(to.Y, limits.Top, limits.Bottom)));
        _items[_items.IndexOf(_held!)] = moved;
        _held = moved;
        ShowItems();
    }

    /// <summary>
    /// Removes the step or stamp under the mouse. The steps that count on from it move up, so 1 2 3 4 without the 2 is
    /// 1 2 3. Numbers after a gap stay as they are, because that gap was made on purpose.
    /// </summary>
    public bool EraseItem()
    {
        if (PointedItem is not { } item) return false;
        Remember();
        _held = null;
        _items.Remove(item);
        if (item is not StepAnnotation step) { ShowItems(); return true; }
        var taken = _items.OfType<StepAnnotation>().Select(s => s.Number).ToHashSet();
        int last = step.Number;
        if (!taken.Contains(last)) while (taken.Contains(last + 1)) last++;
        for (int i = 0; i < _items.Count; i++)
            if (_items[i] is StepAnnotation s && s.Number > step.Number && s.Number <= last) _items[i] = s.Renumbered(s.Number - 1);
        ShowItems();
        return true;
    }

    /// <summary>
    /// Changes the number under the mouse, or else the next one. Digits typed quickly make one number. With stamps,
    /// picks one of them.
    /// </summary>
    public bool TypeDigit(int digit)
    {
        if (Tool == Tool.Stamp)
        {
            if (digit >= 1 && digit <= StampAnnotation.All.Count) Stamp = StampAnnotation.All[digit - 1].Stamp;
            return true;
        }
        var step = PointedStep;
        if (step == null && Tool != Tool.Step) return false;
        if (_held != null) return true; // not halfway through a drag

        long time = Environment.TickCount64;
        var before = step;
        int number = digit;
        if (_typed is { } last && last.Now == step && last.Number < 100 && time - last.Time < 1000)
        {
            (before, number) = (last.Before, last.Number * 10 + digit);
            if (step != before) Restore(_past.Pop()); // "1" and then "2" is one change, to 12
        }

        var now = before;
        if (before == null) _typedNext = number;
        else if (before.Number != number)
        {
            now = before.Renumbered(number);
            Remember();
            _items[_items.IndexOf(before)] = now;
        }
        _typed = (before, now, number, time);
        ShowItems();
        return true;
    }

    // ---- Typing ----

    private void OpenEditor(Point p)
    {
        double lineHeight = TextSize * TextAnnotation.Face.FontFamily.LineSpacing;
        _editor = new TextBox
        {
            Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>" +
                "<ScrollViewer x:Name='PART_ContentHost' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/></ControlTemplate>"),
            FontFamily = TextAnnotation.Face.FontFamily,
            FontWeight = TextAnnotation.Face.Weight,
            AcceptsReturn = true,
            MinWidth = lineHeight * 1.5,
            FocusVisualStyle = null,
        };
        StyleEditor();
        _editorFrame = new Grid();
        _editorFrame.Children.Add(new Rectangle
        {
            Stroke = Theme.Accent,
            StrokeThickness = UiScale,
            StrokeDashArray = [4, 3],
            Margin = new(-4 * UiScale, -2 * UiScale, -4 * UiScale, -2 * UiScale),
        });
        _editorFrame.Children.Add(_editor);
        SetLeft(_editorFrame, Math.Round(p.X));
        SetTop(_editorFrame, Math.Round(p.Y - lineHeight / 2));
        Children.Add(_editorFrame);
        UpdateLayout();
        _editor.Focus();
        Keyboard.Focus(_editor);
        Changed?.Invoke();
    }

    private void StyleEditor()
    {
        if (_editor == null) return;
        var brush = new SolidColorBrush(Color);
        _editor.Foreground = _editor.CaretBrush = brush;
        _editor.FontSize = TextSize;
    }

    /// <summary>Turns what was typed into an annotation. Does nothing when no text box is open.</summary>
    public void CommitText()
    {
        if (_editor is not { } editor) return;
        UpdateLayout();
        // Where the box really put its first letter, so the text doesn't jump when it's committed.
        var first = editor.GetRectFromCharacterIndex(0);
        var origin = editor.TranslatePoint(first.IsEmpty ? new Point() : first.TopLeft, this);
        var text = new TextAnnotation(origin, editor.Text.ReplaceLineEndings("\n").TrimEnd(), Color, editor.FontSize);

        Children.Remove(_editorFrame);
        (_editor, _editorFrame) = (null, null);
        if (text.IsEmpty) Changed?.Invoke(); else Add(text);
        TextClosed?.Invoke();
    }

    internal void TypeForTest(string text)
    {
        _editor!.Text = text;
        _editor.CaretBrush = Brushes.Transparent; // it blinks, and tests compare pixels
    }

    /// <summary>Keeps one visual per annotation, so adding one doesn't redraw the rest.</summary>
    private sealed class Layer : FrameworkElement
    {
        private readonly VisualCollection _visuals;
        private readonly DrawingVisual _draft = new();
        private readonly List<Annotation?> _shown = [];

        public Layer()
        {
            _visuals = new(this) { _draft }; // first, because setting a property asks for the children
            IsHitTestVisible = false;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale); // the same as in the saved file
        }

        public void ShowDraft(double opacity, params Annotation?[] drafts)
        {
            _draft.Opacity = opacity;
            using var dc = _draft.RenderOpen();
            foreach (var draft in drafts) draft?.Draw(dc);
        }

        /// <summary>Redraws only what's different from the last time.</summary>
        public void Show(IReadOnlyList<Annotation> items)
        {
            while (_shown.Count > items.Count)
            {
                _shown.RemoveAt(_shown.Count - 1);
                _visuals.RemoveAt(_visuals.Count - 2);
            }
            for (int i = 0; i < items.Count; i++)
            {
                if (i == _shown.Count)
                {
                    _shown.Add(null);
                    _visuals.Insert(i, new DrawingVisual()); // below the draft
                }
                if (_shown[i] == items[i]) continue;
                _shown[i] = items[i];
                using var dc = ((DrawingVisual)_visuals[i]).RenderOpen();
                items[i].Draw(dc);
            }
        }

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];
    }
}
