using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Darkshot.Tests;

/// <summary>One UI thread for all tests, because WPF objects can't move between threads.</summary>
[TestClass]
public static class Ui
{
    private static Dispatcher _dispatcher = null!;

    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        Settings.DataFolder = Directory.CreateTempSubdirectory("darkshot-test").FullName; // keep test errors out of the real log
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            // Not "new App()": that would start the real thing, tray icon and all.
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown,
                Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/Darkshot;component/Ui/Theme.xaml") },
            };
            _dispatcher = app.Dispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public static void Run(Action action) => _dispatcher.Invoke(action);
    public static T Run<T>(Func<T> action) => _dispatcher.Invoke(action);

    /// <summary>Lets timers, layout and rendering catch up.</summary>
    public static void Settle(int milliseconds = 30)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}

public static class Fake
{
    public static readonly string Snapshots = Directory.CreateDirectory(
        Environment.GetEnvironmentVariable("DARKSHOT_SNAPSHOTS") ?? Path.Combine(AppContext.BaseDirectory, "snapshots")).FullName;

    private static readonly string[] Words = ("the quick brown fox jumps over a lazy dog while seventeen printers hum in the workshop and someone measures "
        + "keychains twice before cutting filament because good tools make small jobs feel calm and nobody likes a warped first layer on Monday").Split(' ');

    public static FormattedText Text(string text, double size, Color color, bool bold = false, string font = "Segoe UI") => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, new SolidColorBrush(color), 1);

    public static string Sentence(Random random, int words)
    {
        string s = string.Join(' ', Enumerable.Range(0, words).Select(_ => Words[random.Next(Words.Length)]));
        return char.ToUpper(s[0]) + s[1..] + ".";
    }

    public static PixelBuffer Draw(int width, int height, Action<DrawingContext> draw, Color? background = null)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background ?? Colors.White), null, new Rect(0, 0, width, height));
            draw(dc);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return PixelBuffer.FromBitmap(bitmap);
    }

    /// <summary>A two-monitor desktop: 100% on the left, and 150% on the right sitting a bit lower.</summary>
    public static ScreenShot Desktop(double leftScale = 1, double rightScale = 1.5)
    {
        var left = new PxRect(0, 0, 1280, 800);
        var right = new PxRect(1280, 120, 1600, 1000);
        var pixels = Draw(2880, 1120, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x27, 0x3B, 0x5E), Color.FromRgb(0x7A, 0x4B, 0x6B), 40), null, left.ToRect());
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x20, 0x55, 0x4F), Color.FromRgb(0x1B, 0x27, 0x3A), 60), null, right.ToRect());
            Window(dc, new Rect(90, 60, 900, 640), false, 1);
            Window(dc, new Rect(1480, 250, 1200, 760), true, 1.5);
        }, Colors.Black);
        return new()
        {
            Pixels = pixels,
            Origin = new(0, 0),
            Windows = [new(90, 60, 900, 640), new(1480, 250, 1200, 760), new(0, 760, 1280, 40)],
            Monitors =
            [
                new(left, left with { Height = 760 }, leftScale, true),
                new(right, right with { Height = 940 }, rightScale, false),
            ],
        };
    }

    private static void Window(DrawingContext dc, Rect r, bool dark, double s)
    {
        Color back = dark ? Color.FromRgb(0x1E, 0x1E, 0x24) : Colors.White, ink = dark ? Color.FromRgb(0xD8, 0xDA, 0xE0) : Color.FromRgb(0x22, 0x25, 0x2B);
        dc.DrawRoundedRectangle(new SolidColorBrush(back), null, r, 8 * s, 8 * s);
        dc.DrawRoundedRectangle(new SolidColorBrush(dark ? Color.FromRgb(0x2A, 0x2A, 0x33) : Color.FromRgb(0xEC, 0xEE, 0xF1)), null, new Rect(r.X, r.Y, r.Width, 36 * s), 8 * s, 8 * s);
        dc.DrawText(Text(dark ? "notes.md" : "Order 1042, shipping details", 13 * s, ink, true), new Point(r.X + 16 * s, r.Y + 9 * s));
        var random = new Random(dark ? 4 : 7);
        double y = r.Y + 60 * s;
        for (int i = 0; y < r.Bottom - 40 * s; i++)
        {
            bool heading = i % 6 == 0;
            dc.DrawText(Text(heading ? Sentence(random, 4) : Sentence(random, 11), (heading ? 20 : 14) * s, ink, heading), new Point(r.X + 24 * s, y));
            y += (heading ? 38 : 25) * s;
        }
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xEB)), null, new Rect(r.Right - 170 * s, r.Bottom - 60 * s, 140 * s, 36 * s), 6 * s, 6 * s);
    }

    public static void Save(this PixelBuffer picture, string name) => File.WriteAllBytes(Path.Combine(Snapshots, name + ".png"), Output.ToPng(picture));

    /// <summary>Puts an element in a window that's never shown, so it lays out and behaves like a visible one.</summary>
    public static HwndSource Host(FrameworkElement element)
    {
        var source = new HwndSource(new HwndSourceParameters("test") { WindowStyle = unchecked((int)0x80000000), Width = 10, Height = 10 }) { RootVisual = element };
        element.UpdateLayout();
        return source;
    }

    public static PixelBuffer Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return PixelBuffer.FromBitmap(bitmap);
    }
}
