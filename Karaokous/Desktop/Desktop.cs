using Avalonia.Input;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>
/// Coordinates global input, playback and screen changes for a single application window.
/// </summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="display">Owner of the stage canvas and display settings.</param>
/// <param name="screens">Navigation state and screen transitions.</param>
/// <param name="browser">Song selection and browser commands.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
/// <param name="guests">Guest server and its current endpoint.</param>
/// <param name="notifications">Desktop status and error messages.</param>
/// <param name="previews">Browser preview controller.</param>
/// <param name="playback">Current performance and its playback resources.</param>
/// <param name="music">Menu music controller.</param>
/// <param name="lifetime">Host shutdown coordinator.</param>
internal sealed class Desktop(Settings settings, Display display, Navigation screens,
    BrowserViewModel browser, BackgroundJobs jobs, GuestServer guests, Notifications notifications,
    BrowserPlayback previews, PlaybackSession playback, MenuMusic music, IHostApplicationLifetime lifetime) : IDisposable
{
    public event Action? ScreenshotRequested;
    public event Action? SceneChanged;

    /// <summary>Whether startup discovery and queue restoration have finished.</summary>
    public bool LibraryLoaded { get; private set; }
    public Screen Current => screens.Current;

    void Invalidate() => SceneChanged?.Invoke();

    /// <summary>Enable navigation and guests immediately, then refresh the active screen after discovery.</summary>
    /// <param name="openBrowser">Whether startup should go directly to the song list.</param>
    /// <param name="play">Optional chart to open immediately.</param>
    /// <returns>Task completing after startup discovery and any requested direct launch.</returns>
    public async Task OpenAsync(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += browser.RefreshSongs;
        browser.SongsChanged += OnSongsChanged;
        screens.ScreenChanged += Invalidate;
        previews.PlayerChanged += Invalidate;

        if (openBrowser)
            screens.Browse();
        else if (play == null)
            music.Play();

        guests.Restart();
        // A fast local scan may have published before the window opened.
        if (!jobs.InitialLoad.IsCompleted)
            browser.RefreshSongs();
        Invalidate();
        await jobs.InitialLoad;

        if (lifetime.ApplicationStopping.IsCancellationRequested)
            return;

        LibraryLoaded = true;
        jobs.Analyze();
        browser.RefreshSongs();

        if (play != null && Current is HomeViewModel or BrowserViewModel)
            screens.Choose(play);

        Invalidate();
    }

    /// <summary>Refreshes the desktop after the browser publishes a new song list.</summary>
    void OnSongsChanged()
    {
        if (Current is BrowserViewModel)
            Invalidate();
    }

    /// <summary>
    /// Takes a renderable snapshot of the active screen, or returns null for a menu without a
    /// stage.
    /// </summary>
    public StageScene? CreateScene() => Current switch
    {
        SingingViewModel singing => playback.SingingScene(showLyrics: singing.Pause == null),
        VocalSelectionViewModel => playback.ReadyScene(),
        BrowserViewModel => previews.CreateScene(),
        _ => null
    };

    /// <summary>Handles a rendering error on the UI thread and returns control to the host.</summary>
    public void StageFailed(Exception error)
    {
        notifications.Report(error);
        screens.Browse();
    }

    /// <summary>
    /// Applies a user action, resets idle behavior and publishes the resulting screen state.
    /// </summary>
    /// <param name="action">Current screen action to run after recording user activity.</param>
    public void Interact(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }
        finally
        {
            screens.ResetIdleTime();

            if (Current is SettingsViewModel)
                music.Play();

            Invalidate();
        }
    }

    /// <summary>Adds paths dropped on the window and schedules a library refresh.</summary>
    public void AddFolders(IEnumerable<string> paths)
    {
        var folders = paths.Select(path => Directory.Exists(path) ? path : Path.GetDirectoryName(path));
        settings.Folders = settings.Folders.Concat(folders.OfType<string>()).Distinct().ToArray();
        settings.Save();
        jobs.Scan();
    }

    public void Back() => Interact(screens.Back);

    public void Scroll(int direction, double height) => Interact(() => screens.Scroll(direction, height));

    /// <summary>Forwards committed text to the browser independently of keyboard shortcuts.</summary>
    public void Type(string text)
    {
        if (Current is BrowserViewModel { Jukebox: false, Popup: null })
            Interact(() => screens.Type(text));
    }

    public void KeyDown(Key key, KeyModifiers modifiers, double height) =>
        Interact(() => HandleKey(key, modifiers, height));

    /// <summary>Handles application shortcuts before routing other keys to the current screen.</summary>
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
            bool music = Current is SingingViewModel or VocalSelectionViewModel;
            int volume = settings.ChangeVolume(music, key == Key.Up ? 1 : -1);
            notifications.Flash($"{(music ? "Music" : "Menu")} volume {volume}%");
        }
        else
            screens.HandleKey(key, ctrl, shift, height);
    }

    public void Dispose()
    {
        jobs.LibraryChanged -= browser.RefreshSongs;
        browser.SongsChanged -= OnSongsChanged;
        screens.ScreenChanged -= Invalidate;
        previews.PlayerChanged -= Invalidate;
        settings.Save();
    }
}
