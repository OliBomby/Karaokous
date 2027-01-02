using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

internal static partial class Ass
{
    /// <summary>
    /// Mugen can put singer labels in a legend and add the symbols only to the
    /// rendered dialogue. Recover that information without running any templates.
    /// </summary>
    sealed class SingerSymbols
    {
        /// <summary>Identity associated with a mark in a chart legend.</summary>
        /// <param name="Name">Display name for the part.</param>
        /// <param name="Color">Optional accent from the singer's style.</param>
        sealed record Singer(string Name, string? Color);

        static readonly Regex LegendEntry = new(@"(?<marks>[^{}\\]+)\{\\r(?<style>[^}\\]+)\}(?<name>[^{}\\]+)",
            RegexOptions.NonBacktracking);
        static readonly Regex ChoirSuffix = new(@"[\s_-]*Choir$", RegexOptions.IgnoreCase);

        readonly HashSet<Event> legends = [];
        readonly Dictionary<string, Singer> singers = [];
        readonly Dictionary<string, string> byStyle = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> byActor = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Collects symbol assignments before distributing events to singers.</summary>
        /// <param name="events">Dialogue and source events in script order.</param>
        /// <param name="styles">Named styles indexed by their ASS names.</param>
        public SingerSymbols(List<Event> events, Dictionary<string, AssStyle> styles)
        {
            ReadLegends(events, styles);
            if (singers.Count >= 2)
            {
                // Explicit roles take precedence over editor labels. A singer's
                // alternate choir style can also be present only in source cues.
                foreach (string style in styles.Keys)
                    if (byStyle.TryGetValue(ChoirSuffix.Replace(style, ""), out var marks))
                        byStyle.TryAdd(style, marks);
            }

            var declared = byStyle.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool rendered = events.Any(e => e.Effect == "fx");
            foreach (var cue in events)
            {
                if (IsLegend(cue) || rendered && cue.Source || cue.Style.EndsWith("-furigana", StringComparison.OrdinalIgnoreCase))
                    continue;
                string marks = Prefix(cue.Text);
                if (!declared.Contains(cue.Style))
                    Learn(byStyle, cue.Style, marks);
                Learn(byActor, cue.Actor, marks);
            }
            if (singers.Count < 2)
                InferSingers(styles);
        }

        /// <summary>Registers named marks and remembers which events to omit from the lyrics.</summary>
        /// <param name="events">Dialogue and source events in script order.</param>
        /// <param name="styles">Named styles indexed by their ASS names.</param>
        void ReadLegends(List<Event> events, Dictionary<string, AssStyle> styles)
        {
            foreach (var cue in events)
            {
                if (cue.Effect != "legend" && !cue.Text.Contains(@"\r", StringComparison.Ordinal))
                    continue;

                // A style reset immediately after a symbol introduces its printed name.
                var entries = LegendEntry.Matches(cue.Text).Select(m => (
                    Marks: Symbols(m.Groups["marks"].Value.Trim()),
                    Style: m.Groups["style"].Value.Trim(), Name: m.Groups["name"].Value.Trim()))
                    .Where(e => e.Marks.Length > 0 && e.Name.Length > 0 && styles.ContainsKey(e.Style)).ToArray();
                if (entries.Length < 2 && cue.Effect != "legend")
                    continue;

                legends.Add(cue);
                foreach (var entry in entries)
                {
                    byStyle[entry.Style] = entry.Marks;
                    if (!entry.Marks.Contains(' '))
                        singers[entry.Marks] = new(entry.Name, styles[entry.Style].Accent);
                }
            }
        }

        /// <summary>Resolves unambiguous marks from recurring actor and style names.</summary>
        /// <remarks>
        /// Without a legend, prefer consistently marked styles, then unambiguous
        /// actor names if all singers use the same style.
        /// </remarks>
        /// <param name="styles">Named styles indexed by their ASS names.</param>
        void InferSingers(Dictionary<string, AssStyle> styles)
        {
            foreach (var (style, marks) in byStyle)
            {
                if (marks.Length == 0 || marks.Contains(' ') || singers.ContainsKey(marks))
                    continue;
                string name = ChoirSuffix.Replace(style, "");
                if (name.Length == 0 || name.Equals("Default", StringComparison.OrdinalIgnoreCase))
                    continue;
                var position = Position.Match(name);
                if (position.Success)
                    name = position.Groups[1].Value;
                var numbered = NumberedVoices.Match(name);
                if (numbered.Success)
                    name = "Voice " + numbered.Groups[1].Value;
                if (name.Length > 0)
                    singers[marks] = new(name, styles.GetValueOrDefault(name)?.Accent ?? styles.GetValueOrDefault(style)?.Accent);
            }
            foreach (var group in byActor.Where(p => p.Value.Length > 0 && !p.Value.Contains(' ')).GroupBy(p => p.Value))
                if (group.Count() == 1)
                    singers.TryAdd(group.Key, new(group.Single().Key, null));
        }

