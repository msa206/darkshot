using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>Runs a capture from hotkey to result: opens the overlay, then copies, saves or reads what was chosen.</summary>
public sealed class Capturer(Settings settings)
{
    private OverlayWindow? _overlay;
    private CancellationTokenSource? _scrolling;

    public bool IsBusy => _overlay != null || _scrolling != null;

    public void Start(OverlayMode mode)
    {
        if (_scrolling != null) return;
        if (_overlay != null)
        {
            if (mode != OverlayMode.Screenshot) _overlay.View.SetMode(mode);
            _overlay.TakeFocus();
            return;
        }
        try
        {
            var shot = ScreenShot.Take();
            var view = new OverlayView(shot, mode, settings.Ink);
            _overlay = new OverlayWindow(view);
            view.Finished += result => _ = FinishAsync(shot, result);
            _overlay.Closed += (_, _) => _overlay = null; // Alt+F4
            _overlay.Show();
        }
        catch (Exception e)
        {
            CloseOverlay(); // never leave a window covering the screen
            Report("Couldn't take the screenshot", e);
        }
    }

    /// <summary>Enter or Esc during a scrolling capture, when no window of ours has the keyboard.</summary>
    public void StopScrolling() => _scrolling?.Cancel();

    public bool IsScrolling => _scrolling != null;
    public event Action? ScrollingChanged;

    /// <summary>For when something unexpected breaks while the overlay covers the screen.</summary>
    public void Abort()
    {
        _scrolling?.Cancel();
        CloseOverlay();
    }

    private async Task FinishAsync(ScreenShot shot, OverlayResult result)
    {
        try
        {
            if (result.Action == OverlayAction.Scroll) { await ScrollAsync(shot, result.Area); return; }
            CloseOverlay();
            await DeliverAsync(shot.Pixels, result);
        }
        catch (Exception e)
        {
            Abort();
            Report("That didn't work", e);
        }
        finally { FreeMemorySoon(); }
    }

    private async Task DeliverAsync(PixelBuffer picture, OverlayResult result)
    {
        switch (result.Action)
        {
            case OverlayAction.Copy:
            case OverlayAction.Save:
            case OverlayAction.CopyPath:
                await ExportAsync(Composer.Compose(picture, result.Area, result.Annotations), result.Action);
                break;

            case OverlayAction.GrabText:
                string text = await Ocr.ReadAsync(picture.Crop(result.Area));
                if (text.Length == 0) { Toast.Show("No text found there"); break; }
                Output.CopyText(text);
                Toast.Show("Text copied", text.ReplaceLineEndings(" "));
                break;

            case OverlayAction.PickColor:
                Output.CopyText(result.Value!);
                Theme.TryParseHex(result.Value, out var color);
                Toast.Show($"{result.Value} copied", swatch: color);
                break;

            case OverlayAction.Measure:
                Output.CopyText(result.Value!);
                Toast.Show($"{result.Value} copied");
                break;
        }
    }

