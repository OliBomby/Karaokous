using System.Collections.Concurrent;

namespace Karaokous;

/// <summary>
/// Publishes a searchable snapshot of the song library and caches unchanged charts between
/// scans.
/// </summary>
internal sealed class Catalog(Settings? settings = null)
{
    // Bump when new metadata cannot be inferred from previously cached songs.
    const int CacheVersion = 11;

    /// <summary>
    /// Stored chart metadata and the file revision used to decide whether it can be reused.
    /// </summary>
    record Cached(long Modified, long FolderStamp, Song Song, int Version,
        string? Subtitle = null, long LyricsStamp = 0)
    {
        public bool CanReuse()
        {
            if (Version == CacheVersion)
                return true;
            // Version 10 added the Mugen ID. Earlier manifests need a full read.
            // Recount multi-part ASS imports that may include editing labels as singers.
            if (Charts.IsManifest(Song.File))
                return Version == 10 && Song.Voices == 1;
            if (Path.GetExtension(Song.File).ToLowerInvariant() is ".ass" or ".ssa")
                return Version is >= 5 and <= 10 && Song.Voices == 1;

            // Previous versions counted overlapping lines as additional voices.
            // Reuse solo charts and formats that already counted by singer.
            if (Version is >= 5 and <= 8)
            {
                bool timedLyrics = Subtitle != null || Path.GetExtension(Song.File).ToLowerInvariant() is
                    ".ttml" or ".lrc" or ".kbp" or ".kfn";
                return !timedLyrics || Song.Voices == 1;
            }
            return Version is 9 or 10;
        }
    }

