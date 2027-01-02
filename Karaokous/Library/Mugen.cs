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

    /// <summary>Removes the synthetic mix suffix before reading a manifest.</summary>
    /// <param name="key">Catalog key for an original or generated mix.</param>
    /// <returns>Physical manifest path or the unchanged key for other files.</returns>
    public static string ManifestPath(string key) =>
        key.EndsWith(".kara.json" + MixSuffix, StringComparison.OrdinalIgnoreCase)
            ? key[..^MixSuffix.Length] : key;

    /// <summary>Creates a distinct queue identity for a generated mix.</summary>
    /// <param name="original">Original catalog entry.</param>
    /// <returns>Song pointing at the mix while retaining the source recording.</returns>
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

    /// <summary>Locates the shared metadata root for a chart.</summary>
    /// <param name="file">Path to the manifest or standalone bundle.</param>
    /// <returns>Parent of the chart directory for standard layouts, otherwise the chart directory.</returns>
    static string Root(string file)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(file)!);
        return folder.Name.ToLowerInvariant() is "karaokes" or "karas" ? folder.Parent!.FullName : folder.FullName;
    }

    /// <summary>Selects the preferred media or lyric entry.</summary>
    /// <param name="choices">Nonempty JSON array of alternatives.</param>
    /// <returns>Marked default or first entry.</returns>
    static JsonElement Default(JsonElement choices) =>
        choices.EnumerateArray().FirstOrDefault(e => e.TryGetProperty("default", out var flag) &&
            flag.ValueKind == JsonValueKind.True) is { ValueKind: JsonValueKind.Object } item ? item : choices[0];

    /// <summary>Validates a manifest filename before combining it with a directory.</summary>
    /// <param name="item">Object containing the filename.</param>
    /// <param name="key">JSON property to read.</param>
    /// <returns>A single filename without directory components.</returns>
    static string Name(JsonElement item, string key = "filename")
    {
        string name = item.GetProperty(key).GetString()!;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new InvalidDataException("Invalid Mugen filename");
        return name;
    }

    /// <summary>Reads an optional manifest field.</summary>
    /// <param name="item">JSON object to inspect.</param>
    /// <param name="key">Property name.</param>
    /// <returns>Field text, or empty when absent.</returns>
    static string Field(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value.ToString() : "";

    /// <summary>Chooses a metadata fallback in priority order.</summary>
    /// <param name="values">Candidate strings.</param>
    /// <returns>First nonblank value or an empty string.</returns>
    static string First(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    /// <summary>Infers a missing artist only from a matching bundle filename.</summary>
    /// <param name="file">Bundle path.</param>
    /// <param name="title">Title from the manifest.</param>
    /// <returns>Prefix before the title, or empty if the filename differs.</returns>
    static string BundleLabel(string file, string title)
    {
        string name = Path.GetFileName(file);
        string suffix = " - " + title + ".karabundle.json";
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : "";
    }

    /// <summary>Checks known media folders before using a repository cache path.</summary>
    /// <param name="root">Repository root containing the chart metadata.</param>
    /// <param name="name">Validated recording filename.</param>
    /// <param name="external">Optional repository media folder.</param>
    /// <returns>Local recording path, expected download path or null if unresolved.</returns>
    static string? Media(string root, string name, string? external)
    {
        var folder = new DirectoryInfo(root);
        string parent = folder.Name.Equals("json", StringComparison.OrdinalIgnoreCase) ? folder.Parent!.FullName : root;
        string[] candidates = [Path.Combine(parent, "medias", name), Path.Combine(root, "medias", name), Path.Combine(root, name)];
        return candidates.FirstOrDefault(File.Exists) ?? (external == null ? null : Path.Combine(external, name));
    }

    /// <summary>Loads the selected recording and subtitle, verifying any cached mix.</summary>
    /// <param name="key">Catalog key for an original or generated mix.</param>
    /// <param name="selected">
    /// Previously selected entry to verify against the current manifest, or null for a fresh read.
    /// </param>
    /// <returns>Resolved song and complete vocal chart.</returns>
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
        var chart = ReadLyrics(Charts.ReadText(lyrics), Root(file));
        return (song with { Voices = chart.Parts.Length }, chart);
    }

    /// <summary>Requires at least one vocal part in a Mugen subtitle.</summary>
    /// <param name="text">ASS subtitle source.</param>
    /// <param name="folder">Optional metadata root for locating fonts.</param>
    /// <returns>Parsed chart with its vocal parts and optional captions.</returns>
    public static Chart ReadLyrics(string text, string? folder = null)
    {
        var chart = Ass.Read(text, new(StringComparer.OrdinalIgnoreCase), folder);
        return chart.Parts.Length > 0 ? chart : throw new InvalidDataException("No Mugen vocal lines");
    }

    /// <summary>Resolves manifest metadata and checks the selected recording before playback.</summary>
    /// <param name="file">Path to the manifest or standalone bundle.</param>
    /// <param name="tags">Optional shared tag lookup for the scan.</param>
    /// <param name="repository">Connected source, or null for a local file.</param>
    /// <param name="selected">
    /// Previously selected entry to verify against the current manifest, or null for a fresh read.
    /// </param>
    /// <returns>Catalog entry and local subtitle path.</returns>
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
        string title = First(Field(titles, Field(data, "titles_default_language")), Field(titles, "eng"),
            titles.ValueKind == JsonValueKind.Object ? titles.EnumerateObject().FirstOrDefault().Value.ToString() : "",
            Field(data, "title"), Field(data, "songname"), Path.GetFileNameWithoutExtension(file));
        var artist = First(tags.Labels(groups, "singers"), tags.Labels(groups, "singergroups"), tags.Labels(groups, "series"),
            Charts.IsBundle(file) ? BundleLabel(file, title) : "", "Unknown artist");
        var song = new Song(file, artist, title, audio)
        {
            Id = Charts.ChartId(file),
            MugenId = id,
            Repository = repository?.Id,
            Video = Charts.IsVideo(recording) ? audio : null,
            Duration = Charts.Number(Field(media, "duration")),
            Year = Field(data, "year"),
            Language = tags.Labels(groups, "langs"),
            Creator = tags.Labels(groups, "authors"),
            Genre = tags.Labels(groups, "genres"),
            Edition = tags.Labels(groups, "series"),
            Collection = tags.Labels(groups, "collections"),
            ProvidedBy = Field(data, "repository")
        };
        return (song, lyrics);
    }

    /// <summary>Index tag filenames once per scan and only open tags referenced by a chart.</summary>
    /// <param name="root">Repository root containing the chart metadata.</param>
    sealed class Tags(string root)
    {
        readonly ConcurrentDictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        readonly Lazy<ILookup<string, string>> paths = new(() =>
        {
            string folder = Path.Combine(root, "tags");
            var files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.tag.json") : [];
            return files.ToLookup(TagKey, StringComparer.OrdinalIgnoreCase);
        });

        /// <summary>Extracts the identifier suffix from a tag filename.</summary>
        /// <remarks>
        /// kara.moe uses Name.12345678.tag.json. Other catalogs use a full UUID, sometimes
        /// preceded by a name. The short form is only a hint, as two tags can share a prefix.
        /// </remarks>
        /// <param name="path">Path to a tag JSON file.</param>
        /// <returns>Full UUID or final identifier segment.</returns>
        static string TagKey(string path)
        {
            string stem = Path.GetFileName(path)[..^".tag.json".Length];
            if (stem.Length >= 36 && Guid.TryParseExact(stem.AsSpan(^36), "D", out _))
                return stem[^36..];
            return stem[(stem.LastIndexOf('.') + 1)..];
        }

        /// <summary>Expands a manifest tag group into display names.</summary>
        /// <param name="groups">Tag groups from the manifest.</param>
        /// <param name="type">Group name to expand.</param>
        /// <returns>Comma-separated known labels, or empty for a missing group.</returns>
        public string Labels(JsonElement groups, string type)
        {
            if (groups.ValueKind != JsonValueKind.Object || !groups.TryGetProperty(type, out var ids))
                return "";

            var labels = ids.EnumerateArray().Select(id => Label(id.GetString()!));
            return string.Join(", ", labels.Where(label => label.Length > 0));
        }

        /// <summary>Caches tag names across charts in the same repository.</summary>
        /// <param name="id">Tag identifier from the manifest.</param>
        /// <returns>Resolved name or an empty string for an unknown tag.</returns>
        public string Label(string id) => names.GetOrAdd(id, ResolveName);

        /// <summary>Verifies candidate tag files against the requested identifier.</summary>
        /// <param name="id">Tag identifier from the manifest.</param>
        /// <returns>English or default name, or empty if no tag matches.</returns>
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

    /// <summary>Shares repository connections and tag caches across one library scan.</summary>
    internal sealed class Index
    {
        readonly Dictionary<string, Tags> roots;
        readonly Dictionary<string, Repository> connections;

        /// <summary>Indexes the available roots before charts are read in parallel.</summary>
        /// <param name="manifests">Local manifest paths.</param>
        /// <param name="repositories">Enabled repository connections.</param>
        public Index(string[] manifests, Repository[] repositories)
        {
            connections = repositories.DistinctBy(r => r.Root).ToDictionary(r => Path.GetFullPath(r.Root));
            roots = manifests.Select(Root).Union(connections.Keys).ToDictionary(r => r, r => new Tags(r));
        }

        /// <summary>Identifies subtitles already owned by a Mugen repository.</summary>
        /// <param name="path">Candidate chart path.</param>
        /// <returns>True for an ASS file in a known lyrics directory.</returns>
        public bool InLyricsFolder(string path)
        {
            if (!path.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
                return false;

            var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
            return folder.Name == "lyrics" && folder.Parent != null && roots.ContainsKey(folder.Parent.FullName);
        }

        /// <summary>Resolves a chart using the connection and tag cache for its root.</summary>
        /// <param name="path">Path to the manifest or standalone bundle.</param>
        /// <returns>Catalog metadata and the associated subtitle filename.</returns>
        public (Song Song, string Subtitle) Lookup(string path)
        {
            string root = Root(path);
            return Resolve(path, roots[root], connections.GetValueOrDefault(root));
        }
    }
}
