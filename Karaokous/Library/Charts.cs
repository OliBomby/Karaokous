using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>
/// Reads supported chart formats and resolves the recording, artwork and optional companion
/// files.
/// </summary>
internal static class Charts
{
    static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Loads a chart and its catalog entry from one song file.</summary>
    /// <param name="file">Path to a chart or Mugen manifest.</param>
    /// <param name="selected">Already resolved catalog metadata for playback, when available.</param>
    /// <returns>The catalog entry and the complete chart, including vocal parts and section markers.</returns>
    public static (Song Song, Chart Chart) Read(string file, Song? selected = null)
    {
        file = Path.GetFullPath(file);

        if (IsManifest(file))
            return Mugen.Read(file, selected);
        if (file.EndsWith(".kfn", StringComparison.OrdinalIgnoreCase))
            return KaraFun.Read(file);

        var folder = Path.GetDirectoryName(file)!;
        var files = Directory.GetFiles(folder).Order().ToArray();
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var text = ReadText(file);

        string extension = Path.GetExtension(file).ToLowerInvariant();
        bool standalone = extension is ".ass" or ".ssa" or ".ttml" or ".lrc" or ".kbp";
        bool subtitleMix = standalone && IsOffVocal(file);
        if (standalone)
            TimedLyrics.DefaultTags(file, tags);
        if (standalone && !subtitleMix)
        {
            var recording = Recording(file, files);
            tags["AUDIO"] = Path.GetFileName(recording);
            if (IsVideo(recording))
                tags["VIDEO"] = tags["AUDIO"];
        }

        Chart chart = extension switch
        {
            ".ass" or ".ssa" => Ass.Read(text, tags, folder),
            ".ttml" => Ttml.Read(text, tags),
            ".lrc" => Lrc.Read(text, tags, Duration(Path.Combine(folder, tags["AUDIO"]))),
            ".kbp" => KaraokeBuilder.Read(text, tags),
            ".xml" => SingStar.Read(text, tags),
            ".ini" => Midi.Read(text, files, tags),
            _ => UltraStar.Read(text, tags)
        };

        if (chart.Parts.Length == 0)
            throw new InvalidDataException("No vocal lines");

        if (subtitleMix)
            ResolveSubtitleMix(file, files, tags);

        var song = ReadSong(file, folder, files, tags, chart.Parts.Length);

        if (standalone && !tags.ContainsKey("VIDEO"))
            song = song with { Video = null };

        return (song, chart);
    }

    /// <summary>Recognizes Mugen chart identities including derived mixes.</summary>
    /// <param name="file">Filename or path to classify.</param>
    /// <returns>True for a manifest, bundle or manifest-backed mix.</returns>
    public static bool IsManifest(string file) => Mugen.ManifestPath(file).EndsWith(".kara.json", StringComparison.OrdinalIgnoreCase)
        || IsBundle(file);

