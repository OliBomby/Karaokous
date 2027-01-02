using System.Collections.Concurrent;
using System.Text.Json;
using Level = Karaokous.Loudness.Level;

namespace Karaokous;

/// <summary>
/// Playback reads the latest levels while the single analysis worker checkpoints new measurements.
/// </summary>
internal sealed class LoudnessCache
{
    const string Snapshot = "loudness.json";
    const int BatchSize = 100;
    readonly string journal = Path.Combine(Storage.Home, "loudness.jsonl");
    readonly ConcurrentDictionary<string, Level> levels = Storage.Load<ConcurrentDictionary<string, Level>>(Snapshot);
    readonly Dictionary<string, Level> pending = [];

    bool resume;

    public string Home { get; } = Storage.Home;

    public LoudnessCache()
    {
        if (!File.Exists(journal))
            return;

        // A crash can leave an incomplete final line. Keep all earlier batches.
        resume = true;
        try
        {
            foreach (string line in File.ReadLines(journal))
                if (line.Length > 0)
                    RestoreBatch(line);
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"Loudness journal: {error.Message}");
        }
    }

    void RestoreBatch(string line)
    {
        try
        {
            var batch = JsonSerializer.Deserialize<Dictionary<string, Level>>(line);
            if (batch != null)
                foreach (var (path, level) in batch)
                    levels[path] = level;
        }
        catch (JsonException error)
        {
            Console.Error.WriteLine($"Loudness checkpoint: {error.Message}");
        }
    }

    public Level? Get(string path) => levels.GetValueOrDefault(path);

    /// <summary>Records the level for one file revision in the profile cache.</summary>
    /// <param name="path">Path to the local recording.</param>
    /// <param name="level">Measured gain, peak and file stamp.</param>
    /// <param name="checkpoint">Whether to persist the measurement immediately.</param>
    public void Update(string path, Level level, bool checkpoint = false)
    {
        if (Get(path) == level)
            return;

        levels[path] = pending[path] = level;

        if (checkpoint || pending.Count >= BatchSize)
        {
            // Separate the next checkpoint from a potentially torn last line.
            string prefix = resume ? "\n" : "";
            File.AppendAllText(journal, prefix + JsonSerializer.Serialize(pending) + "\n");
            resume = false;
            pending.Clear();
        }
    }

    /// <summary>Only a completed scan can retire paths missing from the library.</summary>
    public void Finish(HashSet<string>? library)
    {
        bool changed = pending.Count > 0 || File.Exists(journal);

        if (library != null)
        {
            foreach (var (path, _) in levels)
                if (!library.Contains(path))
                    changed |= levels.TryRemove(path, out _);
        }

        if (!changed)
            return;

        Storage.Save(Snapshot, levels);
        pending.Clear();
        File.Delete(journal);
        resume = false;
    }
}
