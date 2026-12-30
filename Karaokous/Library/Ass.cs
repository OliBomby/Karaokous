using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Extracts timed text and presentation hints from ASS without executing automation.</summary>
internal static partial class Ass
{
    static readonly Regex Token = new(@"\{([^}]*)\}|([^{]+)", RegexOptions.NonBacktracking);
    static readonly Regex Override = new(@"\\(?:(kf|ko|kt|[kK])\s*(\d+)|(fn|(?:[123]?c|bord|fs|[ibp])(?![A-Za-z])|r)([^\\}]*))");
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

    sealed record Event(double Start, double End, string Style, string Actor, string Effect, string Text,
        bool Source, Margins Margins, int Layer);

    sealed record AssStyle(string? Font = null, string? Primary = null, string? Secondary = null,
        int? Weight = null, bool Italic = false, double? Outline = null, string? OutlineColor = null, double? FontSize = null,
        int Alignment = 0, Margins Margins = default)
    {
        // ASS normally highlights in the primary color. Some Mugen charts put
        // white first and the singer's accent second. Keep the user's text color.
        public string? Highlight => string.Equals(Primary, "#FFFFFF", StringComparison.OrdinalIgnoreCase)
            ? Secondary ?? Primary : Primary ?? Secondary;

        public LyricHints Hints(bool jump, HighlightTransition? transition = null) =>
            new(Font, Highlight, Weight, Italic, transition, jump, new(Outline, OutlineColor, FontSize),
                TextColor: Secondary, HighlightColor: Primary);
    }

    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        string section = "";
        string[] fields = [];
        int width = 0, height = 0;
        var styles = new Dictionary<string, AssStyle>(StringComparer.OrdinalIgnoreCase);
        var events = new List<Event>();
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
            if (section == "[script info]")
            {
                if (type is "title" or "artist" && body != "")
                    tags[type] = body;
                if (type == "original timing")
                    tags["CREATOR"] = body;
                if (type == "playresx")
                    width = Integer(body);
                if (type == "playresy")
                    height = Integer(body);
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

            var margins = new Margins(Integer(Field("MarginL")), Integer(Field("MarginR")), Integer(Field("MarginV")));
            if (type == "style")
            {
                styles[Field("Name")] = new(Field("Fontname"), Color(Field("PrimaryColour")), Color(Field("SecondaryColour")),
                    TimedLyrics.FontWeight(Field("Bold")), Field("Italic") is "-1" or "1",
                    TimedLyrics.Length(Field("Outline")), Color(Field("OutlineColour")), TimedLyrics.Length(Field("Fontsize")),
                    Integer(Field("Alignment")), margins);
            }
            else if (section == "[events]")
            {
                string effect = Field("Effect").ToLowerInvariant();
                bool source = type == "comment";
                if (source && effect != "karaoke" || effect is "legend" or "credits" || effect.StartsWith("template"))
                    continue;

                string actor = Field("Name");
                events.Add(new(TimedLyrics.Time(Field("Start")), TimedLyrics.Time(Field("End")),
                    Field("Style"), actor.Length > 0 ? actor : Field("Actor"), effect, Field("Text"), source,
                    margins, Integer(Field("Layer"))));
            }
        }

        var lyrics = new TimedLyrics();
        bool templates = events.Any(e => e.Source);
        var placement = new Placement(width, height, templates ? events : []);
        bool mugen = events.Any(e => e.Style.StartsWith("Sample KM [", StringComparison.OrdinalIgnoreCase));
        foreach (var cue in events.Distinct())
        {
            if (templates && cue.Effect == "fx" || cue.Style.EndsWith("-furigana", StringComparison.OrdinalIgnoreCase))
                continue;
            var style = styles.GetValueOrDefault(cue.Style) ?? new();
            var notes = ParseText(cue, style, styles);
            bool singerStyle = styles.ContainsKey(cue.Style + "-furigana") ||
                mugen && (cue.Source || styles.ContainsKey(cue.Style));
            var line = new Phrase(notes) { Position = placement.Resolve(cue, style) };
            AddLine(lyrics, cue, line, style.Highlight, singerStyle);
        }
        // Mugen charts often give the last syllable a fixed hold, even when
        // the next line comes in sooner.
        return lyrics.Build(overlapTolerance: .5);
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
        var hints = style.Hints(cue.Effect == "jump");
        var bufferedHints = hints;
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
                if (buffer.Length == 0)
                    bufferedHints = hints;
                buffer.Append(token.Value.Replace(@"\N", "\n").Replace(@"\n", " ").Replace(@"\h", " "));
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
                    {
                        end = start + seconds;
                        var transition = kind is "K" or "kf" ? HighlightTransition.Wipe : HighlightTransition.Instant;
                        if (transition != hints.Transition)
                            hints = hints with { Transition = transition };
                    }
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
                    case "fn":
                        style = style with { Font = argument };
                        break;
                    case "b":
                        style = style with { Weight = TimedLyrics.FontWeight(argument) ?? basis.Weight };
                        break;
                    case "bord":
                        style = style with { Outline = TimedLyrics.Length(argument) ?? basis.Outline };
                        break;
                    case "3c":
                        style = style with { OutlineColor = Color(argument) ?? basis.OutlineColor };
                        break;
                    case "fs":
                        style = style with { FontSize = TimedLyrics.Length(argument) ?? basis.FontSize };
                        break;
                    case "i":
                        style = style with { Italic = argument != "0" };
                        break;
                    case "c" or "1c":
                        style = style with { Primary = Color(argument) ?? basis.Primary };
                        break;
                    case "2c":
                        style = style with { Secondary = Color(argument) ?? basis.Secondary };
                        break;
                }
                // Inline formatting can follow the timing tag in the same syllable.
                hints = style.Hints(hints.Jump, hints.Transition);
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
                new Syllable(start, stop, fragments[0]) { Hints = bufferedHints };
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
