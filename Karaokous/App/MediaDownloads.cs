namespace Karaokous;

/// <summary>Share downloading and normalization between queue requests and immediate playback.</summary>
/// <param name="store">Repository catalog and media storage.</param>
/// <param name="queue">Shared playlist of host and guest requests.</param>
/// <param name="settings">Active profile and playback preferences.</param>
internal sealed class MediaDownloads(RepositoryStore store, Playlist queue, Settings settings) : IAsyncDisposable
{
    readonly Lock gate = new();
    readonly Dictionary<string, Task<bool>> pending = [];
    readonly CancellationTokenSource closing = new();

    /// <summary>Raised before fetching a recording that is missing from the local cache.</summary>
    public event Action<Song>? Started;

    /// <summary>Raised before measuring a requested track for normalization.</summary>
    public event Action<Song>? Measuring;

    /// <summary>Raised when the media and any required measurement are available for playback.</summary>
    public event Action<Song>? Ready;

    /// <summary>Reports preparation errors while the host is running.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Whether any recording is being transferred or measured.</summary>
    public bool Busy
    {
        get
        {
            lock (gate)
                return pending.Count > 0;
        }
    }

    /// <summary>Subscribes to new and restored playlist requests.</summary>
    public void Start() => queue.Requested += Enqueue;

    /// <summary>Checks local availability and normalization for connected tracks.</summary>
    /// <param name="song">Recording selected for playback.</param>
    /// <returns>True if playback can start without another transfer or loudness measurement.</returns>
    public bool IsReady(Song song) =>
        song.Available && (!song.IsRemote || !settings.Normalize || Loudness.IsMeasured(song.Audio));

    /// <summary>Starts background preparation for a remote request.</summary>
    /// <param name="song">Requested song from the shared playlist.</param>
    void Enqueue(Song song)
    {
        if (song.IsRemote)
            _ = PrepareAsync(song);
    }

    /// <summary>Shares one preparation task across simultaneous requests for the same recording.</summary>
    /// <remarks>
    /// Requests can arrive on the UI, guest server or queue restoration thread.
    /// </remarks>
    /// <param name="song">Recording selected for playback.</param>
    /// <returns>Task yielding true when ready, false on failure or shutdown.</returns>
    public Task<bool> PrepareAsync(Song song)
    {
        lock (gate)
        {
            if (closing.IsCancellationRequested)
                return Task.FromResult(false);
            if (pending.TryGetValue(song.Audio, out var transfer))
                return transfer;
            if (IsReady(song))
                return Task.FromResult(true);

            transfer = Task.Run(() => DownloadAsync(song));
            pending.Add(song.Audio, transfer);
            return transfer;
        }
    }

    /// <summary>Fetches missing media and measures loudness before announcing readiness.</summary>
    /// <param name="song">Recording selected for playback.</param>
    /// <returns>True on success, false after cancellation or a reported error.</returns>
    async Task<bool> DownloadAsync(Song song)
    {
        try
        {
            if (!song.Available)
            {
                Started?.Invoke(song);
                await store.PrepareAsync(song, closing.Token);
            }
            if (settings.Normalize && !Loudness.IsMeasured(song.Audio))
            {
                Measuring?.Invoke(song);
                await Loudness.PrepareAsync(song.Audio, closing.Token);
            }
            closing.Token.ThrowIfCancellationRequested();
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

    /// <summary>Stops accepting requests and cancels outstanding transfers.</summary>
    /// <returns>Operation completing once the in-flight requests have finished.</returns>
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
