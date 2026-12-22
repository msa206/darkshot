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

    private enum Edit { Resize, Nudge }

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
    private TextAnnotation? _retyped; // the text that's being changed in the text box
    private Ink _textInk;
    private Color _ink, _marker = Color.FromRgb(0xFF, 0xE0, 0x00);

    private Annotation? _held, _heldBefore; // the drawing being dragged, the way it is now and the way it was
    private Point _heldAt;
    private int? _handle; // the point of it being dragged, or null when all of it moves
    private (Annotation Item, Edit Edit)? _lastEdit; // a few of the same small changes in a row are one undo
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
            Selected = null;
            ShowDraft();
            Changed?.Invoke();
        }
    }

    /// <summary>The drawing that the color, the size and the Delete key are for. Only while no tool is on.</summary>
    public Annotation? Selected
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

    /// <summary>What the next drawing gets. The highlighter remembers its own color, because red ink and yellow marker is what people want.</summary>
    private Ink NextInk => new(Tool == Tool.Highlighter ? _marker : _ink, _size, UiScale);

    /// <summary>The color and size the toolbar shows: of the text being changed, the selected drawing, or else the next one.</summary>
    private Ink ShownInk => _retyped != null ? _textInk : Selected?.Ink is { } ink ? Selected.HasColor ? ink : ink with { Color = _ink } : NextInk;

    public Color Color
    {
        get => ShownInk.Color;
        set
        {
            if (_retyped != null) StyleEditor(_textInk with { Color = value });
            else if (Selected is { HasColor: true, Ink: { } ink }) Change(Selected, Selected.With(ink with { Color = value }));
            else
            {
                if (Tool == Tool.Highlighter) _marker = value; else _ink = value;
                StyleEditor(NextInk);
            }
            ShowDraft();
            Changed?.Invoke();
        }
    }

    public int Size
    {
        get => ShownInk.Size;
        set
        {
            value = Math.Clamp(value, MinSize, MaxSize);
            if (Size == value) return;
            if (_retyped != null) StyleEditor(_textInk with { Size = value });
            else if (Selected is { Ink: { } ink }) Change(Selected, Selected.With(ink with { Size = value }), Edit.Resize);
            else
            {
                _size = value;
                StyleEditor(NextInk);
            }
            ShowDraft();
            Changed?.Invoke();
        }
    }
    private int _size = 4;

    /// <summary>False when the scroll wheel has nothing to change: the blocks of the pixelate tool have one size.</summary>
    public bool HasSize => Selected != null ? Selected.Ink != null : Tool != Tool.Pixelate;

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

    /// <summary>Starts with the drawings of a picture that was finished before.</summary>
    public void Load(IEnumerable<Annotation> items)
    {
        _items.Clear();
        _items.AddRange(items.Select(i => i is PixelateAnnotation blocks ? blocks.On(_picture) : i));
        ShowItems();
    }

    /// <param name="clicks">2 for the second press of a double-click, which opens a text to change it.</param>
    public void PointerDown(Point p, int clicks = 1)
    {
        if (IsTyping) { CommitText(); return; } // the first click outside only finishes the text
        int? handle = HandleAt(p);
        var item = handle != null ? Selected : ItemAt(p);
        if (Tool == Tool.None) Selected = item;
        if (item is TextAnnotation text && clicks == 2) { OpenEditor(text); return; }
        if (item != null)
        {
            (_held, _heldBefore, _heldAt, _handle) = (item, item, p, handle);
            ShowDraft();
            return;
        }

        switch (Tool)
        {
            case Tool.Text: OpenEditor(p); return;
            case Tool.Step:
                Remember();
                _items.Add(new StepAnnotation(p, NextNumber, NextInk));
                _typedNext = null;
                ShowItems();
                return;
            case Tool.Stamp:
                Add(new StampAnnotation(p, Stamp, NextInk));
                return;
        }
        _draft = Tool switch
        {
            Tool.Arrow => new ArrowAnnotation(p, p, NextInk),
            Tool.Box => new BoxAnnotation(p, p, NextInk),
            Tool.Line => new LineAnnotation(p, p, NextInk),
            Tool.Pen => StrokeAnnotation.Pen(p, NextInk),
            Tool.Highlighter => StrokeAnnotation.Highlighter(p, NextInk),
            Tool.Pixelate => new PixelateAnnotation(_picture, p, p, BlockSize),
            _ => null,
        };
        _aim = BrushAt(p)?.DrawingAt(p);
        ShowDraft();
    }

    public void PointerMove(Point p, bool straight)
    {
        if (_held != null) { MoveHeld(p, straight); return; }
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
        if (_held is { } held)
        {
            MoveHeld(p, straight);
            bool moved = _held != _heldBefore;
            _held = null;
            if (!moved && Tool == Tool.Text) OpenEditor((TextAnnotation)held); else ShowDraft();
            return;
        }
        if (_draft is not { } draft) return;
        draft.DragTo(p, straight);
        CancelDraft();
        if (!draft.IsEmpty) Add(draft);
    }

    /// <summary>Drops what's being drawn, or puts the drawing being dragged back.</summary>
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
        (_typed, _lastEdit) = (null, null);
    }

    private void Restore(State state)
    {
        // What was selected stays selected, the way it was then. When something was added or erased, it may be gone.
        int selected = Selected != null && _items.Count == state.Items.Length ? _items.IndexOf(Selected) : -1;
        _items.Clear();
        _items.AddRange(state.Items);
        (_typedNext, _typed, _held, _lastEdit) = (state.TypedNext, null, null, null);
        Selected = selected >= 0 ? _items[selected] : null;
        ShowItems();
    }

    /// <summary>Puts a changed drawing in the place of the old one.</summary>
    /// <param name="edit">When the last change was the same kind of small step, undo takes them back together.</param>
    private void Change(Annotation item, Annotation changed, Edit? edit = null)
    {
        if (edit == null || _lastEdit != (item, edit.Value)) Remember();
        _items[_items.IndexOf(item)] = changed;
        if (Selected == item) Selected = changed;
        if (edit is { } kind) _lastEdit = (changed, kind);
        ShowItems();
    }

    public void Undo()
    {
        if (_retyped != null) CommitText();
        if (!_past.TryPop(out var state)) return;
        _future.Push(Now);
        Restore(state);
    }

    public void Redo()
    {
        if (_retyped != null) CommitText();
        if (!_future.TryPop(out var state)) return;
        _past.Push(Now);
        Restore(state);
    }

    private void ShowItems()
    {
        _layer.Show([.. _items.Where(i => i != _retyped)]);
        ShowDraft();
        Changed?.Invoke();
    }

    /// <summary>What's being drawn, or else the step or stamp that a click would place, how thick the next line is, or what's selected.</summary>
    private void ShowDraft()
    {
        if (ShowsNextItem) _layer.ShowDraft(0.65, Tool == Tool.Step ? new StepAnnotation(Pointer!.Value, NextNumber, NextInk) : new StampAnnotation(Pointer!.Value, Stamp, NextInk));
        else _layer.ShowDraft(1, _draft, Brush, Selected != null && _retyped == null ? new SelectionMarks(Selected, UiScale) : null);
    }

    /// <summary>The crosshair at the mouse, around a dot as thick as the next line. Not outside the part that shows drawings.</summary>
    internal BrushTip? Brush => _draft == null ? Pointer is { } p ? BrushAt(p) : null : _aim is { } aim && Limits.Contains(aim.Center) ? aim : null;

    private BrushTip? BrushAt(Point p) => Tool switch
    {
        Tool.Arrow or Tool.Box or Tool.Line or Tool.Pen => new(p, NextInk.Line, Color, false, UiScale),
        Tool.Highlighter => new(p, NextInk.Marker, Color, true, UiScale),
        _ => null,
    };

    // ---- Changing what's drawn ----

    /// <summary>The drawing under the mouse, or the one being dragged. The tools that draw lines go over them instead.</summary>
    public Annotation? PointedItem => _held ?? (Pointer is { } p && !IsTyping ? HandleAt(p) != null ? Selected : ItemAt(p) : null);

    private StepAnnotation? PointedStep => PointedItem as StepAnnotation;

    /// <summary>The mouse cursor for what's under the mouse, or null when nothing is.</summary>
    public Cursor? PointedCursor
    {
        get
        {
            if (PointedItem is not { } item) return null;
            int? handle = _held != null ? _handle : HandleAt(Pointer!.Value);
            if (handle is { } i) return Selection.CursorFor(item.Handles[i].Grip);
            bool isMoving = _held != null && _held != _heldBefore;
            return Tool == Tool.Text && !isMoving ? Cursors.IBeam : Cursors.Hand; // a click changes the text
        }
    }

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

    /// <summary>With no tool, everything can be changed. With steps, stamps or text, only that kind.</summary>
    private Annotation? ItemAt(Point p)
    {
        IEnumerable<Annotation> items = Tool switch
        {
            Tool.None => _items,
            Tool.Step => _items.OfType<StepAnnotation>(),
            Tool.Stamp => _items.OfType<StampAnnotation>(),
            Tool.Text => _items.OfType<TextAnnotation>(),
            _ => [],
        };
        return items.LastOrDefault(i => i.Contains(p, 5 * UiScale));
    }

    /// <summary>The point of the selected drawing that a press would drag.</summary>
    private int? HandleAt(Point p)
    {
        if (Selected is not { } item) return null;
        double reach = Math.Min(8 * UiScale, Math.Max(item.Bounds.Width, item.Bounds.Height) / 4); // leaves room to grab a small one in between
        var near = item.Handles.Select((h, i) => ((h.At - p).Length, Index: i)).Where(h => h.Length <= reach).ToList();
        return near.Count == 0 ? null : near.Min().Index;
    }

    /// <summary>The part that shows drawings.</summary>
    private Rect Limits => Clip?.Bounds ?? new Rect(0, 0, _picture.Width, _picture.Height);

    private void MoveHeld(Point p, bool straight)
    {
        var by = p - _heldAt;
        if (_held == _heldBefore && by.Length < 3 * UiScale) return; // a click that slipped a little
        var moved = _handle is { } handle
            ? _heldBefore!.Reshaped(handle, _heldBefore.Handles[handle].At + by, straight)
            : _heldBefore!.MovedBy(KeepInside(_heldBefore, by));
        if (moved.IsEmpty) return; // squeezed to nothing
        if (_held == _heldBefore) Remember();
        _items[_items.IndexOf(_held!)] = moved;
        if (Selected == _held) Selected = moved;
        _held = moved;
        ShowItems();
    }

    /// <summary>The middle can't leave the part that shows drawings, or there would be nothing left to grab.</summary>
    private Vector KeepInside(Annotation item, Vector by)
    {
        Rect limits = Limits, bounds = item.Bounds;
        double x = bounds.X + bounds.Width / 2, y = bounds.Y + bounds.Height / 2;
        return new(
            Math.Clamp(by.X, Math.Min(0, limits.Left - x), Math.Max(0, limits.Right - x)),
            Math.Clamp(by.Y, Math.Min(0, limits.Top - y), Math.Max(0, limits.Bottom - y)));
    }

    /// <summary>Moves the selected drawing by a few pixels.</summary>
    public bool Nudge(int dx, int dy)
    {
        if (Selected is not { } item || _held != null) return false;
        var by = KeepInside(item, new(dx, dy));
        if (by.Length > 0) Change(item, item.MovedBy(by), Edit.Nudge);
        return true;
    }

    /// <summary>
    /// Removes the drawing under the mouse. The steps that count on from a step move up, so 1 2 3 4 without the 2 is
    /// 1 2 3. Numbers after a gap stay as they are, because that gap was made on purpose.
    /// </summary>
    /// <param name="orSelected">When there's nothing under the mouse, remove the selected one.</param>
    public bool EraseItem(bool orSelected = false)
    {
        if ((PointedItem ?? (orSelected ? Selected : null)) is not { } item) return false;
        Remember();
        _held = null;
        _items.Remove(item);
        if (Selected == item) Selected = null;
        if (item is not StepAnnotation step) { ShowItems(); return true; }
        var taken = _items.OfType<StepAnnotation>().Select(s => s.Number).ToHashSet();
        int last = step.Number;
        if (!taken.Contains(last)) while (taken.Contains(last + 1)) last++;
        for (int i = 0; i < _items.Count; i++)
            if (_items[i] is StepAnnotation s && s.Number > step.Number && s.Number <= last)
            {
                _items[i] = s.Renumbered(s.Number - 1);
                if (Selected == s) Selected = _items[i];
            }
        ShowItems();
        return true;
    }

    // ---- Numbered steps and stamps ----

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
            Change(before, now);
        }
        _typed = (before, now, number, time);
        ShowItems();
        return true;
    }

    // ---- Typing ----

    /// <summary>Opens a text that's already there, with its letters exactly where they were.</summary>
    private void OpenEditor(TextAnnotation text)
    {
        _retyped = text;
        OpenEditor(text.Origin, text.Ink!.Value, text.Text);
        var off = text.Origin - FirstLetter(_editor!);
        SetLeft(_editorFrame, GetLeft(_editorFrame) + off.X);
        SetTop(_editorFrame, GetTop(_editorFrame) + off.Y);
        _editor!.CaretIndex = text.Text.Length;
        ShowItems(); // without the old one
    }

    private void OpenEditor(Point p)
    {
        double lineHeight = NextInk.Text * TextAnnotation.Face.FontFamily.LineSpacing;
        OpenEditor(new(Math.Round(p.X), Math.Round(p.Y - lineHeight / 2)), NextInk, "");
        Changed?.Invoke();
    }

    private void OpenEditor(Point topLeft, Ink ink, string text)
    {
        _editor = new TextBox
        {
            Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>" +
                "<ScrollViewer x:Name='PART_ContentHost' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/></ControlTemplate>"),
            FontFamily = TextAnnotation.Face.FontFamily,
            FontWeight = TextAnnotation.Face.Weight,
            AcceptsReturn = true,
            MinWidth = ink.Text * TextAnnotation.Face.FontFamily.LineSpacing * 1.5,
            FocusVisualStyle = null,
            Text = text,
        };
        StyleEditor(ink);
        _editorFrame = new Grid();
        _editorFrame.Children.Add(new Rectangle
        {
            Stroke = Theme.Accent,
            StrokeThickness = UiScale,
            StrokeDashArray = [4, 3],
            Margin = new(-4 * UiScale, -2 * UiScale, -4 * UiScale, -2 * UiScale),
        });
        _editorFrame.Children.Add(_editor);
        SetLeft(_editorFrame, topLeft.X);
        SetTop(_editorFrame, topLeft.Y);
        Children.Add(_editorFrame);
        UpdateLayout();
        _editor.Focus();
        Keyboard.Focus(_editor);
    }

    private void StyleEditor(Ink ink)
    {
        if (_editor == null) return;
        _textInk = ink;
        var brush = new SolidColorBrush(ink.Color);
        _editor.Foreground = _editor.CaretBrush = brush;
        _editor.FontSize = ink.Text;
    }

    /// <summary>Where the box really puts its first letter, so the text doesn't jump when it's opened or committed.</summary>
    private Point FirstLetter(TextBox editor)
    {
        UpdateLayout();
        var first = editor.GetRectFromCharacterIndex(0);
        return editor.TranslatePoint(first.IsEmpty ? new Point() : first.TopLeft, this);
    }

    /// <summary>Turns what was typed into an annotation. Does nothing when no text box is open.</summary>
    public void CommitText()
    {
        if (_editor is not { } editor) return;
        var old = _retyped;
        var text = new TextAnnotation(old?.Origin ?? FirstLetter(editor), editor.Text.ReplaceLineEndings("\n").TrimEnd(), _textInk);

        Children.Remove(_editorFrame);
        (_editor, _editorFrame, _retyped) = (null, null, null);
        if (old == null) { if (text.IsEmpty) Changed?.Invoke(); else Add(text); }
        else if (text.IsEmpty)
        {
            Remember();
            _items.Remove(old);
            if (Selected == old) Selected = null;
            ShowItems();
        }
        else if (text.Text != old.Text || text.Ink != old.Ink) Change(old, text);
        else ShowItems();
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

        public void ShowDraft(double opacity, params Drawable?[] drafts)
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
