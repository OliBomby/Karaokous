using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>Discovers chart files and owns the read cache for a single library scan.</summary>
internal sealed class CatalogScan
{
    // Older entries can still identify moved requests, but their metadata must be rebuilt.
    const int CacheVersion = 12;
    static readonly JsonSerializerOptions CacheOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    /// <summary>Metadata and file stamps used to decide whether to reuse a chart entry.</summary>
    /// <param name="Modified">Chart modification time in UTC ticks.</param>
    /// <param name="FolderStamp">Parent directory modification time in UTC ticks.</param>
    /// <param name="Song">Resolved catalog entry.</param>
    /// <param name="Version">Cache schema version.</param>
    /// <param name="Subtitle">Associated subtitle path when using a manifest.</param>
    /// <param name="LyricsStamp">Subtitle modification time in UTC ticks.</param>
    /// <param name="LyricsHash">Content fingerprint used to reuse the voice count.</param>
    sealed record Cached(long Modified, long FolderStamp, Song Song, int Version,
        string? Subtitle = null, long LyricsStamp = 0, string? LyricsHash = null);

    readonly Dictionary<string, Cached> cache;
    readonly ConcurrentDictionary<string, Cached> fresh = new();
    readonly ConcurrentDictionary<string, long> directoryStamps = new();
    readonly HashSet<string> remote;
    readonly Mugen.Index index;
    readonly ParallelOptions parallel;
    readonly bool force;

    /// <summary>Collection filter captured at the start of this scan.</summary>
    /// <remarks>
    /// Both startup snapshots must use the same sources, filters and downloads.
    /// </remarks>
    public string Collection { get; }

    /// <summary>Repository identifiers eligible for on-demand transfers.</summary>
    public HashSet<string> OnlineRepositories { get; }

    /// <summary>Recording paths present when the scan began.</summary>
    public HashSet<string> CachedMedia { get; }

    /// <summary>Whether any remote manifests were deferred after reading queued charts.</summary>
    public bool HasRemaining => remote.Count > 0;

    /// <summary>Snapshot of entries successfully read or reused so far.</summary>
    public Song[] Songs => fresh.Values.Select(c => c.Song).ToArray();

    /// <summary>Discovers charts and reads local files before processing queued remote requests.</summary>
    /// <param name="folders">Local song directories to scan.</param>
    /// <param name="config">Repository settings, or null for a local-only scan.</param>
    /// <param name="force">True to bypass cached chart metadata.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    public CatalogScan(string[] folders, RepositorySettings? config, bool force, CancellationToken token)
    {
        var repositories = config?.Sources.Where(r => r.Enabled).ToArray() ?? [];
        OnlineRepositories = config is { Offline: false }
            ? repositories.Where(r => r.MediaSource != null).Select(r => r.Id).ToHashSet()
            : [];
        Collection = config?.Collection ?? "";
        CachedMedia = CachedFiles(repositories.Select(r => r.MediaFolder));
        cache = Storage.Load<Dictionary<string, Cached>>("catalog.json");
        this.force = force;
        parallel = new() { MaxDegreeOfParallelism = 4, CancellationToken = token };
        var paths = new HashSet<string>();
        Collect(folders, paths, token);
        remote = RepositoryCharts(repositories, token);
        paths.ExceptWith(remote);
        var manifests = paths.Where(Charts.IsManifest).ToArray();
        index = new Mugen.Index(manifests, repositories);

        // A manifest owns its adjacent ASS. Other lyrics in its repository
        // are alternate versions and should also stay out of the song list.
        Parallel.ForEach(manifests, parallel, Read);
        paths.ExceptWith(manifests);
        foreach (var item in fresh.Values)
            if (item.Subtitle != null)
                paths.Remove(item.Subtitle);
        Parallel.ForEach(paths.Where(path => !index.InLyricsFolder(path)), parallel, Read);
    }

