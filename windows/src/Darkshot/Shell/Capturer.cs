using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Darkshot;

/// <summary>Runs a capture from hotkey to result: opens the overlay, then copies, saves or reads what was chosen.</summary>
public sealed class Capturer(Settings settings)
{
    private OverlayWindow? _overlay;
    private CancellationTokenSource? _scrolling, _recording;
    private LastShot? _last;

    public bool IsBusy => _overlay != null || _scrolling != null || _recording != null;

    public void Start(OverlayMode mode)
    {
        if (_scrolling != null || StopRecording()) return;
        if (_overlay != null)
        {
            if (mode != OverlayMode.Screenshot) _overlay.View.SetMode(mode);
            _overlay.TakeFocus();
            return;
        }
        try { Open(ScreenShot.Take(), mode); }
        catch (Exception e)
        {
            CloseOverlay(); // never leave a window covering the screen
            Report("Couldn't take the screenshot", e);
        }
    }

    /// <summary>Like <see cref="Start"/>, with one whole monitor already selected. They're counted from the left, starting at 1.</summary>
    public void StartOnScreen(int number)
    {
        if (_scrolling != null || StopRecording()) return;
        if (_overlay == null)
        {
            Start(OverlayMode.Screenshot); // takes the keyboard itself, once it's on screen
            _overlay?.View.SelectScreen(number);
            return;
        }
        _overlay.View.SelectScreen(number);
        _overlay.TakeFocus();
    }

    private void Open(ScreenShot shot, OverlayMode mode, LastShot? last = null)
    {
        var view = new OverlayView(shot, mode, settings.Ink);
        if (last != null) view.Restore(last.Area, last.Items);
        _overlay = new OverlayWindow(view);
        view.Finished += result => _ = FinishAsync(shot, result);
        _overlay.Closed += (_, _) => _overlay = null; // Alt+F4
        _overlay.Show();
    }

    public bool CanReopen => _last != null;

    /// <summary>Brings back the last finished screenshot the way it was, to change it and copy it again.</summary>
    public void Reopen()
    {
        if (_scrolling != null || StopRecording()) return;
        if (_overlay is { View.Area: not null }) { _overlay.TakeFocus(); return; } // busy with another one
        CloseOverlay();
        if (_last is not { } last)
        {
            Toast.Show("No screenshot to open yet", "Darkshot remembers the last one you copied or saved until you quit.");
            return;
        }
        try
        {
            if (last.On(MonitorInfo.All()) is { } shot) { Open(shot, OverlayMode.Screenshot, last); return; }
            var (picture, area) = (last.Picture, last.Area);
            if (area == picture.Bounds) OpenEditor(picture, last.Items);
            else OpenEditor(picture.Crop(area), [.. last.Items.Select(i => i.MovedBy(new(-area.X, -area.Y)))]);
        }
        catch (Exception e)
        {
            CloseOverlay();
            Report("Couldn't open the last screenshot", e);
        }
    }

    private void OpenEditor(PixelBuffer picture, IReadOnlyList<Annotation>? items = null)
    {
        var editor = new EditorWindow(picture, settings.Ink, items);
        editor.Finished += async result =>
        {
            try { await DeliverAsync(null, picture, result); }
            catch (Exception e) { Report("That didn't work", e); }
            finally { FreeMemorySoon(); }
        };
        editor.Show();
        editor.Activate();
    }

    /// <summary>Enter or Esc during a scrolling capture, when no window of ours has the keyboard.</summary>
    public void StopScrolling() => _scrolling?.Cancel();

    public bool IsScrolling => _scrolling != null;
    public bool IsRecording => _recording != null;

    /// <summary>Any of our hotkeys ends a recording, so nobody has to remember which one started it. Enter and Esc go to the app that's being recorded.</summary>
    /// <returns>Whether there was one to stop.</returns>
    private bool StopRecording()
    {
        _recording?.Cancel();
        return _recording != null;
    }

    public event Action? ScrollingChanged;

    /// <summary>For when something unexpected breaks while the overlay covers the screen.</summary>
    public void Abort()
    {
        _scrolling?.Cancel();
        _recording?.Cancel();
        CloseOverlay();
    }

    private async Task FinishAsync(ScreenShot shot, OverlayResult result)
    {
        try
        {
            if (result.Action == OverlayAction.Scroll) { await ScrollAsync(shot, result.Area); return; }
            if (result.Action == OverlayAction.Record) { await RecordAsync(shot, result.Area); return; }
            CloseOverlay();
            await DeliverAsync(shot, shot.Pixels, result);
        }
        catch (Exception e)
        {
            Abort();
            Report("That didn't work", e);
        }
        finally { FreeMemorySoon(); }
    }

