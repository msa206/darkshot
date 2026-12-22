using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>Starts in the tray and connects the hotkeys, the menu and the settings to the capturer.</summary>
public partial class App : Application
{
    private const string HostTitle = "DarkshotHost";
    private const int CommandMessage = Native.WM_APP + 2, EscHotkeyId = 1000, EnterHotkeyId = 1001;

    /// <summary>What a second "Darkshot.exe --something" asks the running one to do. The order is the message number.</summary>
    private static readonly string[] Commands = ["--settings", "--screenshot", "--text", "--color", "--ruler", "--quit", "--reopen", "--gif"];

    private Settings _settings = new();
    private HwndSource? _host;
    private HotkeyManager? _hotkeys;
    private Tray? _tray;
    private Capturer? _capturer;
    private SettingsWindow? _settingsWindow;
    private int _screens;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // One at a time, so that two quick double-clicks don't start two copies.
        using var starting = new Mutex(false, @"Local\Darkshot.Starting");
        bool mine;
        try { mine = starting.WaitOne(5000); }
        catch (AbandonedMutexException) { mine = true; }
        try { Start(e.Args); }
        catch (Exception x) // without this it would keep running with no icon and no hotkeys
        {
            Log.Write(x);
            MessageBox.Show($"Darkshot couldn't start.\n\n{x.Message}", "Darkshot", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
        finally { if (mine) starting.ReleaseMutex(); }
    }

    private void Start(string[] args)
    {
        int command = Array.IndexOf(Commands, args.FirstOrDefault());
        IntPtr running = Native.FindWindow(null, HostTitle);
        if (running != 0)
        {
            if (!args.Contains("--background"))
            {
                _ = Native.GetWindowThreadProcessId(running, out uint pid);
                Native.AllowSetForegroundWindow(pid);
                Native.PostMessage(running, CommandMessage, Math.Max(0, command), 0);
            }
            Shutdown();
            return;
        }
        if (Commands.ElementAtOrDefault(command) == "--quit") { Shutdown(); return; }

        DispatcherUnhandledException += (_, problem) =>
        {
            _capturer?.Abort(); // first of all, uncover the screen
            Log.Write(problem.Exception);
            Toast.Show("Darkshot ran into a problem", problem.Exception.Message, problem: true);
            problem.Handled = true;
        };

        (_settings, bool firstRun) = Settings.Load();
        if (firstRun) _settings.Save();
        Autostart.Apply(_settings.StartWithWindows);

        // Receives hotkeys, tray clicks and commands. It counts as visible but sits far off screen: Windows won't bring
        // a hidden window to the front, and that's what closes the hidden-icons popup and makes the tray menu work.
        _host = new HwndSource(new HwndSourceParameters(HostTitle)
        {
            WindowStyle = Native.WS_POPUP | Native.WS_VISIBLE, ExtendedWindowStyle = Native.WS_EX_TOOLWINDOW,
            PositionX = -32000, PositionY = -32000, Width = 1, Height = 1,
        });
        _host.AddHook(WndProc);
        Output.ClipboardOwner = _host.Handle;

        _capturer = new Capturer(_settings);
        _capturer.ScrollingChanged += () =>
        {
            foreach (var (id, key) in new[] { (EscHotkeyId, Native.VK_ESCAPE), (EnterHotkeyId, Native.VK_RETURN) })
                if (_capturer.IsScrolling) Native.RegisterHotKey(_host.Handle, id, 0, key);
                else Native.UnregisterHotKey(_host.Handle, id);
        };
        _hotkeys = new HotkeyManager(_host);
        _hotkeys.Changed += () => _settingsWindow?.RefreshHotkeys();
        ApplyHotkeys();
        _tray = new Tray(_host, () => StartAfterMenus(OverlayMode.Screenshot), BuildMenu);

        _capturer.FreeMemorySoon(); // starting up uses far more than sitting in the tray

        if (command >= 0) Run(command);
        else if (firstRun) Toast.Show("Darkshot is running", $"Press {Hotkey.Parse(_settings.ScreenshotHotkey).Display} to take a screenshot. The icon next to the clock has everything else.");
    }

    private void ApplyHotkeys()
    {
        Action Start(OverlayMode mode) => () => _capturer!.Start(mode);
        (Hotkey Keys, Action Run)[] hotkeys =
        [
            (Hotkey.Parse(_settings.ScreenshotHotkey), Start(OverlayMode.Screenshot)),
            (Hotkey.Parse(_settings.ScreenshotHotkey2), Start(OverlayMode.Screenshot)),
            (Hotkey.Parse(_settings.ReopenHotkey), () => _capturer!.Reopen()),
            (Hotkey.Parse(_settings.GrabTextHotkey), Start(OverlayMode.GrabText)),
            (Hotkey.Parse(_settings.PickColorHotkey), Start(OverlayMode.PickColor)),
            (Hotkey.Parse(_settings.RulerHotkey), Start(OverlayMode.Ruler)),
            (Hotkey.Parse(_settings.RecordHotkey), Start(OverlayMode.Record)),
            .. Hotkey.Parse(_settings.ScreenHotkey).Numbered(_screens = MonitorInfo.All().Count).Select((keys, i) => (keys, (Action)(() => _capturer!.StartOnScreen(i + 1)))),
        ];
        if (hotkeys.Any(h => h.Keys == new Hotkey(ModifierKeys.None, Key.PrintScreen))) PrintScreenKey.Take(_settings);
        else PrintScreenKey.GiveBack(_settings);
        _hotkeys!.Set(hotkeys);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == CommandMessage) { Run((int)w); handled = true; }
        if (msg == Native.WM_HOTKEY && (int)w is EscHotkeyId or EnterHotkeyId) { _capturer?.StopScrolling(); handled = true; }
        if (msg == Native.WM_DISPLAYCHANGE && _hotkeys != null && MonitorInfo.All().Count != _screens) // one more key for a new monitor
        {
            ApplyHotkeys();
            _settingsWindow?.RefreshHotkeys();
        }
        return 0;
    }

