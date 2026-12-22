using System.IO;
using System.Windows.Media.Imaging;

namespace Darkshot;

/// <summary>
/// The last finished screenshot, with its drawings still separate so they can be changed. Only in memory, and packed,
/// because a picture of three monitors takes tens of megabytes.
/// </summary>
public sealed class LastShot(ScreenShot? shot, PixelBuffer picture, PxRect area, IReadOnlyList<Annotation> items)
{
    private readonly PxPoint _origin = shot?.Origin ?? default;
    private readonly IReadOnlyList<MonitorInfo>? _monitors = shot?.Monitors;
    private readonly IReadOnlyList<PxRect> _windows = shot?.Windows ?? [];
    private PixelBuffer? _picture = picture;
    private byte[]? _packed;

    public PxRect Area => area;
    public IReadOnlyList<Annotation> Items { get; private set; } = items;

    /// <summary>Takes a moment, so the picture itself is there until it's done.</summary>
    public async Task PackAsync()
    {
        if (_picture is not { } picture) return;
        _packed = await Task.Run(() => Output.ToPng(picture));
        _picture = null;
        Items = [.. Items.Select(i => i is PixelateAnnotation blocks ? blocks.On(null) : i)]; // they hold on to the picture too
    }

    /// <summary>The whole picture that it was cut out of.</summary>
    public PixelBuffer Picture
    {
        get
        {
            if (_picture != null) return _picture;
            using var stream = new MemoryStream(_packed!);
            return PixelBuffer.FromBitmap(BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad));
        }
    }

    /// <summary>The frozen screen to show it on, or null for a scrolling capture, or when the monitors aren't the same anymore.</summary>
    public ScreenShot? On(IReadOnlyList<MonitorInfo> now)
    {
        if (_monitors == null) return null;
        var then = _monitors.Select(m => (m.Bounds.Offset(_origin.X, _origin.Y), m.Scale));
        return then.SequenceEqual(now.Select(m => (m.Bounds, m.Scale))) ? new() { Pixels = Picture, Origin = _origin, Monitors = _monitors, Windows = _windows } : null;
    }
}
