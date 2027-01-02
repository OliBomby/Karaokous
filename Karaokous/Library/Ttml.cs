using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Karaokous;

/// <summary>Music TTML. Keep literal spaces between timed spans, but discard XML indentation.</summary>
internal static class Ttml
{
    /// <summary>Looks up an attribute by local name across namespace prefixes.</summary>
    /// <param name="node">TTML element to inspect.</param>
    /// <param name="key">Local attribute name.</param>
    /// <returns>Attribute value or null if absent.</returns>
    static string? Attr(XElement node, string key) =>
        node.Attributes().FirstOrDefault(a => a.Name.LocalName == key)?.Value;

    /// <summary>Reads the semantic role of a text span.</summary>
    /// <param name="e">TTML element to inspect.</param>
    /// <returns>Role name or empty when unspecified.</returns>
    static string Role(XElement e) => Attr(e, "role") ?? "";

    /// <summary>Reads the language declared directly on an element.</summary>
    /// <param name="e">TTML element to inspect.</param>
    /// <returns>Language tag or empty when absent.</returns>
    static string Language(XElement e) => Attr(e, "lang") ?? "";

    /// <summary>Separates secondary text from the main sung words.</summary>
    /// <param name="e">TTML element to inspect.</param>
    /// <returns>True for backing, translation or romanization elements.</returns>
    static bool IsAuxiliary(XElement e) => Role(e) is "x-bg" or "x-translation" or "x-roman";

    /// <summary>Reads a timing attribute when present.</summary>
    /// <param name="e">TTML element to inspect.</param>
    /// <param name="key">Timing attribute name.</param>
    /// <returns>Time in seconds or null for an absent attribute.</returns>
    static double? Clock(XElement e, string key) => Attr(e, key) is { } time ? TimedLyrics.Time(time) : null;

    /// <summary>Prefers an explicit end time over a relative duration.</summary>
    /// <param name="e">TTML element to inspect.</param>
    /// <param name="start">Onset used to resolve relative duration.</param>
    /// <returns>End time in seconds, or null without an end or duration.</returns>
    static double? End(XElement e, double start) =>
        Clock(e, "end") ?? (Clock(e, "dur") is { } duration ? start + duration : null);

    /// <summary>Reads timed paragraphs, named singers and alternate text from a TTML document.</summary>
    /// <param name="text">TTML document text.</param>
    /// <param name="tags">Metadata dictionary updated with fields present in the chart.</param>
    /// <returns>Chart with sections, vocal parts and distinct captions in onset order.</returns>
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

        ReadMetadata(root, metadata, tags);

