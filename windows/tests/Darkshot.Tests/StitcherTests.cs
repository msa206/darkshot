using System.Windows;
using System.Windows.Media;

namespace Darkshot.Tests;

/// <summary>A pretend browser window: a tall page with things that stay put while it scrolls.</summary>
internal sealed class FakePage
{
    public const int Width = 1000, View = 800;

    public required PixelBuffer Page { get; init; }
    public int Header { get; init; }
    public int Footer { get; init; }
    public int Sidebar { get; init; }
    public bool Bubble { get; init; }
    public bool ScrollBar { get; init; }
    public bool Hover { get; init; }
    public bool Spinner { get; init; }
    public bool Shadow { get; init; }

    private static readonly PixelBuffer Chrome = Ui.Run(() => Fake.Draw(Width, 400, dc =>
    {
        dc.DrawRectangle(Brushes.MidnightBlue, null, new Rect(0, 0, Width, 100));
        dc.DrawText(Fake.Text("Example Shop        Home    Models    Orders    Account", 17, Colors.White, true), new(24, 18));
        dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 100, Width, 100));
        dc.DrawLine(new Pen(Brushes.Silver, 1), new(0, 100.5), new(Width, 100.5));
        dc.DrawText(Fake.Text("We use cookies to make this page work.      Accept      Decline", 14, Colors.Black), new(24, 118));
        dc.DrawEllipse(Brushes.SeaGreen, null, new(40, 260), 30, 30);
        dc.DrawText(Fake.Text("?", 30, Colors.White, true), new(33, 240));
    }));

    private static readonly PixelBuffer SidebarPicture = Ui.Run(() => Fake.Draw(220, View, dc =>
    {
        for (int i = 0; i < 20; i++) dc.DrawText(Fake.Text($"Section {i + 1}", 14, Colors.DimGray), new(20, 80 + i * 34));
    }, Colors.Gainsboro));

    public int MaxScroll => Page.Height - View;

    public PixelBuffer Frame(int scroll, int tick = 0)
    {
        var f = Page.Crop(new(0, scroll, Width, View));
        if (Hover) // the row under the mouse is highlighted
            for (int y = View * 62 / 100 - 18; y < View * 62 / 100 + 18; y++)
                foreach (ref uint p in f.Row(y)) if ((p & 0xFFFFFF) == 0xFFFFFF) p = 0xFFE8F0FE;
        if (Sidebar > 0) Paste(SidebarPicture, new(0, 0, Sidebar, View), f, 0, 0);
        if (Bubble) Paste(Chrome, new(10, 230, 60, 60), f, Width - 110, View - 90 - Footer);
        if (Header > 0) Paste(Chrome, new(0, 0, Width, Header), f, 0, 0);
        if (Shadow) // the header darkens a few rows of the page below it
            for (int y = Header; y < Header + 8; y++)
                foreach (ref uint p in f.Row(y))
                {
                    uint k = (uint)(200 + (y - Header) * 6);
                    p = 0xFF000000 | (p >> 16 & 255) * k / 255 << 16 | (p >> 8 & 255) * k / 255 << 8 | (p & 255) * k / 255;
                }
        if (Footer > 0) Paste(Chrome, new(0, 100, Width, Footer), f, 0, View - Footer);
        if (Spinner) for (int y = 300; y < 340; y++) f.Row(y)[900..940].Fill(tick % 2 == 0 ? 0xFF112233u : 0xFF445566u);
        if (ScrollBar)
        {
            int thumb = View * View / Page.Height, at = (int)((long)(View - thumb) * scroll / Math.Max(1, MaxScroll));
            for (int y = 0; y < View; y++) f.Row(y)[(Width - 15)..].Fill(y >= at && y < at + thumb ? 0xFF888888u : 0xFFF0F0F0u);
        }
        return f;
    }

    private static void Paste(PixelBuffer from, PxRect part, PixelBuffer to, int x, int y)
    {
        for (int i = 0; i < part.Height; i++) from.Row(part.Y + i).Slice(part.X, part.Width).CopyTo(to.Row(y + i)[x..]);
    }

    /// <param name="dense">Only text. A gap taller than the captured area would leave nothing to compare.</param>
    public static PixelBuffer Article(int height, int seed = 3, bool dark = false, double nudge = 0, bool dense = false) => Ui.Run(() =>
    {
        var random = new Random(seed);
        var ink = dark ? Colors.Gainsboro : Color.FromRgb(0x20, 0x22, 0x26);
        return Fake.Draw(Width, height, dc =>
        {
            for (double y = 90 + nudge; y < height - 60;)
            {
                int kind = dense ? 9 : random.Next(10);
                if (kind == 0) { dc.DrawText(Fake.Text(Fake.Sentence(random, 5), 26, ink, true), new(240, y)); y += 56; }
                else if (kind == 1) // a photo
                {
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)random.Next(256), 120, 90), Color.FromRgb(40, (byte)random.Next(256), 160), random.Next(90)), null, new Rect(240, y, 620, 260));
                    y += 290;
                }
                else if (kind == 2) y += random.Next(60, 200); // empty space
                else { dc.DrawText(Fake.Text(Fake.Sentence(random, 12), 15, ink), new(240, y)); y += 24; }
            }
        }, dark ? Color.FromRgb(0x18, 0x1A, 0x1F) : Colors.White);
    });

    /// <summary>A table where every row looks the same except the number, or exactly the same.</summary>
    public static PixelBuffer Table(int height, bool numbered) => Ui.Run(() => Fake.Draw(Width, height, dc =>
    {
        for (int i = 0; i * 40 + 100 < height; i++)
        {
            double y = 80 + i * 40;
            dc.DrawLine(new Pen(Brushes.LightGray, 1), new(240, y + 0.5), new(900, y + 0.5));
            dc.DrawText(Fake.Text(numbered ? $"Order {1000 + i}" : "Order", 14, Colors.Black), new(250, y + 10));
            dc.DrawText(Fake.Text("Shipped      PLA, black      1 pc", 14, Colors.Black), new(420, y + 10));
        }
    }));
}

