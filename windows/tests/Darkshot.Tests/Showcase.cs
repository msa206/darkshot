using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot.Tests;

/// <summary>
/// Makes the pictures for the README: the real overlay on a made-up desktop, so there's never a real screen in them.
/// Only runs when the DARKSHOT_SHOWCASE environment variable says which folder they go in.
/// </summary>
[TestClass]
public class Showcase
{
    private const double Scale = 1.25;
    private static readonly PxRect Screen = new(0, 0, 1600, 1000), Shop = new(40, 40, 1010, 870), Photo = new(1020, 90, 530, 430), Notes = new(1090, 570, 430, 320);
    private static readonly PxRect Page = new(236, 140, 768, 746);
    private static readonly Color Paper = Colors.White, Dark = Color.FromRgb(0x1C, 0x22, 0x2E), Soft = Color.FromRgb(0x6B, 0x75, 0x86), Blue = Color.FromRgb(0x2F, 0x6F, 0xEB);
    private static readonly string? Folder = Environment.GetEnvironmentVariable("DARKSHOT_SHOWCASE");

    [TestMethod]
    public void Pictures_for_the_readme()
    {
        if (string.IsNullOrEmpty(Folder)) return;
        Directory.CreateDirectory(Folder);
        Ui.Run(() =>
        {
            Annotated(); Windows(); PenAndLines(); Palette(); Changing(); StepsAndStamps(); Reopened(); OneScreen(); Saved(); PathCopied();
            Colors_(); Ruler(); Text(); Scrolling(); Recording(); TrayMenu(); Settings_();
        });
    }

    [TestMethod]
    public void Demo_for_the_readme()
    {
        if (string.IsNullOrEmpty(Folder)) return;
        Directory.CreateDirectory(Folder);
        Ui.Run(() => { Demo(); UndoDemo(); });
    }

    // ---- The pictures ----

    private static void Annotated()
    {
        using var s = Start();
        s.Drag(Page.X, Page.Y, Page.Right - 1, Page.Bottom - 1);
        s.Press(Key.B).Drag(488, 624, 712, 884);
        Ink(s.Press(Key.R), 3).Drag(499, 206, 737, 306);
        s.Press(Key.H).Drag(256, 689, 456, 689);
        Ink(s.Press(Key.A), 0).Drag(568, 504, 704, 412);
        s.Press(Key.T).Click(384, 500);
        s.View.Annotations.TypeForTest("Best week yet!");
        s.Click(960, 160).Press(Key.N).Click(499, 206).Click(488, 624);
        s.Press(Key.I).Press(Key.D1).Click(858, 642).Press(Key.D2).Click(858, 826);
        s.Press(Key.A).View.PointerMove(new(640, 172));
        Save(s, "annotate");
    }

    private static void Windows()
    {
        using var s = Start();
        s.View.PointerMove(new(1290, 330));
        s.View.SetMode(OverlayMode.Screenshot);
        Save(s, "window", mouse: new(1290, 330));
    }

    private static void StepsAndStamps()
    {
        using var s = Start();
        s.Drag(Page.X, 576, Page.Right - 1, Page.Bottom - 1);
        s.Press(Key.N).Click(322, 642).Click(322, 688).Click(322, 734);
        s.Press(Key.I);
        foreach (var (key, y) in new[] { (Key.D1, 642), (Key.D4, 688), (Key.D3, 734), (Key.D5, 780), (Key.D2, 826), (Key.D6, 846) }) s.Press(key).Click(858, y);
        s.Press(Key.D1).View.PointerMove(new(690, 780));
        Save(s, "stamps", new(160, 310, 1040, 650));
    }

    /// <summary>The top half of the page with a box, an arrow and a text on it.</summary>
    private static OverlayTests.Session Drawn()
    {
        var s = Start();
        s.Drag(Page.X, Page.Y, Page.Right - 1, 575);
        s.Press(Key.R).Drag(499, 206, 737, 306).Press(Key.A).Drag(568, 504, 704, 412);
        s.Press(Key.T).Click(384, 500);
        s.View.Annotations.TypeForTest("Best week yet!");
        return s.Click(960, 160);
    }

    private static void Changing()
    {
        using var s = Drawn();
        s.Press(Key.V).Click(636, 458);
        s.View.PointerMove(new(704, 412));
        Save(s, "change", new(170, 30, 1040, 650), mouse: new(704, 412));
    }

