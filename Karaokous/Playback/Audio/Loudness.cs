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
    static LoudnessCache? cache;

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
    /// <param name="library">Snapshot of the songs to measure.</param>
    /// <param name="settings">Live normalization and tag-writing preferences.</param>
    /// <param name="token">Stops measurement when the host closes.</param>
    public static void Analyze(Song[] library, Settings settings, CancellationToken token)
    {
        var levels = Cache;
        var recordings = library.Select(s => s.Audio).ToHashSet();

        foreach (var path in recordings)
        {
            if (token.IsCancellationRequested || !settings.Normalize)
                break;

            try
            {
                var level = Measure(path, token);

                if (settings.WriteTags && !level.Tagged)
                    WriteTags(path, level);

                levels.Update(path, level);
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

        levels.Finish(token.IsCancellationRequested || !settings.Normalize ? null : recordings);
    }
}