        var lyrics = new TimedLyrics();
        var translations = new List<Translation>();
        var sections = new HashSet<XElement>();
        foreach (var line in root.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            // One translation may span several speakers, or end halfway through a sung line.
            if (Role(line) == "x-translation")
            {
                AddTranslation(translations, line, 0, null);
                continue;
            }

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

                var translated = cue.Elements().Where(e => Role(e) == "x-translation");
                if (!backing && Attr(line, "key") is { } lineKey)
                    translated = translated.Concat(auxiliary[lineKey].Where(e => e.Parent?.Name.LocalName == "translation"));
                foreach (var item in translated)
                    AddTranslation(translations, item, start, end);

                var phrase = new Phrase(notes)
                {
                    Romanization = roman == null ? [] : Notes(roman, start, end, styles, out _),
                    SingerSymbols = backing ? "" : string.Join(" ", ids.Select(id => Symbol(agents, id)).OfType<string>()),
                    Shared = !backing && ids.Length > 1
                };
                if (backing)
                    lyrics.Add("Backing", phrase, backing: true);
                else if (everyone)
                    lyrics.Add("", phrase, everyone: true);
                else
                    foreach (string singer in ids)
                        lyrics.Add(Voice(agents, singer), phrase, color: color);
            }
        }
        // A singer can appear only in group lines and still needs their own panel.
        var people = agents.Where(a => Attr(a.Value, "type") is null or "person" or "character").Select(a => Voice(agents, a.Key));
        return lyrics.Build(people) with
        {
            Translations = translations.Distinct().OrderBy(t => t.Start).ToArray()
        };
    }

    /// <summary>Maps document language, title and music metadata to the library fields.</summary>
    /// <param name="root">Document root.</param>
    /// <param name="metadata">Elements from the TTML header.</param>
    /// <param name="tags">Metadata dictionary updated with fields present in the chart.</param>
    static void ReadMetadata(XElement root, XElement[] metadata, Dictionary<string, string> tags)
    {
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
    }

    /// <summary>Prefers the full name of a declared singer.</summary>
    /// <param name="agents">Agent declarations indexed by identifier.</param>
    /// <param name="id">Agent identifier from a lyric paragraph.</param>
    /// <returns>Full name, first available name or agent identifier.</returns>
    static string Voice(Dictionary<string, XElement> agents, string id)
    {
        var names = agents.GetValueOrDefault(id)?.Elements().Where(e => e.Name.LocalName == "name");
        return names?.FirstOrDefault(e => Attr(e, "type") == "full")?.Value ?? names?.FirstOrDefault()?.Value ?? id;
    }

    /// <summary>Recognizes a single pictographic alias as a singer mark.</summary>
    /// <param name="agents">Agent declarations indexed by identifier.</param>
    /// <param name="id">Agent identifier from a lyric paragraph.</param>
    /// <returns>Complete symbol including any variation selector, or null.</returns>
    static string? Symbol(Dictionary<string, XElement> agents, string id) => agents.GetValueOrDefault(id)?.Elements()
        .Where(e => e.Name.LocalName == "name" && Attr(e, "type") == "alias")
        .Select(e => e.Value.Trim()).FirstOrDefault(s => s.Length is > 0 and <= 16 &&
            CharUnicodeInfo.GetUnicodeCategory(s, 0) == UnicodeCategory.OtherSymbol &&
            StringInfo.GetNextTextElementLength(s) == s.Length);

    /// <summary>Combines literal text and explicit line breaks.</summary>
    /// <param name="item">Translation element.</param>
    /// <returns>Trimmed multiline caption.</returns>
    static string Caption(XElement item) => string.Concat(item.DescendantNodes().Select(n =>
        n is XText literal ? literal.Value : n is XElement { Name.LocalName: "br" } ? "\n" : "")).Trim();

    /// <summary>Resolves the nearest language declaration in scope.</summary>
    /// <param name="item">Translation element.</param>
    /// <returns>Language tag, or empty when no ancestor supplies one.</returns>
    static string CaptionLanguage(XElement item) =>
        item.AncestorsAndSelf().Select(Language).FirstOrDefault(l => l != "") ?? "";

    /// <summary>Collects a caption only when its language, duration and text are usable.</summary>
    /// <param name="translations">Destination for the resulting caption.</param>
    /// <param name="item">Translation element.</param>
    /// <param name="start">Fallback start time in seconds.</param>
    /// <param name="end">Fallback end time in seconds, or null for a standalone caption.</param>
    static void AddTranslation(List<Translation> translations, XElement item, double start, double? end)
    {
        string language = CaptionLanguage(item);
        double from = Clock(item, "begin") ?? start;
        double to = End(item, from) ?? end ?? from;
        string caption = Caption(item);

        if (language != "" && to > from && caption.Length is > 0 and <= 8192)
            translations.Add(new(from, to, language, caption));
    }

    /// <summary>Resolved text attributes inherited by child spans.</summary>
    /// <param name="Color">Optional accent.</param>
    /// <param name="Bold">Bold emphasis.</param>
    /// <param name="Italic">Italic emphasis.</param>
    /// <param name="Underline">Underline decoration.</param>
    readonly record struct Style(string? Color, bool Bold, bool Italic, bool Underline);

    /// <summary>Reads a single cue independently of any nested alternate scripts.</summary>
    /// <param name="cue">Timed text container to read.</param>
    /// <param name="start">Inherited start time in seconds.</param>
    /// <param name="end">Inherited end time in seconds.</param>
    /// <param name="styles">Named TTML styles indexed by identifier.</param>
    /// <param name="color">Receives the first color encountered, or null for an uncolored cue.</param>
    /// <returns>Syllables in document order with inherited emphasis and any timed readings.</returns>
    static Syllable[] Notes(XElement cue, double start, double end, Dictionary<string, XElement> styles,
        out string? color) => new NoteReader(cue, styles).Read(start, end, out color);

    /// <summary>Collects text, spacing and emphasis while walking one cue's nested spans.</summary>
    /// <param name="cue">Timed text container to read.</param>
    /// <param name="styles">Named TTML styles indexed by identifier.</param>
    sealed class NoteReader(XElement cue, Dictionary<string, XElement> styles)
    {
        readonly List<Syllable> result = [];
        readonly bool hasSpans = cue.Elements().Any(e => e.Name.LocalName != "br" && !IsAuxiliary(e));
        string? accent;
        string prefix = "";

        /// <summary>Applies ancestor styles before walking the cue.</summary>
        /// <param name="start">Inherited start time in seconds.</param>
        /// <param name="end">Inherited end time in seconds.</param>
        /// <param name="color">Receives the first color encountered, or null for an uncolored cue.</param>
        /// <returns>Syllables in document order with inherited emphasis and any timed readings.</returns>
        public Syllable[] Read(double start, double end, out string? color)
        {
            var defaults = new Style();
            foreach (var ancestor in cue.Ancestors().Reverse())
                defaults = Inherit(ancestor, defaults);

            Visit(cue, start, end, defaults);
            color = accent;
            return result.ToArray();
        }

        /// <summary>Checks a direct attribute before its referenced style.</summary>
        /// <param name="element">TTML element to inspect.</param>
        /// <param name="style">Referenced style element if available.</param>
        /// <param name="name">Attribute name.</param>
        /// <returns>Local or referenced value, or null to inherit.</returns>
        static string? Property(XElement element, XElement? style, string name) =>
            Attr(element, name) ?? (style != null ? Attr(style, name) : null);

        /// <summary>Overlays explicit formatting on the parent style.</summary>
        /// <param name="element">TTML element to inspect.</param>
        /// <param name="inherited">Style of the enclosing span.</param>
        /// <returns>Effective style for this element and its children.</returns>
        Style Inherit(XElement element, Style inherited)
        {
            var style = styles.GetValueOrDefault(Attr(element, "style") ?? "");
            return new Style(Property(element, style, "color") ?? inherited.Color,
                Property(element, style, "fontWeight") is { } weight ? TimedLyrics.Bold(weight) : inherited.Bold,
                Property(element, style, "fontStyle") is { } slant ? slant == "italic" : inherited.Italic,
                Property(element, style, "textDecoration") is { } decoration ? decoration.Split(' ').Contains("underline") : inherited.Underline);
        }

        /// <summary>Walks sung text and line breaks while keeping alternate scripts separate.</summary>
        /// <param name="element">Current container or span.</param>
        /// <param name="from">Inherited start time in seconds.</param>
        /// <param name="until">Inherited end time in seconds.</param>
        /// <param name="inherited">Style of the enclosing span.</param>
        void Visit(XElement element, double from, double until, Style inherited)
        {
            from = Clock(element, "begin") ?? from;
            until = End(element, from) ?? until;
            var style = Inherit(element, inherited);
            accent ??= style.Color;

            if (Attr(element, "ruby") == "container")
            {
                AddRuby(element, from, until, style);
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
                    if (string.IsNullOrWhiteSpace(value) || element == cue && hasSpans)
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

        /// <summary>Associates a base word with its independently timed pronunciation guides.</summary>
        /// <param name="element">Ruby container with base and text spans.</param>
        /// <param name="from">Inherited start time in seconds.</param>
        /// <param name="until">Inherited end time in seconds.</param>
        /// <param name="style">Effective style of the base syllable.</param>
        void AddRuby(XElement element, double from, double until, Style style)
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
        }

        /// <summary>Attaches untimed spacing to the previous syllable or buffers it before the first.</summary>
        /// <param name="value">Literal text or line break to preserve.</param>
        void Append(string value)
        {
            if (result.Count == 0)
                prefix += value;
            else
                result[^1] = result[^1] with { Text = result[^1].Text + value };
        }
    }
}