    private static void PenAndLines()
    {
        using var s = Start();
        s.Drag(Page.X, Page.Y, Page.Right - 1, 575);
        Ink(s.Press(Key.L), 3).Drag(284, 508, 955, 392);
        Ink(s, 1).Drag(268, 366, 380, 366);
        Ink(s.Press(Key.P), 0);
        var circle = Enumerable.Range(0, 91).Select(i => i / 90.0 * 2.15 * Math.PI - 2.2).Select(a => new Point(574 + (76 + a * 1.5) * Math.Cos(a), 267 + (27 + a) * Math.Sin(a))).ToList();
        s.View.PointerMove(circle[0]);
        s.View.PointerDown(circle[0]);
        foreach (var p in circle) s.View.PointerMove(p);
        s.View.PointerUp(circle[^1]);
        s.View.PointerMove(new(800, 180));
        Save(s, "pen", new(170, 30, 1040, 650));
    }

    private static void Palette()
    {
        using var s = Start();
        s.Drag(Page.X, Page.Y, Page.Right - 1, 575);
        s.Press(Key.A);
        foreach (var (color, size, i) in new[] { (Theme.Inks[0].Color, 2, 0), (Theme.Inks[1].Color, 5, 1), (Theme.Inks[3].Color, 9, 2), (Color.FromRgb(0x7B, 0x2F, 0xF7), 14, 3) })
        {
            s.View.Annotations.Color = color;
            s.View.Annotations.Size = size;
            s.Drag(350 + i * 152, 525, 450 + i * 152, 400);
        }
        s.View.PointerMove(new(1250, 650));
        s.View.UpdateLayout();
        s.View.TogglePalette(true);
        Save(s, "palette", new(310, 30, 1040, 650));
    }

    private static void Reopened()
    {
        var desktop = Desktop();
        using var before = Drawn();
        using var s = new OverlayTests.Session(shot: desktop);
        s.View.Restore(before.View.Area!.Value, before.View.Annotations.Items);
        s.View.PointerMove(new(850, 700));
        Save(s, "reopen", new(170, 30, 1040, 650), new(850, 700), "Ctrl  Alt  PrtScn", new(420, 640));
    }

