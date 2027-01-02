using System.Collections.Concurrent;
using System.Text.Json;

namespace Karaokous;

/// <summary>Reads v4 manifests. The manifest is the stable chart identity, even with separate media roots.</summary>
internal static class Mugen
{
    // Keep an independent library key for queues, favorites and guest requests.
    // The catalog archive can be replaced at any time, so both versions read
    // the same real manifest and subtitles.
    const string MixSuffix = ".off-vocal";

    public static string ManifestPath(string key) =>
        key.EndsWith(".kara.json" + MixSuffix, StringComparison.OrdinalIgnoreCase)
            ? key[..^MixSuffix.Length] : key;

    public static Song OffVocal(Song original)
    {
        string key = original.File + MixSuffix;
        return original with
        {
            File = key,
            Id = Charts.ChartId(key),
            Title = original.Title + " (Off-vocal)",
            Audio = AudioTracks.OffVocalPath(original.Audio),
            OriginalAudio = original.Audio
        };
    }

    static string Root(string file)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(file)!);
        return folder.Name.ToLowerInvariant() is "karaokes" or "karas" ? folder.Parent!.FullName : folder.FullName;
    }

    static JsonElement Default(JsonElement choices) =>
        choices.EnumerateArray().FirstOrDefault(e => e.TryGetProperty("default", out var flag) &&
            flag.ValueKind == JsonValueKind.True) is { ValueKind: JsonValueKind.Object } item ? item : choices[0];

    static string Name(JsonElement item, string key = "filename")
    {
        string name = item.GetProperty(key).GetString()!;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new InvalidDataException("Invalid Mugen filename");
        return name;
    }

    static string Field(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value.ToString() : "";

    static string First(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    // Standalone bundles often ship without the tag files. Use the identifying
    // prefix only when the rest of the filename matches the manifest title.
    static string BundleLabel(string file, string title)
    {
        string name = Path.GetFileName(file);
        string suffix = " - " + title + ".karabundle.json";
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : "";
    }

    static string? Media(string root, string name, string? external)
    {
        var folder = new DirectoryInfo(root);
        string parent = folder.Name.Equals("json", StringComparison.OrdinalIgnoreCase) ? folder.Parent!.FullName : root;
        string[] candidates = [Path.Combine(parent, "medias", name), Path.Combine(root, "medias", name), Path.Combine(root, name)];
        return candidates.FirstOrDefault(File.Exists) ?? (external == null ? null : Path.Combine(external, name));
    }

    public static (Song, Chart) Read(string key, Song? selected = null)
    {
        string file = ManifestPath(key);
        var (song, lyrics) = Resolve(file, null, null, selected);
        if (key != file)
        {
            song = selected ?? OffVocal(song);
            if (!File.Exists(song.Audio))
                throw new InvalidDataException("The generated off-vocal mix is no longer cached");
        }
        var chart = Ass.Read(Charts.ReadText(lyrics), new(StringComparer.OrdinalIgnoreCase), Root(file));
        if (chart.Parts.Length == 0)
            throw new InvalidDataException("No Mugen vocal lines");
        return (song with { Voices = chart.Parts.Length }, chart);
    }

    static (Song Song, string Lyrics) Resolve(string file, Tags? tags, Repository? repository, Song? selected = null)
    {
        using var doc = JsonDocument.Parse(Charts.ReadText(file));
        var manifest = doc.RootElement;
        var data = manifest.GetProperty("data");
        var media = Default(manifest.GetProperty("medias"));
        string recording = Name(media);
        string subtitle = Name(Default(media.GetProperty("lyrics")));
        if (!Charts.IsRecording(recording) || !subtitle.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsupported Mugen media or lyrics");

        string root = Root(file);
        string folder = Path.GetDirectoryName(file)!;
        string lyrics = Path.Combine(root, "lyrics", subtitle);
        if (!File.Exists(lyrics))
            lyrics = Path.Combine(folder, subtitle);
        // A downloaded bundle can keep the UUID in its manifest while exporting
        // the ASS under the human-readable song name beside the JSON.
        if (!File.Exists(lyrics) && Charts.IsBundle(file) && data.TryGetProperty("songname", out _))
            lyrics = Path.Combine(folder, Name(data, "songname") + ".ass");
        if (!File.Exists(lyrics))
            throw new InvalidDataException("Missing Mugen subtitle");

        string audio = Media(root, recording, repository?.MediaFolder) ??
            throw new InvalidDataException("Missing Mugen media");
        Guid? id = Guid.TryParse(Field(data, "kid"), out var kid) && kid != Guid.Empty ? kid : null;
        // Playback already has the metadata from the scan. Verify the manifest
        // still describes the prepared recording without indexing its tags again.
        if (selected != null)
        {
            if (selected.MugenId != id || selected.SourceMedia != audio)
                throw new InvalidDataException("The selected recording changed. Refresh the library and try again.");
            return (selected, lyrics);
        }

        tags ??= new Tags(root);
        data.TryGetProperty("titles", out var titles);
        data.TryGetProperty("tags", out var groups);
        string Label(string type) => groups.ValueKind == JsonValueKind.Object && groups.TryGetProperty(type, out var ids)
            ? string.Join(", ", ids.EnumerateArray().Select(id => tags.Label(id.GetString()!)).Where(t => t != "")) : "";

        string title = First(Field(titles, Field(data, "titles_default_language")), Field(titles, "eng"),
            titles.ValueKind == JsonValueKind.Object ? titles.EnumerateObject().FirstOrDefault().Value.ToString() : "",
            Field(data, "title"), Field(data, "songname"), Path.GetFileNameWithoutExtension(file));
        var artist = First(Label("singers"), Label("singergroups"), Label("series"),
            Charts.IsBundle(file) ? BundleLabel(file, title) : "", "Unknown artist");
        var song = new Song(file, artist, title, audio)
        {
            Id = Charts.ChartId(file),
            MugenId = id,
            Repository = repository?.Id,
            Video = Charts.IsVideo(recording) ? audio : null,
            Duration = Charts.Number(Field(media, "duration")),
            Year = Field(data, "year"),
            Language = Label("langs"),
            Creator = Label("authors"),
            Genre = Label("genres"),
            Edition = Label("series"),
            Collection = Label("collections"),
            ProvidedBy = Field(data, "repository"),
            Voices = 1
        };
        return (song, lyrics);
    }

    /// <summary>Index tag filenames once per scan and only open tags referenced by a chart.</summary>
    sealed class Tags(string root)
    {
        readonly ConcurrentDictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        readonly Lazy<ILookup<string, string>> paths = new(() =>
        {
            string folder = Path.Combine(root, "tags");
            var files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.tag.json") : [];
            return files.ToLookup(TagKey, StringComparer.OrdinalIgnoreCase);
        });

        // kara.moe uses Name.12345678.tag.json. Other catalogs use a full UUID, sometimes
        // preceded by a name. The short form is only a hint, as two tags can share a prefix.
        static string TagKey(string path)
        {
            string stem = Path.GetFileName(path)[..^".tag.json".Length];
            if (stem.Length >= 36 && Guid.TryParseExact(stem.AsSpan(^36), "D", out _))
                return stem[^36..];
            return stem[(stem.LastIndexOf('.') + 1)..];
        }

        public string Label(string id) => names.GetOrAdd(id, ResolveName);

        string ResolveName(string id)
        {
            var candidates = paths.Value[id];
            if (Guid.TryParseExact(id, "D", out _))
                candidates = candidates.Concat(paths.Value[id[..8]]);

            foreach (string file in candidates)
            {
                try
                {
                    using var json = JsonDocument.Parse(Charts.ReadText(file));
                    if (!json.RootElement.TryGetProperty("tag", out var tag))
                        continue;
                    string tid = Field(tag, "tid");
                    if (!id.Equals(tid.Length == 0 ? TagKey(file) : tid, StringComparison.OrdinalIgnoreCase))
                        continue;
                    tag.TryGetProperty("i18n", out var translations);
                    return First(Field(translations, "eng"), Field(tag, "name"));
                }
                catch (Exception error) when (error is JsonException or IOException or InvalidOperationException)
                {
                    Console.Error.WriteLine($"Skipping tag {file}: {error.Message}");
                }
            }
            return "";
        }
    }

    internal sealed class Index
    {
        readonly Dictionary<string, Tags> roots;
        readonly Dictionary<string, Repository> connections;

        public Index(string[] manifests, Repository[] repositories)
        {
            connections = repositories.DistinctBy(r => r.Root).ToDictionary(r => Path.GetFullPath(r.Root));
            roots = manifests.Select(Root).Union(connections.Keys).ToDictionary(r => r, r => new Tags(r));
        }

        public bool InLyricsFolder(string path)
        {
            if (!path.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
                return false;

            var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
            return folder.Name == "lyrics" && folder.Parent != null && roots.ContainsKey(folder.Parent.FullName);
        }

        public (Song Song, string Subtitle) Lookup(string path)
        {
            string root = Root(path);
            var connection = connections.GetValueOrDefault(root);
            var (song, lyrics) = Resolve(path, roots[root], connection);
            var chart = Ass.Read(Charts.ReadText(lyrics), new(StringComparer.OrdinalIgnoreCase));
            if (chart.Parts.Length == 0)
                throw new InvalidDataException("No Mugen vocal lines");
            return (song with { Voices = chart.Parts.Length }, lyrics);
        }
    }
}
