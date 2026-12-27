using System.Diagnostics;

namespace Karaokous;

// Only these six destinations can own the desktop. A vocal picker carries
// its song selection with it, so there is no separate "current song" slot.
internal union Screen(HomeMenu, SettingsScreen, BrowserScreen, PlaylistMenu, VocalMenu, PerformanceScreen);

// Screens own their selection and actions. Only this class decides which
// screen comes next, including transitions triggered by idle timeouts.
internal sealed class Navigation(Settings settings, Playlist queue, BrowserScreen browser,
    PerformanceScreen performance, SettingsScreen configuration,
    MenuMusic music, Notifications notifications)
{
    readonly PlaylistMenu playlist = new(queue);
    readonly Stopwatch clock = Stopwatch.StartNew();
    HomeMenu? home;
    Screen? current;
    double lastInput;

    HomeMenu Home => home ??= new HomeMenu(Browse, OpenQueue, Configure, () => Quit = true);

    public Screen Current
    {
        get => current ?? Home;
        private set
        {
            if (value is not (HomeMenu or SettingsScreen)) music.Stop();
            current = value;
            ScreenChanged?.Invoke();
        }
    }

    public event Action? ScreenChanged;
    public double Now => clock.Elapsed.TotalSeconds;
    public double IdleSeconds => Now - lastInput;

    public bool Quit { get; private set; }
    public bool InQueue => Current is PlaylistMenu;

    void LeaveStage()
    {
        if (Current is PerformanceScreen or VocalMenu) performance.Finish();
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
            Current = new VocalMenu(choice, performance.DrawReady);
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
            if (Current is not BrowserScreen || browser.HasPreview || browser.Jukebox) Browse();
        }
    }

    void AdvanceTimers()
    {
        const double partSelectionSeconds = 5;
        switch (Current)
        {
            case HomeMenu or SettingsScreen:
                music.Update();
                break;
            case PlaylistMenu when !playlist.HasPopup && settings.Timeout > 0 && IdleSeconds >= settings.Timeout:
                PlayNext();
                break;
            case VocalMenu { CanAutoStart: true } vocals when IdleSeconds >= partSelectionSeconds:
                BeginSong(vocals.Selection);
                break;
            case PerformanceScreen:
                HandlePerformance(performance.Update());
                break;
            case BrowserScreen:
                browser.Update();
                break;
        }
    }

    public void ResetIdleTime() => lastInput = Now;

    public void Type(string? text)
    {
        if (Current is BrowserScreen) browser.Type(text);
    }

    public void TogglePause()
    {
        if (Current is PerformanceScreen) performance.TogglePause();
        else if (Current is BrowserScreen) browser.TogglePause();
        else if (Current is HomeMenu or SettingsScreen) music.TogglePause();
    }

    public void Back()
    {
        switch (Current)
        {
            case HomeMenu: Quit = true; break;
            case SettingsScreen:
                if (!configuration.TryGoBack()) Current = Home;
                break;
            case BrowserScreen: HandleBrowser(browser.Back()); break;
            case PlaylistMenu: HandlePlaylist(playlist.Back()); break;
            case VocalMenu vocals: HandleVocals(vocals, VocalMenu.Result.Cancel); break;
            case PerformanceScreen: HandlePerformance(performance.Back()); break;
        }
    }

    public void Scroll(int direction, double height)
    {
        switch (Current)
        {
            case HomeMenu: Home.Move(direction); break;
            case SettingsScreen: configuration.Move(direction); break;
            case BrowserScreen: browser.Scroll(direction); break;
            case PlaylistMenu: playlist.Move(direction); break;
            case VocalMenu vocals: vocals.MoveRow(direction, height); break;
            case PerformanceScreen: performance.Pause?.Move(direction); break;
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
            case HomeMenu: Home.HandleKey(key); break;
            case SettingsScreen: configuration.HandleKey(key, ctrl); break;
            case BrowserScreen: HandleBrowser(browser.HandleKey(key, ctrl, shift)); break;
            case PlaylistMenu: HandlePlaylist(playlist.HandleKey(key, ctrl)); break;
            case VocalMenu vocals: HandleVocals(vocals, vocals.HandleKey(key, height)); break;
            case PerformanceScreen: HandlePerformance(performance.HandleKey(key, ctrl, shift)); break;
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
        if (Current is VocalMenu vocals) HandleVocals(vocals, vocals.Choose(row));
    }

    void HandlePlaylist(PlaylistMenu.Result result)
    {
        if (result.Browse) Browse();
        else if (result.Continue) PlayNext();
        else if (result.Play is Request entry) Choose(entry.Song.File, entry);
    }

    void HandleBrowser(BrowserScreen.Result result)
    {
        switch (result)
        {
            case BrowserScreen.Result.Home: Current = Home; break;
            case BrowserScreen.Result.Queue: OpenQueue(); break;
            case BrowserScreen.Result.PlayQueue:
                // The queue may have emptied while the popup was open.
                if (queue.Snapshot(limit: 1).FirstOrDefault()?.Entry is Request request)
                    Choose(request.Song.File, request);
                break;
            case BrowserScreen.Result.Perform when browser.Selected is Song song: Choose(song.File); break;
        }
    }

    void HandlePerformance(PerformanceScreen.Result result)
    {
        switch (result)
        {
            case PerformanceScreen.Result.Next: Advance(); break;
            case PerformanceScreen.Result.Browse: Browse(); break;
        }
    }

    void HandleVocals(VocalMenu menu, VocalMenu.Result result)
    {
        switch (result)
        {
            case VocalMenu.Result.Cancel:
                if (menu.Selection.Request == null) Browse();
                else OpenQueue();
                break;
            case VocalMenu.Result.Start: BeginSong(menu.Selection); break;
        }
    }
}
