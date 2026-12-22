using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Darkshot.Tests;

/// <summary>Recordings, read back with Windows' own GIF reader.</summary>
[TestClass]
public class GifTests
{
    private const int W = 320, H = 200;

    /// <summary>Plays a GIF: what's on the screen during every frame, and for how many hundredths of a second.</summary>
    private static List<(PixelBuffer Picture, int Delay)> Play(byte[] gif)
    {
        var frames = new List<(PixelBuffer, int)>();
        uint[]? screen = null;
        var decoder = new GifBitmapDecoder(new MemoryStream(gif), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var size = (BitmapMetadata)decoder.Metadata;
        int width = (ushort)size.GetQuery("/logscrdesc/Width"), height = (ushort)size.GetQuery("/logscrdesc/Height");
        foreach (var frame in decoder.Frames)
        {
            var info = (BitmapMetadata)frame.Metadata;
            int left = (ushort)info.GetQuery("/imgdesc/Left"), top = (ushort)info.GetQuery("/imgdesc/Top");
            var part = new uint[frame.PixelWidth * frame.PixelHeight];
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(part, frame.PixelWidth * 4, 0);
            screen ??= new uint[width * height];
            for (int i = 0; i < part.Length; i++)
                if (part[i] >> 24 != 0) screen[(top + i / frame.PixelWidth) * width + left + i % frame.PixelWidth] = part[i] & 0xFFFFFF;
            frames.Add((new PixelBuffer(width, height, [.. screen]), (ushort)info.GetQuery("/grctlext/Delay")));
        }
        return frames;
    }

    private static int BiggestDifference(PixelBuffer a, PixelBuffer b)
    {
        int most = 0;
        for (int i = 0; i < a.Data.Length; i++)
            for (int shift = 0; shift < 24; shift += 8) most = Math.Max(most, Math.Abs((int)(a.Data[i] >> shift & 0xFF) - (int)(b.Data[i] >> shift & 0xFF)));
        return most;
    }

    private static double AverageDifference(PixelBuffer a, PixelBuffer b)
    {
        double sum = 0;
        for (int i = 0; i < a.Data.Length; i++)
            for (int shift = 0; shift < 24; shift += 8) sum += Math.Abs((int)(a.Data[i] >> shift & 0xFF) - (int)(b.Data[i] >> shift & 0xFF));
        return sum / a.Data.Length / 3;
    }

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>A window with a few plain colors, and a button that moves over it.</summary>
    private static PixelBuffer Scene(int x) => Fake.Draw(W, H, dc =>
    {
        dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, W, 30));
        dc.DrawRectangle(Brushes.Orange, null, new Rect(x, 90, 60, 24));
    });

    [TestMethod]
    public void Plays_back_exactly_what_was_on_the_screen() => Ui.Run(() =>
    {
        PixelBuffer a = Scene(20), b = Scene(37), c = Scene(200);
        var gif = new GifWriter(W, H);
        gif.Add(a, Ms(0));
        gif.Add(b, Ms(50));
        gif.Add(b, Ms(100)); // nothing new
        gif.Add(b, Ms(150));
        gif.Add(c, Ms(333));
        gif.Add(a, Ms(340)); // too soon for a frame of its own
        gif.Add(a, Ms(400));
        byte[] file = gif.Finish(Ms(1000));

        var played = Play(file);
        CollectionAssert.AreEqual(new[] { 5, 28, 7, 60 }, played.Select(f => f.Delay).ToArray(), "a still screen is one long frame, and together they last as long as the recording");
        foreach (var (expected, i) in new[] { a, b, c, a }.Select((p, i) => (p, i))) Assert.AreEqual(0, BiggestDifference(expected, played[i].Picture), $"frame {i}");
        Assert.AreEqual("GIF89a", Encoding.ASCII.GetString(file, 0, 6));
        StringAssert.Contains(Encoding.Latin1.GetString(file), "NETSCAPE2.0\x03\x01\0\0\0", "it repeats forever");
    });

    [TestMethod]
    public void Only_changes_take_up_space() => Ui.Run(() =>
    {
        var page = FakePage.Article(900, 3);
        var gif = new GifWriter(page.Width, page.Height);
        gif.Add(page, Ms(0));
        long first = gif.Length;
        var changed = new PixelBuffer(page.Width, page.Height, [.. page.Data]);
        for (int y = 400; y < 420; y++) changed.Row(y).Slice(100, 30).Fill(0x3DDC97);
        gif.Add(changed, Ms(50));
        Assert.IsTrue(gif.Length - first < 1000, $"{gif.Length - first} bytes for a small square");

        var flicker = new PixelBuffer(page.Width, page.Height, [.. changed.Data.Select((p, i) => i % 3 == 0 && (p & 0xFF) is > 2 and < 253 ? p + 2 : p)]);
        gif.Add(flicker, Ms(100));
        Assert.AreEqual(2, gif.Frames, "differences nobody can see don't count");
    });

    [TestMethod]
    public void More_colors_than_fit_stay_close() => Ui.Run(() =>
    {
        PixelBuffer Photo(double angle) => Fake.Draw(W, H, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush([new(Color.FromRgb(0x12, 0x20, 0x4A), 0), new(Color.FromRgb(0xE8, 0x7B, 0x35), 0.55), new(Color.FromRgb(0xF6, 0xE3, 0xB4), 1)], angle), null, new Rect(0, 0, W, H));
            dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(0x3F, 0xD0, 0x7C), Color.FromRgb(0x10, 0x35, 0x2A)), null, new(160, 110), 70, 60);
        });
        var pictures = Enumerable.Range(0, 5).Select(i => Photo(i * 18)).ToList();
        int colors = pictures[1].Data.Distinct().Count();
        Assert.IsTrue(colors > 2 * 255, $"only {colors} colors");
        var gif = new GifWriter(W, H);
        for (int i = 0; i < pictures.Count; i++) gif.Add(pictures[i], Ms(i * 50));
        byte[] file = gif.Finish(Ms(250));
        File.WriteAllBytes(Path.Combine(Fake.Snapshots, "gif-photo.gif"), file);
        var played = Play(file);
        for (int i = 0; i < pictures.Count; i++)
        {
            double off = AverageDifference(pictures[i], played[i].Picture);
            Assert.IsTrue(off < 3, $"frame {i} is {off:F1} off");
        }
        played[4].Picture.Save("gif-photo");
    });

    /// <summary>Noise fills the compression's table over and over, and every number of colors packs differently.</summary>
    [TestMethod]
    public void Any_number_of_colors_and_any_size_can_be_read_back() => Ui.Run(() =>
    {
        var random = new Random(5);
        foreach (int colors in new[] { 1, 2, 3, 4, 5, 15, 16, 17, 127, 128, 254, 255 })
            foreach (var (width, height) in new[] { (1, 1), (7, 3), (211, 173) })
            {
                PixelBuffer Noise() => new(width, height, [.. Enumerable.Range(0, width * height).Select(_ => (uint)random.Next(colors) * 0x010101)]);
                PixelBuffer a = Noise(), b = Noise();
                var gif = new GifWriter(width, height);
                gif.Add(a, Ms(0));
                gif.Add(b, Ms(50));
                var played = Play(gif.Finish(Ms(100)));
                Assert.AreEqual(0, BiggestDifference(a, played[0].Picture), $"{colors} colors at {width} × {height}");
                Assert.IsTrue(BiggestDifference(b, played[^1].Picture) <= 2, $"{colors} colors at {width} × {height}, second frame");
            }
    });

    [TestMethod]
    public void Shrinking_averages_the_pixels() => Ui.Run(() =>
    {
        var checker = new PixelBuffer(8, 8, [.. Enumerable.Range(0, 64).Select(i => (i / 8 + i) % 2 == 0 ? 0xFF000000u : 0x00FFFFFFu)]);
        Assert.IsTrue(checker.Shrink(4, 4).Data.All(p => p == 0x808080));
        var stripes = new PixelBuffer(3, 1, [0xFF0000, 0x00FF00, 0x0000FF]);
        CollectionAssert.AreEqual(new uint[] { 0xAA5500, 0x0055AA }, stripes.Shrink(2, 1).Data);
        var page = FakePage.Article(900, 3);
        page.Shrink(page.Width * 2 / 3, 600).Save("gif-shrunk");
        Assert.IsTrue(new PixelBuffer(2560, 1440, Enumerable.Repeat(0x123456u, 2560 * 1440).ToArray()).Shrink(1280, 720).Data.All(p => p == 0x123456));

        Assert.AreEqual((640, 360), GifRecorder.SizeFor(640, 360), "small ones stay as they are");
        Assert.AreEqual((1280, 720), GifRecorder.SizeFor(2560, 1440));
        Assert.AreEqual((432, 1280), GifRecorder.SizeFor(486, 1440));
        Assert.AreEqual((1280, 3), GifRecorder.SizeFor(7680, 20));
    });

    [TestMethod]
    public void Recording_until_stopped() => Ui.Run(() =>
    {
        var scenes = Enumerable.Range(0, 200).Select(i => i % 10 == 4 ? null : Scene(i)).ToList();
        int taken = 0;
        using var stop = new CancellationTokenSource();
        var recorder = new GifRecorder(new(0, 0, W, H), () =>
        {
            int i = taken++;
            if (i == 20) stop.Cancel();
            return scenes[i] ?? throw new Win32Exception(5); // Windows won't let anyone look while it asks for a password
        });
        var updates = new List<(TimeSpan Time, long Bytes)>();
        recorder.Progress += (time, bytes) => updates.Add((time, bytes));
        var made = recorder.RunAsync(stop.Token).GetAwaiter().GetResult();

        Assert.AreEqual((W, H, null), (made.Width, made.Height, made.Note));
        Assert.AreEqual(21, taken, "the picture during which it was stopped is the last one");
        Assert.AreEqual(21, updates.Count);
        Assert.IsTrue(made.Length.TotalSeconds is > 0.9 and < 3, $"20 waits of 50 ms took {made.Length.TotalSeconds:F2} s");
        var played = Play(made.Gif);
        Assert.AreEqual(19, played.Count, "two of them couldn't be taken");
        Assert.AreEqual(made.Length.TotalSeconds * 100, played.Sum(f => f.Delay), 3, "it plays at the speed it was recorded");
        Assert.AreEqual(0, BiggestDifference(scenes[20]!, played[^1].Picture));

        var failing = new GifRecorder(new(0, 0, W, H), () => throw new Win32Exception(5)).RunAsync(CancellationToken.None);
        Assert.ThrowsExactly<Win32Exception>(() => failing.GetAwaiter().GetResult(), "without a single picture it's an error");
    });

    [TestMethod]
    public void The_file_goes_on_the_clipboard_and_never_replaces_another()
    {
        byte[] list = Output.ToFileList(@"C:\Users\someone\Pictures\a b.gif");
        Assert.AreEqual((20, 1), (BitConverter.ToInt32(list, 0), BitConverter.ToInt32(list, 16)));
        Assert.AreEqual("C:\\Users\\someone\\Pictures\\a b.gif\0\0", Encoding.Unicode.GetString(list, 20, list.Length - 20));

        string folder = Directory.CreateTempSubdirectory("darkshot-gif").FullName;
        var when = new DateTime(2026, 12, 22, 10, 30, 5);
        Assert.AreEqual("2026-12-22_10-30-05.gif", Path.GetFileName(Output.SaveToFolder([1], folder, when, ".gif")));
        Assert.AreEqual("2026-12-22_10-30-05_2.gif", Path.GetFileName(Output.SaveToFolder([2], folder, when, ".gif")));
        Directory.Delete(folder, true);
    }
}
