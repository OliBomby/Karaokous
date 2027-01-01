using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Finds compatible recordings beside a chart and remembers the listener's selected mix.</summary>
internal sealed class AudioTracks
{
    readonly Song song;
    readonly List<string> mixes = [];
    volatile string selected;

    /// <summary>The recording requested by the UI. Its decoder may still be starting.</summary>
    public string Selected => selected;

    /// <summary>
    /// Starts with the chart recording and discovers alternatives only for a live performance.
    /// </summary>
    public AudioTracks(Song song, AudioMode mode)
    {
        this.song = song;
        selected = song.Audio;
        mixes.Add(selected);

        if (mode == AudioMode.Performance)
            DiscoverMixes();
    }

    /// <summary>Chooses a backing that can be combined with a separate vocal stem when available.</summary>
    /// <param name="mutedVocals">Whether the user wants an instrumental when there is no separate vocal stem.</param>
    public string Backing(bool mutedVocals)
    {
        string requested = selected;

        if (requested != song.Audio || song.Instrumental == null)
            return requested;

        return song.Vocals != null || mutedVocals ? song.Instrumental : requested;
    }

    /// <summary>Includes any newly exported instrumental before advancing to the next recording.</summary>
    /// <returns>The filename or a message for the on-screen notification.</returns>
    public string Cycle()
    {
        DiscoverMixes();

        if (mixes.Count == 1)
            return "No alternate audio found";

        int next = (mixes.IndexOf(selected) + 1) % mixes.Count;
        selected = mixes[next];

        return Path.GetFileName(selected);
    }

    /// <summary>Checks only new candidates and skips tracks with incompatible durations.</summary>
    void DiscoverMixes()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        foreach (var file in Mixes(song).Except(mixes, comparer))
        {
            try
            {
                if (HasMatchingDuration(song.Audio, file))
                    mixes.Add(file);
            }
            catch (InvalidDataException)
            {
                // A broken alternate should not prevent playback of the chart.
            }
        }
    }

    /// <summary>Allows two seconds of padding or encoder delay between versions of a recording.</summary>
    public static bool HasMatchingDuration(string original, string candidate) =>
        Math.Abs(MediaInfo.Probe(candidate).Duration - MediaInfo.Probe(original).Duration) <= 2;

    /// <summary>
    /// Locates synchronized MIDI backing stems, excluding the recording already selected as the
    /// primary input.
    /// </summary>
    public static string[] Stems(Song song)
    {
        if (!song.File.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            return [];

        return Directory.GetFiles(Path.GetDirectoryName(song.File)!)
            .Where(file => file != song.Audio && Regex.IsMatch(
                Path.GetFileName(file), @"^(drums|rhythm|bass|keys|guitar|song)(_\d+)?\.(ogg|mp3|wav|flac)$",
                RegexOptions.IgnoreCase)).ToArray();
    }

    static readonly Regex Alternate = new(
        @"[ ._\-(\[]*(?:off[ _-]?vocals?|instrumental|karaoke|no[ _-]?vocals?)[)\]]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Checks the recording name for a recognized instrumental or off-vocal suffix.</summary>
    public static bool IsAlternate(string audio) => Alternate.IsMatch(Path.GetFileNameWithoutExtension(audio));

    public static string OffVocalPath(string audio) => Path.ChangeExtension(audio, "off-vocal.ogg");

    /// <summary>
    /// Resolves a generated chart's sibling to recover the original recording even if its name
    /// differs.
    /// </summary>
    static string? OriginalRecording(string chart)
    {
        if (!Charts.IsOffVocal(chart))
            return null;

        string extension = Path.GetExtension(chart);
        string suffix = ".off-vocal" + extension;
        string original = chart[..^suffix.Length] + extension;

        if (!File.Exists(original))
            return null;

        // A missing or damaged companion must not prevent this chart playing.
        try
        {
            return Charts.Read(original).Song.Audio;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Skipping companion chart {original}: {error.Message}");
            return null;
        }
    }

    /// <summary>
    /// Enumerates the original, explicit instrumental and neighboring candidate mixes in
    /// selection order.
    /// </summary>
    public static IEnumerable<string> Mixes(Song song)
    {
        yield return song.Audio;

        if (song.OriginalAudio != null)
        {
            yield return song.OriginalAudio;
            yield break;
        }

        if (song.Instrumental != null)
            yield return song.Instrumental;

        // A generated chart may reuse an instrumental with a completely
        // different name. Its sibling chart identifies the original exactly.
        if (OriginalRecording(song.File) is { } original)
            yield return original;

        // A repository can have tens of thousands of unrelated media in the same folder.
        if (Charts.IsManifest(song.File))
        {
            string mix = OffVocalPath(song.Audio);
            if (File.Exists(mix))
                yield return mix;
            yield break;
        }

        string stem = Path.GetFileNameWithoutExtension(song.Audio);
        string originalStem = Alternate.Replace(stem, "");
        bool reverse = stem != originalStem;

        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(song.Audio)!).Order())
        {
            if (Path.GetExtension(file).ToLowerInvariant() is not
                (".mp3" or ".ogg" or ".oga" or ".flac" or ".wav" or ".m4a" or ".opus" or ".aac" or ".mp4" or ".webm"))
                continue;

            string name = Path.GetFileNameWithoutExtension(file);

            if (IsAlternate(file) || (reverse && name.Equals(originalStem, StringComparison.OrdinalIgnoreCase)))
                yield return file;
        }
    }
}
