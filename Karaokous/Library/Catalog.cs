namespace Karaokous;

/// <summary>Publishes the local library first, then a complete searchable snapshot.</summary>
internal sealed class Catalog(Settings? settings = null)
{
    sealed record Snapshot(Song[] All, Song[] Remote, string[] Collections,
        Dictionary<string, Song> ByFile, Dictionary<Guid, Song> LocalById)
    {
        public Song[] Local { get; } = All.Where(s => !s.IsRemote).ToArray();
        readonly string[] mediaFolders = Remote.Where(s => s.IsRemote)
            .Select(s => Path.GetDirectoryName(s.Audio)!).Distinct().ToArray();

        public Song[] LocalAndCached(Song[]? songs = null)
        {
            songs ??= All;
            var cached = CatalogScan.CachedFiles(mediaFolders);
            if (cached.Count == 0 && songs == All)
                return Local;
            return songs.Where(s => !s.IsRemote ||
                cached.Contains(s.Audio) && (s.OriginalAudio == null || cached.Contains(s.OriginalAudio))).ToArray();
        }

        // Restore and playback must choose the same recording. An explicit mix
        // always needs its own key, even when a local original is available.
        public Song? Resolve(string file, Guid? expectedId)
        {
            var song = ByFile.GetValueOrDefault(file);
            if (expectedId != null && song != null && song.MugenId != expectedId)
                return null;
            if (file != Mugen.ManifestPath(file) || (expectedId ?? song?.MugenId) is not { } id)
                return song;

            static bool Present(Song s) => File.Exists(s.File) && File.Exists(s.Audio);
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
    public Song[] Songs => snapshot.All;
    public string[] Collections => snapshot.Collections;
    public bool HasRemoteSongs => snapshot.Remote.Length != 0;

    public Song[] ForSource(SongSource source) => source switch
    {
        SongSource.Local => snapshot.Local,
        SongSource.LocalCached => snapshot.LocalAndCached(),
        SongSource.Remote => snapshot.Remote,
        _ => snapshot.All
    };

    public Song[] LocalAndCached(Song[] songs) => snapshot.LocalAndCached(songs);

    public Song? ForPlayback(string file, Song? queued)
    {
        var song = snapshot.Resolve(file, queued?.MugenId);
        return song ?? (Charts.IsManifest(file) ? null : queued);
    }

    Task locals = Task.CompletedTask;
    Task complete = Task.CompletedTask;

    /// <summary>A guest connecting at launch can request local songs before remote indexing finishes.</summary>
    public Task ReadyFor(SongSource source) => source == SongSource.Local ? locals : complete;

    /// <summary>Restore requests once at startup, before guests can add new ones.</summary>
    public async Task LoadAsync(string[] folders, Playlist queue, CancellationToken token, Action? localReady = null)
    {
        var local = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        locals = local.Task;
        complete = all.Task;
        try
        {
            await Task.Run(Load, token).ConfigureAwait(false);
        }
        finally
        {
            // A failed or cancelled scan must also release waiting guest requests.
            local.TrySetResult();
            all.TrySetResult();
        }

        void Load()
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
    }

    /// <summary>Keep the current library available until the rescan is complete.</summary>
    public void Scan(string[] folders, bool force = false, CancellationToken token = default)
    {
        var scan = new CatalogScan(folders, settings?.Repositories, force, token);
        snapshot = FinishScan(scan);
    }

    static Snapshot FinishScan(CatalogScan scan)
    {
        scan.Complete();
        return BuildSnapshot(scan);
    }

    static Snapshot BuildSnapshot(CatalogScan scan)
    {
        var charts = scan.Songs;
        var filter = scan.Collection;
        var media = scan.CachedMedia;
        bool InCollection(Song song) => filter.Length == 0 || !Charts.IsManifest(song.File) ||
            song.Collection.Split(", ").Contains(filter, StringComparer.OrdinalIgnoreCase);

        var collections = charts.SelectMany(s => s.Collection.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct().Order().ToArray();

        // Keep queued recordings resolvable even when a collection filter hides them.
        var byFile = charts.Where(s => !s.IsRemote && File.Exists(s.Audio)).ToDictionary(s => s.File);
        var entries = byFile.Values.Where(InCollection).ToList();
        var localById = entries.Where(s => s.MugenId != null).OrderBy(s => s.File, StringComparer.Ordinal)
            .DistinctBy(s => s.MugenId).ToDictionary(s => s.MugenId!.Value);
        var matched = new HashSet<string>();
        foreach (var song in charts.Where(s => s.IsRemote))
        {
            bool visible = InCollection(song);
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
