using System.ComponentModel;
using System.Diagnostics;

namespace Darkshot;

/// <summary>Films an area of the screen and makes a GIF of it on the way.</summary>
/// <param name="grab">Takes a picture of the area. Tests bring their own.</param>
public sealed class GifRecorder(PxRect area, Func<PixelBuffer>? grab = null)
{
    /// <summary>GIFs get heavy fast. This is big enough to read, and small enough to send.</summary>
    public const int LongestSide = 1280;

    private const int FramesPerSecond = 20;
    private static readonly TimeSpan LongestTime = TimeSpan.FromMinutes(3);
    private const long BiggestFile = 100_000_000;

    private readonly Func<PixelBuffer> _grab = grab ?? (() => ScreenShot.Grab(area, withMouse: true));

    /// <param name="Note">Something worth telling the user, or null when all went well.</param>
    public sealed record Outcome(byte[] Gif, int Width, int Height, TimeSpan Length, string? Note);

    /// <summary>Reports how long it has been filming and the size of the file so far.</summary>
    public event Action<TimeSpan, long>? Progress;

    public static (int Width, int Height) SizeFor(int width, int height)
    {
        double scale = Math.Min(1, (double)LongestSide / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <param name="stop">The user has everything they want.</param>
    public Task<Outcome> RunAsync(CancellationToken stop) => Task.Factory.StartNew(() => Run(stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private Outcome Run(CancellationToken stop)
    {
        var (width, height) = SizeFor(area.Width, area.Height);
        var gif = new GifWriter(width, height);
        string? note = null;
        _ = Native.timeBeginPeriod(1);
        try
        {
            var clock = Stopwatch.StartNew();
            var packing = Task.CompletedTask; // the last picture, while the next one is being taken
            for (long frame = 0; ;)
            {
                var at = frame == 0 ? TimeSpan.Zero : clock.Elapsed;
                var picture = Grab(isFirst: frame == 0);
                packing.GetAwaiter().GetResult();
                long size = gif.Length; // not later: the next picture is being added then
                Progress?.Invoke(at, size);
                if (picture != null) packing = Task.Run(() => gif.Add(picture.Width == width && picture.Height == height ? picture : picture.Shrink(width, height), at));
                if (stop.IsCancellationRequested) break; // only now, so what was on the screen at the end is in it
                if (at >= LongestTime) note = $"Stopped at {LongestTime.TotalMinutes:0} minutes, the longest GIF Darkshot makes.";
                if (size >= BiggestFile) note = $"Stopped at {BiggestFile / 1_000_000} MB, the biggest GIF Darkshot makes.";
                if (note != null) break;

                // Every frame has its own moment. When one took too long, the missed moments are skipped, not made up for.
                frame = Math.Max(frame + 1, (long)(clock.Elapsed.TotalSeconds * FramesPerSecond));
                var wait = TimeSpan.FromSeconds((double)frame / FramesPerSecond) - clock.Elapsed;
                if (wait > TimeSpan.Zero) stop.WaitHandle.WaitOne(wait);
            }
            packing.GetAwaiter().GetResult();
            return new(gif.Finish(clock.Elapsed), width, height, clock.Elapsed, note);
        }
        finally { _ = Native.timeEndPeriod(1); }
    }

    /// <summary>Windows refuses while it asks for permission or a password. Then the last frame stays until that's over.</summary>
    private PixelBuffer? Grab(bool isFirst)
    {
        try { return _grab(); }
        catch (Win32Exception) when (!isFirst) { return null; }
    }
}
