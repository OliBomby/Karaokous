namespace Karaokous;

internal sealed partial class BackgroundJobs
{
    readonly MediaDownloads downloads = new(store, queue, settings);
    Task update = Task.CompletedTask;

    /// <summary>Collection names available for the repository filter.</summary>
    public string[] Collections => catalog.Collections;

    /// <summary>Queues catalog refreshes after startup and any earlier update.</summary>
    /// <param name="selected">Single enabled connection to refresh, or null for all enabled sources.</param>
    public void UpdateRepositories(Repository? selected = null)
    {
        if (settings.Repositories.Offline)
        {
            notifications.Flash("Turn off offline mode to update catalogs");
            return;
        }

        if (selected == null && !update.IsCompleted)
            return;

        var sources = settings.Repositories.Sources
            .Where(source => source.Enabled && (selected == null || source == selected))
            .ToArray();

        if (sources.Length == 0)
        {
            notifications.Flash("Add or enable a repository first");
            return;
        }

        notifications.Flash("Updating catalogs...");
        var previous = update;
        update = Task.Run(() => UpdateCatalogsAsync(sources, previous));
    }

    /// <summary>Refreshes each catalog independently so a failed source cannot block the rest.</summary>
    /// <param name="sources">Enabled repositories selected when the update was queued.</param>
    /// <param name="previous">Earlier update or cleanup that must finish before this one starts.</param>
    /// <returns>A task that completes once the library scan has been requested.</returns>
    async Task UpdateCatalogsAsync(Repository[] sources, Task previous)
    {
        await InitialLoad;
        await previous;

        foreach (var source in sources)
        {
            try
            {
                await store.UpdateAsync(source, closing.Token);
                Post(() => notifications.Flash("Catalog updated. Scanning songs..."));
            }
            catch (Exception error)
            {
                Post(() => notifications.Report(error));
            }
        }

        Post(() => Scan(false));
    }

    /// <summary>Checks the recording and any required loudness measurement.</summary>
    /// <param name="song">Recording selected for playback.</param>
    /// <returns>True if playback can start without another transfer or loudness measurement.</returns>
    public bool IsReady(Song song) => downloads.IsReady(song);

    /// <summary>Starts or joins preparation of a request without blocking the desktop.</summary>
    /// <param name="song">Recording selected for playback.</param>
    /// <param name="ready">Optional callback run on the desktop after success, immediately if already ready.</param>
    public void Prepare(Song song, Action? ready = null)
    {
        if (IsReady(song))
        {
            notifications.Flash("Recording available locally");
            ready?.Invoke();
            return;
        }

        var transfer = downloads.PrepareAsync(song);
        if (ready != null)
            _ = WhenPrepared(transfer, ready);
    }

    /// <summary>Posts the playback callback only after a successful transfer.</summary>
    /// <param name="transfer">Shared download and measurement task.</param>
    /// <param name="ready">Desktop action to run on success.</param>
    /// <returns>Task completing after the result is handled or posted.</returns>
    async Task WhenPrepared(Task<bool> transfer, Action ready)
    {
        if (!await transfer.ConfigureAwait(false))
            return;

        Post(() =>
        {
            try
            {
                ready();
            }
            catch (Exception error)
            {
                notifications.Report(error);
            }
        });
    }

    /// <summary>Clears unqueued recordings when no other media job is active.</summary>
    /// <param name="source">Connection whose cache should be cleared.</param>
    public void ClearRecordings(Repository source)
    {
        if (!scanTask.IsCompleted || downloads.Busy || !update.IsCompleted || !separation.IsCompleted)
            throw new ArgumentException("Wait for scans, transfers and off-vocal generation to finish first");

        update = Task.Run(() => ClearRecordingsAsync(source));
    }

    /// <summary>Removes cached media and requests a rescan even if cleanup only partly succeeds.</summary>
    /// <param name="source">Repository whose unqueued recordings may be deleted.</param>
    /// <returns>A task that completes once the library scan has been requested.</returns>
    async Task ClearRecordingsAsync(Repository source)
    {
        try
        {
            await store.ClearRecordingsAsync(source, QueuedRecordings(), closing.Token);
        }
        catch (Exception error)
        {
            Post(() => notifications.Report(error));
        }

        Post(() => Scan(false));
    }

    /// <summary>Protects both the requested recording and any newer catalog copy.</summary>
    /// <returns>Original media paths to retain during cleanup.</returns>
    IEnumerable<string> QueuedRecordings()
    {
        foreach (var row in queue.Snapshot())
        {
            var song = row.Entry.Song;
            yield return song.SourceMedia;
            if (catalog.ForPlayback(song.File, song) is { } current)
                yield return current.SourceMedia;
        }
    }
}
