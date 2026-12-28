using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Karaokous;

// One background worker measures untagged songs. A gain change takes effect
// on the next open, never in the middle of a performance.
internal static class Loudness
{
    internal record Level(long Stamp, double Db, double Peak, bool Tagged)
    {
        public double Factor => Math.Min(Math.Pow(10, Db / 20), Peak > 0 ? 1 / Peak : double.MaxValue);
    }

    static readonly ConcurrentDictionary<string, Level> Cache = Storage.Load<ConcurrentDictionary<string, Level>>("loudness.json");

    static Level? Tags(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            double db = file.Tag.ReplayGainTrackGain, peak = file.Tag.ReplayGainTrackPeak;
            if (file.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment comment &&
                int.TryParse(comment.GetField("R128_TRACK_GAIN")?.FirstOrDefault(), out int r128))
                db = r128 / 256d + 5;
            if (double.IsFinite(db)) return new(Stamp(path), db, double.IsFinite(peak) ? peak : 0, true);
        }
        catch (Exception e) when (e is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or ArgumentException) { }
        return null;
    }

    static long Stamp(string path) => File.GetLastWriteTimeUtc(path).Ticks;
    static Level? Known(string path) => Cache.TryGetValue(path, out var level) && level.Stamp == Stamp(path)
        ? level : Tags(path);

    public static double Gain(string path) => Known(path)?.Factor ?? 1;

    public static Level Measure(string path, CancellationToken token)
    {
        if (Known(path) is Level existing) return existing;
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
            if (!match.Success || probe.ExitCode != 0) throw new InvalidDataException($"No loudness reading for {path}");
            return Charts.Number(match.Groups[1].Value);
        }
        double peak = Read("track_peak");
        return new(stamp, peak > 0 ? Read("track_gain") : 0, peak, false);
    }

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
            if (Tags(temp) == null || Stamp(path) != level.Stamp) return;
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static void Analyze(Song[] library, Settings settings, CancellationToken token)
    {
        int changes = 0;
        foreach (var path in library.Select(s => s.Audio).Distinct())
        {
            if (token.IsCancellationRequested || !settings.Normalize) break;
            try
            {
                var level = Measure(path, token);
                if (settings.WriteTags && !level.Tagged) WriteTags(path, level);
                if (Cache.GetValueOrDefault(path) == level) continue;
                Cache[path] = level;
                if (++changes % 20 == 0) Storage.Save("loudness.json", Cache);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Console.Error.WriteLine($"Loudness: {e.Message}"); }
        }
        if (changes > 0) Storage.Save("loudness.json", Cache);
    }
}
