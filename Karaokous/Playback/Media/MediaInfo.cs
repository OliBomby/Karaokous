using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Karaokous;

/// <summary>Playback metadata for the first video stream, excluding embedded covers and tags.</summary>
/// <param name="Duration">Container duration in seconds, falling back to the video stream.</param>
/// <param name="Width">Source width in pixels, or zero for audio only.</param>
/// <param name="Height">Source height in pixels, or zero for audio only.</param>
internal sealed record MediaInfo(double Duration, int Width, int Height)
{
    static readonly ConcurrentDictionary<(string, long), MediaInfo> Cache = new();


    /// <summary>Uses the chart end in seconds when it overrides the recording length.</summary>
    public static double DurationOf(Song song) =>
        song.End > 0 ? song.End : Probe(song.Audio).Duration;

    /// <summary>Reads dimensions and timing once per file revision.</summary>
    /// <param name="file">Path to the recording or video. Its last write time identifies the cached revision.</param>
    public static MediaInfo Probe(string file) =>
        Cache.GetOrAdd((file, File.GetLastWriteTimeUtc(file).Ticks), _ => Read(file));

    /// <summary>
    /// Reads stream dimensions and timing while ignoring embedded artwork and metadata tags.
    /// </summary>
    static MediaInfo Read(string file)
    {
        // Metadata can contain repeated keys (e.g. DATE). Only ask for
        // playback fields, skipping tags and embedded album covers entirely.
        using var probe = MediaTools.Start("ffprobe", ["-v", "error", "-select_streams", "V:0",
            "-show_entries", "format=duration:stream=width,height,duration", "-of", "json", file]);
        var output = probe.StandardOutput.ReadToEnd();

        probe.WaitForExit();

        if (probe.ExitCode != 0)
            throw new InvalidDataException($"Cannot read {file}");

        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        var streams = root.GetProperty("streams");
        double duration = ReadDuration(root.GetProperty("format"));

        if (streams.GetArrayLength() == 0)
            return new(duration, 0, 0);

        var video = streams[0];

        if (duration == 0)
            duration = ReadDuration(video);

        return new(duration, video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32());
    }

    /// <summary>
    /// Parses an invariant duration in seconds, treating absent or unspecified values as zero.
    /// </summary>
    static double ReadDuration(JsonElement metadata) =>
        metadata.TryGetProperty("duration", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;
}
