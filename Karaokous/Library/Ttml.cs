using System.Xml;
using System.Xml.Linq;

namespace Karaokous;

/// <summary>Music TTML. Keep literal spaces between timed spans, but discard XML indentation.</summary>
internal static class Ttml
{
    static string? Attr(XElement node, string key) =>
        node.Attributes().FirstOrDefault(a => a.Name.LocalName == key)?.Value;

    static string Role(XElement e) => Attr(e, "role") ?? "";
    static string Language(XElement e) => Attr(e, "lang") ?? "";
    static bool IsAuxiliary(XElement e) => Role(e) is "x-bg" or "x-translation" or "x-roman";

    static double? Clock(XElement e, string key) => Attr(e, key) is { } time ? TimedLyrics.Time(time) : null;

    static double? End(XElement e, double start) =>
        Clock(e, "end") ?? (Clock(e, "dur") is { } duration ? start + duration : null);

    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 16_000_000
        });
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (root.Name.LocalName != "tt" || root.Descendants().Any(n => n.Ancestors().Take(40).Count() >= 40))
            throw new InvalidDataException("Invalid TTML document");

        var header = root.Elements().FirstOrDefault(e => e.Name.LocalName == "head");
        var metadata = header?.Descendants().ToArray() ?? [];
        var agents = metadata.Where(e => e.Name.LocalName == "agent" && Attr(e, "id") != null)
            .ToDictionary(e => Attr(e, "id")!);
        var styles = metadata.Where(e => e.Name.LocalName == "style" && Attr(e, "id") != null)
            .ToDictionary(e => Attr(e, "id")!);
        var auxiliary = metadata.Where(e => e.Name.LocalName == "text" && Attr(e, "for") != null)
            .ToLookup(e => Attr(e, "for")!);

        if (Language(root) != "")
            tags["LANGUAGE"] = Language(root);
        if (metadata.FirstOrDefault(e => e.Name.LocalName == "title") is { } title)
            tags["TITLE"] = title.Value;

        foreach (var group in metadata.Where(e => e.Name.LocalName == "meta").GroupBy(e => Attr(e, "key")))
        {
            string? key = group.Key switch
            {
                "musicName" => "TITLE",
                "artists" => "ARTIST",
                "album" => "EDITION",
                "ttmlAuthorGithubLogin" => "CREATOR",
                _ => null
            };
            if (key != null)
                tags[key] = string.Join(", ", group.Select(e => Attr(e, "value")));
        }

        string Voice(string id) => agents.GetValueOrDefault(id)?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "name")?.Value ?? id;

        var lyrics = new TimedLyrics();
        var sections = new HashSet<XElement>();
        foreach (var line in root.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            string id = Attr(line, "agent")?.Trim() is { Length: > 0 } value ? value : "P1";
            var ids = id.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            bool everyone = ids.Any(key => agents.TryGetValue(key, out var agent) && Attr(agent, "type") == "group");
            var section = line.Ancestors().FirstOrDefault(e => Attr(e, "song-part") != null || Attr(e, "songPart") != null);

            var content = line.DescendantsAndSelf().Where(e => e == line || Role(e) == "x-bg");
            foreach (var cue in content)
            {
                var timed = cue.DescendantsAndSelf().Where(e => !IsAuxiliary(e) || e == cue).ToArray();
                double start = Clock(cue, "begin") ?? timed.Select(e => Clock(e, "begin")).Min() ?? Clock(line, "begin") ?? 0;
                double end = End(cue, start) ?? timed.Select(e => End(e, Clock(e, "begin") ?? start)).Max()
                    ?? End(line, start) ?? start;
                if (end <= start)
                    continue;

                var notes = Notes(cue, start, end, styles, out var color);
                bool backing = Role(cue) == "x-bg";
                if (notes.Length == 0)
                    continue;

                if (section != null && sections.Add(section))
                    lyrics.Sections.Add(start);

                var roman = cue.Elements().FirstOrDefault(e => Role(e) == "x-roman");
                if (roman == null && !backing && Attr(line, "key") is { } key)
                    roman = auxiliary[key].FirstOrDefault(e => e.Parent?.Name.LocalName == "transliteration");

                var phrase = new Phrase(notes)
                {
                    Romanization = roman == null ? [] : Notes(roman, start, end, styles, out _),
                    Shared = !backing && ids.Length > 1
                };
                if (backing)
                    lyrics.Add("Backing", phrase, backing: true);
                else if (everyone)
                    lyrics.Add("", phrase, everyone: true);
                else
                    foreach (string singer in ids)
                        lyrics.Add(Voice(singer), phrase, color: color);
            }
        }
        // A singer can appear only in group lines and still needs their own panel.
        var people = agents.Where(a => Attr(a.Value, "type") is null or "person").Select(a => Voice(a.Key));
        return lyrics.Build(people) with { Subtitles = new(text, SubtitleFormat.Ttml) };
    }

    readonly record struct Style(string? Color, bool Bold, bool Italic, bool Underline);

    static Syllable[] Notes(XElement cue, double start, double end, Dictionary<string, XElement> styles,
        out string? color)
    {
        string? accent = null;
        var result = new List<Syllable>();
        string prefix = "";
        var defaults = new Style();
        foreach (var ancestor in cue.Ancestors().Reverse())
            defaults = Inherit(ancestor, defaults);
        Visit(cue, start, end, defaults);
        color = accent;
        return result.ToArray();

        Style Inherit(XElement element, Style inherited)
        {
            var style = styles.GetValueOrDefault(Attr(element, "style") ?? "");
            string? Property(string name) => Attr(element, name) ?? (style != null ? Attr(style, name) : null);
            return new Style(Property("color") ?? inherited.Color,
                Property("fontWeight") is { } weight ? TimedLyrics.Bold(weight) : inherited.Bold,
                Property("fontStyle") is { } slant ? slant == "italic" : inherited.Italic,
                Property("textDecoration") is { } decoration ? decoration.Split(' ').Contains("underline") : inherited.Underline);
        }

        void Visit(XElement element, double from, double until, Style inherited)
        {
            from = Clock(element, "begin") ?? from;
            until = End(element, from) ?? until;
            var style = Inherit(element, inherited);
            accent ??= style.Color;

            if (Attr(element, "ruby") == "container")
            {
                var spans = element.Descendants().ToArray();
                string basis = string.Concat(spans.Where(e => Attr(e, "ruby") == "base").Select(e => e.Value));
                var reading = spans.Where(e => Attr(e, "ruby") == "text").Select(e =>
                {
                    double onset = Clock(e, "begin") ?? from;
                    return new Syllable(onset, End(e, onset) ?? until, e.Value);
                }).ToArray();
                if (basis != "")
                {
                    result.Add(new Syllable(reading.FirstOrDefault()?.Start ?? from, reading.LastOrDefault()?.End ?? until,
                        prefix + basis, Italic: style.Italic, Bold: style.Bold, Underline: style.Underline)
                    { Reading = reading });
                    prefix = "";
                }
                return;
            }

            foreach (var node in element.Nodes())
            {
                if (node is XElement child && !IsAuxiliary(child))
                {
                    if (child.Name.LocalName == "br")
                        Append("\n");
                    else
                        Visit(child, from, until, style);
                }
                else if (node is XText literal)
                {
                    string value = literal.Value;
                    if (value.Contains('\n'))
                        value = value.Trim();
                    if (value.Length == 0)
                        continue;
                    if (string.IsNullOrWhiteSpace(value) || element == cue && cue.Elements().Any(e => !IsAuxiliary(e)))
                        Append(value);
                    else
                    {
                        result.Add(new Syllable(from, until, prefix + value,
                            Italic: style.Italic, Bold: style.Bold, Underline: style.Underline));
                        prefix = "";
                    }
                }
            }
        }

        void Append(string value)
        {
            if (result.Count == 0)
                prefix += value;
            else
                result[^1] = result[^1] with { Text = result[^1].Text + value };
        }
    }
}