    private static void OneScreen()
    {
        PxRect right = new(1600, 0, 900, 1000), photo = new(1640, 60, 820, 560), notes = new(1700, 660, 430, 290);
        var pixels = Fake.Draw(2500, 1000, dc =>
        {
            dc.DrawImage(Desktop().Pixels.ToBitmap(), Screen.ToRect());
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1F, 0x5C, 0x5A), Color.FromRgb(0x2C, 0x3E, 0x6B), 60), null, right.ToRect());
            DrawPhotoWindow(dc, photo.ToRect());
            DrawNotes(dc, notes.ToRect());
        });
        var shot = new ScreenShot
        {
            Pixels = pixels, Origin = new(0, 0), Windows = [photo, notes, Photo, Notes, Shop],
            Monitors = [new(Screen, Screen with { Height = 952 }, Scale, true), new(right, right, Scale, false)],
        };
        using var s = new OverlayTests.Session(shot: shot);
        s.View.SelectScreen(2);
        s.View.PointerMove(new(1250, 700));
        Save(s, "screen", new(900, 0, 1600, 1000), new(1250, 700), "Alt  2", new(1250, 921));
    }

    private static void Saved()
    {
        var picture = On(Desktop().Pixels, (Scaled((FrameworkElement)Toast(("Saved", "768 × 746, 2026-12-22_10-30-05.png"))), size => new(Screen.Width - size.Width, 952 - size.Height)));
        Write(Finished(picture, new(1470, 912), Cursors.Arrow, null).Crop(new(960, 600, 640, 400)), "save");
    }

    private static void PathCopied()
    {
        using var s = Drawn();
        s.View.UpdateLayout();
        var button = s.View.Actions.Buttons[3];
        s.View.Tips.Show(button, beside: false);
        var at = button.TransformToAncestor(s.View).Transform(new(button.ActualWidth / 2, button.ActualHeight / 2));
        Save(s, "path", new(460, 330, 640, 400), at, cursor: Cursors.Arrow);
    }

    private static void TrayMenu()
    {
        var menu = WindowTests.TrayMenu();
        menu.Margin = new(0);
        Scaled(menu);
        PixelBuffer picture;
        using (Fake.Host(menu))
        {
            Ui.Settle();
            menu.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            picture = Fake.Render(menu, (int)menu.DesiredSize.Width, (int)menu.DesiredSize.Height);
        }
        var at = new Rect(Screen.Width - picture.Width - 4, 966 - picture.Height, picture.Width, picture.Height);
        var desktop = Desktop().Pixels;
        var whole = Fake.Draw(desktop.Width, desktop.Height, dc =>
        {
            dc.DrawImage(desktop.ToBitmap(), desktop.Bounds.ToRect());
            dc.PushClip(new RectangleGeometry(at, 10, 10));
            dc.DrawImage(picture.ToBitmap(), at);
            dc.Pop();
        });
        Write(Finished(whole, new(1500, 974), Cursors.Arrow, null).Crop(new(800, 500, 800, 500)), "menu");
    }

    private static void Colors_()
    {
        using var s = Start(OverlayMode.PickColor);
        s.View.PointerMove(new(1300, 236));
        s.View.SetMode(OverlayMode.PickColor);
        Save(s, "color", new(800, 40, 800, 500), mouse: new(1300, 236));
    }

    private static void Ruler()
    {
        using var s = Start(OverlayMode.Ruler);
        s.View.PointerMove(new(888, 160));
        s.View.SetMode(OverlayMode.Ruler);
        Save(s, "ruler", new(400, 100, 800, 500), mouse: new(888, 160));
    }

    private static void Text()
    {
        using var s = Start(OverlayMode.GrabText);
        s.Drag(1106, 626, 1440, 838, release: false);
        Save(s, "text", new(800, 450, 800, 500), mouse: new(1440, 838));
    }

    private static void Scrolling()
    {
        var editor = new EditorWindow(LongPage(), Theme.Inks[0].Color);
        Write(WindowTests.Picture(editor, 1000, 1450), "scroll");
    }

    private static void Recording()
    {
        var area = new PxRect(250, 326, 735, 236);
        var bar = new RecordBar("Win + Shift + G", () => { }, () => { });
        bar.Update(TimeSpan.FromSeconds(7.4), 1_240_000);
        var frame = new Border { BorderBrush = Theme.Recording, BorderThickness = new(3), CornerRadius = new(2), Width = area.Width + 6, Height = area.Height + 6 };
        Write(On(Desktop().Pixels, (frame, _ => new(area.X - 3, area.Y - 3)), (Scaled(new FloatingPanel { Margin = new(14), Padding = new(6), Child = bar }), size => new(area.X + (area.Width - size.Width) / 2, area.Bottom))).Crop(new(220, 180, 800, 500)), "record");
    }

    private static void Settings_()
    {
        var window = new SettingsWindow(new Settings { SaveFolder = @"C:\Users\someone\Pictures\Screenshots" }, _ => true);
        Write(WindowTests.Picture(window, 584), "settings");
    }

    // ---- The demo ----

    private static void Demo()
    {
        const int fps = 15;
        var (width, height) = (1200, 750);
        var writer = new GifWriter(width, height);
        double time = 0;
        Point mouse = new(900, 640);
        string? keys = null;

        void Frame(PixelBuffer picture, Cursor? cursor)
        {
            writer.Add(Finished(picture, mouse, cursor, keys).Shrink(width, height), TimeSpan.FromSeconds(time));
            time += 1.0 / fps;
        }
        var desktop = Desktop();
        for (int i = 0; i < fps; i++) { Frame(desktop.Pixels, Cursors.Arrow); if (i == fps / 2) keys = "PrtScn"; }

        using var s = new OverlayTests.Session(shot: desktop);
        void Show(double seconds = 0)
        {
            var picture = Fake.Render(s.View, Screen.Width, Screen.Height);
            for (int i = 0; i < Math.Max(1, seconds * fps); i++) Frame(picture, s.View.Cursor);
        }
        void Go(double x, double y, double seconds)
        {
            var from = mouse;
            int steps = (int)Math.Max(1, seconds * fps);
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps, eased = t * t * (3 - 2 * t);
                mouse = from + (new Point(x, y) - from) * eased;
                s.View.PointerMove(mouse);
                Show();
            }
        }
        void Drag(double x1, double y1, double x2, double y2, double seconds)
        {
            Go(x1, y1, 0.45);
            s.View.PointerDown(mouse);
            Go(x2, y2, seconds);
            s.View.PointerUp(mouse);
            Show(0.15);
        }
        void Press(Key key, string label, double seconds = 0.3) { keys = label; s.Press(key); Show(seconds); }

        s.View.PointerMove(mouse);
        s.View.SetMode(OverlayMode.Screenshot);
        Show(0.5);
        keys = "Drag";
        Drag(Page.X, Page.Y, Page.Right - 1, Page.Bottom - 1, 1);
        Show(0.3);
        Press(Key.A, "A");
        Drag(568, 504, 704, 412, 0.5);
        Press(Key.T, "T");
        Go(384, 500, 0.4);
        s.View.PointerDown(mouse);
        s.View.PointerUp(mouse);
        const string text = "Best week yet!";
        for (int i = 1; i <= text.Length; i++) { s.View.Annotations.TypeForTest(text[..i]); Ui.Settle(1); Show(); }
        s.View.Annotations.CommitText();
        Show(0.3);
        Press(Key.B, "B");
        Drag(488, 624, 712, 884, 0.7);
        Press(Key.N, "N");
        foreach (var (x, y) in new[] { (250, 208), (502, 208), (754, 208) }) { Go(x, y, 0.35); s.View.PointerDown(mouse); s.View.PointerUp(mouse); Show(0.1); }
        Press(Key.None, "Ctrl C", 0.6);
        s.Press(Key.C, ModifierKeys.Control);
        Assert.AreEqual(OverlayAction.Copy, s.Results.Single().Action);

        keys = null;
        var content = (FrameworkElement)Toast(new("Copied and saved", "768 × 746, 2026-12-22_10-30-05.png"));
        var done = On(desktop.Pixels, (Scaled(content), size => new(Screen.Width - size.Width, 952 - size.Height)));
        for (int i = 0; i < 2.4 * fps; i++) Frame(done, Cursors.Arrow);
        for (int i = 0; i < fps / 2; i++) Frame(desktop.Pixels, Cursors.Arrow);
        File.WriteAllBytes(Path.Combine(Folder!, "demo.gif"), writer.Finish(TimeSpan.FromSeconds(time)));
    }

    private static void UndoDemo()
    {
        var part = new PxRect(170, 30, 1040, 650);
        var (width, height) = (800, 500);
        var writer = new GifWriter(width, height);
        double time = 0;
        using var s = Drawn();
        var mouse = new Point(850, 700);
        s.Press(Key.N).Click(256, 206).Click(499, 206).Press(Key.V).View.PointerMove(mouse);
        void Show(string? keys, double seconds)
        {
            Ui.Settle();
            var picture = Finished(Fake.Render(s.View, Screen.Width, Screen.Height), mouse, s.View.Cursor, keys, new(420, 640));
            writer.Add(picture.Crop(part).Shrink(width, height), TimeSpan.FromSeconds(time));
            time += seconds;
        }
        int all = s.View.Annotations.Items.Count;
        Show(null, 1);
        for (int i = 0; i < all; i++) { s.Press(Key.Z, ModifierKeys.Control); Show("Ctrl  Z", 0.55); }
        Assert.AreEqual(0, s.View.Annotations.Items.Count);
        Show(null, 0.5);
        for (int i = 0; i < all; i++) { s.Press(Key.Y, ModifierKeys.Control); Show("Ctrl  Y", 0.55); }
        Assert.AreEqual(all, s.View.Annotations.Items.Count);
        Show(null, 0.8);
        File.WriteAllBytes(Path.Combine(Folder!, "undo.gif"), writer.Finish(TimeSpan.FromSeconds(time)));
    }

    private static object Toast((string Title, string Detail) message)
    {
        var toast = Darkshot.Toast.ForTest(message.Title, message.Detail);
        var content = toast.Content;
        toast.Content = null!;
        return content;
    }

    // ---- Putting pictures together ----

    private static OverlayTests.Session Start(OverlayMode mode = OverlayMode.Screenshot) => new(mode, Desktop());

    private static OverlayTests.Session Ink(OverlayTests.Session s, int number)
    {
        s.View.Annotations.Color = Theme.Inks[number].Color;
        return s;
    }

    private static void Save(OverlayTests.Session s, string name, PxRect? part = null, Point? mouse = null, string? keys = null, Point? keysAt = null, Cursor? cursor = null)
    {
        Ui.Settle();
        var picture = Fake.Render(s.View, s.View.Shot.Pixels.Width, s.View.Shot.Pixels.Height);
        if (mouse is { } at) picture = Finished(picture, at, cursor ?? s.View.Cursor, keys, keysAt);
        Write(part is { } p ? picture.Crop(p) : picture, name);
    }

    private static void Write(PixelBuffer picture, string name) => File.WriteAllBytes(Path.Combine(Folder!, name + ".png"), Output.ToPng(picture));

    /// <summary>Adds the mouse, which Windows draws and not Darkshot, and the keys being pressed.</summary>
    private static PixelBuffer Finished(PixelBuffer picture, Point mouse, Cursor? cursor, string? keys, Point? keysAt = null) => Fake.Draw(picture.Width, picture.Height, dc =>
    {
        dc.DrawImage(picture.ToBitmap(), picture.Bounds.ToRect());
        if (cursor == Cursors.IBeam)
        {
            foreach (var (brush, w) in new[] { (Brushes.Black, 4.0), (Brushes.White, 1.5) })
                dc.DrawLine(new Pen(brush, w), mouse + new Vector(0, -13), mouse + new Vector(0, 13));
        }
        else if (cursor == Crosshair.At(Scale))
        {
            foreach (var (brush, w, arm) in new[] { (new SolidColorBrush(Color.FromArgb(0xD0, 0, 0, 0)), 4.5, 16.0), (Brushes.White, 2.0, 15.0) })
            {
                dc.DrawLine(new Pen(brush, w), mouse + new Vector(-arm, 0), mouse + new Vector(arm, 0));
                dc.DrawLine(new Pen(brush, w), mouse + new Vector(0, -arm), mouse + new Vector(0, arm));
            }
        }
        else if (cursor != Cursors.None) new StampAnnotation(mouse, Stamp.Pointer, new Ink(Colors.White, 2, 1)).Draw(dc);
        if (keys == null) return;
        var label = Fake.Text(keys, 26, Colors.White, true);
        var middle = keysAt ?? new Point(1305, 875);
        var cap = new Rect(middle.X - label.Width / 2 - 22, middle.Y - 27, label.Width + 44, 54);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xF0, 0x14, 0x16, 0x1B)), new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0x62, 0x72)), 1.5), cap, 11, 11);
        dc.DrawText(label, new(cap.X + 22, cap.Y + (cap.Height - label.Height) / 2));
    });

    private static FrameworkElement Scaled(FrameworkElement element)
    {
        element.LayoutTransform = new ScaleTransform(Scale, Scale);
        return element;
    }

    private static PixelBuffer On(PixelBuffer back, params (FrameworkElement Element, Func<Size, Point> Place)[] parts)
    {
        var canvas = new Canvas { Width = back.Width, Height = back.Height, UseLayoutRounding = true };
        canvas.Children.Add(new Image { Source = back.ToBitmap(), Width = back.Width, Height = back.Height });
        foreach (var (element, _) in parts) canvas.Children.Add(element);
        using var host = Fake.Host(canvas);
        foreach (var (element, place) in parts)
        {
            element.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            var at = place(element.DesiredSize);
            Canvas.SetLeft(element, Math.Round(at.X));
            Canvas.SetTop(element, Math.Round(at.Y));
        }
        Ui.Settle();
        return Fake.Render(canvas, back.Width, back.Height);
    }

    // ---- The made-up desktop ----

    private static ScreenShot Desktop() => new()
    {
        Pixels = Fake.Draw(Screen.Width, Screen.Height, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x67), Color.FromRgb(0x9A, 0x5B, 0x7C), 35), null, Screen.ToRect());
            DrawShop(dc, Shop.ToRect());
            DrawPhotoWindow(dc, Photo.ToRect());
            DrawNotes(dc, Notes.ToRect());
            DrawTaskbar(dc);
        }),
        Origin = new(0, 0),
        Windows = [Photo, Notes, Shop, new(0, 952, 1600, 48)],
        Monitors = [new(Screen, Screen with { Height = 952 }, Scale, true)],
    };

    private static SolidColorBrush Fill(byte r, byte g, byte b, byte a = 255) => new(Color.FromArgb(a, r, g, b));

    private static void Frame(DrawingContext dc, Rect r, Color back, Color bar, string title, Color ink)
    {
        for (int i = 6; i > 0; i--) dc.DrawRoundedRectangle(Fill(0, 0, 0, 14), null, Rect.Inflate(new Rect(r.X, r.Y + 4, r.Width, r.Height), i * 2, i * 2), 12 + i, 12 + i);
        dc.DrawRoundedRectangle(new SolidColorBrush(back), null, r, 10, 10);
        dc.PushClip(new RectangleGeometry(r, 10, 10));
        dc.DrawRectangle(new SolidColorBrush(bar), null, new Rect(r.X, r.Y, r.Width, 42));
        dc.Pop();
        dc.DrawText(Fake.Text(title, 15, ink), new(r.X + 18, r.Y + 11));
        var pen = new Pen(new SolidColorBrush(ink), 1.3);
        double x = r.Right - 30, y = r.Y + 21;
        dc.DrawLine(pen, new(x - 5, y - 5), new(x + 5, y + 5));
        dc.DrawLine(pen, new(x - 5, y + 5), new(x + 5, y - 5));
        dc.DrawRectangle(null, pen, new Rect(x - 47, y - 5, 10, 10));
        dc.DrawLine(pen, new(x - 90, y), new(x - 79, y));
    }

    private static void DrawShop(DrawingContext dc, Rect r)
    {
        Frame(dc, r, Paper, Color.FromRgb(0xDD, 0xE3, 0xEC), "Orders, Example Shop", Dark);
        dc.DrawRectangle(Fill(0xF3, 0xF5, 0xF9), null, new Rect(r.X, r.Y + 42, r.Width, 46));
        dc.DrawRoundedRectangle(Brushes.White, new Pen(Fill(0xD5, 0xDB, 0xE5), 1), new Rect(r.X + 110, r.Y + 50, r.Width - 220, 30), 15, 15);
        dc.DrawText(Fake.Text("shop.example.com/orders", 14.5, Soft), new(r.X + 130, r.Y + 55));

        dc.PushClip(new RectangleGeometry(r, 10, 10));
        dc.DrawRectangle(Fill(0xF7, 0xF8, 0xFB), null, new Rect(r.X, r.Y + 88, 186, r.Height));
        dc.Pop();
        string[] menu = ["Overview", "Orders", "Products", "Customers", "Reports", "Settings"];
        for (int i = 0; i < menu.Length; i++)
        {
            double y = 156 + i * 44;
            if (i == 1) dc.DrawRoundedRectangle(Fill(0xE1, 0xEA, 0xFD), null, new Rect(r.X + 12, y - 8, 162, 38), 8, 8);
            dc.DrawRoundedRectangle(new SolidColorBrush(i == 1 ? Blue : Color.FromRgb(0xB9, 0xC2, 0xD0)), null, new Rect(r.X + 26, y + 3, 16, 16), 4, 4);
            dc.DrawText(Fake.Text(menu[i], 16, i == 1 ? Blue : Dark, i == 1), new(r.X + 54, y));
        }

        dc.DrawText(Fake.Text("Orders", 28, Dark, true), new(250, 150));
        dc.DrawRoundedRectangle(new SolidColorBrush(Blue), null, new Rect(875, 152, 110, 36), 7, 7);
        var export = Fake.Text("Export", 15, Colors.White, true);
        dc.DrawText(export, new(930 - export.Width / 2, 160));

        var line = new Pen(Fill(0xDF, 0xE4, 0xEC), 1);
        (string, string, string, bool)[] tiles = [("Orders", "1,284", "+12%", true), ("Revenue", "$38,520", "+8%", true), ("Returns", "21", "-3%", false)];
        for (int i = 0; i < tiles.Length; i++)
        {
            var (name, value, change, up) = tiles[i];
            var box = new Rect(250.5 + i * 252, 208.5, 231, 95);
            dc.DrawRoundedRectangle(Brushes.White, line, box, 9, 9);
            dc.DrawText(Fake.Text(name, 14.5, Soft), new(box.X + 18, box.Y + 14));
            dc.DrawText(Fake.Text(value, 30, Dark, true), new(box.X + 17, box.Y + 36));
            dc.DrawText(Fake.Text(change, 15, up ? Color.FromRgb(0x1C, 0x8F, 0x4A) : Color.FromRgb(0xC2, 0x4A, 0x3C), true), new(box.Right - 58, box.Y + 52));
        }

        var panel = new Rect(250.5, 326.5, 735, 236);
        dc.DrawRoundedRectangle(Brushes.White, line, panel, 9, 9);
        dc.DrawText(Fake.Text("Orders per week", 15, Dark, true), new(268, 340));
        double[] weeks = [0.24, 0.32, 0.27, 0.42, 0.38, 0.52, 0.60, 0.94, 0.70, 0.64, 0.73, 0.69];
        for (int i = 0; i < 4; i++) dc.DrawLine(new Pen(Fill(0xEE, 0xF1, 0xF6), 1), new(268, 398.5 + i * 42), new(968, 398.5 + i * 42));
        var points = weeks.Select((v, i) => new Point(284 + i * 61, 528 - v * 140)).ToList();
        Geometry Curve(bool closed)
        {
            var shape = new StreamGeometry();
            using var g = shape.Open();
            g.BeginFigure(closed ? new(points[0].X, 536) : points[0], closed, closed);
            if (closed) g.LineTo(points[0], false, false);
            for (int i = 1; i < points.Count; i++)
            {
                double middle = (points[i - 1].X + points[i].X) / 2;
                g.BezierTo(new(middle, points[i - 1].Y), new(middle, points[i].Y), points[i], true, true);
            }
            if (closed) g.LineTo(new(points[^1].X, 536), false, false);
            return shape;
        }
        dc.DrawGeometry(Fill(0x2F, 0x6F, 0xEB, 0x22), null, Curve(true));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Blue), 3), Curve(false));
        dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Blue), 3), points[7], 6, 6);

        double[] columns = [262, 344, 500, 730, 906];
        string[] heads = ["Order", "Customer", "Email", "Status", "Total"];
        for (int i = 0; i < heads.Length; i++) dc.DrawText(Fake.Text(heads[i], 14, Soft, true), new(columns[i], 590));
        (string, string, string, string)[] orders =
        [
            ("Garden Café", "hello@example.com", "Shipped", "$38.50"), ("Corner Books", "books@example.com", "Shipped", "$112.00"), ("Bike Repair", "shop@example.com", "Packing", "$64.90"),
            ("Flower Stand", "orders@example.com", "Shipped", "$27.25"), ("Toy Library", "team@example.com", "Returned", "$85.00"), ("Tea House", "tea@example.com", "Packing", "$19.80"),
        ];
        for (int i = 0; i < orders.Length; i++)
        {
            var (customer, email, status, total) = orders[i];
            double y = 624 + i * 46;
            dc.DrawLine(line, new(250, y - 4.5), new(986, y - 4.5));
            string[] cells = [$"{1042 - i}", customer, email];
            for (int c = 0; c < cells.Length; c++) dc.DrawText(Fake.Text(cells[c], 16, c == 2 ? Soft : Dark), new(columns[c], y + 7));
            var (back, ink) = status switch { "Shipped" => (Fill(0xDD, 0xF4, 0xE4), Color.FromRgb(0x17, 0x6B, 0x3A)), "Packing" => (Fill(0xFF, 0xF0, 0xD2), Color.FromRgb(0x8A, 0x5A, 0x06)), _ => (Fill(0xFB, 0xE1, 0xDE), Color.FromRgb(0xA0, 0x32, 0x28)) };
            var label = Fake.Text(status, 14, ink, true);
            dc.DrawRoundedRectangle(back, null, new Rect(columns[3] - 4, y + 4, label.Width + 24, 28), 14, 14);
            dc.DrawText(label, new(columns[3] + 8, y + 8));
            dc.DrawText(Fake.Text(total, 16, Dark, true), new(columns[4], y + 7));
        }
    }

    private static void DrawPhotoWindow(DrawingContext dc, Rect r)
    {
        Frame(dc, r, Color.FromRgb(0x20, 0x22, 0x28), Color.FromRgb(0x20, 0x22, 0x28), "lake.jpg", Color.FromRgb(0xD5, 0xD8, 0xDF));
        DrawPhoto(dc, new Rect(r.X + 12, r.Y + 46, r.Width - 24, r.Height - 58));
    }

    /// <summary>An evening at a lake: sky, sun, mountains and their reflection.</summary>
    private static void DrawPhoto(DrawingContext dc, Rect r)
    {
        dc.PushClip(new RectangleGeometry(r, 4, 4));
        double shore = r.Y + r.Height * 0.68;
        dc.DrawRectangle(new LinearGradientBrush([new(Color.FromRgb(0x3C, 0x4A, 0x86), 0), new(Color.FromRgb(0xC7, 0x6B, 0x86), 0.45), new(Color.FromRgb(0xFF, 0xB8, 0x6B), 0.7)], 90), null, r);
        var sun = new Point(r.X + r.Width * 0.7, r.Y + r.Height * 0.36);
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xB0, 0xFF, 0xE9, 0xB0), Color.FromArgb(0, 0xFF, 0xD0, 0x90)), null, sun, 110, 110);
        dc.DrawEllipse(Fill(0xFF, 0xF0, 0xC8), null, sun, 26, 26);
        void Range(double[] heights, Color color, bool below)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new(r.X, shore), true, true);
                for (int i = 0; i < heights.Length; i++) g.LineTo(new(r.X + r.Width * i / (heights.Length - 1), shore + (below ? 0.45 : -1) * r.Height * heights[i]), false, true);
                g.LineTo(new(r.Right, shore), false, false);
            }
            dc.DrawGeometry(new SolidColorBrush(color), null, shape);
        }
        double[] far = [0.16, 0.27, 0.21, 0.38, 0.30, 0.46, 0.29, 0.22, 0.31, 0.19, 0.24], near = [0.20, 0.12, 0.17, 0.08, 0.05, 0.03, 0.06, 0.11, 0.09, 0.18, 0.14];
        Range(far, Color.FromRgb(0x6D, 0x55, 0x8A), false);
        Range(near, Color.FromRgb(0x33, 0x34, 0x5E), false);
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xE0, 0x93, 0x79), Color.FromRgb(0x3A, 0x3F, 0x72), 90), null, new Rect(r.X, shore, r.Width, r.Bottom - shore));
        Range(far, Color.FromArgb(0x90, 0x6D, 0x55, 0x8A), true);
        Range(near, Color.FromArgb(0xC0, 0x33, 0x34, 0x5E), true);
        for (int i = 0; i < 7; i++) dc.DrawRoundedRectangle(Fill(0xFF, 0xE3, 0xB0, (byte)(0xB0 - i * 18)), null, new Rect(sun.X - 34 + i * 4 + i % 2 * 7, shore + 8 + i * 12, 60 - i * 7, 3), 1.5, 1.5);
        dc.Pop();
    }

    private static void DrawNotes(DrawingContext dc, Rect r)
    {
        Frame(dc, r, Color.FromRgb(0xFF, 0xF8, 0xDC), Color.FromRgb(0xF6, 0xE9, 0xB4), "Notes", Dark);
        string[] lines = ["Packing list", "12 small boxes", "2 rolls of tape", "Thank-you cards", "Labels for order 1042", "Questions: help@example.com"];
        for (int i = 0; i < lines.Length; i++) dc.DrawText(Fake.Text(lines[i], i == 0 ? 22 : 18, Dark, i == 0), new(r.X + 24, r.Y + 58 + i * 36 + (i > 0 ? 6 : 0)));
    }

    private static readonly BitmapSource Icon = Ui.Run(() => LoadIcon());

    private static BitmapSource LoadIcon([CallerFilePath] string here = "")
    {
        var sizes = BitmapDecoder.Create(new Uri(Path.Combine(Path.GetDirectoryName(here)!, @"..\..\src\Darkshot\Assets\Darkshot.ico")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        return sizes.Where(f => f.PixelWidth >= 26).MinBy(f => f.PixelWidth)!;
    }

    private static void DrawTaskbar(DrawingContext dc)
    {
        dc.DrawRectangle(Fill(0x17, 0x1B, 0x28, 0xE8), null, new Rect(0, 952, 1600, 48));
        Color[] apps = [Color.FromRgb(0x4C, 0x8D, 0xF6), Color.FromRgb(0xF2, 0xB1, 0x3C), Color.FromRgb(0x3F, 0xB9, 0x83), Color.FromRgb(0xE0, 0x6B, 0x8B), Color.FromRgb(0x9A, 0x7C, 0xE8)];
        for (int i = 0; i < apps.Length; i++) dc.DrawRoundedRectangle(new SolidColorBrush(apps[i]), null, new Rect(690 + i * 46, 963, 26, 26), 7, 7);
        dc.DrawImage(Icon, new Rect(1488, 963, 26, 26));
        dc.DrawText(Fake.Text("10:30", 15, Colors.White), new(1538, 965));
    }

    /// <summary>A page that's much taller than a screen, as a scrolling capture joins it.</summary>
    private static PixelBuffer LongPage()
    {
        const int width = 900, height = 2600;
        return Fake.Draw(width, height, dc =>
        {
            dc.DrawRectangle(Fill(0x22, 0x2B, 0x45), null, new Rect(0, 0, width, 74));
            dc.DrawText(Fake.Text("Example Travel", 24, Colors.White, true), new(40, 20));
            dc.DrawText(Fake.Text("Places     Guides     About", 17, Color.FromRgb(0xC9, 0xD2, 0xE6)), new(620, 25));
            dc.DrawText(Fake.Text("Three days at the lake", 48, Dark, true), new(40, 110));
            dc.DrawText(Fake.Text("Where to walk, what to pack, and when the light is best", 21, Soft), new(42, 180));
            DrawPhoto(dc, new Rect(40, 240, 820, 460));
            double y = 740;
            (string Title, string[] Lines)[] days =
            [
                ("Day 1: around the shore", ["Start early at the wooden pier and keep the water on your left. The path is flat and", "takes about three hours. There are two places to fill a bottle along the way, and a", "small beach where the water is warm enough by noon."]),
                ("Day 2: up to the viewpoint", ["The climb is short but steep. Go in the afternoon, so the sun is behind you on the way", "up and in front of you at the top. Bring a jacket: the wind picks up at the ridge even", "when it is quiet down at the lake."]),
                ("Day 3: by boat", ["Rowing boats are for rent next to the pier. It takes an hour to cross. On the other", "side there is a meadow with tables, and the best view of the mountains."]),
                ("What to pack", ["Good shoes, a jacket, a bottle, and something to sit on. A map helps in the forest,", "where the signs are old and hard to read."]),
            ];
            for (int i = 0; i < days.Length; i++)
            {
                dc.DrawText(Fake.Text(days[i].Title, 30, Dark, true), new(40, y));
                y += 54;
                foreach (string text in days[i].Lines) { dc.DrawText(Fake.Text(text, 20.5, Dark), new(40, y)); y += 34; }
                y += 24;
                if (i is 0 or 1) { for (int p = 0; p < 2; p++) DrawPhoto(dc, new Rect(40 + p * 420, y, 400, 240)); y += 276; }
            }
            dc.DrawRectangle(Fill(0xF1, 0xF4, 0xF9), null, new Rect(0, height - 150, width, 150));
            dc.DrawText(Fake.Text("Questions? Write to help@example.com", 20, Soft), new(40, height - 92));
        });
    }
}
