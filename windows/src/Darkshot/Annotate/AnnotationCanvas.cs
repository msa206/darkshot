using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Darkshot;

public enum Tool { None, Arrow, Box, Line, Pen, Highlighter, Text, Step, Pixelate }

/// <summary>The drawing surface that sits on top of a picture. One unit is one picture pixel.</summary>
public sealed class AnnotationCanvas : Canvas
{
    public const int MinSize = 1, MaxSize = 20;

    private readonly PixelBuffer _picture;
    private readonly List<Annotation> _items = [];
    private readonly Stack<Annotation> _undone = new();
    private readonly Layer _layer = new();
    private Annotation? _draft;
    private Grid? _editorFrame;
    private TextBox? _editor;
    private Color _ink, _marker = Color.FromRgb(0xFF, 0xE0, 0x00);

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
    public bool CanUndo => _items.Count > 0;
    public bool CanRedo => _undone.Count > 0;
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
            Changed?.Invoke();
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
            Changed?.Invoke();
        }
    } = 4;

    private double LineWidth => Size * UiScale;
    private double MarkerWidth => (Size * 4 + 4) * UiScale;
    private double TextSize => (10 + Size * 2.5) * UiScale;
    private double StepRadius => (8 + Size * 1.5) * UiScale;
    private int BlockSize => (int)Math.Round((6 + Size * 2) * UiScale);

    public void PointerDown(Point p)
    {
        if (IsTyping) { CommitText(); return; } // the first click outside only finishes the text

        switch (Tool)
        {
            case Tool.Text: OpenEditor(p); return;
            case Tool.Step: Add(new StepAnnotation(p, _items.OfType<StepAnnotation>().Count() + 1, Color, StepRadius)); return;
        }
        _draft = Tool switch
        {
            Tool.Arrow => new ArrowAnnotation(p, Color, LineWidth),
            Tool.Box => new BoxAnnotation(p, Color, LineWidth),
            Tool.Line => new LineAnnotation(p, Color, LineWidth),
            Tool.Pen => StrokeAnnotation.Pen(p, Color, LineWidth),
            Tool.Highlighter => StrokeAnnotation.Highlighter(p, Color, MarkerWidth),
            Tool.Pixelate => new PixelateAnnotation(_picture, p, BlockSize),
            _ => null,
        };
        _layer.Draft = _draft;
    }

    public void PointerMove(Point p, bool straight)
    {
        if (_draft == null) return;
        _draft.DragTo(p, straight);
        _layer.Draft = _draft;
    }

    public void PointerUp(Point p, bool straight)
    {
        if (_draft is not { } draft) return;
        draft.DragTo(p, straight);
        CancelDraft();
        if (!draft.IsEmpty) Add(draft);
    }

    public bool CancelDraft()
    {
        if (_draft == null) return false;
        _draft = null;
        _layer.Draft = null;
        return true;
    }

    private void Add(Annotation item)
    {
        _items.Add(item);
        _undone.Clear();
        _layer.Push(item);
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_items.Count == 0) return;
        _undone.Push(_items[^1]);
        _items.RemoveAt(_items.Count - 1);
        _layer.Pop();
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (!_undone.TryPop(out var item)) return;
        _items.Add(item);
        _layer.Push(item);
        Changed?.Invoke();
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

        public Layer()
        {
            _visuals = new(this) { _draft }; // first, because setting a property asks for the children
            IsHitTestVisible = false;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale); // the same as in the saved file
        }

        public Annotation? Draft
        {
            set
            {
                using var dc = _draft.RenderOpen();
                value?.Draw(dc);
            }
        }

        public void Push(Annotation item)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) item.Draw(dc);
            _visuals.Insert(_visuals.Count - 1, visual); // below the draft
        }

        public void Pop() => _visuals.RemoveAt(_visuals.Count - 2);

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];
    }
}