[TestClass]
public class StitcherTests
{
    /// <summary>Feeds the frames to a stitcher and returns the result.</summary>
    private static PixelBuffer Stitch(FakePage page, IEnumerable<int> scrolls, int repeatedFrames = 0)
    {
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        int tick = 0, last = -1;
        foreach (int raw in scrolls)
        {
            int scroll = Math.Clamp(raw, 0, page.MaxScroll);
            var step = stitcher.Add(page.Frame(scroll, tick++), expected: last < 0 ? 0 : scroll - last);
            if (last >= 0) Assert.AreEqual(scroll == last ? Stitcher.Step.Still : Stitcher.Step.Moved, step, $"scroll {last} to {scroll}");
            if (last >= 0 && scroll != last) Assert.AreEqual(scroll - last, stitcher.LastShift, $"scroll {last} to {scroll}");
            for (int i = 0; i < repeatedFrames; i++) Assert.AreEqual(Stitcher.Step.Still, stitcher.Add(page.Frame(scroll, tick++)));
            last = scroll;
        }
        int promised = stitcher.Height;
        var result = stitcher.Finish();
        Assert.AreEqual(promised, result.Height);
        return result;
    }

    private static IEnumerable<int> Steps(FakePage page, int step)
    {
        for (int at = 0; at < page.MaxScroll + step; at += step) yield return Math.Min(at, page.MaxScroll);
    }

    /// <summary>The result must be the page itself, with the header once at the top and the footer once at the bottom.</summary>
    private static void AssertIsWholePage(FakePage page, PixelBuffer result, string name)
    {
        if (result.Height != page.Page.Height) result.Save("stitch-FAILED-" + name);
        Assert.AreEqual(page.Page.Height, result.Height, name);
        PixelBuffer first = page.Frame(0), last = page.Frame(page.MaxScroll);
        Assert.AreEqual(FakePage.Width - (page.ScrollBar ? 15 : 0), result.Width, "the scroll bar is cut off and nothing else is");
        int right = result.Width, bad = 0, firstBad = -1;
        for (int y = 0; y < result.Height; y++)
        {
            // What's floating in the first and last frame belongs in the picture. Everything between is pure page.
            bool top = y < FakePage.View / 2, bottom = y >= page.MaxScroll + FakePage.View / 2;
            var want = top ? first.Row(y) : bottom ? last.Row(y - page.MaxScroll) : page.Page.Row(y);
            for (int x = page.Sidebar; x < right; x++)
                if (((want[x] ^ result.Row(y)[x]) & 0xFFFFFF) != 0) { bad++; if (firstBad < 0) firstBad = y; break; }
        }
        if (bad > 0) result.Save("stitch-FAILED-" + name);
        Assert.AreEqual(0, bad, $"{name}: wrong rows, starting at {firstBad}");
    }

