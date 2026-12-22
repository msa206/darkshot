using System.Windows.Controls;
using System.Windows.Input;

namespace Darkshot;

/// <summary>The keys that work the same in the overlay and in the scrolling capture editor.</summary>
internal static class Shortcuts
{
    private const ModifierKeys None = ModifierKeys.None, Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift;

    public static OverlayAction? ActionFor(Key key, ModifierKeys mods) => (key, mods) switch
    {
        (Key.Enter, None) or (Key.C, Ctrl) => OverlayAction.Copy,
        (Key.C, Ctrl | Shift) => OverlayAction.CopyPath,
        (Key.S, Ctrl) => OverlayAction.Save,
        (Key.G, None) => OverlayAction.GrabText,
        _ => null,
    };

    /// <summary>Undo, redo, the one-letter tool keys, and the keys for what's already drawn.</summary>
    public static bool Edit(Key key, ModifierKeys mods, ToolStrip tools, AnnotationCanvas canvas, bool isRepeat)
    {
        switch (key, mods)
        {
            case (Key.Z, Ctrl): canvas.Undo(); return true;
            case (Key.Y, Ctrl) or (Key.Z, Ctrl | Shift): canvas.Redo(); return true;
        }
        if (mods != None) return false;
        if (key is Key.Delete or Key.Back) return canvas.EraseItem(orSelected: true);
        int digit = key is >= Key.D0 and <= Key.D9 ? key - Key.D0 : key is >= Key.NumPad0 and <= Key.NumPad9 ? key - Key.NumPad0 : -1;
        if (digit >= 0) return isRepeat || canvas.TypeDigit(digit);
        foreach (var tool in ToolStrip.Tools)
            if (tool.Key == key) { tools.Toggle(tool.Tool); return true; }
        return false;
    }

    /// <summary>
    /// A focused text box gets every key, except the ones that mean "done typing": Esc, Ctrl+Enter, and
    /// Ctrl+C or Ctrl+S when no text is selected.
    /// </summary>
    /// <returns>True when the key is taken care of and shouldn't do anything else.</returns>
    public static bool HandleTyping(KeyEventArgs e, AnnotationCanvas canvas)
    {
        if (Keyboard.FocusedElement is not TextBox { IsVisible: true } box) return false;
        if (!canvas.IsTyping) return true; // the hex color box
        bool ctrl = Keyboard.Modifiers.HasFlag(Ctrl);
        bool done = e.Key == Key.Escape || ctrl && e.Key == Key.Enter;
        bool output = ctrl && (e.Key is Key.C or Key.S) && box.SelectionLength == 0;
        if (!done && !output) return true;
        canvas.CommitText();
        e.Handled = done;
        return done;
    }
}
