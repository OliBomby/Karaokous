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

    sealed record Cached(long Modified, long FolderStamp, Song Song, int Version,
        string? Subtitle = null, long LyricsStamp = 0, string? LyricsHash = null);

    readonly Dictionary<string, Cached> cache;
    readonly ConcurrentDictionary<string, Cached> fresh = new();
    readonly ConcurrentDictionary<string, long> directoryStamps = new();
    readonly HashSet<string> remote;
    readonly Mugen.Index index;
    readonly ParallelOptions parallel;
    readonly bool force;

    // Both startup snapshots must use the same sources, filters and downloads.
    public string Collection { get; }
    public HashSet<string> OnlineRepositories { get; }
    public HashSet<string> CachedMedia { get; }
    public bool HasRemaining => remote.Count > 0;
    public Song[] Songs => fresh.Values.Select(c => c.Song).ToArray();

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

    public void Complete()
    {
        Parallel.ForEach(remote, parallel, Read);
        parallel.CancellationToken.ThrowIfCancellationRequested();
        if (fresh.Count != cache.Count || fresh.Any(pair => cache.GetValueOrDefault(pair.Key) != pair.Value))
            Storage.Save("catalog.json", fresh, CacheOptions);
    }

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

    // Replacing an archive changes directory stamps and may change tags.
    // Only the lyrics determine how many parts the chart contains.
    Cached ReadManifest(string path, long stamp, long dir, Cached? previous)
    {
        var (song, subtitle) = index.Lookup(path);
        string text = Charts.ReadText(subtitle);
        string hash = Convert.ToBase64String(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));
        int voices = previous?.LyricsHash == hash ? previous.Song.Voices : Mugen.ReadLyrics(text).Parts.Length;
        return new(stamp, dir, song with { Voices = voices }, CacheVersion,
            subtitle, File.GetLastWriteTimeUtc(subtitle).Ticks, hash);
    }

    // A repository can have tens of thousands of songs but just a handful of downloads.
    // List the cache once per folder instead of testing every possible recording on disk.
    public static HashSet<string> CachedFiles(IEnumerable<string> folders)
    {
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string folder in folders)
            if (Directory.Exists(folder))
                files.UnionWith(Directory.EnumerateFiles(folder));
        return files;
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
