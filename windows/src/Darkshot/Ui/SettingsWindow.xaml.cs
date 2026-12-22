using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Darkshot;

/// <summary>Every change applies and saves right away, so there's no OK button.</summary>
public partial class SettingsWindow : Window
{
    private readonly Settings _settings;
    private readonly Func<Hotkey, bool> _isActive;
    private readonly List<(HotkeyBox[] Boxes, TextBlock Warning)> _rows = [];
    private readonly HotkeyBox _screens;

    /// <param name="isActive">Whether a hotkey works, or another app is holding it.</param>
    public SettingsWindow(Settings settings, Func<Hotkey, bool> isActive)
    {
        (_settings, _isActive) = (settings, isActive);
        InitializeComponent();

        AddHotkeys("Take a screenshot", (settings.ScreenshotHotkey, v => settings.ScreenshotHotkey = v), (settings.ScreenshotHotkey2, v => settings.ScreenshotHotkey2 = v));
        AddHotkeys("Open the last screenshot again", (settings.ReopenHotkey, v => settings.ReopenHotkey = v));
        AddHotkeys("Copy text from the screen", (settings.GrabTextHotkey, v => settings.GrabTextHotkey = v));
        AddHotkeys("Pick a color", (settings.PickColorHotkey, v => settings.PickColorHotkey = v));
        AddHotkeys("Ruler", (settings.RulerHotkey, v => settings.RulerHotkey = v));
        var (_, recording) = AddHotkeys("Record a GIF", (settings.RecordHotkey, v => settings.RecordHotkey = v));
        recording.Children.Insert(1, new TextBlock { Text = "The same keys stop it.", Style = (Style)FindResource("Note") });
        var (screens, label) = AddHotkeys("Take a screenshot of one screen", (settings.ScreenHotkey, v => settings.ScreenHotkey = v));
        _screens = screens[0];
        _screens.Numbers = MonitorInfo.All().Count;
        label.Children.Insert(1, new TextBlock { Text = "Opens with that screen selected. 1 is the one on the left.", Style = (Style)FindResource("Note") });

        FolderText.Text = settings.SaveFolder;
        ChangeFolder.Click += (_, _) => PickFolder();
        OpenFolder.Click += (_, _) => ShowFolder(settings.SaveFolder);

        SaveEverything.IsChecked = settings.SaveEverything;
        SaveEverything.Click += (_, _) => { settings.SaveEverything = SaveEverything.IsChecked == true; Changed?.Invoke(); };

        var palette = new ColorPalette(withSize: false);
        palette.Show(settings.Ink);
        palette.ColorChosen += c => { settings.DefaultColor = Theme.Hex(c); palette.Show(c); Changed?.Invoke(); };
        PaletteHost.Content = palette;

        StartWithWindows.IsChecked = settings.StartWithWindows;
        StartWithWindows.Click += (_, _) => { settings.StartWithWindows = StartWithWindows.IsChecked == true; Changed?.Invoke(); };
        RefreshHotkeys();
    }

    /// <summary>A setting changed and should be saved and applied.</summary>
    public event Action? Changed;

    /// <summary>A box is waiting for keys, so the hotkeys should let go of them.</summary>
    public event Action<bool>? Recording;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.SetFlag(new WindowInteropHelper(this).Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, true);
    }

    public static void ShowFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    /// <summary>Marks the hotkeys another app is holding. Also call it when a monitor comes or goes.</summary>
    public void RefreshHotkeys()
    {
        _screens.Numbers = MonitorInfo.All().Count;
        foreach (var (boxes, warning) in _rows)
        {
            var blocked = boxes.Where(b => !b.IsRecording).SelectMany(b => b.Hotkeys).Where(h => !_isActive(h)).Select(h => h.Display).ToList();
            warning.Text = blocked.Count == 0 ? "" : $"Another app is using {string.Join(" and ", blocked)}. It starts working when that app closes.";
            warning.Visibility = blocked.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <returns>The boxes, and what's on the left, to add a line to.</returns>
    private (HotkeyBox[] Boxes, StackPanel Label) AddHotkeys(string label, params (string Value, Action<string> Set)[] keys)
    {
        var row = new DockPanel { Margin = new(0, 12, 0, 0) };
        var warning = new TextBlock { Style = (Style)FindResource("Note"), Foreground = Theme.Warning };
        var boxes = new List<HotkeyBox>();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (value, set) in keys)
        {
            var box = new HotkeyBox { Value = Hotkey.Parse(value), Margin = new(boxes.Count == 0 ? 0 : 8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, label + " hotkey");
            box.Recording += on => Recording?.Invoke(on);
            box.Changed += hotkey =>
            {
                // The same keys can't do two things, so the old owner gives them up.
                foreach (var other in _rows.SelectMany(r => r.Boxes).Where(b => b != box && b.Hotkeys.Intersect(box.Hotkeys).Any())) other.Clear();
                set(hotkey.ToString());
                Changed?.Invoke();
                RefreshHotkeys();
            };
            box.Cleared += () => set("");
            boxes.Add(box);
            right.Children.Add(box);
        }
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = label }, warning } };
        row.Children.Add(left);
        HotkeyRows.Children.Add(row);
        _rows.Add(([.. boxes], warning));
        return ([.. boxes], left);
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Where should screenshots go?", InitialDirectory = Directory.Exists(_settings.SaveFolder) ? _settings.SaveFolder : "" };
        if (dialog.ShowDialog(this) != true) return;
        _settings.SaveFolder = FolderText.Text = dialog.FolderName;
        Changed?.Invoke();
    }
}
