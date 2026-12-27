using Avalonia.Input;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

// All input and frame updates run on the UI thread. The desktop has no
// message loop of its own, so the same actions can drive a fixed test frame.
internal sealed class Desktop(Settings settings, Display display, Navigation screens,
    BrowserScreen browser, BackgroundJobs jobs, GuestServer guests, Notifications notifications,
    IHostApplicationLifetime lifetime) : IDisposable
{
    bool loaded;
    bool screenshot;
    string? startSong;

    public object Current => screens.Current;
    public bool Closing => screens.Quit || lifetime.ApplicationStopping.IsCancellationRequested || guests.Stopping;

    public void Open(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += browser.Refresh;
        startSong = play;
        if (openBrowser) screens.Browse();
    }

    public void Update()
    {
        if (!loaded && jobs.InitialLoad.IsCompleted) FinishLoading();
        jobs.Update();
        if (loaded) screens.Update();
    }

    void FinishLoading()
    {
        jobs.InitialLoad.GetAwaiter().GetResult();
        loaded = true;
        jobs.Analyze();
        browser.Refresh();
        guests.Restart();
        if (startSong != null) screens.Choose(startSong);
    }

    public FrameBuffer Draw(KaraokeView view, int width, int height)
    {
        var canvas = display.Canvas;
        canvas.Resize(width, height);
        canvas.Begin();
        try
        {
            view.Draw(canvas, new FrameInfo(loaded, screens.Now, screens.IdleSeconds, guests.Address));
            notifications.Draw(canvas);
            if (screenshot) SaveScreenshot(canvas);
        }
        catch (Exception error) when (screens.HasActiveMedia)
        {
            notifications.Report(error);
            screens.Browse();
        }

        canvas.End();
        return canvas.Frame;
    }

    void SaveScreenshot(Canvas canvas)
    {
        screenshot = false;
        string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
        canvas.Screenshot(path);
        notifications.Flash(path);
    }

    public void AddFolders(IEnumerable<string> paths)
    {
        var folders = paths.Select(path => Directory.Exists(path) ? path : Path.GetDirectoryName(path));
        settings.Folders = settings.Folders.Concat(folders.OfType<string>()).Distinct().ToArray();
        settings.Save();
        jobs.Scan();
    }

    public void Type(string text) => screens.Type(text);

    public void KeyDown(Key key, KeyModifiers modifiers, double height)
    {
        if (!loaded) return;
        screens.ResetIdleTime();
        bool ctrl = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;

        if (key == Key.F11 || (alt && key == Key.Enter))
            display.SetFullscreen(!settings.Fullscreen);
        else if (key is Key.PrintScreen or Key.Print || (ctrl && key == Key.F12))
            screenshot = true;
        else if (key == Key.Pause || (ctrl && key == Key.P))
            screens.TogglePause();
        else if (ctrl && (key is Key.Up or Key.Down) && !screens.InQueue)
        {
            int change = key == Key.Up ? 5 : -5;
            settings.Volume = Math.Clamp(settings.Volume + change, 0, 100);
            notifications.Flash($"Volume {settings.Volume}%");
        }
        else screens.HandleKey(key, ctrl, shift, height);
    }

    public void Dispose()
    {
        jobs.LibraryChanged -= browser.Refresh;
        settings.Save();
    }
}
