namespace Karaokous;

/// <summary>Publishes the local library first, then a complete searchable snapshot.</summary>
/// <param name="settings">Optional profile supplying repository settings.</param>
internal sealed class Catalog(Settings? settings = null)
{
    /// <summary>Consistent set of browsing and playback indexes published together.</summary>
    /// <param name="All">Visible songs in browsing order.</param>
    /// <param name="Remote">Remote view including matching local copies.</param>
    /// <param name="Collections">Collection names available for filtering.</param>
    /// <param name="ByFile">Entries by file key including hidden requests.</param>
    /// <param name="LocalById">Preferred local copy for each Mugen identifier.</param>
    sealed record Snapshot(Song[] All, Song[] Remote, string[] Collections,
        Dictionary<string, Song> ByFile, Dictionary<Guid, Song> LocalById)
    {
        /// <summary>Visible entries originating from local folders.</summary>
        public Song[] Local { get; } = All.Where(s => !s.IsRemote).ToArray();
        readonly string[] mediaFolders = Remote.Where(s => s.IsRemote)
            .Select(s => Path.GetDirectoryName(s.Audio)!).Distinct().ToArray();

        /// <summary>Checks current media availability without reindexing all charts.</summary>
        /// <param name="songs">Candidates to filter, defaulting to the entire visible library.</param>
        /// <returns>Local entries and downloaded songs in the input order.</returns>
        public Song[] LocalAndCached(Song[]? songs = null)
        {
            songs ??= All;
            var cached = CatalogScan.CachedFiles(mediaFolders);
            if (cached.Count == 0 && songs == All)
                return Local;
            return songs.Where(s => !s.IsRemote ||
                cached.Contains(s.Audio) && (s.OriginalAudio == null || cached.Contains(s.OriginalAudio))).ToArray();
        }

        /// <summary>Checks both the local chart and its recording.</summary>
        /// <param name="song">Catalog entry to check.</param>
        /// <returns>True if both files still exist.</returns>
        static bool Present(Song song) => File.Exists(song.File) && File.Exists(song.Audio);

        /// <summary>Prefers an available local copy of the requested original and preserves explicit mixes.</summary>
        /// <param name="file">Requested chart path or mix key.</param>
        /// <param name="expectedId">Stored Mugen identifier when known.</param>
        /// <returns>Matching song, or null when the identity changed or no copy remains.</returns>
        public Song? Resolve(string file, Guid? expectedId)
        {
            var song = ByFile.GetValueOrDefault(file);
            if (expectedId != null && song != null && song.MugenId != expectedId)
                return null;
            if (file != Mugen.ManifestPath(file) || (expectedId ?? song?.MugenId) is not { } id)
                return song;

            if (song is { IsRemote: false } && Present(song))
                return song;

            if (LocalById.TryGetValue(id, out var local) && Present(local))
                return local;
            if (song is { IsRemote: true })
                return song;
            return ByFile.Values.FirstOrDefault(s => s.IsRemote && s.MugenId == id && s.OriginalAudio == null);
        }
    }

    volatile Snapshot snapshot = new([], [], [], [], []);

    /// <summary>Currently published song list in browser order.</summary>
    public Song[] Songs => snapshot.All;

    /// <summary>Distinct collection names before applying the collection filter.</summary>
    public string[] Collections => snapshot.Collections;

    /// <summary>Whether the remote view contains any entries, including matched local copies.</summary>
    public bool HasRemoteSongs => snapshot.Remote.Length != 0;

    /// <summary>Selects the current browser or guest view of the catalog.</summary>
    /// <param name="source">Browser or guest source filter.</param>
    /// <returns>Songs in the requested view, preserving browser order.</returns>
    public Song[] ForSource(SongSource source) => source switch
    {
        SongSource.Local => snapshot.Local,
        SongSource.LocalCached => snapshot.LocalAndCached(),
        SongSource.Remote => snapshot.Remote,
        _ => snapshot.All
    };

    /// <summary>Restricts an existing result to songs with local media.</summary>
    /// <param name="songs">Candidate songs from a search or browse operation.</param>
    /// <returns>Local and cached entries in the original order.</returns>
    public Song[] LocalAndCached(Song[] songs) => snapshot.LocalAndCached(songs);

    /// <summary>Resolves a request against current files and the queued identity.</summary>
    /// <param name="file">Requested chart path or mix key.</param>
    /// <param name="queued">Original queued entry if available.</param>
    /// <returns>Current playable entry or non-manifest fallback, or null for an unresolved request.</returns>
    public Song? ForPlayback(string file, Song? queued)
    {
        var song = snapshot.Resolve(file, queued?.MugenId);
        return song ?? (Charts.IsManifest(file) ? null : queued);
    }

    Task locals = Task.CompletedTask;
    Task complete = Task.CompletedTask;

    /// <summary>A guest connecting at launch can request local songs before remote indexing finishes.</summary>
    /// <param name="source">Browser or guest source filter.</param>
    /// <returns>Task released when the requested view is published or loading stops.</returns>
    public Task ReadyFor(SongSource source) => source == SongSource.Local ? locals : complete;

