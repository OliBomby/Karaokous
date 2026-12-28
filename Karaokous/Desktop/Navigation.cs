using Avalonia.Threading;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>
/// The set of destinations supported by desktop navigation. Vocal selection carries its own
/// song.
/// </summary>
internal union Screen(
    HomeViewModel, SettingsViewModel, BrowserViewModel,
    PlaylistViewModel, VocalSelectionViewModel, PerformanceViewModel);

/// <summary>Owns screen transitions, including automatic starts after an idle timeout.</summary>
internal sealed class Navigation(Settings settings, Playlist queue, BrowserViewModel browser,
    PerformanceViewModel performance, SettingsViewModel configuration,
    MenuMusic music, Notifications notifications, IHostApplicationLifetime lifetime) : IDisposable
{
    readonly PlaylistViewModel playlist = new(queue);
    HomeViewModel? home;
    Screen? current;
    IDisposable? timeout;

    HomeViewModel Home => home ??= new HomeViewModel(Browse, OpenQueue, Configure, lifetime.StopApplication);

    /// <summary>
    /// Active destination. Changing it also coordinates menu music and pending timeouts.
    /// </summary>
    public Screen Current
    {
        get => current ?? Home;
        private set
        {
            timeout?.Dispose();

            if (value is HomeViewModel or SettingsViewModel)
                music.Play();
            else
                music.Stop();

            current = value;
            ScreenChanged?.Invoke();
        }
    }

    public event Action? ScreenChanged;

    /// <summary>Whether the playlist currently owns the window.</summary>
    public bool InQueue => Current is PlaylistViewModel;

    /// <summary>Closes the selection or performance before switching back to a menu.</summary>
    void LeaveStage()
    {
        if (Current is PerformanceViewModel or VocalSelectionViewModel)
        {
            performance.Ended -= OnPerformanceEnded;
            performance.Finish();
        }
    }

    /// <summary>Opens the browser with the current song selection.</summary>
    public void Browse()
    {
        LeaveStage();
        browser.Open();
        Current = browser;
    }

    /// <summary>Shows the shared queue and its current confirmed order.</summary>
    void OpenQueue()
    {
        LeaveStage();
        Current = playlist;
        playlist.Open(settings.Theme);
        ResetIdleTime();
    }

    /// <summary>Enters the settings menu from Home.</summary>
    void Configure()
    {
        configuration.Open();
        Current = configuration;
    }

    /// <summary>Chooses the next queued request or an eligible autoplay song.</summary>
    void PlayNext()
    {
        var entry = queue.Snapshot(limit: 1).FirstOrDefault()?.Entry;

        if (entry != null)
            Choose(entry.Song.File, entry);
        else if (settings.Autoplay && browser.PickForAutoplay() is Song song)
            Choose(song.File, autoplay: true);
        else
            Browse();
    }

    /// <summary>
    /// Reads a chart before leaving the current preview, then selects parts or starts singing.
    /// </summary>
    /// <param name="file">Chart file to parse.</param>
    /// <param name="request">Queued turn to claim at playback start, if any.</param>
    /// <param name="autoplay">Whether the playlist picked this song after running out of requests.</param>
    public void Choose(string file, Request? request = null, bool autoplay = false)
    {
        // Parse before closing a preview so a malformed chart leaves it intact.
        var choice = new SongSelection(file, request, autoplay);
        browser.ClosePreview();

        if (choice.Chart.Parts.Length == 1)
            BeginSong(choice);
        else
        {
            performance.Prepare(choice.Song);
            Current = new VocalSelectionViewModel(choice);
            ResetIdleTime();
        }
    }

    /// <summary>Opens the performance for a completed vocal selection.</summary>
    void BeginSong(SongSelection choice)
    {
        try
        {
            if (performance.Start(choice))
            {
                performance.Ended += OnPerformanceEnded;
                Current = performance;
            }
            else
            {
                OpenQueue();
                notifications.Flash("That request was cancelled");
            }
        }
        catch
        {
            performance.Finish();
            Browse();
            throw;
        }
    }

    /// <summary>Continues the playlist or returns to browsing when the turn ends.</summary>
    void Advance()
    {
        if (performance.ContinuePlaylist)
            OpenQueue();
        else
            Browse();
    }

    /// <summary>
    /// Distinguishes normal completion from a playback failure before choosing the next screen.
    /// </summary>
    void OnPerformanceEnded(string? error)
    {
        if (error == null)
            Advance();
        else
        {
            notifications.Report(new IOException(error));
            Browse();
        }
    }

    /// <summary>
    /// Restarts the one-shot timer only for screens that may advance without another keypress.
    /// </summary>
    /// <remarks>
    /// Only the playlist and the part picker can advance without input.
    /// Re-arm after an action so an open popup or a manual choice cancels it.
    /// </remarks>
    public void ResetIdleTime()
    {
        if (Current is BrowserViewModel)
            browser.ResetIdleTime();

        timeout?.Dispose();
        timeout = Current switch
        {
            PlaylistViewModel { HasPopup: false } when settings.Timeout > 0 =>
                DispatcherTimer.RunOnce(StartNext, TimeSpan.FromSeconds(settings.Timeout)),
            VocalSelectionViewModel { CanAutoStart: true } =>
                DispatcherTimer.RunOnce(StartNext, TimeSpan.FromSeconds(5)),
            _ => null
        };
    }

    /// <summary>
    /// Rechecks the current selection and popup state before acting on an expired timer.
    /// </summary>
    void StartNext()
    {
        try
        {
            if (Current is PlaylistViewModel { HasPopup: false })
                PlayNext();
            else if (Current is VocalSelectionViewModel { CanAutoStart: true } vocals)
                BeginSong(vocals.Selection);
        }
        catch (Exception error)
        {
            // A chart can disappear after scanning. Leave the host free to pick another song.
            notifications.Report(error);

            if (Current is not BrowserViewModel)
                Browse();
        }
    }

    public void Dispose()
    {
        timeout?.Dispose();
        performance.Ended -= OnPerformanceEnded;
    }

    /// <summary>Directs committed search text to the browser while it has focus.</summary>
    public void Type(string? text)
    {
        if (Current is BrowserViewModel)
            browser.Type(text);
    }

    /// <summary>Routes the pause shortcut to the active player.</summary>
    public void TogglePause()
    {
        if (Current is PerformanceViewModel)
            performance.TogglePause();
        else if (Current is BrowserViewModel)
            browser.TogglePause();
        else if (Current is HomeViewModel or SettingsViewModel)
            music.TogglePause();
    }

    /// <summary>Lets the current screen dismiss its innermost menu before navigating away.</summary>
    public void Back()
    {
        switch (Current)
        {
            case HomeViewModel:
                lifetime.StopApplication();
                break;

            case SettingsViewModel:
                if (!configuration.TryGoBack())
                    Current = Home;
                break;

            case BrowserViewModel:
                HandleBrowser(browser.Back());
                break;

            case PlaylistViewModel:
                HandlePlaylist(playlist.Back());
                break;

            case VocalSelectionViewModel vocals:
                HandleVocals(vocals, VocalSelectionViewModel.Result.Cancel);
                break;

            case PerformanceViewModel:
                HandlePerformance(performance.Back());
                break;
        }
    }

    /// <summary>Applies wheel motion to the active menu in its own coordinate system.</summary>
    /// <param name="direction">Signed wheel step, with the sign selecting the direction of travel.</param>
    /// <param name="height">Logical menu height used by the vocal grid.</param>
    public void Scroll(int direction, double height)
    {
        switch (Current)
        {
            case HomeViewModel:
                Home.Move(direction);
                break;

            case SettingsViewModel:
                configuration.Move(direction);
                break;

            case BrowserViewModel:
                browser.Scroll(direction);
                break;

            case PlaylistViewModel:
                playlist.Move(direction);
                break;

            case VocalSelectionViewModel vocals:
                vocals.MoveRow(direction, height);
                break;

            case PerformanceViewModel:
                performance.Pause?.Move(direction);
                break;
        }
    }

    /// <summary>Dispatches shortcuts to the current screen and applies its navigation result.</summary>
    /// <param name="key">Key after global shortcuts have been processed.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="height">Logical menu height for navigating multi-row vocal choices.</param>
    public void HandleKey(Key key, bool ctrl, bool shift, double height)
    {
        if (key == Key.Escape)
        {
            Back();
            return;
        }

        switch (Current)
        {
            case HomeViewModel:
                Home.HandleKey(key);
                break;

            case SettingsViewModel:
                configuration.HandleKey(key, ctrl);
                break;

            case BrowserViewModel:
                HandleBrowser(browser.HandleKey(key, ctrl, shift));
                break;

            case PlaylistViewModel:
                HandlePlaylist(playlist.HandleKey(key, ctrl));
                break;

            case VocalSelectionViewModel vocals:
                HandleVocals(vocals, vocals.HandleKey(key, height));
                break;

            case PerformanceViewModel:
                HandlePerformance(performance.HandleKey(key, ctrl, shift));
                break;
        }
    }

    /// <summary>Applies the browser’s action for the currently selected cover.</summary>
    public void ChooseSong()
    {
        browser.Picker.FocusSongs();
        HandleBrowser(browser.ChooseSong());
    }

    public void ChooseBrowserAction(int row) => HandleBrowser(browser.ChooseAction(row));
    public void ChoosePlaylistAction(int row) => HandlePlaylist(playlist.ChooseAction(row));
    public void ChoosePauseAction(int row) => HandlePerformance(performance.ChoosePauseAction(row));

    /// <summary>Applies a selected vocal option to the active song picker.</summary>
    public void ChooseVocalPart(int row)
    {
        if (Current is VocalSelectionViewModel vocals)
            HandleVocals(vocals, vocals.Choose(row));
    }

    /// <summary>Applies the queue's request to browse or start a specific guest turn.</summary>
    void HandlePlaylist(PlaylistViewModel.Result result)
    {
        if (result.Browse)
            Browse();
        else if (result.Continue)
            PlayNext();
        else if (result.Play is Request entry)
            Choose(entry.Song.File, entry);
    }

    /// <summary>Routes the browser's choice to Home, the playlist or a selected chart.</summary>
    void HandleBrowser(BrowserViewModel.Result result)
    {
        switch (result)
        {
            case BrowserViewModel.Result.Home:
                Current = Home;
                break;

            case BrowserViewModel.Result.Queue:
                OpenQueue();
                break;

            case BrowserViewModel.Result.PlayQueue:
                // The queue may have emptied while the popup was open.
                if (queue.Snapshot(limit: 1).FirstOrDefault()?.Entry is Request request)
                    Choose(request.Song.File, request);
                break;

            case BrowserViewModel.Result.Perform when browser.Selected is Song song:
                Choose(song.File);
                break;
        }
    }

    /// <summary>Handles the destination requested by the current performance or pause menu.</summary>
    void HandlePerformance(PerformanceViewModel.Result result)
    {
        switch (result)
        {
            case PerformanceViewModel.Result.Next:
                Advance();
                break;

            case PerformanceViewModel.Result.Browse:
                Browse();
                break;
        }
    }

    /// <summary>Starts the selected parts or returns to the previous menu on cancellation.</summary>
    void HandleVocals(VocalSelectionViewModel menu, VocalSelectionViewModel.Result result)
    {
        switch (result)
        {
            case VocalSelectionViewModel.Result.Cancel:
                if (menu.Selection.Request == null)
                    Browse();
                else
                    OpenQueue();
                break;

            case VocalSelectionViewModel.Result.Start:
                BeginSong(menu.Selection);
                break;
        }
    }
}
