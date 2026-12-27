using Avalonia.Input;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

// Own the desktop commands and the transition from loading to interactive.
// Avalonia dispatches input and resumes the initial scan on the UI thread.
internal sealed class Desktop(Settings settings, Display display, Navigation screens,
    BrowserViewModel browser, BackgroundJobs jobs, GuestServer guests, Notifications notifications,
    BrowserPlayback previews, MenuMusic music, IHostApplicationLifetime lifetime) : IDisposable
{
    public event Action? ScreenshotRequested;
    public event Action? SceneChanged;

    public bool Loaded { get; private set; }
    public Screen Current => screens.Current;

    void Invalidate() => SceneChanged?.Invoke();

    public async Task OpenAsync(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += Refresh;
        screens.ScreenChanged += Invalidate;
        previews.PlayerChanged += Invalidate;
        if (openBrowser) screens.Browse();

        await jobs.InitialLoad;
        if (lifetime.ApplicationStopping.IsCancellationRequested) return;
        Loaded = true;
        jobs.Analyze();
        browser.RefreshSongs();
        guests.Restart();
        if (play != null) screens.Choose(play);
        if (Current is HomeViewModel) music.Play();
        Invalidate();
    }

    void Refresh()
    {
        browser.RefreshSongs();
        if (Current is BrowserViewModel) Invalidate();
    }

    public Canvas? RenderStage(int width, int height)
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
                case BrowserViewModel: browser.DrawVideo(canvas); break;
            }
            return canvas;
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
        if (!Loaded) return;
        try { action(); }
        catch (Exception error) { notifications.Report(error); }
        finally
        {
            screens.ResetIdleTime();
            if (Current is SettingsViewModel) music.Play();
            Invalidate();
        }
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
            ScreenshotRequested?.Invoke();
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
        screens.ScreenChanged -= Invalidate;
        previews.PlayerChanged -= Invalidate;
        settings.Save();
    }
}
