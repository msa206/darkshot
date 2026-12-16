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

    /// <param name="isActive">Whether a hotkey works, or another app is holding it.</param>
    public SettingsWindow(Settings settings, Func<Hotkey, bool> isActive)
    {
        (_settings, _isActive) = (settings, isActive);
        InitializeComponent();

        AddHotkeys("Take a screenshot", (settings.ScreenshotHotkey, v => settings.ScreenshotHotkey = v), (settings.ScreenshotHotkey2, v => settings.ScreenshotHotkey2 = v));
        AddHotkeys("Copy text from the screen", (settings.GrabTextHotkey, v => settings.GrabTextHotkey = v));
        AddHotkeys("Pick a color", (settings.PickColorHotkey, v => settings.PickColorHotkey = v));
        AddHotkeys("Ruler", (settings.RulerHotkey, v => settings.RulerHotkey = v));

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

    /// <summary>Marks the hotkeys another app is holding.</summary>
    public void RefreshHotkeys()
    {
        foreach (var (boxes, warning) in _rows)
        {
            var blocked = boxes.Where(b => !b.IsRecording && !b.Value.IsNone && !_isActive(b.Value)).Select(b => b.Value.Display).ToList();
            warning.Text = blocked.Count == 0 ? "" : $"Another app is using {string.Join(" and ", blocked)}. It starts working when that app closes.";
            warning.Visibility = blocked.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void AddHotkeys(string label, params (string Value, Action<string> Set)[] keys)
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
                foreach (var other in _rows.SelectMany(r => r.Boxes).Where(b => b != box && !hotkey.IsNone && b.Value == hotkey)) other.Clear();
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
        row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = label }, warning } });
        HotkeyRows.Children.Add(row);
        _rows.Add(([.. boxes], warning));
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Where should screenshots go?", InitialDirectory = Directory.Exists(_settings.SaveFolder) ? _settings.SaveFolder : "" };
        if (dialog.ShowDialog(this) != true) return;
        _settings.SaveFolder = FolderText.Text = dialog.FolderName;
        Changed?.Invoke();
    }
}
