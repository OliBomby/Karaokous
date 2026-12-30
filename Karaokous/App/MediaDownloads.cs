namespace Karaokous;

/// <summary>Shares a single recording transfer between queue requests and immediate playback.</summary>
internal sealed class MediaDownloads(RepositoryStore store, Playlist queue) : IAsyncDisposable
{
    readonly Lock gate = new();
    readonly Dictionary<string, Task<bool>> pending = [];
    readonly CancellationTokenSource closing = new();

    public event Action<Song>? Started;
    public event Action<Song>? Ready;
    public event Action<Exception>? Failed;

    public bool Busy
    {
        get
        {
            lock (gate)
                return pending.Count > 0;
        }
    }

    public void Start() => queue.Requested += Enqueue;

    void Enqueue(Song song)
    {
        if (!song.Available)
            _ = PrepareAsync(song);
    }

    // Requests can arrive on the UI, guest server or queue restoration thread.
    public Task<bool> PrepareAsync(Song song)
    {
        lock (gate)
        {
            if (closing.IsCancellationRequested)
                return Task.FromResult(false);
            if (pending.TryGetValue(song.Audio, out var transfer))
                return transfer;
            if (song.Available)
                return Task.FromResult(true);

            transfer = Task.Run(() => DownloadAsync(song));
            pending.Add(song.Audio, transfer);
            return transfer;
        }
    }

    async Task<bool> DownloadAsync(Song song)
    {
        try
        {
            Started?.Invoke(song);
            await store.PrepareAsync(song, closing.Token);
            Ready?.Invoke(song);
            return true;
        }
        catch (Exception error)
        {
            if (!closing.IsCancellationRequested)
                Failed?.Invoke(error);
            return false;
        }
        finally
        {
            lock (gate)
                pending.Remove(song.Audio);
        }
    }

    public async ValueTask DisposeAsync()
    {
        queue.Requested -= Enqueue;
        closing.Cancel();
        Task[] transfers;
        lock (gate)
            transfers = [.. pending.Values];
        await Task.WhenAll(transfers).ConfigureAwait(false);
        closing.Dispose();
    }
}
