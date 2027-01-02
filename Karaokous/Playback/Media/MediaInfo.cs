using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Karaokous;

/// <summary>Playback metadata with embedded covers kept separate from playable video.</summary>
/// <param name="Duration">Audio length in seconds, falling back to the container or video stream.</param>
/// <param name="Width">Source width in pixels, or zero for audio only.</param>
/// <param name="Height">Source height in pixels, or zero for audio only.</param>
internal sealed record MediaInfo(double Duration, int Width, int Height)
{
    /// <summary>Whether the recording has an audio stream.</summary>
    public bool HasAudio { get; init; }

    /// <summary>Index of the first attached image stream, or null if absent.</summary>
    public int? CoverStream { get; init; }

    static readonly ConcurrentDictionary<(string, long), MediaInfo> Cache = new();

    /// <summary>Scheduling uses the entire recording, independent of chart start and end markers.</summary>
    /// <param name="song">Selected song and its media paths.</param>
    /// <returns>Full duration in seconds from the recording or its catalog entry before download.</returns>
    public static double DurationOf(Song song) =>
        !song.Available ? song.Duration : Probe(song.Audio).Duration;

    /// <summary>Reads dimensions and timing once per file revision.</summary>
    /// <param name="file">Path to the recording or video. Its last write time identifies the cached revision.</param>
    public static MediaInfo Probe(string file) =>
        Cache.GetOrAdd((file, File.GetLastWriteTimeUtc(file).Ticks), _ => Read(file));

    /// <summary>
    /// Reads stream dimensions, timing and the index of the first attached picture.
    /// </summary>
    /// <param name="file">Local media path for the probe.</param>
    /// <returns>Measured duration, video dimensions and stream information.</returns>
    static MediaInfo Read(string file)
    {
        // Metadata can contain repeated keys (e.g. DATE). Only ask for
        // stream fields and skip arbitrary tags.
        using var probe = MediaTools.Start("ffprobe", ["-v", "error", "-show_entries",
            "format=duration:stream=index,codec_type,width,height,duration:stream_disposition=attached_pic,timed_thumbnails,still_image",
            "-of", "json", file]);
        var output = probe.StandardOutput.ReadToEnd();

        probe.WaitForExit();

        if (probe.ExitCode != 0)
            throw new InvalidDataException($"Cannot read {file}");

        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        double duration = 0, videoDuration = 0;
        bool hasAudio = false;
        int width = 0, height = 0;
        int? coverStream = null;

        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            if (!stream.TryGetProperty("codec_type", out var codec))
                continue;

            string? type = codec.GetString();
            hasAudio |= type == "audio";
            if (type == "audio" && duration == 0)
                duration = ReadDuration(stream);
            if (type != "video")
                continue;

            if (stream.TryGetProperty("disposition", out var flags) &&
                flags.EnumerateObject().Any(flag => flag.Value.GetInt32() != 0))
            {
                if (flags.TryGetProperty("attached_pic", out var cover) && cover.GetInt32() != 0)
                    coverStream ??= stream.GetProperty("index").GetInt32();
                continue;
            }
            if (width > 0)
                continue;

            width = stream.GetProperty("width").GetInt32();
            height = stream.GetProperty("height").GetInt32();
            videoDuration = ReadDuration(stream);
        }

        if (duration == 0)
            duration = ReadDuration(root.GetProperty("format"));

        return new(duration > 0 ? duration : videoDuration, width, height)
        {
            HasAudio = hasAudio,
            CoverStream = coverStream
        };
    }

    /// <summary>
    /// Parses an invariant duration in seconds, treating absent or unspecified values as zero.
    /// </summary>
    static double ReadDuration(JsonElement metadata) =>
        metadata.TryGetProperty("duration", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var seconds) &&
        double.IsFinite(seconds) && seconds > 0 ? seconds : 0;
}
