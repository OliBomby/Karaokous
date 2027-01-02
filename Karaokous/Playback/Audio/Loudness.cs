using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>
/// Reads or measures track gain and caches it for the next time a recording is opened.
/// </summary>
internal static class Loudness
{
    /// <summary>
    /// ReplayGain adjustment in decibels, peak amplitude and metadata source for a file revision.
    /// </summary>
    internal record Level(long Stamp, double Db, double Peak, bool Tagged)
    {
        /// <summary>Linear amplitude multiplier limited by the measured peak to avoid clipping.</summary>
        [JsonIgnore] public double Factor => Math.Min(Math.Pow(10, Db / 20), Peak > 0 ? 1 / Peak : double.MaxValue);
    }

    static readonly Lock gate = new();
    static volatile LoudnessCache? cache;
    // Only hold the analysis slot for one recording. A requested song can jump
    // ahead of the remaining library without competing for the same cache files.
    static readonly SemaphoreSlim worker = new(1, 1);

    static LoudnessCache Cache
    {
        get
        {
            lock (gate)
            {
                if (cache?.Home != Storage.Home)
                    cache = new();

                return cache;
            }
        }
    }

    /// <summary>
    /// Reads ReplayGain metadata and converts Opus R128 values to the same reference level.
    /// </summary>
    static Level? Tags(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            double db = file.Tag.ReplayGainTrackGain, peak = file.Tag.ReplayGainTrackPeak;

            if (file.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment comment &&
                int.TryParse(comment.GetField("R128_TRACK_GAIN")?.FirstOrDefault(), out int r128))
                db = r128 / 256d + 5;

            if (double.IsFinite(db))
                return new(Stamp(path), db, double.IsFinite(peak) ? peak : 0, true);
        }
        catch (Exception e) when (e is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or ArgumentException) { }

        return null;
    }

    static long Stamp(string path) => File.GetLastWriteTimeUtc(path).Ticks;

    /// <summary>Returns cached measurements only while they match the current file revision.</summary>
    static Level? Known(string path) => Cache.Get(path) is { } level && level.Stamp == Stamp(path)
        ? level : Tags(path);

    /// <summary>
    /// Returns the available normalization factor, falling back to unity for an unknown track.
    /// </summary>
    public static double Gain(string path) => Known(path)?.Factor ?? 1;

    /// <summary>Fast readiness check without loading the journal or opening audio tags on the UI thread.</summary>
    /// <param name="path">Path to the local recording.</param>
    /// <returns>True when the current profile already has a measurement for this file revision.</returns>
    public static bool IsMeasured(string path)
    {
        var current = cache;
        return current?.Home == Storage.Home && current.Get(path) is { } level && level.Stamp == Stamp(path);
    }

    /// <summary>Measure a single requested recording and persist it without pruning the rest of the library.</summary>
    /// <param name="path">Path to the local recording.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing when a current measurement is available.</returns>
    public static Task PrepareAsync(string path, CancellationToken token) => IsMeasured(path)
        ? Task.CompletedTask
        : AnalyzeTrackAsync(path, writeTags: false, checkpoint: true, token);

    /// <summary>Serializes measurement, optional tag writing and cache updates.</summary>
    /// <param name="path">Path to the local recording.</param>
    /// <param name="writeTags">Whether to write missing normalization tags.</param>
    /// <param name="checkpoint">Whether to persist the measurement immediately.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing after the level has been cached.</returns>
    static async Task AnalyzeTrackAsync(string path, bool writeTags, bool checkpoint, CancellationToken token)
    {
        await worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var level = Measure(path, token);
            if (writeTags && !level.Tagged)
            {
                WriteTags(path, level);
                if (Stamp(path) != level.Stamp)
                    level = Measure(path, token);
            }

            Cache.Update(path, level, checkpoint);
        }
        finally
        {
            worker.Release();
        }
    }

    /// <summary>
    /// Uses existing tags when possible and otherwise asks FFmpeg to measure the recording.
    /// </summary>
    public static Level Measure(string path, CancellationToken token)
    {
        if (Known(path) is Level existing)
            return existing;

        var stamp = Stamp(path);
        using var probe = MediaTools.Start("ffmpeg", ["-nostdin", "-nostats", "-hide_banner", "-i", path,
            "-vn", "-af", "replaygain", "-f", "null", "-"], errors: true);
        using var stop = token.Register(() => MediaTools.Stop(probe));
        var log = probe.StandardError.ReadToEnd();

        probe.WaitForExit();
        token.ThrowIfCancellationRequested();

        double Read(string label)
        {
            var match = Regex.Match(log, label + @"\s*=\s*([+\-.\d]+)");

            if (!match.Success || probe.ExitCode != 0)
                throw new InvalidDataException($"No loudness reading for {path}");

            return Charts.Number(match.Groups[1].Value);
        }

        double peak = Read("track_peak");

        return new(stamp, peak > 0 ? Read("track_gain") : 0, peak, false);
    }

    /// <summary>Writes the measured gain and peak to a supported audio file.</summary>
    static void WriteTags(string path, Level level)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}{Path.GetExtension(path)}");

        try
        {
            File.Copy(path, temp);

            using (var file = TagLib.File.Create(temp))
            {
                file.Tag.ReplayGainTrackGain = level.Db;
                file.Tag.ReplayGainTrackPeak = level.Peak;
                file.Save();
            }

            if (Tags(temp) == null || Stamp(path) != level.Stamp)
                return;

            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Scans the library for missing levels and optionally writes them to the recordings.
    /// </summary>
    /// <param name="catalog">Library to measure. A rescan during analysis invalidates cleanup.</param>
    /// <param name="settings">Live normalization and tag-writing preferences.</param>
    /// <param name="token">Stops measurement when the host closes.</param>
    /// <returns>Task completing when the current scan of recording levels finishes.</returns>
    public static async Task AnalyzeAsync(Catalog catalog, Settings settings, CancellationToken token)
    {
        var levels = Cache;
        var library = catalog.Songs;
        // A download can finish while this pass is running. Keep all catalog
        // paths for cleanup even when a recording is still on the server.
        var recordings = library.Select(s => s.Audio).ToHashSet();

        foreach (var path in recordings)
        {
            if (token.IsCancellationRequested || !settings.Normalize)
                break;

            try
            {
                if (File.Exists(path))
                    await AnalyzeTrackAsync(path, settings.WriteTags, checkpoint: false, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Loudness: {e.Message}");
            }
        }

        await worker.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // An older scan must not prune a newly downloaded song from a newer catalog.
            bool complete = !token.IsCancellationRequested && settings.Normalize && library == catalog.Songs;
            levels.Finish(complete ? recordings : null);
        }
        finally
        {
            worker.Release();
        }
    }
}
