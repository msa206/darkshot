using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Darkshot;

/// <summary>Scrolls whatever is under an area of the screen and captures it as one tall picture.</summary>
public sealed class ScrollCapture(PxRect area, double scale)
{
    private const int MaxHeight = 30_000;
    private const long MaxPixels = 50_000_000;

    /// <param name="Picture">Null when nothing scrolled, or when the note says what went wrong.</param>
    /// <param name="Note">Something worth telling the user, or null when all went well.</param>
    public sealed record Outcome(PixelBuffer? Picture, string? Note);

    /// <summary>Reports the height so far.</summary>
    public event Action<int>? Progress;

    /// <param name="stop">Ends the capture early and keeps what was collected.</param>
    public Task<Outcome> RunAsync(CancellationToken stop) => Task.Run(() => Run(stop), CancellationToken.None);

    private Outcome Run(CancellationToken stop)
    {
        var stitcher = new Stitcher(area.Width, area.Height, scale);
        Native.GetCursorPos(out var mouseBefore);
        // Below the middle, because rows are taken from above it: a row highlighted by the mouse stays out of the picture.
        var mouse = new Native.POINT { X = area.X + area.Width / 2, Y = area.Y + (int)(area.Height * 0.62) };
        string? note = null;
        try
        {
            stitcher.Add(GrabSettled());
            Native.SetCursorPos(mouse.X, mouse.Y);
            Native.SetForegroundWindow(Native.GetAncestor(Native.WindowFromPoint(mouse), Native.GA_ROOT));

            // A full wheel notch can jump past a short area, so those start with smaller turns.
            int turn = area.Height < 260 * scale ? 40 : 120, notches = 1;
            int patience = turn < 120 ? 5 : 3, still = 0;
            double perNotch = 0;
            while (!stop.IsCancellationRequested && still < patience)
            {
                if (stitcher.Height >= MaxHeight || (long)stitcher.Height * area.Width >= MaxPixels)
                {
                    note = $"Stopped at {stitcher.Height:N0} pixels, the longest picture Darkshot makes.";
                    break;
                }
                Native.SetCursorPos(mouse.X, mouse.Y);
                Scroll(-turn * notches);

                int expected = (int)Math.Round(perNotch * notches);
                var step = stitcher.Add(GrabSettled(), expected);
                for (int retry = 0; step != Stitcher.Step.Moved && retry < (step == Stitcher.Step.Lost ? 4 : 1); retry++)
                {
                    Thread.Sleep(150); // still loading, or still animating
                    step = stitcher.Add(GrabSettled(), expected);
                }
                if (step == Stitcher.Step.Lost)
                {
                    note = "Stopped early because the page changed while it scrolled.";
                    break;
                }
                if (step == Stitcher.Step.Still) { still++; continue; }

                still = 0;
                Progress?.Invoke(stitcher.Height);
                // Learn how far one notch goes, then move about a third of the area at a time.
                perNotch = Math.Max(1, Math.Abs(stitcher.LastShift) / (double)notches);
                notches = Math.Clamp((int)(area.Height * 0.35 / perNotch), 1, 12);
            }
        }
        finally
        {
            Native.SetCursorPos(mouseBefore.X, mouseBefore.Y);
        }
        if (!stitcher.HasMoved) return new(null, note == null ? null : "It scrolled, but the pictures don't fit together. Try a bigger area, without a video or animation in it.");
        stitcher.Add(GrabSettled()); // once more without the mouse over it
        return new(stitcher.Finish(), note);
    }

    /// <summary>Waits for smooth scrolling to finish. Gives up after a while, because a video never settles.</summary>
    private PixelBuffer GrabSettled()
    {
        Thread.Sleep(60);
        var before = ScreenShot.Grab(area);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 600;)
        {
            Thread.Sleep(35);
            var now = ScreenShot.Grab(area);
            if (now.Data.AsSpan().SequenceEqual(before.Data)) return now;
            before = now;
        }
        return before;
    }

    private static void Scroll(int amount)
    {
        var input = new Native.INPUT { type = Native.INPUT_MOUSE, mi = new() { mouseData = amount, dwFlags = Native.MOUSEEVENTF_WHEEL } };
        _ = Native.SendInput(1, [input], Marshal.SizeOf<Native.INPUT>());
    }
}
