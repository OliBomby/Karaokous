using Microsoft.Extensions.Hosting;
using System.Diagnostics;

namespace Karaokous;

internal sealed partial class Desktop : IDisposable
{
    enum Screen { Home, Configure, Browser, Queue, Parts, Stage, Jukebox }
    readonly Settings settings;
    readonly Playlist queue;
    readonly SongBrowser browser;
    readonly HomeMenu home;
    readonly SettingsScreen configuration;
    readonly DesktopWindow window;
    readonly PlaylistMenu playlistMenu;

    readonly Stopwatch clock;
    readonly BackgroundJobs jobs;
    readonly GuestServer guests;
    readonly Notifications notifications;
    readonly IHostApplicationLifetime lifetime;

    Screen screen;
    Canvas canvas => window.Canvas;
    bool running = true;
    bool loaded;
    bool screenshot;

    // Menu timers use wall time. Lyrics follow the audio device instead.
    double Now => clock.Elapsed.TotalSeconds;
    double idle;

    public Desktop(Settings settings, Catalog catalog, Playlist queue, BackgroundJobs jobs,
        GuestServer guests, Notifications notifications, IHostApplicationLifetime lifetime,
        DesktopWindow window, SettingsScreen configuration)
    {
        this.settings = settings;
        this.queue = queue;
        this.jobs = jobs;
        this.guests = guests;
        this.notifications = notifications;
        this.lifetime = lifetime;

        this.window = window;
        this.configuration = configuration;
        clock = Stopwatch.StartNew();
        browser = new SongBrowser(catalog, settings);
        playlistMenu = new PlaylistMenu(queue);
        home = new HomeMenu(Browse, OpenQueue, OpenConfiguration, () => running = false);
    }

    void OpenConfiguration()
    {
        configuration.Open();
        screen = Screen.Configure;
    }

    public void Run(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += Refresh;
        if (openBrowser) Browse();

        const double frameInterval = 1d / 60;
        while (running && !lifetime.ApplicationStopping.IsCancellationRequested && !guests.Stopping)
        {
            double frameStart = Now;
            if (!loaded && jobs.InitialLoad.IsCompleted) FinishLoading(play);

            jobs.Update();
            ReadInput();
            DrawFrame();

            double delay = frameInterval - (Now - frameStart);
            if (delay > 0) Thread.Sleep(TimeSpan.FromSeconds(delay));
        }
    }

    void FinishLoading(string? play)
    {
        jobs.InitialLoad.GetAwaiter().GetResult();
        loaded = true;
        jobs.Analyze();
        Refresh();
        guests.Restart();
        if (play != null) Choose(Charts.Read(play).Song);
    }

    void ReadInput()
    {
        while (SDL_PollEvent(out var e) == 1)
        {
            try { Input(e); }
            catch (Exception error) { notifications.Report(error); }
        }
    }

    void DrawFrame()
    {
        try
        {
            Update();
            canvas.Begin();
            Paint();
            if (screenshot) SaveScreenshot();
            canvas.Present();
        }
        catch (Exception error) when (stage != null)
        {
            notifications.Report(error);
            Leave(advance: false);
        }
    }

    void SaveScreenshot()
    {
        screenshot = false;
        string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
        canvas.Screenshot(path);
        notifications.Flash(path);
    }

    public void Dispose()
    {
        jobs.LibraryChanged -= Refresh;
        stage?.Dispose();
        if (screen == Screen.Stage) queue.Finish();
        home.Dispose();
        settings.Save();
    }
}