    private void Run(int command)
    {
        switch (command)
        {
            case 0: OpenSettings(); break;
            case >= 1 and <= 4: _capturer!.Start((OverlayMode)(command - 1)); break;
            case 5: Shutdown(); break;
            case 6: _capturer!.Reopen(); break;
            case 7: _capturer!.Start(OverlayMode.Record); break;
        }
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Item(string text, string? hotkey, Action run, bool isEnabled = true)
        {
            var keys = Hotkey.Parse(hotkey);
            var item = new MenuItem { Header = text, InputGestureText = keys.IsNone ? "" : keys.Display, IsEnabled = isEnabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Item("Take a screenshot", _settings.ScreenshotHotkey, () => StartAfterMenus(OverlayMode.Screenshot));
        Item("Open the last screenshot again", _settings.ReopenHotkey, () => _capturer!.Reopen(), _capturer!.CanReopen);
        Item("Copy text from the screen", _settings.GrabTextHotkey, () => StartAfterMenus(OverlayMode.GrabText));
        Item("Pick a color", _settings.PickColorHotkey, () => StartAfterMenus(OverlayMode.PickColor));
        Item("Ruler", _settings.RulerHotkey, () => StartAfterMenus(OverlayMode.Ruler));
        Item(_capturer.IsRecording ? "Stop recording" : "Record a GIF", _settings.RecordHotkey, () => StartAfterMenus(OverlayMode.Record));
        menu.Items.Add(new Separator());
        Item("Open screenshots folder", null, () => SettingsWindow.ShowFolder(_settings.SaveFolder));
        Item("Settings", null, OpenSettings);
        menu.Items.Add(new Separator());
        Item("Quit", null, Shutdown);
        return menu;
    }

    /// <summary>Gives our menu and the hidden-icons popup time to close, so they aren't in the picture.</summary>
    private void StartAfterMenus(OverlayMode mode)
    {
        Tray.CloseHiddenIcons();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => { timer.Stop(); _capturer!.Start(mode); };
        timer.Start();
    }

    private void OpenSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(_settings, _hotkeys!.IsActive);
            _settingsWindow.Changed += () =>
            {
                _settings.Save();
                Autostart.Apply(_settings.StartWithWindows);
                ApplyHotkeys();
            };
            _settingsWindow.Recording += on => _hotkeys.Pause(on);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        if (_hotkeys != null) PrintScreenKey.GiveBack(_settings);
        _hotkeys?.Dispose();
        _host?.Dispose();
        base.OnExit(e);
    }
}
