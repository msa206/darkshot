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
    internal static PixelBuffer Picture(Window window, double width, double? height = null, Action<FrameworkElement>? before = null)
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
            Assert.AreEqual(8, boxes.Count);
            CollectionAssert.AreEqual(new[] { "PrtScn", "Win + Shift + Z", "Ctrl + Alt + PrtScn", "Ctrl + PrtScn", "Shift + PrtScn", "Ctrl + Shift + PrtScn", "Win + Shift + G", "Alt + 1" }, boxes.Select(b => b.Value.Display).ToArray());
            int screens = MonitorInfo.All().Count;
            Assert.AreEqual(Hotkey.Parse("Alt+D1").NumberedDisplay(screens), boxes[7].Content);

            boxes[3].Press(Key.LeftCtrl, true);
            boxes[3].Press(Key.LeftAlt, true);
            boxes[3].Press(Key.T, true);
            Assert.AreEqual("Ctrl+Alt+T", settings.GrabTextHotkey);
            Assert.AreEqual(1, saves);

            boxes[3].Press(Key.LeftCtrl, false);
            boxes[3].Press(Key.LeftAlt, false);
            boxes[3].Press(Key.T, true);
            Assert.AreEqual("Ctrl+Alt+T", settings.GrabTextHotkey, "a plain letter is refused");

            boxes[4].Press(Key.LeftCtrl, true);
            boxes[4].Press(Key.LeftAlt, true);
            boxes[4].Press(Key.T, true);
            Assert.AreEqual(("", "Ctrl+Alt+T"), (settings.GrabTextHotkey, settings.PickColorHotkey), "the keys move to the new owner");

            boxes[4].Press(Key.LeftCtrl, false);
            boxes[4].Press(Key.LeftAlt, false);
            boxes[4].Press(Key.Back, true);
            Assert.AreEqual("", settings.PickColorHotkey);

            boxes[7].Press(Key.LWin, true);
            boxes[7].Press(Key.Z, true);
            Assert.AreEqual(("Press a number too", "Alt+D1"), (boxes[7].Content, settings.ScreenHotkey), "the screens need a number");
            boxes[7].Press(Key.D5, true);
            Assert.AreEqual("Win+D1", settings.ScreenHotkey, "any number is kept as the one for the first screen");
            Assert.AreEqual(Hotkey.Parse("Win+D1").NumberedDisplay(screens), boxes[7].Content);
            boxes[7].Press(Key.LWin, false);

            boxes[5].Press(Key.LWin, true);
            boxes[5].Press(Key.D1, true);
            Assert.AreEqual(("Win+D1", ""), (settings.RulerHotkey, settings.ScreenHotkey), "taking one of the screens' keys takes them all");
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
    public void The_last_screenshot_comes_back_with_its_drawings() => Ui.Run(() =>
    {
        var shot = Fake.Desktop();
        var area = new PxRect(100, 100, 800, 500);
        var ink = new Ink(Colors.Red, 4, 1);
        Annotation[] items = [new ArrowAnnotation(new(300, 300), new(500, 400), ink), new PixelateAnnotation(shot.Pixels, new(600, 200), new(760, 260), 14), new TextAnnotation(new(200, 500), "Hello", ink)];
        var before = Composer.Compose(shot.Pixels, area, items);
        var last = new LastShot(shot, shot.Pixels, area, items);
        var packing = last.PackAsync();
        while (!packing.IsCompleted) Ui.Settle();
        packing.GetAwaiter().GetResult();
        Assert.IsTrue(last.Items[1].IsEmpty, "the drawings let go of the picture");

        var back = last.On(shot.Monitors)!;
        Assert.AreNotSame(shot.Pixels, back.Pixels);
        Assert.IsTrue(shot.Pixels.Data.AsSpan().SequenceEqual(back.Pixels.Data) || Enumerable.Range(0, back.Pixels.Data.Length).All(i => (back.Pixels.Data[i] & 0xFFFFFF) == (shot.Pixels.Data[i] & 0xFFFFFF)), "every pixel is the same");
        var view = new OverlayView(back, OverlayMode.Screenshot, Colors.Red);
        view.Restore(last.Area, last.Items);
        Assert.AreEqual((area, 3, false), (view.Area, view.Annotations.Items.Count, view.Annotations.CanUndo));
        var after = Composer.Compose(back.Pixels, view.Area!.Value, view.Annotations.Items);
        Assert.AreEqual(0, Enumerable.Range(0, after.Data.Length).Count(i => (after.Data[i] & 0xFFFFFF) != (before.Data[i] & 0xFFFFFF)), "also with the drawings, blocks included");

        Assert.IsNull(last.On([shot.Monitors[0]]), "a monitor is gone");
        Assert.IsNull(last.On([shot.Monitors[0], shot.Monitors[1] with { Scale = 2 }]));
        Assert.IsNull(new LastShot(null, shot.Pixels, shot.Pixels.Bounds, items).On(shot.Monitors), "a scrolling capture was never on the screen like that");

        // In a window instead: cut out, with the drawings in the same places.
        var editor = new EditorWindow(back.Pixels.Crop(area), Colors.Red, [.. last.Items.Select(i => i.MovedBy(new(-100, -100)))]);
        var cut = Composer.Compose(back.Pixels.Crop(area), new(0, 0, 800, 500), [editor.Annotations.Items[0], editor.Annotations.Items[2]]);
        var same = Composer.Compose(shot.Pixels, area, [items[0], items[2]]);
        Assert.AreEqual(0, Enumerable.Range(0, cut.Data.Length).Count(i => (cut.Data[i] & 0xFFFFFF) != (same.Data[i] & 0xFFFFFF)));
        Assert.IsFalse(editor.Annotations.Items[1].IsEmpty);
        Picture(editor, 900, 600).Save("window-reopened");
    });

    /// <summary>The same as App.BuildMenu, which needs the real app around it.</summary>
    internal static ContextMenu TrayMenu()
    {
        var menu = new ContextMenu { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(16) };
        foreach (var (text, keys) in new[] { ("Take a screenshot", "PrtScn"), ("Open the last screenshot again", "Ctrl + Alt + PrtScn"), ("Copy text from the screen", "Ctrl + PrtScn"), ("Pick a color", "Shift + PrtScn"), ("Ruler", "Ctrl + Shift + PrtScn"), ("Record a GIF", "Win + Shift + G") })
            menu.Items.Add(new MenuItem { Header = text, InputGestureText = keys });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Open screenshots folder" });
        menu.Items.Add(new MenuItem { Header = "Settings" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Quit" });
        return menu;
    }

    [TestMethod]
    public void Messages_and_menu_to_look_at() => Ui.Run(() =>
    {
        var column = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x6B, 0x74, 0x86)), Width = 460 };
        foreach (var toast in new[]
        {
            Toast.ForTest("Copied and saved", "880 × 620, 2026-12-16_14-03-22.png"), Toast.ForTest("Text copied", "Order 1042 ships on Monday, December 21 Total: $38.50 with free returns Questions? Write to help@example.com"),
            Toast.ForTest("#2F6FEB copied", swatch: Color.FromRgb(0x2F, 0x6F, 0xEB)), Toast.ForTest("No text found there"),
            Toast.ForTest("GIF copied and saved", "1280 × 720, 8.4 s, 3.1 MB\n2026-12-22_10-30-05.gif"),
            Toast.ForTest("Nothing scrolled there", "Press S, scroll down inside the frame, then press Enter.", problem: true),
        })
        {
            var content = (FrameworkElement)toast.Content;
            toast.Content = null!;
            content.HorizontalAlignment = HorizontalAlignment.Right;
            column.Children.Add(content);
        }
        foreach (bool started in new[] { false, true })
        {
            var bar = new RecordBar("Win + Shift + G", () => { }, () => { });
            if (started) bar.Update(TimeSpan.FromSeconds(67.8), 12_345_678);
            column.Children.Add(new FloatingPanel { Margin = new(14), Padding = new(6), Child = bar, HorizontalAlignment = HorizontalAlignment.Right });
        }
        var menu = TrayMenu();
        var all = new StackPanel { Children = { column } };
        using (Fake.Host(all)) { Ui.Settle(); all.Measure(new Size(460, 2000)); Fake.Render(all, 460, (int)all.DesiredSize.Height).Save("window-messages"); }
        using (Fake.Host(menu)) { Ui.Settle(); menu.Measure(new Size(400, 600)); Fake.Render(menu, 330, (int)menu.DesiredSize.Height).Save("window-menu"); }
    });
}