    /// <param name="shot">Where the picture was taken, or null when it's in a window of its own.</param>
    private async Task DeliverAsync(ScreenShot? shot, PixelBuffer picture, OverlayResult result)
    {
        switch (result.Action)
        {
            case OverlayAction.Copy:
            case OverlayAction.Save:
            case OverlayAction.CopyPath:
                var last = _last = new LastShot(shot, picture, result.Area, result.Annotations);
                try { await ExportAsync(Composer.Compose(picture, result.Area, result.Annotations), result.Action); }
                finally { await last.PackAsync(); }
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
        var (desktopArea, monitor) = OnDesktop(shot, area);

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
        OpenEditor(picture);
        if (outcome.Note != null) Toast.Show("Scrolling capture", outcome.Note, problem: true);
    }

    private async Task RecordAsync(ScreenShot shot, PxRect area)
    {
        if (Math.Min(area.Width, area.Height) < 20)
        {
            Toast.Show("That's too small to record", "Select a bigger area.", problem: true);
            return;
        }
        var overlay = _overlay!;
        overlay.Hide();
        var (desktopArea, monitor) = OnDesktop(shot, area);
        var keys = Hotkey.Parse(settings.RecordHotkey);
        if (keys.IsNone) keys = Hotkey.Parse(settings.ScreenshotHotkey);

        bool discarded = false;
        GifRecorder.Outcome? gif = null;
        using var stop = _recording = new CancellationTokenSource();
        RecordHud? hud = null;
        try
        {
            hud = new RecordHud(desktopArea, monitor, keys.IsNone ? "" : keys.Display, stop.Cancel, () => { discarded = true; stop.Cancel(); });
            for (int left = 3; left > 0 && !stop.IsCancellationRequested; left--)
            {
                hud.CountDown(left);
                await Task.Delay(1000, stop.Token).ContinueWith(_ => { }, TaskScheduler.FromCurrentSynchronizationContext()); // stopping isn't an error
            }
            if (!stop.IsCancellationRequested)
            {
                CloseOverlay(); // it holds a picture of every monitor
                var recorder = new GifRecorder(desktopArea);
                recorder.Progress += (time, bytes) => overlay.Dispatcher.BeginInvoke(() => hud.Update(time, bytes));
                gif = await recorder.RunAsync(stop.Token);
            }
        }
        finally
        {
            hud?.Close();
            _recording = null;
        }

        if (gif == null && overlay.View.Mode == OverlayMode.Screenshot) // stopped before it started: back to where it was, drawings included
        {
            overlay.Show();
            overlay.TakeFocus();
            return;
        }
        CloseOverlay();
        if (gif != null && !discarded) await ExportAsync(gif);
    }

    /// <summary>A GIF is always a file: that's what you paste, because a picture on the clipboard can't move.</summary>
    private async Task ExportAsync(GifRecorder.Outcome gif)
    {
        var when = DateTime.Now;
        string path;
        Exception? problem = null;
        try { path = await Task.Run(() => Output.SaveToFolder(gif.Gif, settings.SaveFolder, when, ".gif")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Write(problem = e);
            path = await Task.Run(() => Output.SaveToFolder(gif.Gif, Path.Combine(Path.GetTempPath(), "Darkshot"), when, ".gif")); // it can't be recorded again
        }
        Output.CopyFile(path);
        if (problem != null) Toast.Show("GIF copied, but it couldn't be saved in your folder", $"{problem.Message} It's here for now: {path}", file: path, problem: true);
        else Toast.Show("GIF copied and saved", $"{gif.Note ?? $"{gif.Width} × {gif.Height}, {gif.Length.TotalSeconds:0.0} s, {RecordBar.SizeText(gif.Gif.Length)}"}\n{Path.GetFileName(path)}", file: path, problem: gif.Note != null);
    }

    /// <summary>Where the selection is on the real desktop, and the monitor that holds most of it.</summary>
    private static (PxRect Area, MonitorInfo Monitor) OnDesktop(ScreenShot shot, PxRect area)
    {
        area = area.Offset(shot.Origin.X, shot.Origin.Y);
        return (area, MonitorInfo.All().MaxBy(m => { var i = m.Bounds.Intersect(area); return (long)i.Width * i.Height; })!);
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
