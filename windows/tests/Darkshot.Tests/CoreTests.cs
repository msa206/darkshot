using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Darkshot.Tests;

[TestClass]
public class SelectionTests
{
    private static readonly PxRect Screen = new(0, 0, 1000, 800);

    [TestMethod]
    public void Spanning_includes_both_pixels_in_any_direction()
    {
        Assert.AreEqual(new PxRect(10, 20, 11, 6), PxRect.Spanning(new(10, 20), new(20, 25)));
        Assert.AreEqual(new PxRect(10, 20, 11, 6), PxRect.Spanning(new(20, 25), new(10, 20)));
        Assert.AreEqual(new PxRect(5, 5, 1, 1), PxRect.Spanning(new(5, 5), new(5, 5)));
    }

    [TestMethod]
    public void Moving_stops_at_the_screen_edge_and_keeps_the_size()
    {
        var area = new PxRect(100, 100, 300, 200);
        Assert.AreEqual(new PxRect(0, 0, 300, 200), Selection.Adjust(area, Grip.Inside, -500, -500, Screen));
        Assert.AreEqual(new PxRect(700, 600, 300, 200), Selection.Adjust(area, Grip.Inside, 5000, 5000, Screen));
    }

    [TestMethod]
    public void Resizing_past_the_opposite_edge_flips_the_selection()
    {
        var area = new PxRect(100, 100, 50, 50);
        Assert.AreEqual(new PxRect(150, 100, 50, 50), Selection.Adjust(area, Grip.Left, 100, 0, Screen));
        Assert.AreEqual(new PxRect(60, 70, 40, 30), Selection.Adjust(area, Grip.Right | Grip.Bottom, -90, -80, Screen));
    }

    [TestMethod]
    public void Resizing_never_leaves_an_empty_selection_or_leaves_the_screen()
    {
        var random = new Random(1);
        for (int i = 0; i < 20000; i++)
        {
            var start = new PxRect(random.Next(0, 900), random.Next(0, 700), random.Next(1, 100), random.Next(1, 100));
            var grip = (Grip)random.Next(1, 16);
            var result = Selection.Adjust(start, grip, random.Next(-1500, 1500), random.Next(-1500, 1500), Screen);
            Assert.IsFalse(result.IsEmpty, $"{start} {grip}");
            Assert.AreEqual(result, result.Intersect(Screen), $"{start} {grip}");
        }
    }

    [TestMethod]
    public void Edges_and_corners_can_be_grabbed_and_small_selections_can_still_be_moved()
    {
        var area = new PxRect(100, 100, 200, 100);
        Assert.AreEqual(Grip.Left | Grip.Top, Selection.HitTest(area, new(97, 102), 7));
        Assert.AreEqual(Grip.Right, Selection.HitTest(area, new(303, 150), 7));
        Assert.AreEqual(Grip.Bottom, Selection.HitTest(area, new(200, 204), 7));
        Assert.AreEqual(Grip.Inside, Selection.HitTest(area, new(200, 150), 7));
        Assert.AreEqual(Grip.None, Selection.HitTest(area, new(310, 150), 7));
        Assert.AreEqual(Grip.Inside, Selection.HitTest(new(100, 100, 8, 8), new(104, 104), 7));
    }

    [TestMethod]
    public void Toolbars_stay_on_the_monitor_and_never_cover_each_other()
    {
        var random = new Random(2);
        foreach (double scale in (double[])[1, 1.25, 1.5, 2])
            for (int i = 0; i < 20000; i++)
            {
                var monitor = new PxRect(random.Next(-3000, 3000), random.Next(-500, 500), random.Next(1280, 3840), random.Next(800, 2160));
                var area = PxRect.Spanning(
                    new(monitor.X + random.Next(monitor.Width), monitor.Y + random.Next(monitor.Height)),
                    new(monitor.X + random.Next(monitor.Width), monitor.Y + random.Next(monitor.Height)));
                if (i % 50 == 0) area = monitor;
                Size tools = new(42 * scale, 420 * scale), actions = new(262 * scale, 42 * scale);
                if (tools.Height + actions.Height + 30 * scale > monitor.Height) continue;
                var (t, a) = StripPlacement.Place(area, monitor, tools, actions, 10 * scale);
                Rect toolsAt = new(t, tools), actionsAt = new(a, actions), screen = Rect.Inflate(monitor.ToRect(), 1, 1);
                Assert.IsTrue(screen.Contains(toolsAt) && screen.Contains(actionsAt), $"off screen: {monitor} {area} {scale}");
                Assert.IsFalse(toolsAt.IntersectsWith(actionsAt), $"overlap: {monitor} {area} {scale}");
            }
    }
}

