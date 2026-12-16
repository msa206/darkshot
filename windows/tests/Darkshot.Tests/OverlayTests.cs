using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Darkshot.Tests;

/// <summary>Uses the overlay the way a person would, on a pretend desktop. Also saves pictures of it to look at.</summary>
[TestClass]
public class OverlayTests
{
    private sealed class Session : IDisposable
    {
        private readonly HwndSource _host;
        public readonly OverlayView View;
        public readonly List<OverlayResult> Results = [];

        public Session(OverlayMode mode = OverlayMode.Screenshot, ScreenShot? shot = null)
        {
            View = new OverlayView(shot ?? Fake.Desktop(), mode, Theme.Inks[0].Color);
            View.Finished += Results.Add;
            _host = Fake.Host(new System.Windows.Controls.Border { Child = View, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        }

        public Session Drag(double x1, double y1, double x2, double y2, ModifierKeys keys = ModifierKeys.None, bool release = true)
        {
            View.PointerMove(new(x1, y1), keys);
            View.PointerDown(new(x1, y1));
            for (int i = 1; i <= 12; i++) View.PointerMove(new(x1 + (x2 - x1) * i / 12, y1 + (y2 - y1) * i / 12), keys);
            if (release) View.PointerUp(new(x2, y2), keys);
            return this;
        }

        public Session Click(double x, double y)
        {
            View.PointerMove(new(x, y));
            View.PointerDown(new(x, y));
            View.PointerUp(new(x, y));
            return this;
        }

        public Session Press(Key key, ModifierKeys mods = ModifierKeys.None)
        {
            View.KeyPress(key, mods);
            return this;
        }

        public Session Snapshot(string name, PxRect? part = null)
        {
            Ui.Settle();
            var picture = Fake.Render(View, View.Shot.Pixels.Width, View.Shot.Pixels.Height);
            (part is { } p ? picture.Crop(p) : picture).Save(name);
            return this;
        }

        public void Dispose() => _host.Dispose();
    }

    private static readonly PxRect Left = new(0, 0, 1280, 800), Right = new(1280, 120, 1600, 1000);

    [TestMethod]
    public void Selecting_resizing_and_moving() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(200, 150, 699, 449);
        Assert.AreEqual(new PxRect(200, 150, 500, 300), s.View.Area);
        s.Drag(700, 450, 760, 490); // corner
        Assert.AreEqual(new PxRect(200, 150, 560, 340), s.View.Area);
        s.Drag(400, 300, 420, 290); // inside
        Assert.AreEqual(new PxRect(220, 140, 560, 340), s.View.Area);
        s.Press(Key.Right).Press(Key.Up, ModifierKeys.Control).Press(Key.Right, ModifierKeys.Shift);
        Assert.AreEqual(new PxRect(221, 130, 561, 340), s.View.Area);
        s.Drag(1000, 600, 1099, 699); // outside starts over
        Assert.AreEqual(new PxRect(1000, 600, 100, 100), s.View.Area);
        s.Click(300, 300); // a plain click clears it
        Assert.IsNull(s.View.Area);
        s.Press(Key.C, ModifierKeys.Control);
        Assert.AreEqual(0, s.Results.Count, "nothing to copy without a selection");
    });

    [TestMethod]
    public void Every_output_key_reports_the_selection() => Ui.Run(() =>
    {
        foreach (var (key, mods, action) in new[]
        {
            (Key.C, ModifierKeys.Control, OverlayAction.Copy), (Key.Enter, ModifierKeys.None, OverlayAction.Copy),
            (Key.S, ModifierKeys.Control, OverlayAction.Save), (Key.C, ModifierKeys.Control | ModifierKeys.Shift, OverlayAction.CopyPath),
            (Key.G, ModifierKeys.None, OverlayAction.GrabText), (Key.S, ModifierKeys.None, OverlayAction.Scroll), (Key.Escape, ModifierKeys.None, OverlayAction.Cancel),
        })
        {
            using var s = new Session();
            s.Drag(100, 100, 299, 199).Press(key, mods);
            Assert.AreEqual(1, s.Results.Count, action.ToString());
            Assert.AreEqual((action, new PxRect(100, 100, 200, 100)), (s.Results[0].Action, s.Results[0].Area));
        }
    });