    [TestMethod]
    [DataRow(100)]
    [DataRow(280)]
    [DataRow(555)]
    public void Plain_page(int step)
    {
        var page = new FakePage { Page = FakePage.Article(5000) };
        AssertIsWholePage(page, Stitch(page, Steps(page, step)), $"plain-{step}");
    }

    [TestMethod]
    public void Everything_at_once()
    {
        foreach (int seed in Enumerable.Range(10, 12))
        {
            var page = new FakePage { Page = FakePage.Article(6000, seed, dark: seed % 2 == 0), Header = 64, Footer = 54, Bubble = true, ScrollBar = true, Sidebar = seed % 3 == 0 ? 220 : 0 };
            AssertIsWholePage(page, Stitch(page, Steps(page, 270)), $"busy-{seed}");
        }
    }

    [TestMethod]
    public void Uneven_steps_and_scrolling_back_up()
    {
        foreach (int seed in Enumerable.Range(1, 12))
        {
            var random = new Random(seed);
            var page = new FakePage { Page = FakePage.Article(5000, seed), Header = 60, ScrollBar = true };
            var scrolls = new List<int> { 0 };
            while (scrolls[^1] < page.MaxScroll) scrolls.Add(Math.Clamp(scrolls[^1] + random.Next(-250, 560), 0, page.MaxScroll));
            AssertIsWholePage(page, Stitch(page, scrolls), $"uneven-{seed}");
        }
    }

    [TestMethod]
    public void Going_back_up_at_the_end_keeps_the_bottom()
    {
        var page = new FakePage { Page = FakePage.Article(4000, 17), Header = 60, Footer = 54, ScrollBar = true };
        AssertIsWholePage(page, Stitch(page, [.. Steps(page, 270), page.MaxScroll - 200, page.MaxScroll - 700, page.MaxScroll - 1100]), "back-up");

        // The same in small steps, with the turn where no frame would have been used yet.
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        foreach (int at in Steps(page, 30).Concat(Enumerable.Range(1, 30).Select(i => page.MaxScroll - i * 20))) stitcher.Add(page.Frame(at), settled: false);
        AssertIsWholePage(page, stitcher.Finish(), "back-up-slowly");
    }

    [TestMethod]
    public void Only_going_up_adds_nothing()
    {
        var page = new FakePage { Page = FakePage.Article(4000, 18) };
        Assert.AreEqual(FakePage.View, Stitch(page, [1500, 1400, 1000, 800]).Height);
    }

    /// <summary>Scrolls like a person does: in bursts that speed up and slow down, now and then a bit back up.</summary>
    private static IEnumerable<(int Scroll, bool Settled)> ByHand(FakePage page, int seed, int fastest)
    {
        var random = new Random(seed);
        yield return (0, true);
        for (double at = 0; at < page.MaxScroll;)
        {
            double to = Math.Clamp(at + (random.Next(5) == 0 ? -random.Next(40, 300) : random.Next(60, 900)), 0, page.MaxScroll);
            while (Math.Abs(to - at) >= 1)
            {
                at += Math.Clamp((to - at) * 0.3, -fastest, fastest);
                yield return ((int)at, false);
            }
            at = to;
            yield return ((int)at, false);
            yield return ((int)at, true);
        }
    }

    [TestMethod]
    [DataRow(40)]
    [DataRow(380)]
    public void Scrolled_by_hand(int fastest)
    {
        foreach (int seed in Enumerable.Range(60, 6))
        {
            var page = new FakePage { Page = FakePage.Article(5000, seed, dark: seed % 2 == 0), Header = 64, Footer = 54, Bubble = true, ScrollBar = true };
            var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
            foreach (var (scroll, settled) in ByHand(page, seed, fastest)) Assert.AreNotEqual(Stitcher.Step.Lost, stitcher.Add(page.Frame(scroll), settled: settled), $"{seed} at {scroll}");
            AssertIsWholePage(page, stitcher.Finish(), $"hand-{fastest}-{seed}");
        }
    }