    /// <summary>Checks for a standalone Mugen bundle.</summary>
    /// <param name="file">Filename or path to classify.</param>
    /// <returns>True for the .karabundle.json suffix.</returns>
    public static bool IsBundle(string file) => file.EndsWith(".karabundle.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>Recognizes generated companion charts.</summary>
    /// <param name="file">Filename or path to classify.</param>
    /// <returns>True for an off-vocal text, ASS or SSA chart.</returns>
    public static bool IsOffVocal(string file) =>
        file.EndsWith(".off-vocal.txt", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".off-vocal.ass", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".off-vocal.ssa", StringComparison.OrdinalIgnoreCase);

    /// <summary>Classifies video files by their extension.</summary>
    /// <param name="file">Filename or path to classify.</param>
    /// <returns>True for a supported video extension.</returns>
    public static bool IsVideo(string file) => Path.GetExtension(file).ToLowerInvariant() is
        ".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" or ".wmv" or ".ogv" or ".mpg" or ".mpeg";

    /// <summary>Classifies candidate media files by extension.</summary>
    /// <param name="file">Filename or path to classify.</param>
    /// <returns>True for a supported audio or video extension.</returns>
    public static bool IsRecording(string file) => IsVideo(file) || Path.GetExtension(file).ToLowerInvariant() is
        ".ogg" or ".oga" or ".mp3" or ".opus" or ".m4a" or ".wav" or ".aac" or ".flac" or ".mka";

    /// <summary>Restricts media references to the chart's own folder.</summary>
    /// <param name="files">Files beside the chart.</param>
    /// <param name="name">Referenced filename.</param>
    /// <returns>Matching path, or null if the name is absent.</returns>
    static string? Sibling(string[] files, string name) => files.FirstOrDefault(path =>
        Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks the alternate recording and records its audio and optional video filenames.</summary>
    /// <param name="chart">Off-vocal subtitle path.</param>
    /// <param name="files">Files beside the chart.</param>
    /// <param name="tags">Editor references updated with resolved media names.</param>
    static void ResolveSubtitleMix(string chart, string[] files, Dictionary<string, string> tags)
    {
        // Hand-authored editions may rely on a matching filename. Never fall
        // back to the original vocal recording if the requested mix disappears.
        string? mix = tags.TryGetValue("Audio File", out string? audio) ? Sibling(files, audio) : Recording(chart, files);
        if (mix == null || !IsRecording(mix) || !AudioTracks.IsAlternate(mix))
            throw new InvalidDataException("Missing off-vocal recording");

        tags["AUDIO"] = Path.GetFileName(mix);
        string? video = tags.TryGetValue("Video File", out string? movie) ? Sibling(files, movie) : mix;
        if (video != null && IsVideo(video))
            tags["VIDEO"] = Path.GetFileName(video);
    }

    /// <summary>Prefers media with the same stem as the subtitle.</summary>
    /// <param name="chart">Subtitle path.</param>
    /// <param name="files">Files beside the chart.</param>
    /// <returns>Matching recording or the only original in the folder.</returns>
    static string Recording(string chart, string[] files)
    {
        string stem = Path.GetFileNameWithoutExtension(chart);
        var media = files.Where(IsRecording).ToArray();
        var match = media.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m)
            .Equals(stem, StringComparison.OrdinalIgnoreCase));
        if (match != null)
            return match;

        var originals = media.Where(m => !AudioTracks.IsAlternate(m)).ToArray();
        return originals.Length == 1 ? originals[0] :
            throw new InvalidDataException("Name the subtitle after its recording");
    }

    /// <summary>Probes a recording for the end of the last lyric.</summary>
    /// <param name="recording">Local recording path.</param>
    /// <returns>Duration in seconds, or zero for invalid media.</returns>
    static double Duration(string recording)
    {
        try
        {
            return MediaInfo.Probe(recording).Duration;
        }
        catch (InvalidDataException)
        {
            return 0;
        }
    }

    /// <summary>Combines the chart header with files discovered beside the chart.</summary>
    /// <param name="file">Path to the chart.</param>
    /// <param name="folder">Directory containing the chart.</param>
    /// <param name="files">Files beside the chart.</param>
    /// <param name="tags">Parsed header fields.</param>
    /// <param name="voices">Number of vocal parts.</param>
    /// <returns>Catalog metadata with resolved media and companion paths.</returns>
    static Song ReadSong(string file, string folder, string[] files, Dictionary<string, string> tags, int voices)
    {
        string Tag(string name) => tags.GetValueOrDefault(name, "");

        string? Find(string key, string pattern = "") => Resolve(folder, files, Tag(key), pattern);

        // UltraStar always stores END in milliseconds. Version 2 moved the other
        // time offsets from seconds to milliseconds as well.
        bool ultraStar = file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
        bool milliseconds = ultraStar && Tag("VERSION").StartsWith("2.", StringComparison.Ordinal);
        double Offset(string key) => Number(Tag(key)) / (milliseconds ? 1000 : 1);

        // Do not accidentally pick a vocal stem or an exported mix as the main track.
        const string mainTrack = @"^(?!.*(off-vocal|vocals|instrumental)).*\.(ogg|oga|mp3|wav|flac|m4a|opus|aac|mp4|webm)$";
        bool songIni = file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);
        bool offVocal = IsOffVocal(file);
        string audio = Find("AUDIO", songIni ? @"^song\.(ogg|mp3|wav|flac)$" : "")
            ?? Find("MP3", mainTrack)
            ?? Find("INSTRUMENTAL", @"\.(ogg|mp3|wav|flac|m4a|opus|mp4)$")
            ?? throw new InvalidDataException("Missing audio");

