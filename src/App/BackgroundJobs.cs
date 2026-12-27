using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

// Workers never touch the UI. Queue completion handlers for the desktop thread
// so rendering and input see one consistent screen for the entire frame.
internal sealed class BackgroundJobs(Settings settings, Catalog catalog, Playlist queue, Notifications notifications)
    : IHostedService
{
    readonly CancellationTokenSource closing = new();
    readonly ConcurrentQueue<Action> pending = new();
    Task scanTask = Task.CompletedTask;
    Task analysis = Task.CompletedTask;
    Task separation = Task.CompletedTask;
    string progress = "";

    public event Action? LibraryChanged;
    public Task InitialLoad { get; private set; } = Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Show the menu while the catalog and saved guest queue load.
        InitialLoad = Task.Run(() =>
        {
            catalog.Scan(settings.Folders);
            queue.Restore(catalog.Songs);
        });
        scanTask = InitialLoad;
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        closing.Cancel();
        try { await Task.WhenAll(scanTask, analysis, separation).ConfigureAwait(false); }
        finally { closing.Dispose(); }
    }

    public void Update()
    {
        while (pending.TryDequeue(out var action)) action();
        if (pendingScan is { } announce && scanTask.IsCompleted) Scan(announce);
    }

    public void Analyze()
    {
        if (settings.Normalize && analysis.IsCompleted)
            analysis = Task.Run(() => Loudness.Analyze(catalog.Songs, settings, closing.Token));
    }

    bool? pendingScan;

    public void Scan(bool announce = true)
    {
        // Saving Paths during an earlier scan must still apply the latest folders.
        if (!scanTask.IsCompleted)
        {
            pendingScan = announce;
            return;
        }
        pendingScan = null;
        if (announce) notifications.Flash("Scanning songs…");
        scanTask = Task.Run(() =>
        {
            try
            {
                catalog.Scan(settings.Folders, true);
                pending.Enqueue(() =>
                {
                    Analyze();
                    LibraryChanged?.Invoke();
                    if (announce) notifications.Flash($"Loaded {catalog.Songs.Length} songs.");
                });
            }
            catch (Exception error)
            {
                pending.Enqueue(() => notifications.Report(error));
            }
        });
    }

    public void Separate(Song song)
    {
        if (!separation.IsCompleted)
        {
            notifications.Flash(progress);
            return;
        }

        void ShowProgress(string message)
        {
            pending.Enqueue(() =>
            {
                progress = message;
                notifications.Flash(message);
            });
        }

        bool useRoformer = settings.Roformer;
        progress = "Preparing the off-vocal mix…";
        notifications.Flash(progress);
        separation = Task.Run(async () =>
        {
            try
            {
                await Separator.Generate(song, useRoformer, ShowProgress, closing.Token, settings.RequireGpu);

                pending.Enqueue(() =>
                {
                    Scan();
                    notifications.Flash("Off-vocal mix ready. Press Ctrl+B to switch.");
                });
            }
            catch (Exception error)
            {
                pending.Enqueue(() => notifications.Report(error));
            }
        });
    }
}