    [TestMethod]
    [DataRow(8)]
    [DataRow(10)]
    [DataRow(15)]
    [DataRow(25)]
    public void A_table_with_identical_rows_scrolled_by_hand(int step)
    {
        var page = new FakePage { Page = FakePage.Table(3000, numbered: false) };
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        foreach (int at in Steps(page, step)) stitcher.Add(page.Frame(at), settled: false);
        AssertIsWholePage(page, stitcher.Finish(), $"hand-table-{step}");

        page = new FakePage { Page = FakePage.Table(3000, numbered: false), Header = 64, Footer = 54 };
        stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        foreach (int at in Steps(page, step)) stitcher.Add(page.Frame(at), settled: false);
        AssertIsWholePage(page, stitcher.Finish(), $"hand-table-header-{step}");
    }

    [TestMethod]
    public void Too_fast_is_noticed_and_scrolling_back_up_fixes_it()
    {
        var page = new FakePage { Page = FakePage.Article(5000, 19), Header = 64, ScrollBar = true };
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        foreach (int at in new[] { 0, 100, 200 }) stitcher.Add(page.Frame(at), settled: false);
        Assert.AreEqual(Stitcher.Step.Lost, stitcher.Add(page.Frame(1500), settled: false));
        Assert.AreEqual(Stitcher.Step.Lost, stitcher.Add(page.Frame(1200)));
        Assert.AreEqual(Stitcher.Step.Moved, stitcher.Add(page.Frame(600), settled: false));
        foreach (int at in Steps(page, 270).Where(s => s > 600)) Assert.AreEqual(Stitcher.Step.Moved, stitcher.Add(page.Frame(at), settled: false));
        AssertIsWholePage(page, stitcher.Finish(), "too-fast");

        stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        stitcher.Add(page.Frame(0));
        Assert.AreEqual(Stitcher.Step.Lost, stitcher.Add(page.Frame(1500)), "with a header, right away");

        // Coming back from below, with things floating over the bottom of the page. They may not end up in the middle.
        page = new FakePage { Page = FakePage.Article(5000, 19), Header = 64, Footer = 54, Bubble = true, ScrollBar = true };
        stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        int[] back = [0, 100, 200, 1500, .. Enumerable.Range(0, 24).Select(i => 1450 - i * 50), .. Steps(page, 90).Where(s => s > 300)];
        foreach (int at in back)
        {
            stitcher.Add(page.Frame(at), settled: false);
            stitcher.Add(page.Frame(at)); // it stops for a moment between two turns of the wheel
        }
        AssertIsWholePage(page, stitcher.Finish(), "too-fast-floating");
    }

    [TestMethod]
    public void Another_place_is_never_taken_for_this_one()
    {
        FakePage[] pages =
        [
            new() { Page = FakePage.Article(6000, 41), Header = 64, Footer = 54, Bubble = true, ScrollBar = true },
            new() { Page = FakePage.Table(6000, numbered: true), Header = 64, ScrollBar = true }, // every row looks a lot like the others
        ];
        foreach (var page in pages)
            foreach (int seed in Enumerable.Range(0, 8))
            {
                var random = new Random(seed);
                int edge = random.Next(3, 30) * 90, back = random.Next(20, 110);
                var scrolls = Enumerable.Range(0, edge / 90 + 1).Select(i => i * 90).ToList();
                for (int at = Math.Min(page.MaxScroll, edge + random.Next(800, 3000)); at > edge - 100; at -= back) scrolls.Add(at); // too far, and back up
                scrolls.AddRange(Steps(page, 90).Where(s => s >= edge));
                var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
                foreach (int at in scrolls) stitcher.Add(page.Frame(at), settled: random.Next(2) == 0);
                AssertIsWholePage(page, stitcher.Finish(), $"jump-{Array.IndexOf(pages, page)}-{seed}");
            }
    }

    private static ScrollCapture.Outcome Capture(Func<int, PixelBuffer> frame, int frames, List<(int Height, bool Lost)>? said = null)
    {
        var done = new CancellationTokenSource();
        int taken = 0;
        var capture = new ScrollCapture(new(0, 0, FakePage.Width, FakePage.View), 1, () =>
        {
            if (taken == frames) done.Cancel();
            return frame(Math.Max(0, taken++ - 3)); // the first few are for the page to settle
        });
        capture.Progress += (height, lost) => said?.Add((height, lost));
        return capture.RunAsync(done.Token).GetAwaiter().GetResult();
    }

