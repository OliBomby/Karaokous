using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Karaokous;

// FFmpeg owns the decoders. Pass arguments individually so
// filenames need neither shell escaping nor platform-specific quoting.
internal static class Media
{
    internal record Info(double Duration, int Width, int Height);
    static readonly ConcurrentDictionary<(string, long), Info> Cache = new();

    public static double Duration(Song song) =>
        song.End > 0 ? song.End : Probe(song.Audio).Duration;

    public static Info Probe(string file) => Cache.GetOrAdd((file, File.GetLastWriteTimeUtc(file).Ticks), _ =>
    {
        // Metadata can contain repeated keys (e.g. DATE). Only ask for
        // playback fields, skipping tags and embedded album covers entirely.
        using var probe = Start("ffprobe", ["-v", "error", "-select_streams", "V:0",
            "-show_entries", "format=duration:stream=width,height,duration", "-of", "json", file]);
        var output = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0) throw new InvalidDataException($"Cannot read {file}");

        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        var streams = root.GetProperty("streams");
        double duration = ReadDuration(root.GetProperty("format"));
        if (streams.GetArrayLength() == 0) return new(duration, 0, 0);

        var video = streams[0];
        if (duration == 0) duration = ReadDuration(video);
        return new(duration, video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32());
    });

    static double ReadDuration(JsonElement metadata) =>
        metadata.TryGetProperty("duration", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;

    // Published builds carry both tools beside the player. A source build
    // can use the same binaries via KARAOKOUS_NATIVE or the developer's PATH.
    static string Tool(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string local = Path.Combine(AppContext.BaseDirectory, file);
        if (File.Exists(local)) return local;
        return Environment.GetEnvironmentVariable("KARAOKOUS_NATIVE") is { Length: > 0 } dir
            ? Path.Combine(dir, file) : file;
    }

    public static string Seconds(double time) => time.ToString("0.######", CultureInfo.InvariantCulture);

    public static Process Ffmpeg(params string[] args) =>
        Start("ffmpeg", ["-nostdin", "-v", "error", "-threads", "2", "-filter_threads", "2", .. args]);

    internal static Process Start(string name, string[] args, bool errors = false)
    {
        var info = new ProcessStartInfo(Tool(name))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = errors,
            CreateNoWindow = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException($"Could not launch {name}");
    }

    public static void Stop(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) when (p.HasExited) { }
        p.WaitForExit();
    }

    // A MIDI backing can be split over several synchronized audio files.
    // These are audio inputs only, independent of any playable instruments.
    public static string[] Stems(Song song)
    {
        if (!song.File.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) return [];
        return Directory.GetFiles(Path.GetDirectoryName(song.File)!)
            .Where(file => file != song.Audio && System.Text.RegularExpressions.Regex.IsMatch(
                Path.GetFileName(file), @"^(drums|rhythm|bass|keys|guitar|song)(_\d+)?\.(ogg|mp3|wav|flac)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToArray();
    }

    static readonly Regex Alternate = new(
        @"[ ._\-(\[]*(?:off[ _-]?vocals?|instrumental|karaoke|no[ _-]?vocals?)[)\]]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsAlternate(string audio) => Alternate.IsMatch(Path.GetFileNameWithoutExtension(audio));

    static string? OriginalRecording(string chart)
    {
        if (!chart.EndsWith(".off-vocal.txt", StringComparison.OrdinalIgnoreCase)) return null;
        string original = chart[..^".off-vocal.txt".Length] + ".txt";
        if (!File.Exists(original)) return null;

        // A missing or damaged companion must not prevent this chart playing.
        try { return Charts.Read(original).Song.Audio; }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Skipping companion chart {original}: {error.Message}");
            return null;
        }
    }

    public static IEnumerable<string> Mixes(Song song)
    {
        yield return song.Audio;
        if (song.Instrumental != null) yield return song.Instrumental;

        // A generated chart may reuse an instrumental with a completely
        // different name. Its sibling chart identifies the original exactly.
        if (OriginalRecording(song.File) is { } original) yield return original;

        string stem = Path.GetFileNameWithoutExtension(song.Audio);
        string originalStem = Alternate.Replace(stem, "");
        bool reverse = stem != originalStem;
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(song.Audio)!).Order())
        {
            if (Path.GetExtension(file).ToLowerInvariant() is not
                (".mp3" or ".ogg" or ".oga" or ".flac" or ".wav" or ".m4a" or ".opus" or ".aac" or ".mp4" or ".webm")) continue;

            string name = Path.GetFileNameWithoutExtension(file);
            if (IsAlternate(file) || (reverse && name.Equals(originalStem, StringComparison.OrdinalIgnoreCase)))
                yield return file;
        }
    }
}
