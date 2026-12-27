using Avalonia.Input;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

// All input and frame updates run on the UI thread. The desktop has no
// message loop of its own, so the same actions can drive a fixed test frame.
internal sealed class Desktop(Settings settings, Display display, Navigation screens,
    BrowserViewModel browser, BackgroundJobs jobs, GuestServer guests, Notifications notifications,
    IHostApplicationLifetime lifetime) : IDisposable
{
    bool loaded;
    public bool ScreenshotRequested { get; set; }
    public bool Loaded => loaded;
    public event Action? MenuChanged;
    string? startSong;

    public Screen Current => screens.Current;
    public bool Closing => screens.Quit || lifetime.ApplicationStopping.IsCancellationRequested || guests.Stopping;

    public void Open(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += Refresh;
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
        browser.RefreshSongs();
        guests.Restart();
        if (startSong != null) screens.Choose(startSong);
        MenuChanged?.Invoke();
    }

    void Refresh()
    {
        browser.RefreshSongs();
        if (Current is BrowserViewModel) MenuChanged?.Invoke();
    }

    public FrameBuffer? RenderStage(int width, int height)
    {
        if (Current is not (PerformanceViewModel or VocalSelectionViewModel or BrowserViewModel { ShowVideo: true }))
            return null;

        var canvas = display.Canvas;
        canvas.Resize(width, height);
        canvas.Begin();
        try
        {
            switch (Current)
            {
                case PerformanceViewModel performance: performance.DrawStage(); break;
                case VocalSelectionViewModel vocals: vocals.DrawReady(); break;
                case BrowserViewModel: browser.DrawVideo(canvas, screens.IdleSeconds); break;
            }
            return canvas.Frame;
        }
        catch (Exception error)
        {
            notifications.Report(error);
            screens.Browse();
            return null;
        }
        finally { canvas.End(); }
    }

    public void Interact(Action action)
    {
        if (!loaded) return;
        screens.ResetIdleTime();
        try { action(); }
        catch (Exception error) { notifications.Report(error); }
        finally { MenuChanged?.Invoke(); }
    }

    public void AddFolders(IEnumerable<string> paths)
    {
        var folders = paths.Select(path => Directory.Exists(path) ? path : Path.GetDirectoryName(path));
        settings.Folders = settings.Folders.Concat(folders.OfType<string>()).Distinct().ToArray();
        settings.Save();
        jobs.Scan();
    }

    public void Back() => Interact(screens.Back);

    public void Scroll(int direction, double height) => Interact(() => screens.Scroll(direction, height));

    public void Type(string text)
    {
        if (Current is BrowserViewModel { Jukebox: false, Popup: null })
            Interact(() => screens.Type(text));
    }

    public void KeyDown(Key key, KeyModifiers modifiers, double height) =>
        Interact(() => HandleKey(key, modifiers, height));

    void HandleKey(Key key, KeyModifiers modifiers, double height)
    {
        bool ctrl = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;

        if (key == Key.F11 || (alt && key == Key.Enter))
            display.SetFullscreen(!settings.Fullscreen);
        else if (key is Key.PrintScreen or Key.Print || (ctrl && key == Key.F12))
            ScreenshotRequested = true;
        else if (key == Key.Pause || (ctrl && key == Key.P))
            screens.TogglePause();
        else if (ctrl && (key is Key.Up or Key.Down) && !screens.InQueue)
        {
            bool music = Current is PerformanceViewModel or VocalSelectionViewModel;
            int volume = settings.ChangeVolume(music, key == Key.Up ? 1 : -1);
            notifications.Flash($"{(music ? "Music" : "Menu")} volume {volume}%");
        }
        else screens.HandleKey(key, ctrl, shift, height);
    }

    public void Dispose()
    {
        jobs.LibraryChanged -= Refresh;
        settings.Save();
    }
}
