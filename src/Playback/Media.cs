using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Karaoke;

// The FFmpeg processes own all codec state. Pass arguments individually so
// filenames need neither shell escaping nor platform-specific quoting.
internal static class Media
{
    internal record Info(double Duration, int Width, int Height);
    static readonly ConcurrentDictionary<(string, long), Info> Cache = new();

    public static double Duration(Song song) =>
        song.End > 0 ? song.End : Probe(song.Audio).Duration;

    public static Info Probe(string file) => Cache.GetOrAdd((file, File.GetLastWriteTimeUtc(file).Ticks), _ =>
    {
        using var probe = Start("ffprobe", ["-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=width,height:format=duration", "-of", "json", file]);
        var output = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        if (probe.ExitCode != 0) throw new InvalidDataException($"Cannot read {file}");
        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        var streams = root.GetProperty("streams");
        var length = root.GetProperty("format").TryGetProperty("duration", out var d) ? Charts.Number(d.GetString()) : 0;
        return streams.GetArrayLength() > 0
            ? new(length, streams[0].GetProperty("width").GetInt32(), streams[0].GetProperty("height").GetInt32())
            : new Info(length, 0, 0);
    });

    public static string Seconds(double time) => time.ToString("0.######", CultureInfo.InvariantCulture);

    public static Process Ffmpeg(params string[] args) =>
        Start("ffmpeg", ["-nostdin", "-v", "error", "-threads", "2", "-filter_threads", "2", .. args]);

    internal static Process Start(string name, string[] args, bool errors = false)
    {
        var local = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? name + ".exe" : name);
        var info = new ProcessStartInfo(File.Exists(local) ? local : name)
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
