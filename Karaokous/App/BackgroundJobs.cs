using Avalonia.Threading;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>
/// Runs scans, loudness analysis and off-vocal exports outside the UI thread for the lifetime
/// of the host.
/// </summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="catalog">Library receiving scan results.</param>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
/// <param name="notifications">Desktop status and error messages.</param>
/// <param name="store">Repository catalog and media storage.</param>
internal sealed partial class BackgroundJobs(Settings settings, Catalog catalog, Playlist queue, Notifications notifications,
    RepositoryStore store)
    : IHostedService
{
    readonly CancellationTokenSource closing = new();
    Task scanTask = Task.CompletedTask;
    Task analysis = Task.CompletedTask;
    Task separation = Task.CompletedTask;
    string progress = "";

    public event Action? LibraryChanged;

    /// <summary>Completes when the initial scan and saved queue restoration are both finished.</summary>
    public Task InitialLoad { get; private set; } = Task.CompletedTask;

    /// <summary>Starts the initial scan without blocking display of the home menu.</summary>
    /// <param name="cancellationToken">Host startup token, independent of the lifetime of scheduled jobs.</param>
    /// <returns>Completed task once startup work is scheduled.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        downloads.Started += song => Post(() => notifications.Flash($"Downloading {song.Title}..."));
        downloads.Measuring += song => Post(() => notifications.Flash($"Measuring loudness for {song.Title}..."));
        downloads.Failed += error => Post(() => notifications.Report(error));
        downloads.Ready += song => Post(() =>
        {
            notifications.Flash($"Ready to sing: {song.Title}");
            LibraryChanged?.Invoke();
        });
        downloads.Start();

        InitialLoad = ScanLibraryAsync(startup: true, announce: false);
        scanTask = InitialLoad;
        if (settings.Repositories.UpdateAtStartup && !settings.Repositories.Offline)
            UpdateRepositories();

        return Task.CompletedTask;
    }

    /// <summary>Cancels outstanding jobs and waits for their resources to be released.</summary>
    /// <param name="cancellationToken">Host shutdown token. Cleanup waits for the jobs even if this expires.</param>
    /// <returns>Task that completes after all active jobs have stopped.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        closing.Cancel();

        try
        {
            await Task.WhenAll(scanTask, analysis, separation, downloads.DisposeAsync().AsTask(), update).ConfigureAwait(false);
        }
        finally
        {
            closing.Dispose();
        }
    }

    /// <summary>Delivers a result to the UI only while the host is still running.</summary>
    void Post(Action publish) => Dispatcher.UIThread.Post(() =>
    {
        if (!closing.IsCancellationRequested)
            publish();
    });

    /// <summary>Measures levels for the current library and reports progress to the host.</summary>
    public void Analyze()
    {
        if (settings.Normalize && InitialLoad.IsCompleted && analysis.IsCompleted)
            analysis = Task.Run(() => Loudness.AnalyzeAsync(catalog, settings, closing.Token));
    }

    bool? pendingScan;

    /// <summary>Waits for startup before applying another scan request.</summary>
    async Task ScanWhenReadyAsync()
    {
        await scanTask;

        if (!closing.IsCancellationRequested && pendingScan is { } announce)
            Scan(announce);
    }

    /// <summary>
    /// Refreshes the catalog in the background and publishes the new selection on the dispatcher.
    /// </summary>
    /// <param name="announce">Whether to announce the scan and force a metadata refresh.</param>
    public void Scan(bool announce = true)
    {
        // Saving Paths during an earlier scan must still apply the latest folders.
        if (!scanTask.IsCompleted)
        {
            bool firstRequest = pendingScan == null;
            pendingScan = announce || pendingScan == true;

            if (firstRequest)
                _ = ScanWhenReadyAsync();

            return;
        }

        pendingScan = null;

        if (announce)
            notifications.Flash("Scanning songs...");

        scanTask = ScanLibraryAsync(startup: false, announce);
    }

    /// <summary>Restores the queue at startup or refreshes the published library on a later scan.</summary>
    /// <param name="startup">True for the initial library and queue load.</param>
    /// <param name="announce">Whether to announce the scan and force a metadata refresh.</param>
    /// <returns>Task completing after the scan or error notification is scheduled.</returns>
    async Task ScanLibraryAsync(bool startup, bool announce)
    {
        try
        {
            var folders = settings.ScanFolders;
            if (startup)
            {
                // Desktop.OpenAsync handles the final refresh and any direct launch.
                await catalog.LoadAsync(folders, queue, closing.Token, () => Post(() => LibraryChanged?.Invoke()))
                    .ConfigureAwait(false);
                return;
            }

            await Task.Run(() => catalog.Scan(folders, force: announce, token: closing.Token)).ConfigureAwait(false);
            Post(() =>
            {
                Analyze();
                LibraryChanged?.Invoke();
                if (announce)
                    notifications.Flash($"Loaded {catalog.Songs.Length} songs.");
            });
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error)
        {
            Post(() => notifications.Report(error));
        }
    }

    /// <summary>
    /// Exports an instrumental for one song and reports completion through the desktop
    /// notifications.
    /// </summary>
    /// <param name="song">Original song from which to export an off-vocal mix.</param>
    public void Separate(Song song)
    {
        if (!song.Available)
        {
            notifications.Flash("Prepare the recording first with Ctrl+D");
            return;
        }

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
        progress = "Preparing the off-vocal mix...";
        notifications.Flash(progress);
        separation = Task.Run(async () =>
        {
            try
            {
                await Separator.Generate(song, useRoformer, ShowProgress, closing.Token, settings.RequireGpu);

                Post(() =>
                {
                    // A repository mix adds media, leaving every manifest unchanged.
                    Scan(announce: !song.IsRemote);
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