[TestClass]
public class SmallThingsTests
{
    [TestMethod]
    public void Hotkeys_survive_saving()
    {
        foreach (string text in (string[])["PrintScreen", "Win+Shift+Z", "Ctrl+PrintScreen", "Ctrl+Alt+Shift+F5", "Ctrl+D4"])
            Assert.AreEqual(text, Hotkey.Parse(text).ToString());
        var tilde = new Hotkey(ModifierKeys.Alt, Key.OemTilde); // Windows has two names for this key
        Assert.AreEqual(tilde, Hotkey.Parse(tilde.ToString()));
        Assert.AreEqual(new Hotkey(ModifierKeys.Windows | ModifierKeys.Shift, Key.Z), Hotkey.Parse("win + shift + z"));
        Assert.AreEqual("Win + Shift + Z", Hotkey.Parse("Win+Shift+Z").Display);
        Assert.AreEqual("Ctrl + 4", Hotkey.Parse("Ctrl+D4").Display);
        foreach (string? nonsense in (string?[])["", null, "Ctrl", "Ctrl+Banana"]) Assert.IsTrue(Hotkey.Parse(nonsense).IsNone, nonsense);
    }

    [TestMethod]
    public void Screen_hotkeys_count_screens_from_the_left()
    {
        var first = Hotkey.Parse(new Settings().ScreenHotkey);
        CollectionAssert.AreEqual(new[] { "Alt+D1", "Alt+D2", "Alt+D3" }, first.Numbered(3).Select(h => h.ToString()).ToArray());
        Assert.AreEqual(9, first.Numbered(12).Count(), "there's no key for 10");
        Assert.IsFalse(Hotkey.None.Numbered(3).Any());
        CollectionAssert.AreEqual(new[] { "Alt + 1", "Alt + 1 or 2", "Alt + 1 to 3" }, new[] { 1, 2, 3 }.Select(first.NumberedDisplay).ToArray());

        MonitorInfo At(int x, int y) => new(new(x, y, 1920, 1080), new(x, y, 1920, 1040), 1, x == 0 && y == 0);
        MonitorInfo[] reported = [At(0, 0), At(1920, 0), At(-1920, 0), At(0, -1080)]; // the order Windows lists them in is any order
        CollectionAssert.AreEqual(new[] { reported[2], reported[3], reported[0], reported[1] }, MonitorInfo.LeftToRight(reported).ToArray(), "the one on top comes first");
    }

    [TestMethod]
    public void Plain_letters_cannot_be_hotkeys()
    {
        Assert.IsFalse(Hotkey.Parse("A").IsAllowed);
        Assert.IsFalse(Hotkey.Parse("Shift+A").IsAllowed);
        Assert.IsTrue(Hotkey.Parse("Ctrl+A").IsAllowed);
        Assert.IsTrue(Hotkey.Parse("PrintScreen").IsAllowed);
        Assert.IsTrue(Hotkey.Parse("F9").IsAllowed);
    }

    [TestMethod]
    public void Hex_colors()
    {
        Assert.IsTrue(Theme.TryParseHex(" #1a2B3c ", out var c));
        Assert.AreEqual("#1A2B3C", Theme.Hex(c));
        Assert.IsTrue(Theme.TryParseHex("abc", out c));
        Assert.AreEqual("#AABBCC", Theme.Hex(c));
        foreach (string? bad in (string?[])[null, "", "#12", "#12345", "red", "#GGGGGG", "+12345"]) Assert.IsFalse(Theme.TryParseHex(bad, out _), bad);
    }

