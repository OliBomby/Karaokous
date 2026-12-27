using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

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
            // Prefer a file named in the chart. Some libraries were created on
            // case-insensitive systems and need a second pass over the folder.
            string name = Tag(key).Replace('\\', '/');
            if (name != "" && !Path.IsPathRooted(name))
            {
                string path = Path.GetFullPath(name, folder);
                string root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
                if (path.StartsWith(root, StringComparison.Ordinal) && File.Exists(path)) return path;

                var match = files.FirstOrDefault(candidate =>
                    Path.GetFileName(candidate).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            if (pattern.Length == 0) return null;
            return files.FirstOrDefault(candidate =>
                Regex.IsMatch(Path.GetFileName(candidate), pattern, RegexOptions.IgnoreCase));
        }

        // Do not accidentally pick a vocal stem or an exported mix as the main track.
        const string mainTrack = @"^(?!.*(off-vocal|vocals|instrumental)).*\.(ogg|oga|mp3|wav|flac|m4a|opus|aac|mp4|webm)$";
        bool songIni = file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);
        bool offVocal = file.EndsWith(".off-vocal.txt", StringComparison.OrdinalIgnoreCase);
        string audio = Find("AUDIO", songIni ? @"^song\.(ogg|mp3|wav|flac)$" : "")
            ?? Find("MP3", mainTrack)
            ?? Find("INSTRUMENTAL", @"\.(ogg|mp3|wav|flac|m4a|opus|mp4)$")
            ?? throw new InvalidDataException("Missing audio");

        var song = new Song(file, tags["ARTIST"], tags["TITLE"], audio)
        {
            Id = ChartId(file),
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
            Vocals = offVocal ? null : Find("VOCALS", @"^vocals\.(ogg|mp3|wav|flac)$"),
            Bpm = Number(Tag("BPM")),
            VideoGap = Number(Tag("VIDEOGAP")),
            Preview = Number(Tag("PREVIEWSTART")),
            Start = Number(Tag("START")),
            End = Number(Tag("END"))
        };
        return (song, chart);
    }

    static long ChartId(string file)
    {
        // Translations and alternate mixes can share metadata. Use the complete
        // path and keep the result within JavaScript's exact integer range.
        var hash = SHA256.HashData(Utf8.GetBytes(file));
        return BitConverter.ToInt64(hash) & ((1L << 53) - 1);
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
