using Microsoft.AspNetCore.Builder;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Karaoke;

internal sealed partial class Desktop : IDisposable
{
    enum Screen { Home, Configure, Folders, Browser, Queue, Parts, Stage, Jukebox }
    readonly Settings settings;
    readonly Catalog catalog;
    readonly Playlist queue;
    readonly SongBrowser browser;
    readonly HomeMenu home;
    readonly FolderPicker folders;

    Screen screen;
    Canvas canvas;
    Stage? stage;
    WebApplication? remote;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly ConcurrentQueue<Action> pending = new();
    readonly CancellationTokenSource closing = new();
    Task? separation;
    string progress = "";
    Task? scanTask;
    Task? analysis;
    bool running = true;
    bool loaded;
    bool screenshot;
    string notice = "";
    double expires;
    double Now => clock.Elapsed.TotalSeconds;
    double idle;
    string? address;

    public Desktop(Settings settings, Catalog catalog, Playlist queue)
    {
        this.settings = settings;
        this.catalog = catalog;
        this.queue = queue;

        canvas = new Canvas(settings);
        browser = new SongBrowser(catalog, settings);
        folders = new FolderPicker(settings);
        home = new HomeMenu(Browse, OpenQueue, () => screen = Screen.Configure, () => running = false);
    }

    public void Run(Task initial, bool openBrowser, string? play)
    {
        scanTask = initial;
        if (openBrowser) Browse();
        Console.CancelKeyPress += Cancel;
        while (running && remote?.Lifetime.ApplicationStopping.IsCancellationRequested != true)
        {
            double frame = Now;
            if (!loaded && initial.IsCompleted)
            {
                initial.GetAwaiter().GetResult();
                loaded = true;
                Analyze();
                Refresh();
                Listen();
                if (play != null) Choose(Charts.Read(play).Song);
            }
            while (pending.TryDequeue(out var action)) action();
            while (SDL_PollEvent(out var e) == 1)
            {
                try { Input(e); }
                catch (Exception exception) { Report(exception); }
            }

            try
            {
                Update();
                canvas.Begin();
                Paint();
                if (screenshot)
                {
                    screenshot = false;
                    string path = Path.Combine(Storage.Home, $"karaoke-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
                    canvas.Screenshot(path);
                    Flash(path);
                }
                canvas.Present();
            }
            catch (Exception e) when (stage != null)
            {
                Report(e);
                Leave(false);
            }
            double delay = 1d / 60 - (Now - frame);
            if (delay > 0) Thread.Sleep(TimeSpan.FromSeconds(delay));
        }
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
            catch (IOException) when (settings.Port == 8000)
            {
                settings.Port++;
                remote = Remote.Start(settings, catalog, queue);
            }
            var host = settings.Lan ? Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip)) : null;
            address = settings.Url != "" ? settings.Url : $"http://{host ?? IPAddress.Loopback}:{settings.Port}";
            Console.WriteLine($"Requests: {address}");
        }
        catch (Exception e) { Report(e); }
    }

    void Analyze()
    {
        if (settings.Normalize && analysis?.IsCompleted != false)
            analysis = Task.Run(() => Loudness.Analyze(catalog.Songs, settings, closing.Token));
    }

    void Scan()
    {
        if (scanTask?.IsCompleted == false) return;
        Flash("Scanning songs…");
        scanTask = Task.Run(() =>
        {
            try
            {
                catalog.Scan(settings.Folders, true);
                pending.Enqueue(() =>
                {
                    Analyze();
                    Refresh();
                    Flash($"Loaded {catalog.Songs.Length} songs.");
                });
            }
            catch (Exception error) { pending.Enqueue(() => Report(error)); }
        });
    }

    void Separate(Song song)
    {
        if (separation?.IsCompleted == false)
        {
            Flash(progress);
            return;
        }
        var model = settings.Roformer;
        progress = "Preparing the off-vocal mix…";
        Flash(progress);
        separation = Task.Run(async () =>
        {
            try
            {
                await Separator.Generate(song, model, text => pending.Enqueue(() => Flash(progress = text)),
                    closing.Token, settings.RequireGpu);
                pending.Enqueue(() =>
                {
                    Scan();
                    Flash("Off-vocal mix ready. Press Ctrl+B to switch.");
                });
            }
            catch (Exception error) { pending.Enqueue(() => Report(error)); }
        });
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
