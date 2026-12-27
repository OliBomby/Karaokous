using System.Diagnostics;

namespace Karaokous;

// Screens own their controls and drawing. Only this class decides which
// screen comes next, including transitions triggered by idle timeouts.
internal sealed class Navigation(Settings settings, Playlist queue, BrowserScreen browser,
    PerformanceScreen performance, SettingsScreen configuration,
    Notifications notifications)
{
    readonly PlaylistMenu playlist = new(queue);
    readonly Stopwatch clock = Stopwatch.StartNew();
    HomeMenu? home;
    object? current;
    double lastInput;

    HomeMenu Home => home ??= new HomeMenu(Browse, OpenQueue, Configure, () => Quit = true);

    // Avalonia selects a view by the type of the active screen. Carry the
    // actual model so a part picker cannot outlive its song selection.
    public object Current => current ?? Home;
    public double Now => clock.Elapsed.TotalSeconds;
    public double IdleSeconds => Now - lastInput;

    public bool Quit { get; private set; }
    public bool InQueue => Current is PlaylistMenu;
    public bool HasActiveMedia => Current is PerformanceScreen or VocalMenu || (Current is BrowserScreen && browser.HasPreview);

    void LeaveStage()
    {
        if (Current is PerformanceScreen or VocalMenu) performance.Finish();
    }

    public void Browse()
    {
        LeaveStage();
        browser.Open();
        current = browser;
    }

    void OpenQueue()
    {
        LeaveStage();
        current = playlist;
        playlist.Open(settings.Theme);
        ResetIdleTime();
    }

    void Configure()
    {
        configuration.Open();
        current = configuration;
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
            current = new VocalMenu(choice, performance.DrawReady);
            ResetIdleTime();
        }
    }

    void BeginSong(SongSelection choice)
    {
        try
        {
            if (performance.Start(choice)) current = performance;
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
    }

    public void HandleKey(Key key, bool ctrl, bool shift, double height)
    {
        switch (Current)
        {
            case HomeMenu: Home.HandleKey(key); break;
            case SettingsScreen:
                configuration.HandleKey(key, ctrl);
                if (!configuration.IsOpen) current = Home;
                break;
            case BrowserScreen: HandleBrowser(browser.HandleKey(key, ctrl, shift)); break;
            case PlaylistMenu:
                var result = playlist.HandleKey(key, ctrl);
                if (result.Browse) Browse();
                else if (result.Continue) PlayNext();
                else if (result.Play is Request entry) Choose(entry.Song.File, entry);
                break;
            case VocalMenu vocals: PartKey(key, vocals, height); break;
            case PerformanceScreen: HandlePerformance(performance.HandleKey(key, ctrl, shift)); break;
        }
    }

    void HandleBrowser(BrowserScreen.Result result)
    {
        switch (result)
        {
            case BrowserScreen.Result.Home: current = Home; break;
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

    void PartKey(Key key, VocalMenu menu, double height)
    {
        switch (menu.HandleKey(key, height))
        {
            case VocalMenu.Result.Cancel:
                if (menu.Selection.Request == null) Browse();
                else OpenQueue();
                break;
            case VocalMenu.Result.Start: BeginSong(menu.Selection); break;
        }
    }
}
