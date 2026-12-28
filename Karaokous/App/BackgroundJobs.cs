using Avalonia.Threading;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

// Post results to Avalonia. Workers can finish even if the UI thread is
// waiting for the host to shut down.
internal sealed class BackgroundJobs(Settings settings, Catalog catalog, Playlist queue, Notifications notifications)
    : IHostedService
{
    readonly CancellationTokenSource closing = new();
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

    void Post(Action publish) => Dispatcher.UIThread.Post(() =>
    {
        if (!closing.IsCancellationRequested) publish();
    });

    public void Analyze()
    {
        if (settings.Normalize && analysis.IsCompleted)
            analysis = Task.Run(() => Loudness.Analyze(catalog.Songs, settings, closing.Token));
    }

    bool? pendingScan;

    async Task ScanWhenReadyAsync()
    {
        await scanTask;
        if (!closing.IsCancellationRequested && pendingScan is { } announce) Scan(announce);
    }

    public void Scan(bool announce = true)
    {
        // Saving Paths during an earlier scan must still apply the latest folders.
        if (!scanTask.IsCompleted)
        {
            bool firstRequest = pendingScan == null;
            pendingScan = announce;
            if (firstRequest) _ = ScanWhenReadyAsync();
            return;
        }
        pendingScan = null;
        if (announce) notifications.Flash("Scanning songs…");
        scanTask = Task.Run(() =>
        {
            try
            {
                catalog.Scan(settings.Folders, true);
                Post(() =>
                {
                    Analyze();
                    LibraryChanged?.Invoke();
                    if (announce) notifications.Flash($"Loaded {catalog.Songs.Length} songs.");
                });
            }
            catch (Exception error)
            {
                Post(() => notifications.Report(error));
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
            Post(() =>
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

                Post(() =>
                {
                    Scan();
                    notifications.Flash("Off-vocal mix ready. Press Ctrl+B to switch.");
                });
            }
            catch (Exception error)
            {
                Post(() => notifications.Report(error));
            }
        });
    }
}
