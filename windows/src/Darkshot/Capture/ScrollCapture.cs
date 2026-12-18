using System.Diagnostics;

namespace Darkshot;

/// <summary>Watches an area of the screen while the user scrolls it, and joins what goes by into one tall picture.</summary>
/// <param name="grab">Takes a picture of the area. Tests bring their own.</param>
public sealed class ScrollCapture(PxRect area, double scale, Func<PixelBuffer>? grab = null)
{
    private const int MaxHeight = 30_000;
    private const long MaxPixels = 50_000_000;
    private readonly Func<PixelBuffer> _grab = grab ?? (() => ScreenShot.Grab(area));

    /// <param name="Picture">Null when nothing scrolled, or when the note says what went wrong.</param>
    /// <param name="Note">Something worth telling the user, or null when all went well.</param>
    public sealed record Outcome(PixelBuffer? Picture, string? Note);

    /// <summary>Reports the height so far, and whether it lost track of the page because that went by too fast.</summary>
    public event Action<int, bool>? Progress;

    /// <param name="done">The user has everything they want.</param>
    public Task<Outcome> RunAsync(CancellationToken done) => Task.Run(() => Run(done), CancellationToken.None);

    private Outcome Run(CancellationToken done)
    {
        var stitcher = new Stitcher(area.Width, area.Height, scale);
        var before = GrabSettled(250);
        stitcher.Add(before);

        string? note = null;
        bool seen = true, lost = false;
        var lostFor = new Stopwatch();
        var said = (stitcher.Height, false);
        while (!done.IsCancellationRequested)
        {
            if (stitcher.Height >= MaxHeight || (long)stitcher.Height * area.Width >= MaxPixels)
            {
                note = $"Stopped at {stitcher.Height:N0} pixels, the longest picture Darkshot makes.";
                break;
            }
            var now = _grab();
            bool settled = now.Data.AsSpan().SequenceEqual(before.Data);
            before = now;
            if (!settled || !seen)
            {
                lost = stitcher.Add(now, settled: settled) == Stitcher.Step.Lost;
                if (!lost) lostFor.Reset();
                else if (!lostFor.IsRunning) lostFor.Start();
            }
            seen = settled;
            var status = (stitcher.Height, lostFor.ElapsedMilliseconds > 150); // a page that's still loading can look lost for a moment
            if (status != said) Progress?.Invoke(status.Height, status.Item2);
            said = status;
            done.WaitHandle.WaitOne(settled ? 20 : 5);
        }

        // Once more, in case the page was still moving or the mouse was over it.
        if (note == null) lost = stitcher.Add(GrabSettled(600), isEnd: true) == Stitcher.Step.Lost;
        if (stitcher.Height <= area.Height) return new(null, lost ? "It went by too fast. Try again and scroll slower." : null);
        if (lost) note = "The end is missing, because the page went by too fast there.";
        return new(stitcher.Finish(), note);
    }

    /// <summary>Waits for the page to stop moving. Gives up after a while, because a video never does.</summary>
    private PixelBuffer GrabSettled(int patience)
    {
        Thread.Sleep(60);
        var before = _grab();
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < patience;)
        {
            Thread.Sleep(35);
            var now = _grab();
            if (now.Data.AsSpan().SequenceEqual(before.Data)) return now;
            before = now;
        }
        return before;
    }
}
