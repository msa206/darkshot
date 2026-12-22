using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Darkshot;

/// <summary>A button that shows a hotkey. Click it and press the new keys to change it, or Backspace to clear it.</summary>
public sealed class HotkeyBox : Button
{
    private readonly Native.HookProc _hookProc; // kept in a field, or the garbage collector takes it while Windows still calls it
    private IntPtr _hook;
    private ModifierKeys _held;

    public HotkeyBox()
    {
        _hookProc = OnKey;
        SetResourceReference(StyleProperty, typeof(Button)); // a subclass doesn't get the button style by itself
        MinWidth = 124;
        Padding = new(10, 5, 10, 6);
        Click += (_, _) => { if (IsRecording) Stop(); else Start(); };
        LostKeyboardFocus += (_, _) => Stop();
        Unloaded += (_, _) => Stop();
    }

    public event Action<Hotkey>? Changed;

    /// <summary>True when it starts listening and false when it stops.</summary>
    public event Action<bool>? Recording;

    /// <summary>Emptied because another box took the same keys.</summary>
    public event Action? Cleared;

    public bool IsRecording => _hook != 0;

    public void Clear()
    {
        Value = Hotkey.None;
        Cleared?.Invoke();
    }

    public Hotkey Value
    {
        get;
        set { field = value; Refresh(); }
    } = Hotkey.None;

    /// <summary>
    /// Above 0 for the box of the screens: it takes a number key, and stands for that many hotkeys, the same keys with 1, 2, 3 and so on.
    /// </summary>
    public int Numbers
    {
        get;
        set { field = value; Refresh(); }
    }

    /// <summary>Every hotkey this box stands for.</summary>
    public IEnumerable<Hotkey> Hotkeys => Numbers > 0 ? Value.Numbered(Numbers) : Value.IsNone ? [] : [Value];

    private void Refresh(string? prompt = null)
    {
        Content = prompt ?? (IsRecording ? "Press keys" : Numbers > 0 ? Value.NumberedDisplay(Numbers) : Value.Display);
        Foreground = IsRecording ? Theme.Accent : Value.IsNone ? Theme.Muted : Theme.Text;
        BorderBrush = IsRecording ? Theme.Accent : Theme.Line;
    }

    private void Start()
    {
        Focus();
        _held = ModifierKeys.None;
        Recording?.Invoke(true);
        // A hook, because PrtScn and the Windows key never reach a window as normal key presses.
        _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _hookProc, Native.GetModuleHandle(null), 0);
        Refresh();
    }

    private void Stop()
    {
        if (!IsRecording) return;
        Native.UnhookWindowsHookEx(_hook);
        _hook = 0;
        Refresh();
        Recording?.Invoke(false);
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code < 0) return Native.CallNextHookEx(_hook, code, message, data);
        var info = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(data);
        bool down = message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
        Dispatcher.BeginInvoke(() => Press(KeyInterop.KeyFromVirtualKey((int)info.vkCode), down));
        return 1; // nothing else gets the keys while recording
    }

    internal void Press(Key key, bool down)
    {
        var modifier = key switch
        {
            Key.LeftCtrl or Key.RightCtrl => ModifierKeys.Control,
            Key.LeftShift or Key.RightShift => ModifierKeys.Shift,
            Key.LeftAlt or Key.RightAlt => ModifierKeys.Alt,
            Key.LWin or Key.RWin => ModifierKeys.Windows,
            _ => ModifierKeys.None,
        };
        if (modifier != ModifierKeys.None)
        {
            _held = down ? _held | modifier : _held & ~modifier;
            return;
        }
        if (!down || key == Key.None) return;

        if (_held == ModifierKeys.None && key == Key.Escape) { Stop(); return; }
        bool clear = _held == ModifierKeys.None && (key is Key.Back or Key.Delete);
        var pressed = clear ? Hotkey.None : new Hotkey(_held, key);
        if (!clear && Numbers > 0)
        {
            if (key is not ((>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9))) { Refresh("Press a number too"); return; }
            pressed = pressed with { Key = Key.D1 }; // any number will do: it's kept as the one for the first screen
        }
        if (!clear && !pressed.IsAllowed) { Refresh("Add Ctrl, Alt or Win"); return; }
        Value = pressed;
        Stop();
        Changed?.Invoke(pressed);
    }
}