    /// <summary>Restore requests once at startup, before guests can add new ones.</summary>
    /// <param name="folders">Local song directories to scan.</param>
    /// <param name="queue">Playlist to restore before publishing the local library.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <param name="localReady">Optional callback when local browsing can begin before remote indexing finishes.</param>
    /// <returns>Task that finishes after the full scan or propagates a startup failure.</returns>
    public async Task LoadAsync(string[] folders, Playlist queue, CancellationToken token, Action? localReady = null)
    {
        var local = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        locals = local.Task;
        complete = all.Task;
        try
        {
            await Task.Run(() => Load(folders, queue, token, local, localReady), token).ConfigureAwait(false);
        }
        finally
        {
            // A failed or cancelled scan must also release waiting guest requests.
            local.TrySetResult();
            all.TrySetResult();
        }
    }

    /// <summary>Publishes the restored queue and local songs before the remaining remote manifests.</summary>
    /// <param name="folders">Local song directories to scan.</param>
    /// <param name="queue">Playlist to restore before publishing the local library.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <param name="local">Signal for clients waiting only for local songs.</param>
    /// <param name="localReady">Optional callback when local browsing can begin before remote indexing finishes.</param>
    void Load(string[] folders, Playlist queue, CancellationToken token, TaskCompletionSource local, Action? localReady)
    {
        var scan = new CatalogScan(folders, settings?.Repositories, force: false, token);
        var saved = Playlist.LoadSaved();
        scan.ReadQueued(saved);

        // If every chart is already loaded, finish the cache and publish just once.
        var initial = scan.HasRemaining ? BuildSnapshot(scan) : FinishScan(scan);
        queue.Restore(saved, row => initial.Resolve(row.File, row.MugenId));
        snapshot = initial;
        if (!scan.HasRemaining)
            return;

        local.TrySetResult();
        localReady?.Invoke();
        snapshot = FinishScan(scan);
    }

    /// <summary>Keep the current library available until the rescan is complete.</summary>
    /// <param name="folders">Local song directories to scan.</param>
    /// <param name="force">True to bypass cached chart metadata.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    public void Scan(string[] folders, bool force = false, CancellationToken token = default)
    {
        var scan = new CatalogScan(folders, settings?.Repositories, force, token);
        snapshot = FinishScan(scan);
    }

    /// <summary>Finishes outstanding manifests before building the final indexes.</summary>
    /// <param name="scan">Current scan with its captured source and collection settings.</param>
    /// <returns>Complete library snapshot.</returns>
    static Snapshot FinishScan(CatalogScan scan)
    {
        scan.Complete();
        return BuildSnapshot(scan);
    }

    /// <summary>Applies the selected collection only to Mugen charts.</summary>
    /// <param name="song">Catalog entry to check.</param>
    /// <param name="filter">Collection name, or empty for all collections.</param>
    /// <returns>True if the entry should appear in the browser.</returns>
    static bool InCollection(Song song, string filter) => filter.Length == 0 || !Charts.IsManifest(song.File) ||
        song.Collection.Split(", ").Contains(filter, StringComparer.OrdinalIgnoreCase);

    /// <summary>Combines local and remote entries while preserving hidden playback keys.</summary>
    /// <param name="scan">Current scan with its captured source and collection settings.</param>
    /// <returns>Browser lists and lookup tables for the charts read so far.</returns>
    static Snapshot BuildSnapshot(CatalogScan scan)
    {
        var charts = scan.Songs;
        var filter = scan.Collection;
        var media = scan.CachedMedia;
        var collections = charts.SelectMany(s => s.Collection.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct().Order().ToArray();

        // Keep queued recordings resolvable even when a collection filter hides them.
        var byFile = charts.Where(s => !s.IsRemote && File.Exists(s.Audio)).ToDictionary(s => s.File);
        var entries = byFile.Values.Where(song => InCollection(song, filter)).ToList();
        var localById = entries.Where(s => s.MugenId != null).OrderBy(s => s.File, StringComparer.Ordinal)
            .DistinctBy(s => s.MugenId).ToDictionary(s => s.MugenId!.Value);
        var matched = new HashSet<string>();
        foreach (var song in charts.Where(s => s.IsRemote))
        {
            bool visible = InCollection(song, filter);
            if (song.MugenId is { } id && localById.TryGetValue(id, out var copy))
            {
                if (visible)
                    matched.Add(copy.File);
            }
            else if (!scan.OnlineRepositories.Contains(song.Repository!) && !media.Contains(song.Audio))
                continue;
            else if (visible)
                entries.Add(song);

            // Keep the original for playback if a matching local drive disappears.
            byFile.Add(song.File, song);
            if (media.Contains(song.Audio) && media.Contains(AudioTracks.OffVocalPath(song.Audio)))
            {
                var mix = Mugen.OffVocal(song);
                byFile.Add(mix.File, mix);
                if (visible)
                    entries.Add(mix);
            }
        }

        var all = entries.OrderBy(s => s.Artist).ThenBy(s => s.Title).ThenBy(s => s.File).ToArray();
        var remote = all.Where(s => s.IsRemote || matched.Contains(s.File)).ToArray();
        return new(all, remote, collections, byFile, localById);
    }
}
