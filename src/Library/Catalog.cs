using System.Collections.Concurrent;

namespace Karaoke;

internal sealed class Catalog
{
    record Cached(long Modified, long FolderStamp, Song Song);
    volatile Song[] songs = [];
    public Song[] Songs => songs;
    public event Action<string>? Progress;

    // Build a snapshot off the render thread. A remote search always sees
    // either the complete old index or the complete new one.
    public void Scan(string[] folders, bool force = false)
    {
        var cache = force ? [] : Storage.Load<Dictionary<string, Cached>>("catalog.json");
        var fresh = new ConcurrentDictionary<string, Cached>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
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
                if (!cache.TryGetValue(path, out var item) || item.Modified != stamp || item.FolderStamp != dir)
                    item = new(stamp, dir, Charts.Read(path).Song);
                fresh[path] = item;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Skipping {path}: {e.Message}");
            }
        });

        Storage.Save("catalog.json", fresh);
        songs = fresh.Values.Select(c => c.Song).OrderBy(s => s.Artist).ThenBy(s => s.Title).ThenBy(s => s.File).ToArray();
        Progress?.Invoke($"Loaded {songs.Length} songs.");
    }
}