    [TestMethod]
    public void Settings_survive_saving_and_a_broken_file()
    {
        string folder = Directory.CreateTempSubdirectory("darkshot-test").FullName;
        try
        {
            Assert.IsTrue(Settings.Load(folder).FirstRun);
            new Settings { SaveFolder = @"D:\Shots", SaveEverything = false, DefaultColor = "#0A84FF", RulerHotkey = "" }.Save(folder);
            var (loaded, first) = Settings.Load(folder);
            Assert.IsFalse(first);
            Assert.AreEqual(@"D:\Shots", loaded.SaveFolder);
            Assert.IsFalse(loaded.SaveEverything);
            Assert.AreEqual(Color.FromRgb(0x0A, 0x84, 0xFF), loaded.Ink);
            Assert.IsTrue(Hotkey.Parse(loaded.RulerHotkey).IsNone);

            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ oops");
            Assert.AreEqual("PrintScreen", Settings.Load(folder).Settings.ScreenshotHotkey);
            Assert.IsTrue(File.Exists(Path.Combine(folder, "settings.json.broken")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Files_in_the_same_second_get_different_names()
    {
        string folder = Path.Combine(Directory.CreateTempSubdirectory("darkshot-test").FullName, "made", "on demand");
        var when = new DateTime(2026, 12, 16, 14, 3, 22);
        string[] names = [.. Enumerable.Range(0, 3).Select(i => Path.GetFileName(Output.SaveToFolder([(byte)i], folder, when)))];
        CollectionAssert.AreEqual(new[] { "2026-12-16_14-03-22.png", "2026-12-16_14-03-22_2.png", "2026-12-16_14-03-22_3.png" }, names);
        Assert.AreEqual(1, File.ReadAllBytes(Path.Combine(folder, names[1]))[0]);
    }

    [TestMethod]
    public void Ruler_stops_at_color_changes_and_gives_the_css_size()
    {
        var picture = new PixelBuffer(200, 100);
        Array.Fill(picture.Data, 0xFFFFFFu);
        for (int y = 30; y < 70; y++) picture.Row(y)[50..150].Fill(0x2F6FEB);
        picture.Data[50 * 200 + 120] = 0x3070EC; // noise that should be ignored
        Assert.AreEqual(new PxRect(50, 30, 100, 40), EdgeFinder.Measure(picture, new(80, 50), picture.Bounds, 24));
        Assert.AreEqual(new PxRect(50, 30, 70, 40), EdgeFinder.Measure(picture, new(80, 50), picture.Bounds, 0));
        Assert.AreEqual(50, EdgeFinder.Measure(picture, new(10, 50), picture.Bounds, 24).Width);
        Assert.AreEqual("300 × 120 px", RulerLayer.Describe(new(0, 0, 300, 120), 1));
        Assert.AreEqual("300 × 120 px   (200 × 80 at 150%)", RulerLayer.Describe(new(0, 0, 300, 120), 1.5));
    }
}

[TestClass]
public class PictureTests
{
    private static PixelBuffer Noise(int w, int h, int seed = 1)
    {
        var random = new Random(seed);
        var p = new PixelBuffer(w, h);
        for (int i = 0; i < p.Data.Length; i++) p.Data[i] = (uint)random.Next(0x1000000);
        return p;
    }

    [TestMethod]
    public void Png_and_clipboard_bitmap_keep_every_pixel() => Ui.Run(() =>
    {
        var picture = Noise(173, 91);
        using var stream = new MemoryStream(Output.ToPng(picture));
        var frame = System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        Assert.AreEqual(PixelFormats.Bgr24, frame.Format);
        var back = PixelBuffer.FromBitmap(frame);
        for (int i = 0; i < picture.Data.Length; i++) Assert.AreEqual(picture.Data[i], back.Data[i] & 0xFFFFFF);

        byte[] dib = Output.ToDib(picture);
        Assert.AreEqual(40 + 173 * 91 * 4, dib.Length);
        Assert.AreEqual(picture[0, 90] | 0xFF000000, BitConverter.ToUInt32(dib, 40)); // first stored row is the bottom one
    });

    [TestMethod]
    public void Pixels_without_an_annotation_stay_exact() => Ui.Run(() =>
    {
        var picture = Noise(400, 300);
        var box = new BoxAnnotation(new(120, 120), new(120, 120), new(Colors.Red, 4, 1));
        box.DragTo(new(200, 180), false);
        var area = new PxRect(50, 40, 300, 200);
        var result = Composer.Compose(picture, area, [box]);
        Assert.AreEqual((300, 200), (result.Width, result.Height));
        Assert.AreEqual(picture[50, 40], result[0, 0]);
        Assert.AreEqual(picture[160, 150], result[110, 110], "inside the box is untouched");
        Assert.AreEqual(0xFF0000u, result[70, 100], "the left edge is drawn");
        int changed = Enumerable.Range(0, 300 * 200).Count(i => result[i % 300, i / 300] != picture[i % 300 + 50, i / 300 + 40]);
        Assert.IsTrue(changed is > 900 and < 1500, $"{changed} pixels changed");
    });

    [TestMethod]
    public void Annotations_land_in_the_right_place_on_very_tall_pictures() => Ui.Run(() =>
    {
        var picture = new PixelBuffer(300, 9000);
        Array.Fill(picture.Data, 0xFFFFFFu);
        var steps = new[] { 100, 2048, 4096, 8950 }.Select((y, i) => new StepAnnotation(new(150, y), i + 1, new(Colors.Blue, 8, 1))).ToArray();
        var result = Composer.Compose(picture, picture.Bounds, steps);
        foreach (int y in new[] { 100, 2048, 4096, 8950 }) Assert.AreEqual(0x0000FFu, result[137, y], $"at {y}");
        Assert.AreEqual(0xFFFFFFu, result[150, 1000]);
    });

    [TestMethod]
    public void Pixelating_hides_the_content_and_differs_every_time() => Ui.Run(() =>
    {
        static PixelBuffer Page(string secret) => Fake.Draw(300, 60, dc => dc.DrawText(Fake.Text(secret, 20, Colors.Black), new(10, 15)));
        var text = Page("secret-password-123");
        var area = new PxRect(5, 10, 250, 40);
        var one = PixelateAnnotation.Blocks(text, area, 14, 1);
        var two = PixelateAnnotation.Blocks(text, area, 14, 2);
        Assert.IsFalse(one.Data.AsSpan().SequenceEqual(two.Data));
        var other = PixelateAnnotation.Blocks(Page("something else"), area, 14, 1);
        Assert.IsTrue(one.Data.AsSpan().SequenceEqual(other.Data), "the blocks say nothing about what's under them");
        PixelateAnnotation.Blocks(text, text.Bounds, 14, 1); // nothing around it to take a color from
        var found = new HashSet<uint>(one.Data);
        Assert.IsTrue(found.Count <= 18 * 3, $"{found.Count} colors, expected one per block");

        var annotation = new PixelateAnnotation(text, new(5, 10), new(5, 10), 14);
        annotation.DragTo(new(254, 49), false);
        var result = Composer.Compose(text, text.Bounds, [annotation]);
        for (int y = 11; y < 49; y++)
            for (int x = 7; x < 253; x++)
                Assert.AreEqual(result[(x - 5) / 14 * 14 + 5 + 1, (y - 10) / 14 * 14 + 10 + 1], result[x, y], $"{x},{y} isn't a solid block");
    });

    [TestMethod]
    public void Every_icon_is_drawable_and_fits_the_grid() => Ui.Run(() =>
    {
        var icons = typeof(Icons).GetFields().Select(f => (f.Name, (Geometry)f.GetValue(null)!)).ToList();
        Assert.IsTrue(icons.Count >= 16);
        foreach (var (name, shape) in icons) Assert.IsTrue(new Rect(0, 0, 24, 24).Contains(shape.Bounds), $"{name}: {shape.Bounds}");
    });
}