    private async Task ExportAsync(PixelBuffer picture, OverlayAction action)
    {
        var when = DateTime.Now;
        byte[] png = await Task.Run(() => Output.ToPng(picture));
        string size = $"{picture.Width} × {picture.Height}";

        if (action == OverlayAction.Copy)
        {
            Output.CopyImage(picture, png);
            if (!settings.SaveEverything) { Toast.Show("Copied", size); return; }
        }

        string path;
        try { path = await Task.Run(() => Output.SaveToFolder(png, settings.SaveFolder, when)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Write(e);
            Toast.Show(action == OverlayAction.Copy ? "Copied, but couldn't save the file" : "Couldn't save the file", $"{settings.SaveFolder}: {e.Message}", problem: true);
            return;
        }
        if (action == OverlayAction.CopyPath)
        {
            Output.CopyPath(path);
            Toast.Show("File path copied", path, file: path);
        }
        else Toast.Show(action == OverlayAction.Copy ? "Copied and saved" : "Saved", $"{size}, {Path.GetFileName(path)}", file: path);
    }

    private async Task ScrollAsync(ScreenShot shot, PxRect area)
    {
        if (Math.Min(area.Width, area.Height) < 40)
        {
            Toast.Show("That's too small to scroll", "Select a bigger part of the window.", problem: true);
            return;
        }
        var overlay = _overlay!;
        overlay.Hide();
        var desktopArea = area.Offset(shot.Origin.X, shot.Origin.Y);
        var monitor = MonitorInfo.All().MaxBy(m => { var i = m.Bounds.Intersect(desktopArea); return (long)i.Width * i.Height; })!;

        PointInto(desktopArea);
        _scrolling = new CancellationTokenSource();
        ScrollingChanged?.Invoke();
        var hud = new ScrollHud(desktopArea, monitor, StopScrolling);
        ScrollCapture.Outcome outcome;
        try
        {
            var capture = new ScrollCapture(desktopArea, monitor.Scale);
            capture.Progress += (height, lost) => overlay.Dispatcher.BeginInvoke(() => hud.Update(height, lost));
            outcome = await capture.RunAsync(_scrolling.Token);
        }
        finally
        {
            hud.Close();
            _scrolling.Dispose();
            _scrolling = null;
            ScrollingChanged?.Invoke();
        }

        if (outcome.Picture is not { } picture)
        {
            overlay.Show(); // back to where it was, drawings included
            overlay.TakeFocus();
            Toast.Show(outcome.Note == null ? "Nothing scrolled there" : "Couldn't follow the page", outcome.Note ?? "Press S, scroll down inside the frame, then press Enter.", problem: true);
            return;
        }

        CloseOverlay();
        var editor = new EditorWindow(picture, settings.Ink);
        editor.Finished += async result =>
        {
            try { await DeliverAsync(picture, result); }
            catch (Exception e) { Report("That didn't work", e); }
            finally { FreeMemorySoon(); }
        };
        editor.Show();
        editor.Activate();
        if (outcome.Note != null) Toast.Show("Scrolling capture", outcome.Note, problem: true);
    }

    /// <summary>
    /// Gets the window under the area ready to be scrolled. The mouse has to be over it for the wheel to work. It goes a bit
    /// below the middle, because rows are taken from above it: what's highlighted under the mouse stays out of the picture.
    /// </summary>
    private static void PointInto(PxRect area)
    {
        var spot = new Native.POINT { X = area.X + area.Width / 2, Y = area.Y + (int)(area.Height * 0.62) };
        Native.GetCursorPos(out var mouse);
        if (!area.Contains(new(mouse.X, mouse.Y)) || mouse.Y < area.Y + area.Height * 0.55) Native.SetCursorPos(spot.X, spot.Y);
        Native.SetForegroundWindow(Native.GetAncestor(Native.WindowFromPoint(spot), Native.GA_ROOT));
    }

    private void CloseOverlay()
    {
        _overlay?.Close();
        _overlay = null;
    }

    private static void Report(string title, Exception e)
    {
        Log.Write(e);
        Toast.Show(title, e.Message, problem: true);
    }

    /// <summary>A picture of three monitors is tens of megabytes. Give it back instead of holding it all day.</summary>
    public void FreeMemorySoon()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (IsBusy || Application.Current.Windows.OfType<EditorWindow>().Any()) return;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers(); // the pictures themselves are only freed after this, and then collected below
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

            // WPF hands graphics memory back the next time it draws, so draw something nobody sees.
            var speck = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                Left = -32000, Top = -32000, Width = 4, Height = 4,
                Content = new System.Windows.Controls.Border(), // without content, ContentRendered never comes and the window stays
            };
            speck.ContentRendered += (_, _) => speck.Close();
            speck.Closed += (_, _) => Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), -1, -1);
            speck.Show();
        };
        timer.Start();
    }
}
