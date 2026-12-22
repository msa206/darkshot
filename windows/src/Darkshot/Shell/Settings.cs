using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Microsoft.Win32;

namespace Darkshot;

/// <summary>What the Settings window edits. Saved as JSON in %APPDATA%\Darkshot.</summary>
public sealed class Settings
{
    public string ScreenshotHotkey { get; set; } = "PrintScreen";

    /// <summary>A second key for the same thing. Starts as the one Lightshot was set to, so old habits keep working.</summary>
    public string ScreenshotHotkey2 { get; set; } = "Win+Shift+Z";

    public string ReopenHotkey { get; set; } = "Ctrl+Alt+PrintScreen";
    public string GrabTextHotkey { get; set; } = "Ctrl+PrintScreen";
    public string PickColorHotkey { get; set; } = "Shift+PrintScreen";
    public string RulerHotkey { get; set; } = "Ctrl+Shift+PrintScreen";

    /// <summary>Starts recording a GIF, and stops it.</summary>
    public string RecordHotkey { get; set; } = "Win+Shift+G";

    /// <summary>Opens a screenshot with the screen on the left already selected. The next screen is the same keys with 2, and so on.</summary>
    public string ScreenHotkey { get; set; } = "Alt+D1";

    public string SaveFolder { get; set; } = DefaultFolder;

    /// <summary>Also save a file when a screenshot is only copied.</summary>
    public bool SaveEverything { get; set; } = true;

    /// <summary>The color that arrows, boxes and text start with.</summary>
    public string DefaultColor { get; set; } = "#FF3B30";

    public bool StartWithWindows { get; set; } = true;

    /// <summary>Darkshot turned off "PrtScn opens Snipping Tool" and owes it back. See <see cref="PrintScreenKey"/>.</summary>
    public bool TookPrintScreen { get; set; }

    [JsonIgnore] public Color Ink => Theme.TryParseHex(DefaultColor, out var c) ? c : Theme.Inks[0].Color;

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    public static string DataFolder { get; internal set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Darkshot");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <returns>The saved settings, and whether this is the first run.</returns>
    public static (Settings Settings, bool FirstRun) Load(string? folder = null)
    {
        string file = Path.Combine(folder ?? DataFolder, "settings.json");
        if (!File.Exists(file)) return (new(), true);
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new();
            if (string.IsNullOrWhiteSpace(settings.SaveFolder)) settings.SaveFolder = DefaultFolder;
            return (settings, false);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write(e);
            try { File.Copy(file, file + ".broken", overwrite: true); } catch (IOException) { } // keep it, in case it was edited by hand
            return (new(), false);
        }
    }

    public void Save(string? folder = null)
    {
        folder ??= DataFolder;
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "settings.json"), draft = file + ".new";
        File.WriteAllText(draft, JsonSerializer.Serialize(this, Json));
        File.Move(draft, file, overwrite: true); // never leaves a half-written file behind
    }
}

public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Darkshot";

    public static void Apply(bool enabled)
    {
        string path = Environment.ProcessPath!;
        if (path.Contains(@"\bin\")) return; // a development build must not replace the installed one
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, $"\"{path}\" --background");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>
/// Windows 11 sends PrtScn to Snipping Tool. An app that registers the key is told it worked, but never gets it,
/// unless this setting is off at the moment of registering.
/// </summary>
public static class PrintScreenKey
{
    private const string KeyboardKey = @"Control Panel\Keyboard", Name = "PrintScreenKeyForSnippingEnabled";

    /// <summary>Call before registering hotkeys. Does nothing when the setting was already off.</summary>
    public static void Take(Settings settings)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyboardKey);
        if (key.GetValue(Name) is 0) return;
        key.SetValue(Name, 0, RegistryValueKind.DWord);
        settings.TookPrintScreen = true;
        settings.Save();
    }

    /// <summary>Gives the key back to Snipping Tool, if Darkshot is the one who took it.</summary>
    public static void GiveBack(Settings settings)
    {
        if (!settings.TookPrintScreen) return;
        using var key = Registry.CurrentUser.CreateSubKey(KeyboardKey);
        key.DeleteValue(Name, throwOnMissingValue: false); // missing means on
        settings.TookPrintScreen = false;
        settings.Save();
    }
}

public static class Log
{
    /// <summary>Adds an error to %APPDATA%\Darkshot\errors.log. Logging must never cause a second error.</summary>
    public static void Write(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Settings.DataFolder);
            string file = Path.Combine(Settings.DataFolder, "errors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {e}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
