using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>A key with modifiers, like Win+Shift+Z.</summary>
public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public static readonly Hotkey None = new(ModifierKeys.None, Key.None);

    public bool IsNone => Key == Key.None;

    /// <summary>Keys that do nothing on their own, so they can be a hotkey without a modifier.</summary>
    public bool IsAllowed => !IsNone && (Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)
        || Key is Key.PrintScreen or Key.Pause or Key.Scroll or (>= Key.F1 and <= Key.F24));

    /// <summary>For the screen: "Win + Shift + Z".</summary>
    public string Display => IsNone ? "None" : string.Join(" + ", Parts(KeyName(Key)));

    /// <summary>
    /// When this is the hotkey of the first screen, the hotkeys of all of them: the same modifiers with 1, 2, 3 and so on.
    /// Never more than 9.
    /// </summary>
    public IEnumerable<Hotkey> Numbered(int count)
    {
        var modifiers = Modifiers;
        return IsNone ? [] : Enumerable.Range(1, Math.Clamp(count, 1, 9)).Select(n => new Hotkey(modifiers, Key.D0 + n));
    }

    /// <summary>For the screen, when <see cref="Numbered"/>: "Ctrl + Alt + 1 to 3".</summary>
    public string NumberedDisplay(int count) => IsNone ? Display : string.Join(" + ", Parts(Math.Clamp(count, 1, 9) switch { 1 => "1", 2 => "1 or 2", int n => $"1 to {n}" }));

    /// <summary>For the settings file: "Win+Shift+Z".</summary>
    public override string ToString() => IsNone ? "" : string.Join('+', Parts(Key == Key.PrintScreen ? "PrintScreen" : Key.ToString()));

    private List<string> Parts(string key)
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key);
        return parts;
    }

    /// <summary>Reads what <see cref="ToString"/> wrote. Anything else is no hotkey.</summary>
    public static Hotkey Parse(string? text)
    {
        var modifiers = ModifierKeys.None;
        var key = Key.None;
        foreach (string part in (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "win": modifiers |= ModifierKeys.Windows; break;
                case "ctrl": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                default:
                    if (!Enum.TryParse(part, true, out key)) return None;
                    break;
            }
        }
        return key == Key.None ? None : new(modifiers, key);
    }

    private static string KeyName(Key key) => key switch
    {
        Key.PrintScreen => "PrtScn",
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.OemTilde => "`", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]",
        Key.OemPipe => "\\", Key.OemSemicolon => ";", Key.OemQuotes => "'", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/",
        Key.Return => "Enter", Key.Next => "Page Down", Key.Prior => "Page Up", Key.Scroll => "Scroll Lock",
        _ => key.ToString(),
    };
}

/// <summary>
/// Global hotkeys. One that another app is holding is tried again every two seconds, so it starts
/// working by itself the moment that app closes.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private sealed class Binding(int id, Hotkey keys, Action run)
    {
        public int Id => id;
        public Hotkey Keys => keys;
        public Action Run => run;
        public bool Active { get; set; }
    }

    private readonly HwndSource _window;
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(2) };
    private List<Binding> _bindings = [];
    private bool _paused;

    public HotkeyManager(HwndSource window)
    {
        _window = window;
        _window.AddHook(WndProc);
        _retry.Tick += (_, _) => Register();
    }

    /// <summary>Raised when a hotkey starts or stops working.</summary>
    public event Action? Changed;

    public void Set(IEnumerable<(Hotkey Keys, Action Run)> hotkeys)
    {
        Unregister();
        _bindings = [.. hotkeys.Where(h => !h.Keys.IsNone).DistinctBy(h => h.Keys).Select((h, i) => new Binding(i + 1, h.Keys, h.Run))];
        Register();
    }

    /// <summary>False when another app has taken it.</summary>
    public bool IsActive(Hotkey keys) => _bindings.Any(b => b.Keys == keys && b.Active);

    /// <summary>Lets go of all hotkeys, so Settings can see the keys being pressed.</summary>
    public void Pause(bool paused)
    {
        _paused = paused;
        if (paused) Unregister(); else Register();
    }

    private void Register()
    {
        if (_paused) return;
        bool changed = false;
        foreach (var binding in _bindings.Where(b => !b.Active))
        {
            // WPF's ModifierKeys values are the same as the Windows ones.
            binding.Active = Native.RegisterHotKey(_window.Handle, binding.Id, (uint)binding.Keys.Modifiers | Native.MOD_NOREPEAT, (uint)KeyInterop.VirtualKeyFromKey(binding.Keys.Key));
            changed |= binding.Active;
        }
        _retry.IsEnabled = _bindings.Any(b => !b.Active);
        if (changed || _retry.IsEnabled) Changed?.Invoke();
    }

    private void Unregister()
    {
        _retry.Stop();
        foreach (var binding in _bindings.Where(b => b.Active))
        {
            Native.UnregisterHotKey(_window.Handle, binding.Id);
            binding.Active = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != Native.WM_HOTKEY || _bindings.FirstOrDefault(b => b.Id == (int)w) is not { } binding) return 0; // not ours, like Esc
        binding.Run();
        handled = true;
        return 0;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(WndProc);
    }
}