    [TestMethod]
    public void A_capture_from_start_to_done()
    {
        var page = new FakePage { Page = FakePage.Article(4000, 23), Header = 64, ScrollBar = true };
        var said = new List<(int Height, bool Lost)>();
        var outcome = Capture(i => page.Frame(Math.Min(i * 60, page.MaxScroll)), 70, said);
        Assert.IsNull(outcome.Note);
        AssertIsWholePage(page, outcome.Picture!, "capture");
        Assert.AreEqual((page.Page.Height, false), said[^1]);

        Assert.AreEqual(new ScrollCapture.Outcome(null, null), Capture(_ => page.Frame(0), 10), "nothing scrolled");

        outcome = Capture(i => page.Frame(i < 20 ? i * 30 : 2800), 60);
        Assert.AreEqual(19 * 30 + FakePage.View, outcome.Picture!.Height, "up to where it went too fast");
        StringAssert.Contains(outcome.Note, "The end is missing");

        outcome = Capture(i => page.Frame(i < 10 ? i * 20 : i < 20 ? 2800 : 720), 40);
        Assert.AreEqual((720 + FakePage.View, null), (outcome.Picture!.Height, outcome.Note), "done while there's little overlap");
    }

    [TestMethod]
    public void Highlighted_row_under_the_mouse_stays_out_of_the_picture()
    {
        var page = new FakePage { Page = FakePage.Article(5000, 8), Hover = true };
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        var calm = new FakePage { Page = page.Page };
        stitcher.Add(calm.Frame(0)); // the real capture takes the first and last frame with the mouse elsewhere
        foreach (int scroll in Steps(page, 280).Skip(1)) stitcher.Add(page.Frame(scroll));
        Assert.AreEqual(Stitcher.Step.Still, stitcher.Add(calm.Frame(page.MaxScroll)));
        AssertIsWholePage(calm, stitcher.Finish(), "hover");
    }

    [TestMethod]
    public void A_header_with_a_shadow()
    {
        foreach (int seed in Enumerable.Range(40, 4))
        {
            var page = new FakePage { Page = FakePage.Article(5000, seed), Header = 100, Shadow = true };
            foreach (int step in new[] { 200, 330, 380 }) AssertIsWholePage(page, Stitch(page, Steps(page, step)), $"shadow-{seed}-{step}");
        }
    }

    [TestMethod]
    public void The_scroll_bar_is_cut_off_wherever_the_capture_starts()
    {
        var page = new FakePage { Page = FakePage.Article(6000, 31), Header = 64, Footer = 54, ScrollBar = true };
        foreach (int start in new[] { 0, 1500, 3000, 4200 })
        {
            var result = Stitch(page, Steps(page, 270).Where(s => s >= start));
            Assert.AreEqual(FakePage.Width - 15, result.Width, $"starting at {start}");
        }
    }

    [TestMethod]
    public void Tables_with_similar_rows()
    {
        var page = new FakePage { Page = FakePage.Table(4000, numbered: true), Header = 64, ScrollBar = true };
        AssertIsWholePage(page, Stitch(page, Steps(page, 250)), "table");
    }

    [TestMethod]
    public void Tables_with_identical_rows_prefer_the_usual_distance()
    {
        var page = new FakePage { Page = FakePage.Table(4000, numbered: false) };
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        stitcher.Add(page.Frame(0));
        Assert.AreEqual(Stitcher.Step.Moved, stitcher.Add(page.Frame(120)));
        Assert.AreEqual(120, stitcher.LastShift, "the heading space above the table gives it away");
    }

    [TestMethod]
    public void A_spinner_does_not_count_as_scrolling()
    {
        var page = new FakePage { Page = FakePage.Article(3000, 5), Spinner = true };
        Stitch(page, [0, 280, 560], repeatedFrames: 3);
    }

    [TestMethod]
    public void Crossing_an_empty_stretch_uses_the_usual_distance()
    {
        var page = new FakePage { Header = 60, Page = Ui.Run(() => Fake.Draw(FakePage.Width, 3000, dc =>
        {
            for (int i = 0; i < 4; i++) dc.DrawText(Fake.Text($"Before the gap {i}", 16, Colors.Black), new(240, 100 + i * 30));
            for (int i = 0; i < 50; i++) dc.DrawText(Fake.Text($"After the gap {i}", 16, Colors.Black), new(240, 950 + i * 30));
        })) };
        // Like the real thing: one small step first, to learn the distance, and bigger ones after that.
        AssertIsWholePage(page, Stitch(page, [0, 100, .. Enumerable.Range(1, 8).Select(i => 100 + i * 270)]), "gap");
    }