    [TestMethod]
    public void Drawing_with_every_tool_then_undo_and_redo() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 70, 979, 689);
        var canvas = s.View.Annotations;
        s.Press(Key.A).Drag(560, 330, 420, 250);
        s.Press(Key.R).Drag(110, 110, 480, 150);
        s.Press(Key.L).Drag(520, 160, 800, 190, ModifierKeys.Shift);
        s.Press(Key.P);
        s.View.PointerDown(new(620, 420));
        for (int i = 0; i <= 60; i++) s.View.PointerMove(new(620 + i * 4, 420 + Math.Sin(i / 5.0) * 26));
        s.View.PointerUp(new(860, 420));
        s.Press(Key.H).Drag(115, 259, 400, 259);
        s.Press(Key.N).Click(140, 420).Click(140, 470).Click(140, 520);
        s.Press(Key.B).Drag(180, 400, 460, 440);
        s.Press(Key.T).Click(620, 520);
        Assert.IsTrue(canvas.IsTyping);
        canvas.TypeForTest("Check this one\nbefore Friday");
        Assert.AreEqual(9, canvas.Items.Count);
        s.Click(900, 600); // finishes the text, and doesn't start another
        Assert.IsFalse(canvas.IsTyping);
        Assert.AreEqual(10, canvas.Items.Count);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, canvas.Items.OfType<StepAnnotation>().Select(a => a.Number).ToArray());

        s.Press(Key.T); // put the tool away
        s.View.PointerMove(new(1100, 700));
        s.Snapshot("overlay-1-annotated", Left);

        for (int i = 0; i < 12; i++) s.Press(Key.Z, ModifierKeys.Control);
        Assert.AreEqual(0, canvas.Items.Count);
        for (int i = 0; i < 12; i++) s.Press(Key.Y, ModifierKeys.Control);
        Assert.AreEqual(10, canvas.Items.Count);

        s.Press(Key.C, ModifierKeys.Control);
        var result = s.Results.Single();
        var picture = Composer.Compose(s.View.Shot.Pixels, result.Area, result.Annotations);
        picture.Save("overlay-1-result");
        Assert.AreEqual((880, 620), (picture.Width, picture.Height));
    });

    [TestMethod]
    public void The_saved_picture_matches_the_screen() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(150, 100, 949, 599);
        s.Press(Key.A).Drag(300, 500, 700, 200).Press(Key.N).Click(400, 300).Press(Key.H).Drag(200, 400, 800, 400).Press(Key.B).Drag(500, 420, 700, 480);
        s.Press(Key.B);
        s.Press(Key.T).Click(600, 300);
        s.View.Annotations.TypeForTest("Same on both");
        s.Click(700, 350);
        s.Press(Key.T);
        Ui.Settle();
        var screen = Fake.Render(s.View, 2880, 1120);
        var saved = Composer.Compose(s.View.Shot.Pixels, s.View.Area!.Value, s.View.Annotations.Items);
        int different = 0;
        var where = new List<string>();
        for (int y = 8; y < saved.Height - 8; y++) // the handles overlap the edge
            for (int x = 8; x < saved.Width - 8; x++)
            {
                uint a = saved[x, y], b = screen[x + 150, y + 100];
                if (Math.Abs((int)(a & 255) - (int)(b & 255)) > 16 || Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)) > 16 || Math.Abs((int)(a >> 16) - (int)(b >> 16)) > 16) { different++; where.Add($"{x},{y} {a:X6}/{b:X6}"); }
            }
        // Letters are smoothed a little differently on screen. 200 of 400,000 pixels leaves room for that and nothing else.
        Assert.IsTrue(different < 200, $"{different} pixels differ: {string.Join("  ", where.Take(12))}");
    });

    [TestMethod]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(1.75)]
    [DataRow(2.0)]
    public void Shows_exact_pixels_on_a_scaled_monitor(double scaling) => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 80, 1100, 700);
        s.View.PointerMove(new(1200, 760));
        // What WPF does on a scaled monitor: draw everything bigger. OverlayWindow shrinks the view by the same factor.
        var frame = (System.Windows.Controls.Border)System.Windows.Media.VisualTreeHelper.GetParent(s.View);
        s.View.LayoutTransform = new ScaleTransform(1 / scaling, 1 / scaling);
        frame.Measure(new Size(2880 / scaling, 1120 / scaling));
        frame.Arrange(new Rect(0, 0, 2880 / scaling, 1120 / scaling));
        frame.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(2880, 1120, 96 * scaling, 96 * scaling, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var shown = PixelBuffer.FromBitmap(bitmap);
        int wrong = 0;
        for (int y = 95; y < 690; y++)
            for (int x = 115; x < 1085; x++)
                if (shown[x, y] != s.View.Shot.Pixels[x, y]) wrong++;
        Assert.AreEqual(0, wrong, $"pixels that don't match at {scaling * 100}%");
    });

    [TestMethod]
    public void Text_does_not_jump_when_committed() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 100, 900, 600).Press(Key.T).Click(300, 300);
        s.View.Annotations.TypeForTest("Hjk");
        Ui.Settle();
        static (int, int, int) InkBounds(PixelBuffer p)
        {
            int left = int.MaxValue, top = int.MaxValue, right = 0;
            for (int y = 0; y < p.Height; y++)
                for (int x = 0; x < p.Width; x++)
                    if (p[x, y] >> 16 > 200 && (p[x, y] >> 8 & 255) < 110) (left, top, right) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x));
            return (left, top, right);
        }
        var area = new PxRect(296, 280, 90, 40);
        var typing = InkBounds(Fake.Render(s.View, 2880, 1120).Crop(area));
        s.Click(700, 500);
        s.View.PointerMove(new(1000, 700));
        var committed = InkBounds(Fake.Render(s.View, 2880, 1120).Crop(area));
        Assert.AreEqual(typing.Item1, committed.Item1, 1, "left");
        Assert.AreEqual(typing.Item2, committed.Item2, 1, "top");
        Assert.AreEqual(typing.Item3, committed.Item3, 2, "right");
    });

    [TestMethod]
    public void Color_and_size() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 100, 900, 600);
        var canvas = s.View.Annotations;
        Assert.AreEqual(Theme.Inks[0].Color, canvas.Color);
        s.Press(Key.H);
        Assert.AreEqual("#FFE000", Theme.Hex(canvas.Color), "the highlighter starts yellow");
        canvas.Color = Colors.Lime;
        s.Press(Key.A);
        Assert.AreEqual(Theme.Inks[0].Color, canvas.Color, "and doesn't change the ink");
        for (int i = 0; i < 40; i++) s.View.Wheel(1);
        Assert.AreEqual(AnnotationCanvas.MaxSize, canvas.Size);
        for (int i = 0; i < 40; i++) s.View.Wheel(-1);
        Assert.AreEqual(AnnotationCanvas.MinSize, canvas.Size);
    });

    [TestMethod]
    public void Picking_a_color_and_grabbing_text() => Ui.Run(() =>
    {
        using (var s = new Session(OverlayMode.PickColor))
        {
            s.Click(900, 660); // the blue button
            Assert.AreEqual((OverlayAction.PickColor, "#2F6FEB"), (s.Results.Single().Action, s.Results[0].Value));
        }
        using (var s = new Session(OverlayMode.GrabText))
        {
            s.Drag(100, 100, 500, 300);
            Assert.AreEqual((OverlayAction.GrabText, new PxRect(100, 100, 401, 201)), (s.Results.Single().Action, s.Results[0].Area));
        }
        using (var s = new Session())
        {
            s.Press(Key.C).Click(900, 660); // from the screenshot overlay
            Assert.AreEqual("#2F6FEB", s.Results.Single().Value);
        }
    });

    [TestMethod]
    public void Measuring() => Ui.Run(() =>
    {
        using (var s = new Session(OverlayMode.Ruler))
        {
            s.Click(900, 660); // inside the 140 x 36 button
            Assert.AreEqual("140 x 36", s.Results.Single().Value);
        }
        using (var s = new Session(OverlayMode.Ruler))
        {
            s.Drag(200, 200, 519, 379);
            Assert.AreEqual(0, s.Results.Count, "the box stays on screen");
            s.View.PointerMove(new(600, 500));
            s.Press(Key.C, ModifierKeys.Control);
            Assert.AreEqual("320 x 180", s.Results.Single().Value);
        }
    });

    [TestMethod]
    public void Right_click_steps_back_one_thing_at_a_time() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 100, 900, 600).Press(Key.A);
        s.View.StepBack();
        Assert.AreEqual((Tool.None, true), (s.View.Annotations.Tool, s.View.Area != null));
        s.View.StepBack();
        Assert.IsNull(s.View.Area);
        s.View.StepBack();
        Assert.AreEqual(OverlayAction.Cancel, s.Results.Single().Action);
    });

    [TestMethod]
    public void Pictures_to_look_at() => Ui.Run(() =>
    {
        using (var s = new Session()) { s.View.PointerMove(new(530, 331)); s.View.SetMode(OverlayMode.Screenshot); s.Snapshot("overlay-2-start"); }
        using (var s = new Session()) s.Drag(160, 130, 720, 420, release: false).Snapshot("overlay-3-dragging", Left);
        using (var s = new Session())
        {
            s.Drag(1500, 300, 2300, 800).Press(Key.A).Drag(2200, 700, 1900, 480);
            s.View.PointerMove(new(2000, 700));
            s.View.TogglePalette(true);
            s.Snapshot("overlay-4-mixed-scaling", Right);
        }
        using (var s = new Session())
        {
            s.View.PointerMove(new(600, 300));
            s.Press(Key.A, ModifierKeys.Control);
            s.View.UpdateLayout();
            s.View.Tips.Show(s.View.Tools.Buttons.First(), beside: true);
            s.Snapshot("overlay-5-whole-monitor", Left);
        }
        using (var s = new Session(OverlayMode.PickColor)) { s.View.PointerMove(new(900, 660)); s.View.SetMode(OverlayMode.PickColor); s.Snapshot("overlay-6-color", Left); }
        using (var s = new Session(OverlayMode.Ruler)) { s.View.PointerMove(new(2400, 960)); s.View.SetMode(OverlayMode.Ruler); s.Snapshot("overlay-7-ruler", Right); }
        using (var s = new Session(OverlayMode.Ruler)) s.Drag(120, 180, 640, 420).Snapshot("overlay-8-ruler-box", Left);
        using (var s = new Session())
        {
            s.Drag(300, 300, 339, 323);
            s.View.UpdateLayout();
            s.View.Tips.Show(s.View.Actions.Buttons[2], beside: false);
            s.Snapshot("overlay-9-tiny", Left);
        }
    });
}
