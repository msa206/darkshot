using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Darkshot.Tests;

/// <summary>Settings and the editor, without ever showing a window.</summary>
[TestClass]
public class WindowTests
{
    /// <summary>Takes the content out of a window that was never shown and draws it.</summary>
    private static PixelBuffer Picture(Window window, double width, double? height = null, Action<FrameworkElement>? before = null)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var frame = new Border { Background = window.Background, Child = content, Width = width, UseLayoutRounding = true };
        if (height is { } h) frame.Height = h;
        TextElement.SetFontFamily(frame, window.FontFamily);
        TextElement.SetForeground(frame, window.Foreground);
        TextElement.SetFontSize(frame, window.FontSize);
        foreach (var key in window.Resources.Keys) frame.Resources[key] = window.Resources[key];
        using var host = Fake.Host(frame);
        frame.Measure(new Size(width, height ?? double.PositiveInfinity));
        frame.Arrange(new Rect(frame.DesiredSize));
        before?.Invoke(content);
        Ui.Settle();
        return Fake.Render(frame, (int)width, (int)frame.DesiredSize.Height);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    [TestMethod]
    public void Settings_show_and_change_everything() => Ui.Run(() =>
    {
        var settings = new Settings { SaveFolder = @"C:\Users\someone\Pictures\Screenshots" };
        int saves = 0;
        var window = new SettingsWindow(settings, hotkey => hotkey != Hotkey.Parse("Win+Shift+Z"));
        window.Changed += () => saves++;
        Picture(window, 584, before: content =>
        {
            var boxes = Find<HotkeyBox>(content).ToList();
            Assert.AreEqual(5, boxes.Count);
            CollectionAssert.AreEqual(new[] { "PrtScn", "Win + Shift + Z", "Ctrl + PrtScn", "Shift + PrtScn", "Ctrl + Shift + PrtScn" }, boxes.Select(b => b.Value.Display).ToArray());

            boxes[2].Press(Key.LeftCtrl, true);
            boxes[2].Press(Key.LeftAlt, true);
            boxes[2].Press(Key.T, true);
            Assert.AreEqual("Ctrl+Alt+T", settings.GrabTextHotkey);
            Assert.AreEqual(1, saves);

            boxes[2].Press(Key.LeftCtrl, false);
            boxes[2].Press(Key.LeftAlt, false);
            boxes[2].Press(Key.T, true);
            Assert.AreEqual("Ctrl+Alt+T", settings.GrabTextHotkey, "a plain letter is refused");

            boxes[3].Press(Key.LeftCtrl, true);
            boxes[3].Press(Key.LeftAlt, true);
            boxes[3].Press(Key.T, true);
            Assert.AreEqual(("", "Ctrl+Alt+T"), (settings.GrabTextHotkey, settings.PickColorHotkey), "the keys move to the new owner");

            boxes[3].Press(Key.LeftCtrl, false);
            boxes[3].Press(Key.LeftAlt, false);
            boxes[3].Press(Key.Back, true);
            Assert.AreEqual("", settings.PickColorHotkey);
        }).Save("window-settings-changed");
    });

    [TestMethod]
    public void Pictures_to_look_at() => Ui.Run(() =>
    {
        Picture(new SettingsWindow(new Settings { SaveFolder = @"C:\Users\someone\Pictures\Screenshots" }, hotkey => hotkey != Hotkey.Parse("Win+Shift+Z")), 584).Save("window-settings");

        var page = FakePage.Article(6000, 10);
        var editor = new EditorWindow(page, Theme.Inks[0].Color);
        editor.Annotations.Tool = Tool.Box;
        editor.Annotations.PointerDown(new(220, 80));
        editor.Annotations.PointerUp(new(900, 260), false);
        Picture(editor, 1060, 800).Save("window-editor");
    });

    [TestMethod]
    public void Messages_and_menu_to_look_at() => Ui.Run(() =>
    {
        var column = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x74, 0x86)), Width = 460 };
        foreach (var toast in new[]
        {
            Toast.ForTest("Copied and saved", "880 × 620, 2026-12-16_14-03-22.png"), Toast.ForTest("Text copied", "Order 1042 ships on Monday, December 21 Total: $38.50 with free returns Questions? Write to help@example.com"),
            Toast.ForTest("#2F6FEB copied", swatch: Color.FromRgb(0x2F, 0x6F, 0xEB)), Toast.ForTest("No text found there"),
            Toast.ForTest("Nothing scrolled there", "Select just the part of the window that scrolls, then try again.", problem: true),
        })
        {
            var content = (FrameworkElement)toast.Content;
            toast.Content = null!;
            content.HorizontalAlignment = HorizontalAlignment.Right;
            column.Children.Add(content);
        }
        var menu = new ContextMenu { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(16) };
        foreach (var (text, keys) in new[] { ("Take a screenshot", "PrtScn"), ("Copy text from the screen", "Ctrl + PrtScn"), ("Pick a color", "Shift + PrtScn"), ("Ruler", "Ctrl + Shift + PrtScn") })
            menu.Items.Add(new MenuItem { Header = text, InputGestureText = keys });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Open screenshots folder" });
        menu.Items.Add(new MenuItem { Header = "Settings" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Quit" });
        var all = new StackPanel { Children = { column } };
        using (Fake.Host(all)) { Ui.Settle(); all.Measure(new Size(460, 2000)); Fake.Render(all, 460, (int)all.DesiredSize.Height).Save("window-messages"); }
        using (Fake.Host(menu)) { Ui.Settle(); menu.Measure(new Size(400, 600)); Fake.Render(menu, 330, (int)menu.DesiredSize.Height).Save("window-menu"); }
    });
}
