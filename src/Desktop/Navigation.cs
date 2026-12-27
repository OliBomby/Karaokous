using System.Diagnostics;

namespace Karaokous;

// Only these six destinations can own the desktop. A vocal picker carries
// its song selection with it, so there is no separate "current song" slot.
internal union Screen(
    HomeViewModel, SettingsViewModel, BrowserViewModel,
    PlaylistViewModel, VocalSelectionViewModel, PerformanceViewModel);

// Screens own their selection and actions. Only this class decides which
// screen comes next, including transitions triggered by idle timeouts.
internal sealed class Navigation(Settings settings, Playlist queue, BrowserViewModel browser,
    PerformanceViewModel performance, SettingsViewModel configuration,
    MenuMusic music, Notifications notifications)
{
    readonly PlaylistViewModel playlist = new(queue);
    readonly Stopwatch clock = Stopwatch.StartNew();
    HomeViewModel? home;
    Screen? current;
    double lastInput;

    HomeViewModel Home => home ??= new HomeViewModel(Browse, OpenQueue, Configure, () => Quit = true);

    public Screen Current
    {
        get => current ?? Home;
        private set
        {
            if (value is not (HomeViewModel or SettingsViewModel)) music.Stop();
            current = value;
            ScreenChanged?.Invoke();
        }
    }

    public event Action? ScreenChanged;
    public double Now => clock.Elapsed.TotalSeconds;
    public double IdleSeconds => Now - lastInput;

    public bool Quit { get; private set; }
    public bool InQueue => Current is PlaylistViewModel;

    void LeaveStage()
    {
        if (Current is PerformanceViewModel or VocalSelectionViewModel) performance.Finish();
    }

    public void Browse()
    {
        LeaveStage();
        browser.Open();
        Current = browser;
    }

    void OpenQueue()
    {
        LeaveStage();
        Current = playlist;
        playlist.Open(settings.Theme);
        ResetIdleTime();
    }

    void Configure()
    {
        configuration.Open();
        Current = configuration;
    }

    void PlayNext()
    {
        var entry = queue.Snapshot(limit: 1).FirstOrDefault()?.Entry;
        if (entry != null) Choose(entry.Song.File, entry);
        else if (settings.Autoplay && browser.PickForAutoplay() is Song song) Choose(song.File);
        else Browse();
    }

    public void Choose(string file, Request? request = null)
    {
        // Parse before closing a preview so a malformed chart leaves it intact.
        var choice = new SongSelection(file, request);
        browser.ClosePreview();
        if (choice.Chart.Parts.Length == 1) BeginSong(choice);
        else
        {
            performance.Prepare(choice.Song);
            Current = new VocalSelectionViewModel(choice, performance.DrawReady);
            ResetIdleTime();
        }
    }

    void BeginSong(SongSelection choice)
    {
        try
        {
            if (performance.Start(choice)) Current = performance;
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

    void Advance()
    {
        if (queue.Count != 0 || settings.Autoplay) OpenQueue();
        else Browse();
    }

    public void Update()
    {
        try { AdvanceTimers(); }
        catch (Exception error)
        {
            // A chart can disappear after scanning. An unattended start
            // must leave the host free to pick another song.
            notifications.Report(error);
            if (Current is not BrowserViewModel || browser.HasPreview || browser.Jukebox) Browse();
        }
    }

    void AdvanceTimers()
    {
        const double partSelectionSeconds = 5;
        switch (Current)
        {
            case HomeViewModel or SettingsViewModel:
                music.Update();
                break;
            case PlaylistViewModel when !playlist.HasPopup && settings.Timeout > 0 && IdleSeconds >= settings.Timeout:
                PlayNext();
                break;
            case VocalSelectionViewModel { CanAutoStart: true } vocals when IdleSeconds >= partSelectionSeconds:
                BeginSong(vocals.Selection);
                break;
            case PerformanceViewModel:
                HandlePerformance(performance.Update());
                break;
            case BrowserViewModel:
                browser.Update();
                break;
        }
    }

    public void ResetIdleTime() => lastInput = Now;

    public void Type(string? text)
    {
        if (Current is BrowserViewModel) browser.Type(text);
    }

    public void TogglePause()
    {
        if (Current is PerformanceViewModel) performance.TogglePause();
        else if (Current is BrowserViewModel) browser.TogglePause();
        else if (Current is HomeViewModel or SettingsViewModel) music.TogglePause();
    }

    public void Back()
    {
        switch (Current)
        {
            case HomeViewModel: Quit = true; break;
            case SettingsViewModel:
                if (!configuration.TryGoBack()) Current = Home;
                break;
            case BrowserViewModel: HandleBrowser(browser.Back()); break;
            case PlaylistViewModel: HandlePlaylist(playlist.Back()); break;
            case VocalSelectionViewModel vocals: HandleVocals(vocals, VocalSelectionViewModel.Result.Cancel); break;
            case PerformanceViewModel: HandlePerformance(performance.Back()); break;
        }
    }

    public void Scroll(int direction, double height)
    {
        switch (Current)
        {
            case HomeViewModel: Home.Move(direction); break;
            case SettingsViewModel: configuration.Move(direction); break;
            case BrowserViewModel: browser.Scroll(direction); break;
            case PlaylistViewModel: playlist.Move(direction); break;
            case VocalSelectionViewModel vocals: vocals.MoveRow(direction, height); break;
            case PerformanceViewModel: performance.Pause?.Move(direction); break;
        }
    }

    public void HandleKey(Key key, bool ctrl, bool shift, double height)
    {
        if (key == Key.Escape)
        {
            Back();
            return;
        }

        switch (Current)
        {
            case HomeViewModel: Home.HandleKey(key); break;
            case SettingsViewModel: configuration.HandleKey(key, ctrl); break;
            case BrowserViewModel: HandleBrowser(browser.HandleKey(key, ctrl, shift)); break;
            case PlaylistViewModel: HandlePlaylist(playlist.HandleKey(key, ctrl)); break;
            case VocalSelectionViewModel vocals: HandleVocals(vocals, vocals.HandleKey(key, height)); break;
            case PerformanceViewModel: HandlePerformance(performance.HandleKey(key, ctrl, shift)); break;
        }
    }

    public void ChooseSong()
    {
        browser.Picker.FocusSongs();
        HandleBrowser(browser.ChooseSong());
    }

    public void ChooseBrowserAction(int row) => HandleBrowser(browser.ChooseAction(row));
    public void ChoosePlaylistAction(int row) => HandlePlaylist(playlist.ChooseAction(row));
    public void ChoosePauseAction(int row) => HandlePerformance(performance.ChoosePauseAction(row));

    public void ChooseVocalPart(int row)
    {
        if (Current is VocalSelectionViewModel vocals) HandleVocals(vocals, vocals.Choose(row));
    }

    void HandlePlaylist(PlaylistViewModel.Result result)
    {
        if (result.Browse) Browse();
        else if (result.Continue) PlayNext();
        else if (result.Play is Request entry) Choose(entry.Song.File, entry);
    }

    void HandleBrowser(BrowserViewModel.Result result)
    {
        switch (result)
        {
            case BrowserViewModel.Result.Home: Current = Home; break;
            case BrowserViewModel.Result.Queue: OpenQueue(); break;
            case BrowserViewModel.Result.PlayQueue:
                // The queue may have emptied while the popup was open.
                if (queue.Snapshot(limit: 1).FirstOrDefault()?.Entry is Request request)
                    Choose(request.Song.File, request);
                break;
            case BrowserViewModel.Result.Perform when browser.Selected is Song song: Choose(song.File); break;
        }
    }

    void HandlePerformance(PerformanceViewModel.Result result)
    {
        switch (result)
        {
            case PerformanceViewModel.Result.Next: Advance(); break;
            case PerformanceViewModel.Result.Browse: Browse(); break;
        }
    }

    void HandleVocals(VocalSelectionViewModel menu, VocalSelectionViewModel.Result result)
    {
        switch (result)
        {
            case VocalSelectionViewModel.Result.Cancel:
                if (menu.Selection.Request == null) Browse();
                else OpenQueue();
                break;
            case VocalSelectionViewModel.Result.Start: BeginSong(menu.Selection); break;
        }
    }
}