    /// <summary>Read only the remote manifests needed to restore requests before local browsing starts.</summary>
    /// <param name="rows">Saved requests updated with known Mugen identifiers from earlier scans.</param>
    public void ReadQueued(Playlist.Saved[] rows)
    {
        var missing = new HashSet<Guid>();
        for (int i = 0; i < rows.Length; i++)
        {
            parallel.CancellationToken.ThrowIfCancellationRequested();
            string path = Mugen.ManifestPath(rows[i].File);
            if (remote.Remove(path))
                Read(path);

            // Older queues stored only a path. Use the last scan to locate copies
            // on another drive and verify their IDs against the current files.
            var id = rows[i].MugenId ?? cache.GetValueOrDefault(path)?.Song.MugenId;
            rows[i] = rows[i] with { MugenId = id };
            var song = fresh.GetValueOrDefault(path)?.Song;
            if (id.HasValue && path == rows[i].File && (song == null || !song.IsRemote && !File.Exists(song.Audio)))
                missing.Add(id.Value);
        }
        if (missing.Count == 0)
            return;

        var candidates = cache.Values.Select(c => c.Song)
            .Where(s => s.IsRemote && s.MugenId is { } id && missing.Contains(id) && remote.Contains(s.File))
            .Select(s => s.File).ToArray();
        remote.ExceptWith(candidates);
        Parallel.ForEach(candidates, parallel, Read);
    }

    /// <summary>Reads the remaining remote manifests and saves changed cache entries.</summary>
    public void Complete()
    {
        Parallel.ForEach(remote, parallel, Read);
        parallel.CancellationToken.ThrowIfCancellationRequested();
        if (fresh.Count != cache.Count || fresh.Any(pair => cache.GetValueOrDefault(pair.Key) != pair.Value))
            Storage.Save("catalog.json", fresh, CacheOptions);
    }

    /// <summary>Reuses an unchanged cache entry or reads one chart, logging unreadable files.</summary>
    /// <param name="path">Path to the chart.</param>
    void Read(string path)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path).Ticks;
            var dir = directoryStamps.GetOrAdd(Path.GetDirectoryName(path)!,
                folder => Directory.GetLastWriteTimeUtc(folder).Ticks);
            var item = cache.GetValueOrDefault(path);
            if (force || item?.Version != CacheVersion)
                item = null;

            if (item != null && item.Modified == stamp && item.FolderStamp == dir &&
                (item.Subtitle == null || File.GetLastWriteTimeUtc(item.Subtitle).Ticks == item.LyricsStamp))
            {
                fresh[path] = item;
            }
            else if (Charts.IsManifest(path))
            {
                fresh[path] = ReadManifest(path, stamp, dir, item);
            }
            else
                fresh[path] = new(stamp, dir, Charts.Read(path).Song, CacheVersion);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Skipping {path}: {e.Message}");
        }
    }

    /// <summary>Refreshes manifest metadata and reuses the voice count for unchanged subtitle content.</summary>
    /// <param name="path">Path to the manifest or standalone bundle.</param>
    /// <param name="stamp">Manifest modification time in UTC ticks.</param>
    /// <param name="dir">Parent directory timestamp in UTC ticks.</param>
    /// <param name="previous">Reusable entry from an earlier scan, if any.</param>
    /// <returns>Cache entry with current metadata and subtitle stamps.</returns>
    Cached ReadManifest(string path, long stamp, long dir, Cached? previous)
    {
        var (song, subtitle) = index.Lookup(path);
        string text = Charts.ReadText(subtitle);
        string hash = Convert.ToBase64String(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));
        int voices = previous?.LyricsHash == hash ? previous.Song.Voices : Mugen.ReadLyrics(text).Parts.Length;
        return new(stamp, dir, song with { Voices = voices }, CacheVersion,
            subtitle, File.GetLastWriteTimeUtc(subtitle).Ticks, hash);
    }

    /// <summary>Enumerates existing downloads once per folder.</summary>
    /// <param name="folders">Repository media directories.</param>
    /// <returns>Set of media paths using platform filename comparison.</returns>
    public static HashSet<string> CachedFiles(IEnumerable<string> folders)
    {
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string folder in folders)
            if (Directory.Exists(folder))
                files.UnionWith(Directory.EnumerateFiles(folder));
        return files;
    }

    /// <summary>Looks only in the known manifest directories of connected repositories.</summary>
    /// <param name="repositories">Enabled repository connections.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Distinct paths of available manifests.</returns>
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

    /// <summary>Discovers supported charts recursively under local song directories.</summary>
    /// <param name="roots">Root directories to search.</param>
    /// <param name="paths">Destination for absolute chart paths.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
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