        return new Song(file, tags["ARTIST"], tags["TITLE"], audio)
        {
            Id = ChartId(file),
            Voices = voices,
            Edition = Tag("EDITION"),
            Genre = Tag("GENRE"),
            Language = Tag("LANGUAGE"),
            Creator = Tag("CREATOR"),
            ProvidedBy = Tag("PROVIDEDBY"),
            Comment = Tag("COMMENT"),
            Year = Tag("YEAR"),
            Cover = Find("COVER", @"(cover|album|folder|jacket).*\.(jpe?g|png|webp)$"),
            Background = Find("BACKGROUND", @"(background|bg).*\.(png|jpe?g|webp|svg)$"),
            Video = Find("VIDEO", @"\.(mp4|mkv|mov|avi|mpe?g|webm|ogv|wmv)$"),
            Instrumental = Find("INSTRUMENTAL", @"^instrumental\.(ogg|mp3|wav|flac)$"),
            Vocals = offVocal ? null : Find("VOCALS", @"^vocals\.(ogg|mp3|wav|flac)$"),
            Bpm = Number(Tag("BPM")),
            VideoGap = Offset("VIDEOGAP"),
            Preview = Offset("PREVIEWSTART"),
            Start = Offset("START"),
            End = Number(Tag("END")) / (ultraStar ? 1000 : 1)
        };
    }

    /// <summary>Checks an explicit chart path before trying a case-insensitive or conventional filename.</summary>
    static string? Resolve(string folder, string[] files, string requested, string pattern)
    {
        // Prefer a file named in the chart. Some libraries were created on
        // case-insensitive systems and need a second pass over the folder.
        string name = requested.Replace('\\', '/');

        if (name != "" && !Path.IsPathRooted(name))
        {
            string path = Path.GetFullPath(name, folder);
            string root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;

            // Use the directory's spelling even when File.Exists accepts the chart's
            // casing. Mix discovery compares these paths with directory entries.
            if (files.Contains(path))
                return path;

            var match = files.FirstOrDefault(candidate => candidate.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                return match;

            // The directory listing only covers siblings. Charts can also name subfolders.
            if (path.StartsWith(root, StringComparison.Ordinal) && File.Exists(path))
                return path;
        }

        if (pattern.Length == 0)
            return null;

        return files.FirstOrDefault(candidate =>
            Regex.IsMatch(Path.GetFileName(candidate), pattern, RegexOptions.IgnoreCase));
    }

    /// <summary>
    /// Builds a stable identifier small enough for a JavaScript client to represent exactly.
    /// </summary>
    /// <param name="file">Chart path or generated mix key.</param>
    /// <returns>Numeric identity used for the same file key across scans.</returns>
    internal static long ChartId(string file)
    {
        // Translations and alternate mixes can share metadata. Use the complete
        // path and keep the result within JavaScript's exact integer range.
        var hash = SHA256.HashData(Utf8.GetBytes(file));
        return BitConverter.ToInt64(hash) & ((1L << 53) - 1);
    }

    /// <summary>Decodes chart text with a fallback for older song files.</summary>
    internal static string ReadText(string file)
    {
        if (new FileInfo(file).Length > 16_000_000)
            throw new InvalidDataException("Chart too large");

        try
        {
            return File.ReadAllText(file, Utf8);
        }
        catch (DecoderFallbackException)
        {
            var encoding = File.ReadLines(file).Take(40)
                .FirstOrDefault(s => s.StartsWith("#ENCODING:", StringComparison.OrdinalIgnoreCase));
            return File.ReadAllText(file, Encoding.GetEncoding(encoding?[10..].Trim() ?? "windows-1252"));
        }
    }

    /// <summary>Parses numeric chart fields, accepting decimal commas as well as decimal points.</summary>
    /// <param name="text">Numeric chart field.</param>
    /// <returns>Finite numeric value, or zero for an empty or whitespace-only field.</returns>
    internal static double Number(ReadOnlySpan<char> text)
    {
        if (text.IsWhiteSpace())
            return 0;

        if (text.Contains(','))
            text = text.ToString().Replace(',', '.');
        var n = double.Parse(text, CultureInfo.InvariantCulture);

        return double.IsFinite(n) ? n : throw new InvalidDataException("Invalid time");
    }
}
