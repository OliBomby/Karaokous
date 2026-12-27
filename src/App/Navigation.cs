using System.Diagnostics;

namespace Karaokous;

// Screens own their controls and drawing. Only this class decides which
// screen comes next, including transitions triggered by idle timeouts.
internal sealed class Navigation(Settings settings, Playlist queue, BrowserScreen browser,
    PerformanceScreen performance, SettingsScreen configuration, GuestServer guests,
    Notifications notifications) : IDisposable
{
    enum Screen { Home, Configure, Browser, Queue, Parts, Stage }

    readonly WebserverNotice notice = new();
    readonly PlaylistMenu playlist = new(queue);
    readonly Stopwatch clock = Stopwatch.StartNew();
    HomeMenu? home;
    Screen screen;
    VocalMenu? vocals;
    double lastInput;

    HomeMenu Home => home ??= new HomeMenu(Browse, OpenQueue, Configure, () => Quit = true);
    double IdleSeconds => clock.Elapsed.TotalSeconds - lastInput;

    public bool Quit { get; private set; }
    public bool InQueue => screen == Screen.Queue;
    public bool HasActiveMedia => screen is Screen.Stage or Screen.Parts || (screen == Screen.Browser && browser.HasPreview);

    void LeaveStage()
    {
        vocals = null;
        if (screen is Screen.Stage or Screen.Parts) performance.Finish();
    }

    public void Browse()
    {
        LeaveStage();
        browser.Open();
        screen = Screen.Browser;
    }

    void OpenQueue()
    {
        LeaveStage();
        screen = Screen.Queue;
        playlist.Open(settings.Theme);
        ResetIdleTime();
    }

    void Configure()
    {
        configuration.Open();
        screen = Screen.Configure;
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
            vocals = new VocalMenu(choice);
            screen = Screen.Parts;
            ResetIdleTime();
        }
    }

    void BeginSong(SongSelection choice)
    {
        vocals = null;
        try
        {
            if (performance.Start(choice)) screen = Screen.Stage;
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
            if (screen != Screen.Browser || browser.HasPreview || browser.Jukebox) Browse();
        }
    }

    void AdvanceTimers()
    {
        const double partSelectionSeconds = 5;
        switch (screen)
        {
            case Screen.Queue when !playlist.HasPopup && settings.Timeout > 0 && IdleSeconds >= settings.Timeout:
                PlayNext();
                break;
            case Screen.Parts when vocals is { CanAutoStart: true } && IdleSeconds >= partSelectionSeconds:
                BeginSong(vocals.Selection);
                break;
            case Screen.Stage:
                HandlePerformance(performance.Update());
                break;
            case Screen.Browser:
                browser.Update();
                break;
        }
    }

    public void ResetIdleTime() => lastInput = clock.Elapsed.TotalSeconds;

    public void Type(string? text)
    {
        if (screen == Screen.Browser) browser.Type(text);
    }

    public void TogglePause()
    {
        if (screen == Screen.Stage) performance.TogglePause();
        else if (screen == Screen.Browser) browser.TogglePause();
    }

    public void HandleKey(SDL_Keycode key, bool ctrl, bool shift, double height)
    {
        switch (screen)
        {
            case Screen.Home: Home.HandleKey(key); break;
            case Screen.Configure:
                configuration.HandleKey(key, ctrl);
                if (!configuration.IsOpen) screen = Screen.Home;
                break;
            case Screen.Browser: HandleBrowser(browser.HandleKey(key, ctrl, shift)); break;
            case Screen.Queue:
                var result = playlist.HandleKey(key, ctrl);
                if (result.Browse) Browse();
                else if (result.Continue) PlayNext();
                else if (result.Play is Request entry) Choose(entry.Song.File, entry);
                break;
            case Screen.Parts when vocals != null: PartKey(key, vocals, height); break;
            case Screen.Stage: HandlePerformance(performance.HandleKey(key, ctrl, shift)); break;
        }
    }

    void HandleBrowser(BrowserScreen.Result result)
    {
        switch (result)
        {
            case BrowserScreen.Result.Home: screen = Screen.Home; break;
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

    void PartKey(SDL_Keycode key, VocalMenu menu, double height)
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

    public void Draw(Canvas canvas, bool loaded)
    {
        switch (screen)
        {
            case Screen.Home: Home.Draw(canvas, loaded); break;
            case Screen.Configure: configuration.Draw(canvas, clock.Elapsed.TotalSeconds); break;
            case Screen.Browser: browser.Draw(canvas, IdleSeconds); break;
            case Screen.Queue: playlist.Draw(canvas); break;
            case Screen.Parts:
                performance.DrawReady();
                vocals?.Draw(canvas);
                break;
            case Screen.Stage: performance.Draw(canvas); break;
        }

        if (screen is Screen.Stage or Screen.Parts || (screen == Screen.Browser && browser.Jukebox)) return;
        if (screen == Screen.Home || (screen == Screen.Configure && configuration.ShowNotice))
            notice.Draw(canvas, guests.Address, showCode: screen == Screen.Home);

        const double height = 136.6;
        var logo = canvas.Image("logo.svg");
        if (logo != null) canvas.Draw(logo, 68.3, 13.66, logo.Aspect * height, height);
    }

    public void Dispose() => notice.Dispose();
}
