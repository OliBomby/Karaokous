using System.Collections.Concurrent;

namespace Karaokous;

/// <summary>
/// Publishes a searchable snapshot of the song library and caches unchanged charts between
/// scans.
/// </summary>
internal sealed class Catalog(Settings? settings = null)
{
    // Bump when new metadata cannot be inferred from previously cached songs.
    const int CacheVersion = 3;

    /// <summary>
    /// Stored chart metadata and the file revision used to decide whether it can be reused.
    /// </summary>
    record Cached(long Modified, long FolderStamp, Song Song, int Version,
        string? Subtitle = null, long LyricsStamp = 0);

    volatile Song[] songs = [];

    /// <summary>Latest complete library snapshot, shared by the desktop and phone requests.</summary>
    public Song[] Songs => songs;
    public string[] Collections { get; private set; } = [];

    /// <summary>
    /// Discovers charts under the configured roots and replaces the snapshot after the scan
    /// completes.
    /// </summary>
    /// <param name="folders">Library roots to search recursively. Overlapping roots share one catalog entry per chart.</param>
    /// <param name="force">When true, reread every chart even if its file and directory timestamps match the cache.</param>
    public void Scan(string[] folders, bool force = false)
    {
        var cache = Storage.Load<Dictionary<string, Cached>>("catalog.json");
        var fresh = new ConcurrentDictionary<string, Cached>();
        var config = settings?.Repositories;
        var paths = new HashSet<string>();
        Collect(folders, paths);
        Collect(config?.Roots ?? [], paths);
        var manifests = paths.Where(IsManifest).ToArray();
        var index = new Mugen.Index(manifests, config);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = 4 };

        // Resolve manifests first so an adjacent ASS is never listed a second time.
        Parallel.ForEach(manifests, parallel, Read);
        paths.ExceptWith(manifests);
        foreach (var item in fresh.Values)
            if (item.Subtitle != null)
                paths.Remove(item.Subtitle);

        // Non-default lyrics in a repository are not standalone charts.
        Parallel.ForEach(paths.Where(path => !index.InLyricsFolder(path)), parallel, Read);

        if (fresh.Count != cache.Count || fresh.Any(pair => cache.GetValueOrDefault(pair.Key) != pair.Value))
            Storage.Save("catalog.json", fresh);

        Publish(fresh.Values.Select(c => c.Song).ToArray(), config);

        void Read(string path)
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path).Ticks;
                var dir = Directory.GetLastWriteTimeUtc(Path.GetDirectoryName(path)!).Ticks;
                if (!force && cache.TryGetValue(path, out var item) && item.Version == CacheVersion &&
                    item.Modified == stamp && item.FolderStamp == dir && (item.Subtitle == null ||
                    File.GetLastWriteTimeUtc(item.Subtitle).Ticks == item.LyricsStamp))
                {
                    fresh[path] = item;
                }
                else if (IsManifest(path))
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

    static void Collect(IEnumerable<string> roots, HashSet<string> paths)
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
                if (Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".xml" or ".ass" or ".ttml" or
                    ".kbp" or ".kfn" or ".lrc" || IsManifest(path) ||
                    Path.GetFileName(path).Equals("song.ini", StringComparison.OrdinalIgnoreCase))
                    paths.Add(path);
            }
        }
    }

    // The host and guests share one list of charts with local or on-demand recordings.
    void Publish(Song[] charts, RepositorySettings? config)
    {
        Collections = charts.SelectMany(s => s.Collection.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct().Order().ToArray();
        var online = config is { Offline: false }
            ? config.Sources.Where(r => r.Enabled && r.MediaSource != null).Select(r => r.Id).ToHashSet()
            : [];

        bool Include(Song song)
        {
            if (song.Repository == null)
                return File.Exists(song.Audio);
            if (config?.Collection is { Length: > 0 } filter &&
                !song.Collection.Split(", ").Contains(filter, StringComparer.OrdinalIgnoreCase))
                return false;
            return song.Available || online.Contains(song.Repository);
        }

        songs = charts.Where(Include).OrderBy(s => s.Artist).ThenBy(s => s.Title).ThenBy(s => s.File).ToArray();
    }

    static bool IsManifest(string path) => path.EndsWith(".kara.json", StringComparison.OrdinalIgnoreCase);
}