    // A repository can have tens of thousands of songs but just a handful of downloads.
    // List the cache once per folder instead of testing every possible recording on disk.
    static HashSet<string> CachedFiles(IEnumerable<string> folders)
    {
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string folder in folders)
            if (Directory.Exists(folder))
                files.UnionWith(Directory.EnumerateFiles(folder));
        return files;
    }

    // Keep source changes instant even when a repository contains thousands of charts.
    sealed record Snapshot(Song[] All, Song[] Remote, Song[] MatchedOriginals)
    {
        public Song[] Local { get; } = All.Where(s => !s.IsRemote).ToArray();
        public IEnumerable<Song> RepositorySongs => All.Where(s => s.IsRemote).Concat(MatchedOriginals);
        readonly string[] mediaFolders = Remote.Where(s => s.IsRemote)
            .Select(s => Path.GetDirectoryName(s.Audio)!).Distinct().ToArray();

        public Song[] LocalAndCached()
        {
            var cached = CachedFiles(mediaFolders);
            return cached.Count == 0 ? Local : All.Where(s => !s.IsRemote ||
                cached.Contains(s.Audio) && (s.OriginalAudio == null || cached.Contains(s.OriginalAudio))).ToArray();
        }
    }
    volatile Snapshot snapshot = new([], [], []);

    public Song[] Songs => snapshot.All;
    public IEnumerable<Song> RepositorySongs => snapshot.RepositorySongs;
    public bool HasRemoteSongs => snapshot.Remote.Length != 0;

    public Song[] ForSource(SongSource source) => source switch
    {
        SongSource.Local => snapshot.Local,
        SongSource.LocalCached => snapshot.LocalAndCached(),
        SongSource.Remote => snapshot.Remote,
        _ => snapshot.All
    };

    // A drive can disappear or be added between queueing and playback. Never
    // substitute an original recording for an explicitly selected off-vocal mix.
    public Song? ForPlayback(string file, Song? queued)
    {
        var current = snapshot;
        var song = queued ?? current.All.FirstOrDefault(s => s.File == file);
        if (song?.MugenId is not { } id || song.OriginalAudio != null)
            return song;
        if (song.IsRemote && queued == null)
            return song;
        if (!song.IsRemote && File.Exists(song.Audio) && File.Exists(song.File))
            return song;
        var local = current.Local.FirstOrDefault(s => s.MugenId == id && File.Exists(s.Audio) && File.Exists(s.File));
        if (local != null)
            return local;
        if (song.IsRemote)
            return song;
        return current.RepositorySongs.FirstOrDefault(s => s.MugenId == id && s.OriginalAudio == null) ?? song;
    }

    public string[] Collections { get; private set; } = [];

    Task locals = Task.CompletedTask;
    Task complete = Task.CompletedTask;

    /// <summary>A guest connecting at launch can request local songs before remote indexing finishes.</summary>
    public Task ReadyFor(SongSource source) => source == SongSource.Local ? locals : complete;

    public async Task LoadAsync(string[] folders, Playlist queue, CancellationToken token, Action? localReady = null)
    {
        var local = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        locals = local.Task;
        complete = all.Task;
        try
        {
            await Task.Run(() => Scan(folders, token: token, restoreQueue: queue, localReady: () =>
            {
                local.TrySetResult();
                localReady?.Invoke();
            }), token).ConfigureAwait(false);
        }
        finally
        {
            // A failed or cancelled scan must also release waiting guest requests.
            local.TrySetResult();
            all.TrySetResult();
        }
    }

    /// <summary>
    /// Discovers charts under the configured roots and replaces the snapshot after the scan
    /// completes.
    /// </summary>
    /// <param name="folders">Library roots to search recursively. Overlapping roots share one catalog entry per chart.</param>
    /// <param name="force">When true, reread every chart even if its file and directory timestamps match the cache.</param>
    /// <param name="token">Cancels discovery and chart reads on shutdown.</param>
    /// <param name="restoreQueue">Restore saved requests before exposing songs to new requests at startup.</param>
    /// <param name="localReady">Notify the browser when local songs can be used during repository indexing.</param>
    public void Scan(string[] folders, bool force = false, CancellationToken token = default,
        Playlist? restoreQueue = null, Action? localReady = null)
    {
        var cache = Storage.Load<Dictionary<string, Cached>>("catalog.json");
        var fresh = new ConcurrentDictionary<string, Cached>();
        var directoryStamps = new ConcurrentDictionary<string, long>();
        var config = settings?.Repositories;
        var repositories = config?.Sources.Where(r => r.Enabled).ToArray() ?? [];
        var online = config is { Offline: false }
            ? repositories.Where(r => r.MediaSource != null).Select(r => r.Id).ToHashSet()
            : [];
        var paths = new HashSet<string>();
        Collect(folders, paths, token);

        var remote = RepositoryCharts(repositories, token);
        var media = CachedFiles(repositories.Select(r => r.MediaFolder));
        paths.ExceptWith(remote);
        var manifests = paths.Where(Charts.IsManifest).ToArray();
        var index = new Mugen.Index(manifests, repositories);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token };

        // Resolve manifests first so an adjacent ASS is never listed a second time.
        Parallel.ForEach(manifests, parallel, Read);
        paths.ExceptWith(manifests);
        foreach (var item in fresh.Values)
            if (item.Subtitle != null)
                paths.Remove(item.Subtitle);

        // Non-default lyrics in a repository are not standalone charts.
        Parallel.ForEach(paths.Where(path => !index.InLyricsFolder(path)), parallel, Read);

        // Choose the whole local chart so playback, previews and guest requests all
        // use the lyrics that go with its recording. Keep both raw entries in the
        // scan cache so removing a folder restores the repository on the next scan.
        var local = fresh.Values.Select(c => c.Song)
            .Where(s => !s.IsRemote && InCollection(s) && File.Exists(s.Audio)).ToArray();
        var localById = new Dictionary<Guid, Song>();
        foreach (var song in local)
            if (song.MugenId is { } id && (!localById.TryGetValue(id, out var other) ||
                string.CompareOrdinal(song.File, other.File) < 0))
                localById[id] = song;

        Song? LocalCopy(Song song) => song.MugenId is { } id ? localById.GetValueOrDefault(id) : null;

        // Read just the queued remote charts first. The saved queue must be in place
        // before any new host or phone request can rewrite it.
        Song? QueuedChart(string path)
        {
            token.ThrowIfCancellationRequested();
            if (remote.Remove(path))
                Read(path);
            return fresh.GetValueOrDefault(path)?.Song;
        }

        ILookup<Guid?, Song>? previousRepositories = null;
        restoreQueue?.Restore(key =>
        {
            string path = Mugen.ManifestPath(key);
            var song = QueuedChart(path);
            if (key != path)
                return song != null && InCollection(song) ? Companion(song) : null;
            if (song != null && InCollection(song))
            {
                if (song.IsRemote && LocalCopy(song) is { } copy)
                    return copy;
                if (Available(song))
                    return song;
            }

            // A saved local path can be on a disconnected drive. Use the previous
            // scan only to find candidates and verify the current manifest's ID.
            if (cache.GetValueOrDefault(path)?.Song is { IsRemote: false, MugenId: { } id })
            {
                if (localById.TryGetValue(id, out var moved))
                    return moved;
                previousRepositories ??= cache.Values.Select(c => c.Song).Where(s => s.IsRemote).ToLookup(s => s.MugenId);
                foreach (var candidate in previousRepositories[id])
                    if (QueuedChart(candidate.File) is { } fallback && fallback.MugenId == id &&
                        InCollection(fallback) && Available(fallback))
                        return fallback;
            }
            return null;
        });

        if (remote.Count > 0)
        {
            if (localReady != null)
            {
                Publish();
                localReady();
            }
            Parallel.ForEach(remote, parallel, Read);
        }

        token.ThrowIfCancellationRequested();
        if (fresh.Count != cache.Count || fresh.Any(pair => cache.GetValueOrDefault(pair.Key) != pair.Value))
            Storage.Save("catalog.json", fresh);

        Publish();

        bool InCollection(Song song) => config?.Collection is not { Length: > 0 } filter ||
            !Charts.IsManifest(song.File) || song.Collection.Split(", ").Contains(filter, StringComparer.OrdinalIgnoreCase);

        bool Available(Song song) => song.Repository is { } id
            ? online.Contains(id) || media.Contains(song.Audio) : File.Exists(song.Audio);

        // Derive companions from the current media cache, never from catalog.json.
        // This also discovers mixes generated before the browser supported them.
        Song? Companion(Song song) => song.IsRemote && media.Contains(song.Audio) &&
            media.Contains(AudioTracks.OffVocalPath(song.Audio)) ? Mugen.OffVocal(song) : null;

        void Publish()
        {
            var charts = fresh.Values.Select(c => c.Song).ToArray();
            Collections = charts.SelectMany(s => s.Collection.Split(", ", StringSplitOptions.RemoveEmptyEntries))
                .Distinct().Order().ToArray();
            var entries = new List<Song>(charts.Length);
            entries.AddRange(local);
            var matched = new HashSet<string>();
            var originals = new List<Song>();
            foreach (var song in charts.Where(s => s.IsRemote && InCollection(s)))
            {
                if (LocalCopy(song) is { } copy)
                {
                    // The Remote filter can still find the song. Keep the actual
                    // repository path for clearing its cache and finding mixes.
                    matched.Add(copy.File);
                    originals.Add(song);
                }
                else if (Available(song))
                    entries.Add(song);
                else
                    continue;

                if (Companion(song) is { } mix)
                    entries.Add(mix);
            }
            var all = entries.OrderBy(s => s.Artist).ThenBy(s => s.Title).ThenBy(s => s.File).ToArray();
            snapshot = new(all, all.Where(s => s.IsRemote || matched.Contains(s.File)).ToArray(), originals.ToArray());
        }

        void Read(string path)
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path).Ticks;
                var dir = directoryStamps.GetOrAdd(Path.GetDirectoryName(path)!,
                    folder => Directory.GetLastWriteTimeUtc(folder).Ticks);
                if (!force && cache.TryGetValue(path, out var item) && item.CanReuse() &&
                    item.Modified == stamp && item.FolderStamp == dir && (item.Subtitle == null ||
                    File.GetLastWriteTimeUtc(item.Subtitle).Ticks == item.LyricsStamp))
                {
                    fresh[path] = item;
                }
                else if (Charts.IsManifest(path))
                {
                    var (song, subtitle) = index.Lookup(path);
                    fresh[path] = new(stamp, dir, song, CacheVersion, subtitle, File.GetLastWriteTimeUtc(subtitle).Ticks);
                }
                else
                    fresh[path] = new(stamp, dir, Charts.Read(path).Song, CacheVersion);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Skipping {path}: {e.Message}");
            }
        }
    }

    // Connected repositories have a known layout. Their lyrics and tags are only
    // read through manifests, so don't walk those directories looking for charts.
    static HashSet<string> RepositoryCharts(Repository[] repositories, CancellationToken token)
    {
        var paths = new HashSet<string>();
        var options = new EnumerationOptions
        {
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
        };
        foreach (var repository in repositories)
        {
            string directory = Path.Combine(Path.GetFullPath(repository.Root), "karaokes");
            if (!Directory.Exists(directory))
                continue;
            foreach (string file in Directory.EnumerateFiles(directory, "*.kara.json", options))
            {
                token.ThrowIfCancellationRequested();
                paths.Add(file);
            }
        }
        return paths;
    }

    static void Collect(IEnumerable<string> roots, HashSet<string> paths, CancellationToken token)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
        };

        foreach (string folder in roots.Where(Directory.Exists))
        {
            foreach (string path in Directory.EnumerateFiles(Path.GetFullPath(folder), "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".xml" or ".ass" or ".ssa" or ".ttml" or
                    ".kbp" or ".kfn" or ".lrc" || Charts.IsManifest(path) ||
                    Path.GetFileName(path).Equals("song.ini", StringComparison.OrdinalIgnoreCase))
                    paths.Add(path);
            }
        }
    }
}
