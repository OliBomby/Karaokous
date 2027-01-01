using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Extracts voices, timing, readings and emphasis without executing ASS automation.</summary>
internal static partial class Ass
{
    static readonly Regex Token = new(@"\{([^}]*)\}|([^{]+)", RegexOptions.NonBacktracking);
    static readonly Regex Override = new(@"\\(?:(kf|ko|kt|[kK])\s*(\d+)|([ibup](?![A-Za-z])|r)([^\\}]*))");
    static readonly Regex NumberedVoices = new(@"(?:^|\[)Voice\s*(\d+(?:\s*&\s*\d+)*)\]?$", RegexOptions.IgnoreCase);
    static readonly Regex Position = new(@"^(?:Sample KM\s*)?\[(?:Up|Down)\](?:\s*-\s*(.+))?$", RegexOptions.IgnoreCase);
    static readonly Regex Hex = new(@"&?H([A-Fa-f0-9]{6,8})", RegexOptions.IgnoreCase);

    static string? Color(string value)
    {
        if (Hex.Match(value) is not { Success: true } match)
            return null;
        string bgr = match.Groups[1].Value;
        return "#" + bgr[^2..] + bgr[^4..^2] + bgr[^6..^4];
    }

    sealed record Event(double Start, double End, string Style, string Actor, string Effect, string Text, bool Source);

    sealed record AssStyle(string? Accent = null, bool Bold = false, bool Italic = false, bool Underline = false);

