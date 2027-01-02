using Avalonia.Threading;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>
/// The set of destinations supported by desktop navigation. Vocal selection carries its own
/// song.
/// </summary>
internal union Screen(
    HomeViewModel, SettingsViewModel, BrowserViewModel,
    PlaylistViewModel, VocalSelectionViewModel, SingingViewModel);

/// <summary>Owns screen transitions, including automatic starts after an idle timeout.</summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
/// <param name="browser">Song browser and its current selection.</param>
/// <param name="singing">Live performance screen.</param>
/// <param name="configuration">Settings menu and its child pages.</param>
/// <param name="music">Menu music controller.</param>
/// <param name="notifications">Desktop status and error messages.</param>
/// <param name="lifetime">Host shutdown coordinator.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
/// <param name="catalog">Published song library and scan readiness signals.</param>
internal sealed class Navigation(Settings settings, Playlist queue, BrowserViewModel browser,
    SingingViewModel singing, SettingsViewModel configuration,
    MenuMusic music, Notifications notifications, IHostApplicationLifetime lifetime, BackgroundJobs jobs, Catalog catalog) : IDisposable
{
    readonly PlaylistViewModel playlist = new(queue);
    HomeViewModel? home;
    Screen? current;
    IDisposable? timeout;
    int revision;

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

            revision++;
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
        if (Current is SingingViewModel or VocalSelectionViewModel)
        {
            singing.Ended -= OnSongEnded;
            singing.Finish();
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
        var song = catalog.ForPlayback(file, request?.Song);
        if (request != null && song == null)
            throw new InvalidDataException("This request is no longer available in the catalog");

        int operation = ++revision;
        if (song != null && !jobs.IsReady(song))
        {
            bool followSelection = Current is BrowserViewModel && request == null && !autoplay;
            jobs.Prepare(song, () =>
            {
                if (revision == operation && (!followSelection || browser.Selected?.File == file))
                    Choose(file, request, autoplay);
            });
            return;
        }

        // Parse before closing a preview so a malformed chart leaves it intact.
        if (request != null && song != null && request.Song != song)
            request = request with { Song = song };
        var choice = new SongSelection(song?.File ?? file, request, autoplay, song);
        browser.ClosePreview();

        if (choice.Chart.Parts.Length == 1)
            BeginSong(choice);
        else
        {
            singing.Prepare(choice.Song);
            Current = new VocalSelectionViewModel(choice, settings.Lyrics);
            ResetIdleTime();
        }
    }

    /// <summary>Opens the singing screen after vocal selection.</summary>
    void BeginSong(SongSelection choice)
    {
        try
        {
            if (singing.Start(choice))
            {
                singing.Ended += OnSongEnded;
                Current = singing;
            }
            else
            {
                OpenQueue();
                notifications.Flash("That request was cancelled");
            }
        }
        catch
        {
            singing.Finish();
            Browse();
            throw;
        }
    }

    /// <summary>Continues the playlist or returns to browsing when the turn ends.</summary>
    void Advance()
    {
        if (singing.ContinuePlaylist)
            OpenQueue();
        else
            Browse();
    }

    /// <summary>
    /// Distinguishes normal completion from a playback failure before choosing the next screen.
    /// </summary>
    void OnSongEnded(string? error)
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
            browser.ShowTitle();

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
        singing.Ended -= OnSongEnded;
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
        if (Current is SingingViewModel)
            singing.TogglePause();
        else if (Current is BrowserViewModel)
            browser.TogglePause();
        else if (Current is HomeViewModel or SettingsViewModel)
            music.TogglePause();
    }

    /// <summary>Lets the current screen dismiss its innermost menu before navigating away.</summary>
    public void Back()
    {
        revision++;
        switch (Current)
        {
            case HomeViewModel:
                Home.HandleKey(Key.Escape);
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

            case SingingViewModel:
                HandleSinging(singing.Back());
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

            case SingingViewModel:
                singing.Pause?.Move(direction);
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

            case SingingViewModel:
                HandleSinging(singing.HandleKey(key, ctrl, shift));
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
    public void ChoosePauseAction(int row) => HandleSinging(singing.ChoosePauseAction(row));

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
    void HandleSinging(SingingViewModel.Result result)
    {
        switch (result)
        {
            case SingingViewModel.Result.Next:
                Advance();
                break;

            case SingingViewModel.Result.Browse:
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