        /// <summary>Distinguishes explanatory labels from sung phrases.</summary>
        /// <param name="cue">Source event with timing, style and actor.</param>
        /// <returns>True for an explicit legend or a recognized legend event.</returns>
        public bool IsLegend(Event cue) => cue.Effect == "legend" || legends.Contains(cue);

        /// <summary>Retains an association only while all observed uses agree.</summary>
        /// <param name="map">Actor or style lookup to update.</param>
        /// <param name="key">Actor or style name.</param>
        /// <param name="marks">Marks observed on this line.</param>
        static void Learn(Dictionary<string, string> map, string key, string marks)
        {
            if (key.Length > 0 && !map.TryAdd(key, marks) && map[key] != marks)
                map[key] = "";
        }

        /// <summary>Skips leading style overrides before reading singer marks.</summary>
        /// <param name="text">Raw event text.</param>
        /// <returns>Leading marks, or an empty string when no prefix is recognized.</returns>
        static string Prefix(string text)
        {
            var span = text.AsSpan().TrimStart();
            while (span.StartsWith("{"))
            {
                int end = span.IndexOf('}');
                if (end < 0)
                    return "";
                span = span[(end + 1)..].TrimStart();
            }
            return Symbols(span);
        }

        /// <summary>Checks the first Unicode scalar for a pictographic singer mark.</summary>
        /// <param name="value">Remaining text at the start of a line.</param>
        /// <returns>True for a valid symbol in the OtherSymbol category.</returns>
        static bool IsMark(ReadOnlySpan<char> value) =>
            Rune.DecodeFromUtf16(value, out var rune, out _) == System.Buffers.OperationStatus.Done &&
            Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherSymbol;

        /// <summary>Reads complete leading symbols including variation selectors.</summary>
        /// <param name="text">Text following any initial formatting.</param>
        /// <returns>Space-separated marks, or an empty string for invalid or excessive input.</returns>
        static string Symbols(ReadOnlySpan<char> text)
        {
            if (!IsMark(text))
                return "";
            var marks = new List<string>();
            while (IsMark(text))
            {
                int length = StringInfo.GetNextTextElementLength(text);
                if (marks.Count >= 8 || length > 16)
                    return "";
                marks.Add(text[..length].ToString());
                text = text[length..].TrimStart();
            }
            return string.Join(" ", marks);
        }

        /// <summary>Removes a known symbol prefix and distributes the remaining words to the named singers.</summary>
        /// <param name="lyrics">Destination for the parsed vocal lines.</param>
        /// <param name="cue">Source event with timing, style and actor.</param>
        /// <param name="line">Phrase parsed from the event.</param>
        /// <param name="accent">Optional chart color for the line.</param>
        /// <returns>True when every mark resolved and the line was handled.</returns>
        public bool TryAdd(TimedLyrics lyrics, Event cue, Phrase line, string? accent)
        {
            var notes = line.Notes;
            if (singers.Count < 2 || notes.Length == 0)
                return false;

            string prefix = Symbols(notes[0].Text.TrimStart());
            if (prefix.Length > 0 && !prefix.Split(' ').All(singers.ContainsKey))
                prefix = "";
            string marks = prefix.Length > 0 ? prefix : byStyle.GetValueOrDefault(cue.Style, "");
            if (marks.Length == 0)
                marks = byActor.GetValueOrDefault(cue.Actor, "");
            if (marks.Length == 0)
                return false;
            string[] keys = marks.Split(' ');
            if (!keys.All(singers.ContainsKey))
                return false;

            // In rendered-only ASS the prefix may occupy its own timed lead-in.
            // Keep the first sung word's original onset in either representation.
            if (prefix.Length > 0)
            {
                string word = notes[0].Text.TrimStart();
                foreach (string key in keys)
                    word = word[key.Length..].TrimStart();
                if (word.Length == 0)
                    notes = notes[1..];
                else
                    notes[0] = notes[0] with { Text = word };
            }

            var phrase = line with
            {
                Notes = notes,
                SingerSymbols = marks,
                Shared = keys.Length > 1,
                GroupColor = keys.Length > 1 ? accent : null
            };
            foreach (var singer in keys.Select(k => singers[k]).Distinct())
                lyrics.Add(singer.Name, phrase, color: singer.Color ?? accent);
            return true;
        }
    }
}