    /// <summary>Keep the original styles, cues and editor settings, changing only the title and media.</summary>
    public static string OffVocal(Song song, string audio)
    {
        string text = Charts.ReadText(song.File);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();

        int Section(string header, int fallback)
        {
            int index = lines.FindIndex(line => line.Trim().Equals(header, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                return index;
            lines.Insert(fallback, header);
            return fallback;
        }

        void Set(int section, string field, string? value)
        {
            int i = section + 1;
            while (i < lines.Count && !lines[i].TrimStart().StartsWith('['))
            {
                if (lines[i].TrimStart().StartsWith(field + ":", StringComparison.OrdinalIgnoreCase))
                    lines.RemoveAt(i);
                else
                    i++;
            }
            if (value != null)
                lines.Insert(section + 1, $"{field}: {value}");
        }

        int script = Section("[Script Info]", 0);
        Set(script, "Title", song.Title + " (Off-vocal)");
        int next = lines.FindIndex(script + 1, line => line.TrimStart().StartsWith('['));
        int project = Section("[Aegisub Project Garbage]", next < 0 ? lines.Count : next);
        Set(project, "Video File", Path.GetFileName(song.Video));
        Set(project, "Audio File", Path.GetFileName(audio));
        return string.Join(newline, lines);
    }

    public static Chart Read(string text, Dictionary<string, string> tags, string? folder = null)
    {
        string section = "";
        string[] fields = [];
        var styles = new Dictionary<string, AssStyle>(StringComparer.OrdinalIgnoreCase);
        var events = new List<Event>();
        var romanizations = new Dictionary<(double, double, string, string), Event>();
        var translations = new List<Translation>();
        foreach (var row in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (row.StartsWith('['))
            {
                section = row.ToLowerInvariant();
                fields = [];
                continue;
            }

            var pair = row.Split(':', 2);
            if (pair.Length < 2)
                continue;
            string body = pair[1].TrimStart();
            string type = pair[0].ToLowerInvariant();
            if (section == "[aegisub project garbage]" && type is "audio file" or "video file")
            {
                tags[type] = body;
                continue;
            }
            if (section == "[script info]")
            {
                if (type is "title" or "artist" && body != "")
                    tags[type] = body;
                if (type == "original timing")
                    tags["CREATOR"] = body;
                continue;
            }

            if (type == "format")
            {
                fields = body.Split(',', StringSplitOptions.TrimEntries);
                continue;
            }
            if (type is not ("style" or "dialogue" or "comment"))
                continue;

            string[] columns = fields.Length > 0 ? fields : ["Layer", "Start", "End", "Style", "Name",
                "MarginL", "MarginR", "MarginV", "Effect", "Text"];
            var values = body.Split(',', columns.Length);
            string Field(string name)
            {
                int i = Array.FindIndex(columns, c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
                return i < 0 || i >= values.Length ? "" : values[i].Trim();
            }

            if (type == "style")
            {
                string? primary = Color(Field("PrimaryColour")), secondary = Color(Field("SecondaryColour"));
                string? accent = string.Equals(primary, "#FFFFFF", StringComparison.OrdinalIgnoreCase)
                    ? secondary : primary ?? secondary;
                styles[Field("Name")] = new(accent, TimedLyrics.Bold(Field("Bold")),
                    Field("Italic") is "-1" or "1", Field("Underline") is "-1" or "1");
            }
            else if (section == "[events]")
            {
                string effect = Field("Effect").ToLowerInvariant();
                bool source = type == "comment";
                bool roman = effect == "romanization";
                bool translated = effect.StartsWith("translation:", StringComparison.Ordinal);
                if (source && !roman && !translated && effect is not ("karaoke" or "legend") || effect == "credits" || effect.StartsWith("template"))
                    continue;

                string actor = Field("Name");
                var cue = new Event(TimedLyrics.Time(Field("Start")), TimedLyrics.Time(Field("End")),
                    Field("Style"), actor.Length > 0 ? actor : Field("Actor"), effect, Field("Text"), source);
                // Keep auxiliary events away from singer inference and the Mugen template detector.
                if (roman)
                    romanizations[(cue.Start, cue.End, cue.Style, cue.Actor)] = cue;
                else if (translated)
                {
                    string language = effect["translation:".Length..].Trim();
                    string value = string.Concat(Token.Matches(cue.Text).Select(m => m.Groups[2].Value))
                        .Replace(@"\N", "\n").Replace(@"\n", "\n").Replace(@"\h", " ").Trim();
                    if (language.Length > 0 && value.Length is > 0 and <= 8192 && cue.End > cue.Start)
                        translations.Add(new(cue.Start, cue.End, language, value));
                }
                else
                    events.Add(cue);
            }
        }

        var lyrics = new TimedLyrics();
        var symbols = new SingerSymbols(events, styles);
        bool templates = events.Any(e => e.Source && !symbols.IsLegend(e));
        bool mugen = events.Any(e => e.Style.StartsWith("Sample KM [", StringComparison.OrdinalIgnoreCase));
        // Some Mugen projects also use Actor for effects or leave the previous
        // actor in place. Require matching style, reading style and actor elsewhere
        // in the cast before treating a named style as the singer.
        var cast = events.Where(e => e.Style.Equals(e.Actor, StringComparison.OrdinalIgnoreCase) &&
                styles.ContainsKey(e.Style + "-furigana") && !e.Style.Contains('[') &&
                !e.Style.Equals("Default", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Style).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var cue in events.Distinct())
        {
            if (symbols.IsLegend(cue) || templates && cue.Effect == "fx" ||
                cue.Style.EndsWith("-furigana", StringComparison.OrdinalIgnoreCase))
                continue;
            var style = styles.GetValueOrDefault(cue.Style) ?? new();
            var notes = ParseText(cue, style, styles);
            var line = new Phrase(notes);
            if (romanizations.TryGetValue((cue.Start, cue.End, cue.Style, cue.Actor), out var roman))
                line = line with { Romanization = ParseText(roman, style, styles) };
            if (symbols.TryAdd(lyrics, cue, line, style.Accent))
                continue;
            bool singerStyle = styles.ContainsKey(cue.Style + "-furigana") ||
                mugen && (cue.Source || styles.ContainsKey(cue.Style));
            bool namedSinger = cast.Count >= 2 && cast.Contains(cue.Style) &&
                (cast.Contains(cue.Actor) || cue.Actor.StartsWith(cue.Style + " ", StringComparison.OrdinalIgnoreCase));
            AddLine(lyrics, namedSinger ? cue with { Actor = cue.Style } : cue, line, style.Accent, singerStyle);
        }
        // Mugen charts often give the last syllable a fixed hold, even when
        // the next line comes in sooner.
        lyrics.ClassifyChoir();
        return lyrics.Build(overlapTolerance: .5) with
        {
            Translations = translations.Distinct().OrderBy(t => t.Start).ToArray(),
            // Comments alone are editable karaoke sources. libass needs visible dialogue.
            Subtitles = events.Any(e => !e.Source && e.Effect != "legend") ? new(text, folder) : null
        };
    }

    static void AddLine(TimedLyrics lyrics, Event cue, Phrase line, string? color, bool singerStyle)
    {
        if (cue.Style.Contains("choir", StringComparison.OrdinalIgnoreCase))
        {
            lyrics.Add("Choir", line, backing: true, color: color);
            return;
        }

        var numbered = NumberedVoices.Match(cue.Style);
        if (numbered.Success)
        {
            // A trio may have a line for just voices 1 and 2.
            string voices = numbered.Groups[1].Value;
            if (voices.Contains('&'))
                line = line with { Shared = true };
            foreach (string id in voices.Split('&', StringSplitOptions.TrimEntries).Distinct())
                lyrics.Add("Voice " + id, line, color: color);
            return;
        }

        if (cue.Actor.Length > 0)
        {
            lyrics.Add(cue.Actor, line, color: color);
            return;
        }

        // Mugen authors often leave Actor blank. A plain [Up] or [Down] is a
        // position shared by the leads, while "[Up] - Name" identifies a solo.
        var position = Position.Match(cue.Style);
        if (position.Success)
        {
            string name = position.Groups[1].Value;
            lyrics.Add(name, line, color: color, everyone: name.Length == 0);
            return;
        }

        // Ordinary ASS files can change styles purely for visual effects.
        bool named = singerStyle && cue.Style.Length > 0 && !cue.Style.Contains('[')
            && !cue.Style.Equals("Default", StringComparison.OrdinalIgnoreCase);
        lyrics.Add(named ? cue.Style : "P1", line, color: color);
    }

    static Syllable[] ParseText(Event cue, AssStyle basis, Dictionary<string, AssStyle> styles)
    {
        var notes = new List<Syllable>();
        var buffer = new StringBuilder();
        var style = basis;
        var bufferedStyle = style;
        double start = cue.Start, end = cue.Start;
        bool timed = false, drawing = false;
        foreach (Match token in Token.Matches(cue.Text))
        {
            if (token.Groups[2].Success)
            {
                if (drawing)
                    continue;
                // A style override can come before the next timing tag, while
                // the previous syllable is still waiting to be flushed.
                if (buffer.Length > 0 && bufferedStyle != style)
                    Flush();
                if (buffer.Length == 0)
                    bufferedStyle = style;
                buffer.Append(token.Value.Replace(@"\N", " ").Replace(@"\n", " ").Replace(@"\h", " "));
                continue;
            }

            foreach (Match tag in Override.Matches(token.Groups[1].Value))
            {
                if (tag.Groups[1].Success)
                {
                    Flush();
                    string kind = tag.Groups[1].Value;
                    double seconds = Charts.Number(tag.Groups[2].Value) / 100;
                    timed = true;
                    start = end;
                    if (kind == "kt")
                        start = end = cue.Start + seconds;
                    else
                        end = start + seconds;
                    continue;
                }

                string argument = tag.Groups[4].Value;
                switch (tag.Groups[3].Value)
                {
                    case "p":
                        drawing = int.TryParse(argument, out int mode) && mode > 0;
                        continue;
                    case "r":
                        style = styles.GetValueOrDefault(argument) ?? basis;
                        drawing = false;
                        break;
                    case "b":
                        style = style with { Bold = argument == "" ? basis.Bold : TimedLyrics.Bold(argument) };
                        break;
                    case "i":
                        style = style with { Italic = argument == "" ? basis.Italic : argument != "0" };
                        break;
                    case "u":
                        style = style with { Underline = argument == "" ? basis.Underline : argument != "0" };
                        break;
                }
            }
        }
        Flush();
        // A final held syllable can run well beyond the event's visible end.
        // Preserve the onset and all earlier syllables when shortening that tail.
        if (notes.Count > 0 && notes[^1].Start < cue.End && notes[^1].End > cue.End)
            notes[^1] = notes[^1] with { End = cue.End };
        return notes.ToArray();

        void Flush()
        {
            string word = buffer.ToString();
            buffer.Clear();
            // Empty karaoke tags advance the clock, including Mugen's lead-in.
            if (word.Length == 0 || timed && notes.Count == 0 && string.IsNullOrWhiteSpace(word))
                return;
            if (notes.Count >= 4096 || word.Length > 8192)
                throw new InvalidDataException("ASS cue is too long");

            double stop = timed ? end : cue.End;
            string[] fragments = timed ? word.Split(['|', '｜'], 2) : [word];
            bool joined = timed && fragments[0] is "#" or "＃" && notes.Count > 0;
            var reading = fragments.Length == 2 ? fragments[1].TrimStart('!', '<') : "";
            var note = joined ? notes[^1] with { End = stop } :
                new Syllable(start, stop, fragments[0], Italic: bufferedStyle.Italic, Bold: bufferedStyle.Bold,
                    Underline: bufferedStyle.Underline);
            if (note.Reading.Length >= 256)
                throw new InvalidDataException("Too many readings for one syllable");
            if (reading.Length > 0)
                note = note with { Reading = [.. note.Reading, new(start, stop, reading)] };
            if (joined)
                notes[^1] = note;
            else
                notes.Add(note);
        }
    }
}
