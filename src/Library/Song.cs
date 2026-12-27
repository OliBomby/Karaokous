using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Karaoke;

// Seconds are relative to the backing track. The user's adjustment is applied
// at display time, so moving a lyric never edits the chart.
internal sealed record Syllable(double Start, double End, string Text, double Pitch = 0);
internal sealed record Phrase(Syllable[] Notes)
{
    public double Start => Notes[0].Start;
    public double End => Notes[^1].End;
}

internal sealed record Part(string Name, Phrase[] Lines);
internal sealed record Chart(Part[] Parts, double[] Sections);

internal sealed record Song(string File, string Artist, string Title, string Audio)
{
    public string Edition { get; init; } = "";
    public string Language { get; init; } = "";
    public string Genre { get; init; } = "";
    public string Creator { get; init; } = "";
    public string ProvidedBy { get; init; } = "";
    public string Comment { get; init; } = "";
    public string Year { get; init; } = "";
    public string? Cover { get; init; }
    public string? Background { get; init; }
    public string? Video { get; init; }
    public string? Vocals { get; init; }
    public string? Instrumental { get; init; }
    public double VideoGap { get; init; }
    public double Start { get; init; }
    public double End { get; init; }
    public double Preview { get; init; }
    public int Voices { get; init; }
    public long Id { get; init; }

    [JsonIgnore] public string Caption => $"{Artist} - {Title}";

    public bool Matches(string query)
    {
        if (query.Length == 0) return true;

        var text = $"{Artist}\n{Title}\n{Genre}\n{Edition}\n{Language}\n{File}";
        return CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth) >= 0;
    }
}

internal static class Charts
{
    static readonly UTF8Encoding Utf8 = new(false, true);

    public static (Song Song, Chart Chart) Read(string file)
    {
        file = Path.GetFullPath(file);
        var folder = Path.GetDirectoryName(file)!;
        var files = Directory.GetFiles(folder).Order().ToArray();
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var text = ReadText(file);

        Chart chart = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".xml" => SingStar.Read(text, tags),
            ".ini" => Midi.Read(text, files, tags),
            _ => UltraStar.Read(text, tags)
        };

        if (chart.Parts.Length == 0) throw new InvalidDataException("No vocal lines");

        string Tag(string name) => tags.GetValueOrDefault(name, "");
        string? Find(string key, string pattern = "")
        {
            var name = Tag(key).Replace('\\', '/');
            if (name != "" && !Path.IsPathRooted(name))
            {
                var path = Path.GetFullPath(name, folder);
                if (path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar,
                        StringComparison.Ordinal) && File.Exists(path)) return path;
                var match = files.FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            return pattern.Length == 0 ? null : files.FirstOrDefault(f =>
                System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), pattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        }

        var backing = file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
            ? Find("AUDIO", @"^song\.(ogg|mp3|wav|flac)$") : Find("AUDIO");
        string audio = backing ?? Find("MP3", @"^(?!.*(off-vocal|vocals|instrumental)).*\.(ogg|oga|mp3|wav|flac|m4a|opus|aac|mp4|webm)$")
            ?? Find("INSTRUMENTAL", @"\.(ogg|mp3|wav|flac|m4a|opus|mp4)$")
            ?? throw new InvalidDataException("Missing audio");

        // Identify the chart by path. Translations and
        // alternate mixes often have identical metadata in the same folder.
        // Keep the identifier exactly representable in the JavaScript client.
        var hash = System.Security.Cryptography.SHA256.HashData(Utf8.GetBytes(file));
        long id = BitConverter.ToInt64(hash) & ((1L << 53) - 1);
        var song = new Song(file, tags["ARTIST"], tags["TITLE"], audio)
        {
            Id = id,
            Voices = chart.Parts.Length,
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
            Vocals = file.EndsWith(".off-vocal.txt", StringComparison.OrdinalIgnoreCase) ? null : Find("VOCALS", @"^vocals\.(ogg|mp3|wav|flac)$"),
            VideoGap = Number(Tag("VIDEOGAP")),
            Preview = Number(Tag("PREVIEWSTART")),
            Start = Number(Tag("START")),
            End = Number(Tag("END"))
        };
        return (song, chart);
    }

    internal static string ReadText(string file)
    {
        if (new FileInfo(file).Length > 16_000_000) throw new InvalidDataException("Chart too large");
        try { return File.ReadAllText(file, Utf8); }
        catch (DecoderFallbackException)
        {
            var encoding = File.ReadLines(file).Take(40)
                .FirstOrDefault(s => s.StartsWith("#ENCODING:", StringComparison.OrdinalIgnoreCase));
            return File.ReadAllText(file, Encoding.GetEncoding(encoding?[10..].Trim() ?? "windows-1252"));
        }
    }

    internal static double Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var n = double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);
        return double.IsFinite(n) ? n : throw new InvalidDataException("Invalid time");
    }
}
