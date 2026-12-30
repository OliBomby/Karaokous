using System.Collections.Concurrent;

namespace Karaokous;

/// <summary>
/// Publishes a searchable snapshot of the song library and caches unchanged charts between
/// scans.
/// </summary>
internal sealed class Catalog
{
    // Older entries stored raw UltraStar time fields instead of seconds.
    const int CacheVersion = 2;

    /// <summary>
    /// Stored chart metadata and the file revision used to decide whether it can be reused.
    /// </summary>
    record Cached(long Modified, long FolderStamp, Song Song, int Version);

    volatile Song[] songs = [];

    /// <summary>Latest complete library snapshot, shared by the desktop and phone requests.</summary>
    public Song[] Songs => songs;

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
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
        };

        var paths = folders.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*", options))
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".txt" or ".xml" ||
                        Path.GetFileName(p).Equals("song.ini", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath).Distinct();

        Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path).Ticks;
                var dir = Directory.GetLastWriteTimeUtc(Path.GetDirectoryName(path)!).Ticks;

                if (force || !cache.TryGetValue(path, out var item) || item.Version != CacheVersion ||
                    item.Modified != stamp || item.FolderStamp != dir)
                    item = new(stamp, dir, Charts.Read(path).Song, CacheVersion);

                fresh[path] = item;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Skipping {path}: {e.Message}");
            }
        });

        // Forced scans still reread charts, but identical metadata needs no disk write.
        if (fresh.Count != cache.Count || fresh.Any(pair => cache.GetValueOrDefault(pair.Key) != pair.Value))
            Storage.Save("catalog.json", fresh);

        songs = fresh.Values.Select(c => c.Song).OrderBy(s => s.Artist).ThenBy(s => s.Title).ThenBy(s => s.File).ToArray();
    }
}