    [TestMethod]
    public void A_different_page_is_not_glued_on()
    {
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        stitcher.Add(new FakePage { Page = FakePage.Article(2000, 20) }.Frame(0));
        Assert.AreEqual(Stitcher.Step.Lost, stitcher.Add(new FakePage { Page = FakePage.Article(2000, 21) }.Frame(700)));
        Assert.AreEqual(Stitcher.Step.Lost, stitcher.Add(new FakePage { Page = FakePage.Article(2000, 22, dark: true) }.Frame(300)));
    }

    [TestMethod]
    public void Text_drawn_slightly_differently_at_every_position()
    {
        // The second page is the same one drawn 0.4 pixels lower, like apps that don't scroll by whole pixels.
        PixelBuffer exact = FakePage.Article(3000, 9), soft = FakePage.Article(3000, 9, nudge: 0.4);
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        stitcher.Add(new FakePage { Page = exact }.Frame(0));
        for (int i = 1; i <= 6; i++)
        {
            Assert.AreEqual(Stitcher.Step.Moved, stitcher.Add(new FakePage { Page = i % 2 == 0 ? exact : soft }.Frame(i * 260)), $"step {i}");
            Assert.AreEqual(260, stitcher.LastShift, 1.0, $"step {i}");
        }
    }

    [TestMethod]
    public void Lines_that_round_their_position_one_by_one()
    {
        // Half of the lines end up a pixel lower at every other position, like in apps that scroll by parts of a pixel.
        PixelBuffer Lines(double nudge) => Ui.Run(() => Fake.Draw(FakePage.Width, 3000, dc =>
        {
            var random = new Random(4);
            for (int i = 0; i < 120; i++) dc.DrawText(Fake.Text(Fake.Sentence(random, 9), 15, Colors.Black), new(240, 40 + i * 24 + (i % 3 == 0 ? 0 : nudge)));
        }));
        FakePage even = new() { Page = Lines(0) }, odd = new() { Page = Lines(0.5) };
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        for (int i = 0, at = 0; at < even.MaxScroll; i++, at += i % 40 < 20 ? 20 : 3)
            Assert.AreNotEqual(Stitcher.Step.Lost, stitcher.Add((i % 2 == 0 ? even : odd).Frame(at), settled: false), $"at {at}");
        Assert.AreEqual(3000, stitcher.Finish().Height, 24);
    }

    [TestMethod]
    public void Images_that_load_late_are_captured_once_loaded()
    {
        var loaded = new FakePage { Page = FakePage.Article(5000, 12) };
        var blank = new FakePage { Page = FakePage.Article(5000, 12) };
        int step = 270;
        var stitcher = new Stitcher(FakePage.Width, FakePage.View, 1);
        foreach (int scroll in Steps(loaded, step))
        {
            var frame = loaded.Frame(scroll);
            for (int y = FakePage.View - 150; y < FakePage.View; y++) // what just came into view hasn't loaded
                foreach (ref uint p in frame.Row(y)) p = 0xFFFFFFFF;
            Assert.AreNotEqual(Stitcher.Step.Lost, stitcher.Add(frame));
        }
        Assert.AreEqual(Stitcher.Step.Still, stitcher.Add(loaded.Frame(loaded.MaxScroll)));
        AssertIsWholePage(blank, stitcher.Finish(), "late");
    }

    [TestMethod]
    public void Narrow_and_short_areas()
    {
        var article = FakePage.Article(2000, 14, dense: true);
        foreach (var (w, h, step) in new[] { (90, 300, 100), (400, 130, 33), (760, 160, 33), (60, 500, 170) })
        {
            var stitcher = new Stitcher(w, h, 1);
            int max = article.Height - h, at = 0;
            stitcher.Add(article.Crop(new(240, 0, w, h)));
            while (at < max)
            {
                at = Math.Min(at + step, max);
                stitcher.Add(article.Crop(new(240, at, w, h)));
            }
            var result = stitcher.Finish();
            Assert.AreEqual(article.Height, result.Height, $"{w}x{h}");
            Assert.IsTrue(result.Data.AsSpan().SequenceEqual(article.Crop(new(240, 0, w, article.Height)).Data), $"{w}x{h}");
        }
    }
}
