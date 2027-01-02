namespace Karaokous;

internal sealed partial class BackgroundJobs
{
    readonly MediaDownloads downloads = new(store, queue, settings);
    Task update = Task.CompletedTask;

    public string[] Collections => catalog.Collections;

    public void UpdateRepositories(Repository? selected = null)
    {
        if (settings.Repositories.Offline)
        {
            notifications.Flash("Turn off offline mode to update catalogs");
            return;
        }

        if (selected == null && !update.IsCompleted)
            return;

        var sources = settings.Repositories.Sources.Where(s => s.Enabled && (selected == null || s == selected)).ToArray();
        if (sources.Length == 0)
        {
            notifications.Flash("Add or enable a repository first");
            return;
        }
        notifications.Flash("Updating catalogs...");
        var previous = update;
        update = Task.Run(async () =>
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
        });
    }

    public bool IsReady(Song song) => downloads.IsReady(song);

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

    public void ClearRecordings(Repository source)
    {
        if (!scanTask.IsCompleted || downloads.Busy || !update.IsCompleted || !separation.IsCompleted)
            throw new ArgumentException("Wait for scans, transfers and off-vocal generation to finish first");

        update = Task.Run(async () =>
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
        });
    }

    // A catalog update may have changed the recording since the request was made.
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
