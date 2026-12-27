using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using FFMpegCore;
using FFMpegCore.Exceptions;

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
        try
        {
            string? folder = Path.GetDirectoryName(Tool("ffprobe"));
            var media = FFProbe.Analyse(file, new FFOptions { BinaryFolder = folder ?? "" });
            var video = media.PrimaryVideoStream;
            return new(media.Duration.TotalSeconds, video?.Width ?? 0, video?.Height ?? 0);
        }
        catch (FFProbeProcessException e) { throw new InvalidDataException($"Cannot read {file}", e); }
    });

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

    public static IEnumerable<string> Mixes(Song song)
    {
        yield return song.Audio;
        if (song.Instrumental != null) yield return song.Instrumental;
        var path = Path.GetDirectoryName(song.Audio)!;
        foreach (var file in Directory.GetFiles(path).Order())
        {
            var name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant().Replace('_', '-').Replace(' ', '-');
            if (Path.GetExtension(file).ToLowerInvariant() is not (".mp3" or ".ogg" or ".flac" or ".wav" or ".m4a" or ".opus")) continue;
            if (new[] { "off-vocal", "instrumental", "karaoke", "no-vocals", "offvocal" }.Any(name.EndsWith))
                yield return file;
        }
    }
}
