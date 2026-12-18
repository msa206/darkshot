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
    public void C_opens_the_color_picker_and_goes_back() => Ui.Run(() =>
    {
        using (var s = new Session())
        {
            s.Drag(100, 100, 900, 600, release: false);
            Assert.IsFalse(s.View.ShowsMagnifier, "not while selecting");
            s.View.PointerUp(new(900, 600));
            s.Press(Key.A).Drag(300, 300, 500, 400);
            var area = s.View.Area;
            s.View.PointerDown(new(300, 450)); // halfway through another arrow
            s.View.PointerMove(new(500, 500));
            s.Press(Key.C);
            Assert.AreEqual((OverlayMode.PickColor, true), (s.View.Mode, s.View.ShowsMagnifier));
            s.View.KeyPress(Key.C, ModifierKeys.None, isRepeat: true);
            Assert.AreEqual(OverlayMode.PickColor, s.View.Mode, "holding C doesn't flip back");
            s.View.PointerUp(new(500, 500));
            s.Press(Key.C);
            Assert.AreEqual((OverlayMode.Screenshot, false), (s.View.Mode, s.View.ShowsMagnifier));
            Assert.AreEqual((area, 1), (s.View.Area, s.View.Annotations.Items.Count), "the selection and the finished arrow are still there");
            s.Snapshot("overlay-10-back-from-color", Left);
        }
        using (var s = new Session(OverlayMode.Ruler)) Assert.AreEqual(OverlayMode.Ruler, s.Press(Key.C).Press(Key.C).View.Mode);
        using (var s = new Session(OverlayMode.PickColor)) Assert.AreEqual(OverlayMode.PickColor, s.Press(Key.C).View.Mode, "nothing to go back to");
    });

    private static int[] Steps(Session s) => [.. s.View.Annotations.Items.OfType<StepAnnotation>().Select(a => a.Number)];

    /// <summary>A selection with steps 100 apart, starting at 200, 300.</summary>
    private static Session WithSteps(int count)
    {
        var s = new Session();
        s.Drag(100, 100, 1100, 700).Press(Key.N);
        for (int i = 0; i < count; i++) s.Click(200 + i * 100, 300);
        s.View.PointerMove(new(600, 600));
        return s;
    }

    [TestMethod]
    public void Steps_can_be_moved() => Ui.Run(() =>
    {
        using var s = WithSteps(3);
        var canvas = s.View.Annotations;
        StepAnnotation Second() => canvas.Items.OfType<StepAnnotation>().Single(a => a.Number == 2);
        Assert.AreEqual((Cursors.None, true), (s.View.Cursor, canvas.ShowsNextItem), "the next step is the pointer");

        s.View.PointerMove(new(305, 302));
        Assert.AreEqual((Cursors.Hand, false), (s.View.Cursor, canvas.ShowsNextItem));
        var before = Second().Center;
        s.Drag(305, 302, 405, 402);
        Assert.AreEqual(before + new Vector(100, 100), Second().Center, "it keeps its distance to the mouse");
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Steps(s), "no new one was placed");
        s.Press(Key.Z, ModifierKeys.Control);
        Assert.AreEqual(before, Second().Center, "a move is one undo");
        s.Press(Key.Y, ModifierKeys.Control);
        Assert.AreEqual(before + new Vector(100, 100), Second().Center);

        s.Drag(400, 400, 401, 401);
        Assert.AreEqual(before + new Vector(100, 100), Second().Center, "a click that slips a pixel isn't a move");
        s.Drag(400, 400, 1250, 400);
        Assert.AreEqual(s.View.Area!.Value.Right, Second().Center.X, "it can't get lost outside the selection");
        s.Press(Key.Z, ModifierKeys.Control);

        s.Drag(400, 400, 500, 500, release: false).Press(Key.Escape);
        s.View.PointerUp(new(500, 500));
        Assert.AreEqual((before + new Vector(100, 100), 0), (Second().Center, s.Results.Count), "Esc puts it back");

        var area = s.View.Area;
        s.Press(Key.N).Drag(400, 400, 450, 450); // the tool is put away now
        Assert.AreEqual((before + new Vector(150, 150), area), (Second().Center, s.View.Area));
        s.Drag(700, 600, 710, 610);
        Assert.AreNotEqual(area, s.View.Area, "next to a step, dragging still moves the selection");
        s.Press(Key.Z, ModifierKeys.Control);

        s.Press(Key.A).Drag(400, 400, 600, 500);
        Assert.AreEqual((4, before + new Vector(100, 100)), (canvas.Items.Count, Second().Center), "arrows can start on a step");
        s.Press(Key.A).Click(400, 400);
        s.View.PointerDown(new(400, 400), clicks: 2);
        Assert.AreEqual(OverlayAction.Copy, s.Results.Single().Action);
    });

    [TestMethod]
    public void Stamps_are_placed_moved_and_erased() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 70, 979, 689).Press(Key.I);
        var canvas = s.View.Annotations;
        Stamp[] Stamps() => [.. canvas.Items.OfType<StampAnnotation>().Select(a => a.Stamp)];
        s.View.PointerMove(new(300, 300));
        Assert.AreEqual((Cursors.None, true), (s.View.Cursor, canvas.ShowsNextItem), "the next stamp is the pointer");

        s.Click(300, 300).Press(Key.D2).Click(400, 300);
        s.View.Tools.Buttons.Single(b => b.Label == "Star").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        s.Click(500, 300);
        CollectionAssert.AreEqual(new[] { Stamp.Check, Stamp.Cross, Stamp.Star }, Stamps());
        Assert.AreEqual(Stamp.Star, canvas.Stamp);

        s.View.PointerMove(new(405, 303));
        Assert.AreEqual((Cursors.Hand, false), (s.View.Cursor, canvas.ShowsNextItem));
        s.Drag(405, 303, 455, 353);
        Assert.AreEqual((new Point(450.5, 350.5), 3), (canvas.Items.OfType<StampAnnotation>().ElementAt(1).Center, canvas.Items.Count), "moved, not placed");
        s.View.RightClick(new(450, 350));
        CollectionAssert.AreEqual(new[] { Stamp.Check, Stamp.Star }, Stamps());
        s.Press(Key.Z, ModifierKeys.Control);
        Assert.AreEqual(3, canvas.Items.Count, "erasing is one undo");

        s.Press(Key.N).Click(600, 300); // steps don't pick up stamps, and the other way round
        Assert.AreEqual(4, canvas.Items.Count);
        s.Press(Key.I).Click(600, 300);
        Assert.AreEqual(5, canvas.Items.Count);
        s.Press(Key.I).Drag(300, 300, 300, 400);
        Assert.AreEqual(new Point(300.5, 400.5), canvas.Items.OfType<StampAnnotation>().First().Center, "without a tool, stamps move too");
    });

    [TestMethod]
    public void Steps_can_be_erased() => Ui.Run(() =>
    {
        using (var s = WithSteps(4))
        {
            s.View.RightClick(new(300, 300));
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Steps(s), "the rest moves up");
            Assert.AreEqual((Tool.Step, 4), (s.View.Annotations.Tool, s.View.Annotations.NextNumber));
            s.Press(Key.Z, ModifierKeys.Control);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, Steps(s));
            s.View.PointerMove(new(500, 300));
            s.Press(Key.Delete);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Steps(s));
            s.View.PointerMove(new(600, 600));
            s.Press(Key.Delete);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Steps(s), "nothing under the mouse");
            s.View.RightClick(new(600, 600));
            Assert.AreEqual(Tool.None, s.View.Annotations.Tool, "next to a step it's a step back");
            s.View.RightClick(new(200, 300));
            CollectionAssert.AreEqual(new[] { 1, 2 }, Steps(s), "also without the tool");
        }
        using (var s = WithSteps(3)) // 1 2 3 7 8
        {
            s.Press(Key.D7).Click(500, 300).Click(600, 300);
            s.View.RightClick(new(300, 300));
            CollectionAssert.AreEqual(new[] { 1, 2, 7, 8 }, Steps(s), "a gap made on purpose stays");
        }
        using (var s = WithSteps(3)) // 1 2 3 2
        {
            s.Press(Key.D2).Click(500, 300);
            s.View.RightClick(new(300, 300));
            CollectionAssert.AreEqual(new[] { 1, 3, 2 }, Steps(s), "there's still a 2");
        }
    });

    [TestMethod]
    public void Step_numbers_can_be_typed() => Ui.Run(() =>
    {
        using (var s = WithSteps(2))
        {
            var canvas = s.View.Annotations;
            s.Press(Key.D5).Click(400, 300).Click(500, 300);
            CollectionAssert.AreEqual(new[] { 1, 2, 5, 6 }, Steps(s));
            s.Press(Key.Z, ModifierKeys.Control).Press(Key.Z, ModifierKeys.Control);
            Assert.AreEqual(5, canvas.NextNumber, "undo brings the typed number back");
            s.Press(Key.Y, ModifierKeys.Control).Press(Key.Y, ModifierKeys.Control);

            s.View.PointerMove(new(600, 600));
            s.Press(Key.NumPad4).Click(600, 300);
            Assert.AreEqual(7, canvas.NextNumber, "5 and 6 are taken");
            s.View.PointerMove(new(600, 600));
            s.Press(Key.D1).Press(Key.D2);
            Assert.AreEqual(12, canvas.NextNumber);
            Ui.Settle(1100);
            s.Press(Key.D3);
            Assert.AreEqual(3, canvas.NextNumber, "after a pause it's a new number");

            s.View.PointerMove(new(300, 300)); // the 2
            s.Press(Key.D1).Press(Key.D5);
            CollectionAssert.AreEqual(new[] { 1, 15, 5, 6, 4 }, Steps(s));
            s.Press(Key.Z, ModifierKeys.Control);
            CollectionAssert.AreEqual(new[] { 1, 2, 5, 6, 4 }, Steps(s), "two digits are one change");
            s.Press(Key.D2).Press(Key.D0); // starts with the number it already has
            CollectionAssert.AreEqual(new[] { 1, 20, 5, 6, 4 }, Steps(s));
            s.Press(Key.Z, ModifierKeys.Control);
            CollectionAssert.AreEqual(new[] { 1, 2, 5, 6, 4 }, Steps(s));
            s.View.KeyPress(Key.D9, ModifierKeys.None, isRepeat: true);
            CollectionAssert.AreEqual(new[] { 1, 2, 5, 6, 4 }, Steps(s), "holding a key doesn't type it again");

            s.Drag(300, 300, 350, 350, release: false).Press(Key.D8);
            s.View.PointerMove(new(400, 400));
            s.View.PointerUp(new(400, 400));
            CollectionAssert.AreEqual(new[] { 1, 2, 5, 6, 4 }, Steps(s), "not during a drag");
        }
        using (var s = WithSteps(1))
        {
            s.Press(Key.N).Press(Key.D5); // the tool is put away, and the mouse isn't on a step
            Assert.AreEqual(2, s.View.Annotations.NextNumber);
        }
    });

    [TestMethod]
    public void The_next_step_only_shows_where_a_click_places_it() => Ui.Run(() =>
    {
        using var s = WithSteps(2);
        var canvas = s.View.Annotations;
        s.Press(Key.D7).Snapshot("overlay-12-next-step", Left);
        Assert.AreEqual(2, canvas.Items.Count, "it isn't part of the picture");
        foreach (var (x, y, where) in new[] { (100, 400, "the edge"), (50, 400, "outside"), (300, 300, "a step") })
        {
            s.View.PointerMove(new(x, y));
            Assert.AreEqual((false, false), (canvas.ShowsNextItem, s.View.Cursor == Cursors.None), where);
        }
        s.View.PointerMove(new(600, 600));
        s.Press(Key.C);
        Assert.AreEqual((false, false), (canvas.ShowsNextItem, s.View.Cursor == Cursors.None), "the color picker");
        s.Press(Key.C);
        Assert.IsTrue(canvas.ShowsNextItem);
        s.Press(Key.A);
        Assert.IsFalse(canvas.ShowsNextItem);
    });

    [TestMethod]
    public void The_size_of_the_next_line_shows_at_the_mouse() => Ui.Run(() =>
    {
        using var s = new Session();
        var canvas = s.View.Annotations;
        s.Drag(100, 100, 900, 600);
        s.View.PointerMove(new(500, 400));
        foreach (var (key, width) in new[] { (Key.R, 4.0), (Key.A, 4), (Key.L, 4), (Key.P, 4), (Key.H, 20) })
            Assert.AreEqual((new Point(500.5, 400.5), width), (s.Press(key).View.Annotations.Brush!.Center, canvas.Brush!.Width), key.ToString());
        foreach (var key in new[] { Key.H, Key.T, Key.N, Key.B }) Assert.IsNull(s.Press(key).View.Annotations.Brush, "no tool, text, steps and pixelate");

        s.Press(Key.R);
        for (int i = 0; i < 8; i++) s.View.Wheel(1);
        Assert.AreEqual(12, canvas.Brush!.Width, "the wheel shows right away");
        Assert.AreEqual(Cursors.None, s.View.Cursor, "the size is the pointer");
        Ui.Settle();
        var picture = Fake.Render(s.View, 2880, 1120);
        bool IsInk(int x, int y) => (picture[x, y] & 0xFFFFFF) == (uint)(canvas.Color.R << 16 | canvas.Color.G << 8 | canvas.Color.B);
        Assert.AreEqual((true, true, false, false), (IsInk(495, 400), IsInk(505, 400), IsInk(493, 400), IsInk(507, 400)), "as thick as the line");

        s.Press(Key.H);
        picture = Fake.Render(s.View, 2880, 1120);
        Assert.AreEqual((true, false), (picture[477, 377] != picture[470, 370], picture[473, 377] != picture[470, 370]), "the highlighter's is a square, 52 wide");
        s.Press(Key.R);

        s.Drag(300, 300, 400, 380, release: false);
        Assert.AreEqual((new Point(400.5, 380.5), 12.0, Cursors.None), (canvas.Brush!.Center, canvas.Brush.Width, s.View.Cursor), "the crosshair stays the same");
        s.View.Wheel(1);
        Assert.AreEqual(12, canvas.Brush!.Width, "like the box that's being drawn");
        s.View.Wheel(-1);
        s.View.PointerMove(new(1000, 380));
        Assert.AreEqual((null, Cursors.Cross), (canvas.Brush, s.View.Cursor), "outside the selection");
        s.Press(Key.Escape);
        s.View.PointerMove(new(400, 380));
        s.Drag(300, 300, 400, 380, release: false).Press(Key.Escape);
        Assert.AreEqual((true, Cursors.None), (canvas.Brush != null, s.View.Cursor), "Esc drops the box, not the pointer");
        s.Drag(300, 300, 400, 380);
        Assert.IsNotNull(canvas.Brush);
        Assert.AreEqual(1, canvas.Items.Count, "it isn't part of the picture");
        foreach (var (x, y, where) in new[] { (100, 400, "the edge"), (50, 400, "outside") })
        {
            s.View.PointerMove(new(x, y));
            Assert.IsNull(canvas.Brush, where);
        }
        s.View.PointerMove(new(500, 400));
        Assert.IsNotNull(canvas.Brush);
        s.Press(Key.C);
        Assert.IsNull(canvas.Brush, "the color picker");

        using var other = new Session();
        other.Drag(1500, 300, 2300, 800).Press(Key.L);
        other.View.PointerMove(new(2000, 600));
        Assert.AreEqual(6, other.View.Annotations.Brush!.Width, "on a monitor at 150%");
    });

    [TestMethod]
    public void Pixelate_has_one_size_and_the_normal_crosshair() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 100, 900, 600).Press(Key.B);
        s.View.PointerMove(new(500, 400));
        Assert.AreEqual((null, Cursors.Cross), (s.View.Annotations.Brush, s.View.Cursor));
        s.View.Wheel(1);
        Assert.AreEqual(4, s.View.Annotations.Size, "the next line doesn't get thicker either");
        s.Drag(300, 300, 400, 380, release: false);
        Assert.AreEqual((null, Cursors.Cross), (s.View.Annotations.Brush, s.View.Cursor));
    });

    /// <summary>An underline from a shaky hand.</summary>
    private static Point[] Shaky(double scale = 1) =>
        [.. Enumerable.Range(0, 101).Select(i => new Point((200 + i * 3) * scale, (300 + 2 * Math.Sin(i / 1.6) + Math.Sin(i / 2.9)) * scale))];

    [TestMethod]
    public void The_pen_steadies_the_hand() => Ui.Run(() =>
    {
        using var s = new Session();
        s.Drag(100, 70, 979, 689).Press(Key.P);
        var drawn = Shaky();
        s.View.PointerMove(drawn[0]);
        s.View.PointerDown(drawn[0]);
        foreach (var p in drawn[1..^1]) s.View.PointerMove(p);
        s.View.PointerUp(drawn[^1]);

        var line = ((StrokeAnnotation)s.View.Annotations.Items.Single()).Line;
        Assert.IsTrue((line[0] - drawn[0]).Length < 1 && (line[^1] - drawn[^1]).Length < 1, "it starts and ends at the mouse");
        Assert.IsTrue(drawn.Max(p => Math.Abs(p.Y - 300)) > 2.5);
        Assert.IsTrue(line.Where(p => p.X is > 215 and < 485).Max(p => Math.Abs(p.Y - 300)) < 1, "the shake is gone");
    });

    [TestMethod]
    public void Steadying_keeps_the_shape()
    {
        static double Off(IEnumerable<Point> line, Func<Point, double> distance) => line.Max(p => Math.Abs(distance(p)));
        static Point[] Circle(double radius) =>
            [.. Enumerable.Range(0, 49).Select(i => new Point(300 + radius * Math.Cos(i * Math.PI / 24), 300 + radius * Math.Sin(i * Math.PI / 24)))];

        foreach (double radius in new[] { 8, 20, 80 }) // from a small letter to a ring around something
            Assert.IsTrue(Off(Stabilizer.Smooth(Circle(radius), 1), p => (p - new Point(300, 300)).Length - radius) < radius * 0.08, $"a circle of {radius}");

        Point[] corner = [.. Enumerable.Range(0, 31).Select(i => new Point(200 + i * 4, 200)), .. Enumerable.Range(1, 30).Select(i => new Point(320, 200 + i * 4))];
        Assert.IsTrue(Stabilizer.Smooth(corner, 1).Min(p => (p - new Point(320, 200)).Length) < 7, "a corner stays a corner");

        // What's already drawn stays put while the line goes on.
        var drawn = Shaky();
        var (some, all) = (Stabilizer.Smooth(drawn[..90], 1), Stabilizer.Smooth(drawn, 1));
        for (int i = 0; i < 90; i++) Assert.IsTrue((some[i] - all[i]).Length < 0.01);

        // The same at any scaling, and the same numbers as in the Mac app's tests.
        var big = Stabilizer.Smooth(Shaky(2), 2);
        Assert.AreEqual(all.Count, big.Count);
        for (int i = 0; i < all.Count; i++) Assert.IsTrue((big[i] - (all[i] + (Vector)all[i])).Length < 0.001);
        foreach (var (i, x, y) in new[] { (5, 209.494, 300.392), (40, 276.570, 300.162), (100, 391.718, 299.997) })
            Assert.IsTrue((all[i] - new Point(x, y)).Length < 0.002);
    }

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
        using (var s = new Session()) { s.View.PointerMove(new(900, 660)); s.Press(Key.C).Snapshot("overlay-11-color-from-screenshot", Left); }
        using (var s = new Session(OverlayMode.Ruler)) { s.View.PointerMove(new(2400, 960)); s.View.SetMode(OverlayMode.Ruler); s.Snapshot("overlay-7-ruler", Right); }
        using (var s = new Session(OverlayMode.Ruler)) s.Drag(120, 180, 640, 420).Snapshot("overlay-8-ruler-box", Left);
        using (var s = new Session())
        {
            s.Drag(300, 300, 339, 323);
            s.View.UpdateLayout();
            s.View.Tips.Show(s.View.Actions.Buttons[2], beside: false);
            s.Snapshot("overlay-9-tiny", Left);
        }
        using (var s = new Session())
        {
            s.Drag(100, 70, 979, 689).Press(Key.I);
            for (int i = 0; i < StampAnnotation.All.Count; i++) s.Press(Key.D1 + i).Click(200 + i * 90, 300);
            s.View.Annotations.Size = 10;
            for (int i = 0; i < StampAnnotation.All.Count; i++) s.Press(Key.D1 + i).Click(200 + i * 110, 450);
            s.Press(Key.D2).View.PointerMove(new(700, 600));
            s.Snapshot("overlay-16-stamps", Left);
        }
        foreach (var (key, name) in new[] { (Key.R, "box"), (Key.H, "highlighter") })
        {
            using var s = new Session();
            s.Drag(100, 70, 979, 689).Press(key).View.PointerMove(new(400, 300));
            s.View.Annotations.Size = 10;
            s.Snapshot($"overlay-13-size-{name}", Left);
            s.Drag(400, 300, 620, 420, release: false).Snapshot($"overlay-14-drawing-{name}", Left);
        }
        using (var s = new Session())
        {
            s.Drag(100, 70, 979, 689).Press(Key.P);
            var line = Shaky();
            s.View.PointerMove(line[0]);
            s.View.PointerDown(line[0]);
            foreach (var p in line) s.View.PointerMove(p);
            s.Snapshot("overlay-15-steady-pen", Left);
        }
    });
}
