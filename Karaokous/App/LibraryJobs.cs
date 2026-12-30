namespace Karaokous;

internal sealed partial class BackgroundJobs
{
    readonly RepositoryStore store = new(settings.Repositories);
    readonly Dictionary<string, Task> pending = [];
    Task transfers = Task.CompletedTask;
    Task update = Task.CompletedTask;

    public string[] Collections => catalog.Collections;

    public void UpdateRepositories()
    {
        if (settings.Repositories.Offline)
        {
            notifications.Flash("Turn off offline mode to update catalogs");
            return;
        }

        if (!update.IsCompleted)
            return;

        var sources = settings.Repositories.Sources.Where(s => s.Enabled).ToArray();
        if (sources.Length == 0)
        {
            notifications.Flash("Add or enable a repository first");
            return;
        }
        notifications.Flash("Updating catalogs…");
        update = Task.Run(async () =>
        {
            await InitialLoad;
            foreach (var source in sources)
            {
                try
                {
                    await store.UpdateAsync(source, closing.Token);
                    Post(() => notifications.Flash("Catalog updated. Scanning songs…"));
                }
                catch (Exception error)
                {
                    Post(() => notifications.Report(error));
                }
            }
            Post(() => Scan(false));
        });
    }

    // Queue edits can originate on the guest server. Always schedule transfers on the dispatcher.
    void PrepareQueue() => Post(() =>
    {
        foreach (var row in queue.Snapshot())
            if (!row.Entry.Song.Available)
                Prepare(row.Entry.Song);
    });

    public void Prepare(Song song, Action? ready = null)
    {
        if (song.Available)
        {
            notifications.Flash("Recording available locally");
            ready?.Invoke();
            return;
        }

        if (!pending.TryGetValue(song.Audio, out var transfer))
        {
            notifications.Flash($"Preparing {song.Title}…");
            transfer = Task.Run(() => store.PrepareAsync(song, closing.Token));
            pending.Add(song.Audio, transfer);
            var watched = Watch(song, transfer);
            transfers = transfers.IsCompleted ? watched : Task.WhenAll(transfers, watched);
        }

        if (ready != null)
            _ = WhenPrepared(transfer, ready);
    }

    async Task WhenPrepared(Task transfer, Action ready)
    {
        try
        {
            await transfer.ConfigureAwait(false);
        }
        catch
        {
            // Watch reports the error once per transfer.
            return;
        }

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

    async Task Watch(Song song, Task transfer)
    {
        try
        {
            await transfer.ConfigureAwait(false);
            Post(() =>
            {
                pending.Remove(song.Audio);
                notifications.Flash($"Ready to sing • {song.Title}");
                LibraryChanged?.Invoke();
            });
        }
        catch (Exception error)
        {
            Post(() =>
            {
                pending.Remove(song.Audio);
                notifications.Report(error);
            });
        }
    }

    public void ClearRecordings(Repository source)
    {
        if (pending.Count != 0 || !update.IsCompleted)
            throw new ArgumentException("Wait for transfers to finish first");

        var waiting = queue.Snapshot().Select(row => row.Entry.Song.Audio).ToHashSet();
        foreach (var song in catalog.Songs.Where(s => s.Repository == source.Id && !waiting.Contains(s.Audio)))
        {
            if (Path.GetDirectoryName(song.Audio) == source.MediaFolder)
                File.Delete(song.Audio);
        }
        Scan();
    }
}
