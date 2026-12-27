using Microsoft.AspNetCore.Builder;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Karaokous;

internal sealed partial class Desktop : IDisposable
{
    enum Screen { Home, Configure, Devices, Folders, Browser, Queue, Parts, Stage, Jukebox }
    readonly Settings settings;
    readonly Catalog catalog;
    readonly Playlist queue;
    readonly SongBrowser browser;
    readonly HomeMenu home;
    readonly ConfigurationMenu configuration;
    readonly AudioDevices devices = new();
    readonly FolderPicker folders;
    readonly PlaylistMenu playlistMenu;

    readonly Stopwatch clock;
    readonly ConcurrentQueue<Action> pending = new();
    readonly CancellationTokenSource closing = new();
    WebApplication? remote;
    string? address;

    Screen screen;
    Canvas canvas;
    bool running = true;
    bool loaded;
    bool screenshot;

    // Menu timers use wall time. Lyrics follow the audio device instead.
    double Now => clock.Elapsed.TotalSeconds;
    double idle;
    string notice = "";
    double expires;

    public Desktop(Settings settings, Catalog catalog, Playlist queue)
    {
        this.settings = settings;
        this.catalog = catalog;
        this.queue = queue;

        canvas = new Canvas(settings);
        clock = Stopwatch.StartNew();
        browser = new SongBrowser(catalog, settings);
        folders = new FolderPicker(settings);
        configuration = CreateConfiguration();
        playlistMenu = new PlaylistMenu(queue);
        home = new HomeMenu(Browse, OpenQueue, OpenConfiguration, () => running = false);
    }

    public void Run(Task initial, bool openBrowser, string? play)
    {
        scanTask = initial;
        if (openBrowser) Browse();
        Console.CancelKeyPress += Cancel;

        const double frameInterval = 1d / 60;
        while (running && remote?.Lifetime.ApplicationStopping.IsCancellationRequested != true)
        {
            double frameStart = Now;
            if (!loaded && initial.IsCompleted) FinishLoading(initial, play);

            while (pending.TryDequeue(out var action)) action();
            ReadInput();
            DrawFrame();

            double delay = frameInterval - (Now - frameStart);
            if (delay > 0) Thread.Sleep(TimeSpan.FromSeconds(delay));
        }
    }

    void FinishLoading(Task initial, string? play)
    {
        initial.GetAwaiter().GetResult();
        loaded = true;
        Analyze();
        Refresh();
        Listen();
        if (play != null) Choose(Charts.Read(play).Song);
    }

    void ReadInput()
    {
        while (SDL_PollEvent(out var e) == 1)
        {
            try { Input(e); }
            catch (Exception error) { Report(error); }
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
            Report(error);
            Leave(advance: false);
        }
    }

    void SaveScreenshot()
    {
        screenshot = false;
        string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
        canvas.Screenshot(path);
        Flash(path);
    }

    void Cancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        pending.Enqueue(() => running = false);
    }

    void Listen()
    {
        if (remote != null)
        {
            remote.DisposeAsync().AsTask().GetAwaiter().GetResult();
            remote = null;
        }
        address = null;
        if (!loaded || settings.Port == 0) return;
        try
        {
            try { remote = Remote.Start(settings, catalog, queue); }
            catch (IOException) when (settings.Port == Settings.DefaultPort)
            {
                settings.Port++;
                remote = Remote.Start(settings, catalog, queue);
            }

            var host = settings.Lan
                ? Dns.GetHostAddresses(Dns.GetHostName())
                    .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                : null;

            address = settings.Url != "" ? settings.Url : $"http://{host ?? IPAddress.Loopback}:{settings.Port}";
            Console.WriteLine($"Requests: {address}");
        }
        catch (Exception e) { Report(e); }
    }

    void Report(Exception error)
    {
        Console.Error.WriteLine(error);
        Flash(error.Message.Split('\n')[0]);
    }

    void Flash(string text)
    {
        notice = text.Length > 140 ? text[..140] : text;
        expires = Now + 3;
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= Cancel;
        closing.Cancel();
        stage?.Dispose();
        if (screen == Screen.Stage) queue.Finish();
        remote?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        separation?.GetAwaiter().GetResult();
        analysis?.GetAwaiter().GetResult();
        scanTask?.GetAwaiter().GetResult();
        home.Dispose();
        settings.Save();
        canvas.Dispose();
        closing.Dispose();
    }
}
