using System.Globalization;
using System.Text.RegularExpressions;

namespace Karaokous;

internal static partial class Ass
{
    static int Integer(string text) => int.TryParse(text, CultureInfo.InvariantCulture, out int value) ? value : 0;

    readonly record struct Margins(int Left, int Right, int Vertical);

    /// <summary>Translate ASS script coordinates to stage fractions without running any chart code.</summary>
    sealed class Placement
    {
        static readonly Regex Tags = new(@"\\(?:an(\d+)|a(\d+)|(pos|move)\s*\(([^)]*)\))",
            RegexOptions.NonBacktracking);
        static readonly Regex Overrides = new(@"\{[^}]*\}", RegexOptions.NonBacktracking);

        readonly double width;
        readonly double height;
        readonly Dictionary<(string Style, string Actor, string Text), Queue<Event>> generated;

        public Placement(int x, int y, IEnumerable<Event> events)
        {
            // Mugen commonly sets both PlayRes fields to zero. Use the ASS default coordinate space.
            width = x > 0 ? x : y switch { <= 0 => 384, 1024 => 1280, _ => y * 4d / 3 };
            height = y > 0 ? y : x switch { <= 0 => 288, 1280 => 1024, _ => x * 3d / 4 };
            generated = events.Where(e => !e.Source && e.Effect == "fx")
                .GroupBy(Key).ToDictionary(g => g.Key, g => new Queue<Event>(g.OrderBy(e => e.Start)));
        }

        static (string, string, string) Key(Event cue) =>
            (cue.Style, cue.Actor, Overrides.Replace(cue.Text, "").Trim());

        // A generated copy may include the on-screen lead-in and hold. Only match the same
        // text surrounding this exact cue. The source still owns all syllable timings.
        Event DisplayEvent(Event cue)
        {
            if (cue.Source && generated.TryGetValue(Key(cue), out var copies))
            {
                while (copies.TryPeek(out var copy) && copy.Start <= cue.Start)
                {
                    copies.Dequeue();
                    if (copy.End >= cue.End)
                        return copy;
                }
            }
            return cue;
        }

        public ChartPosition? Resolve(Event source, AssStyle style)
        {
            var cue = DisplayEvent(source);
            int alignment = style.Alignment;
            ChartPosition? pinned = null;
            foreach (Match block in Overrides.Matches(cue.Text))
            {
                foreach (Match tag in Tags.Matches(block.Value))
                {
                    if (tag.Groups[1].Success && Integer(tag.Groups[1].Value) is >= 1 and <= 9 and var keypad)
                        alignment = keypad;
                    else if (tag.Groups[2].Success)
                        alignment = Integer(tag.Groups[2].Value) switch
                        {
                            >= 1 and <= 3 and var a => a,
                            >= 5 and <= 7 and var a => a + 2,
                            >= 9 and <= 11 and var a => a - 5,
                            _ => alignment
                        };
                    else if (tag.Groups[3].Success)
                        pinned ??= Coordinates(cue, tag.Groups[3].Value, tag.Groups[4].Value);
                }
            }

            var margin = cue.Margins;
            static double Inset(int value, int fallback, double size) =>
                Math.Clamp((value > 0 ? value : fallback) / size, 0, 1);
            double left = Inset(margin.Left, style.Margins.Left, width);
            double right = Inset(margin.Right, style.Margins.Right, width);
            double vertical = Inset(margin.Vertical, style.Margins.Vertical, height);
            if (alignment is < 1 or > 9)
            {
                if (cue.Style.Contains("[Up]", StringComparison.OrdinalIgnoreCase))
                    alignment = 8;
                else if (pinned != null || left + right + vertical > 0 ||
                    cue.Style.Contains("[Down]", StringComparison.OrdinalIgnoreCase))
                    alignment = 2;
                else
                    return null;
            }

            if (pinned != null)
                return pinned with { Alignment = alignment, Layer = cue.Layer };

            double x = alignment switch { 1 or 4 or 7 => left, 3 or 6 or 9 => 1 - right, _ => (1 + left - right) / 2 };
            double y = alignment switch { <= 3 => 1 - vertical, <= 6 => .5, _ => vertical };
            return new(cue.Start, cue.End, x, y, alignment)
            {
                Layer = cue.Layer,
                Width = left + right < 1 ? 1 - left - right : 1
            };
        }

        ChartPosition? Coordinates(Event cue, string command, string arguments)
        {
            string[] fields = arguments.Split(',', 7);
            if (command == "pos" ? fields.Length != 2 : fields.Length is not (4 or 6))
                return null;

            Span<double> values = stackalloc double[6];
            for (int i = 0; i < fields.Length; i++)
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                    || !double.IsFinite(values[i]) || Math.Abs(values[i]) > 1_000_000)
                    return null;

            ChartPosition.Movement? move = null;
            if (command == "move")
            {
                bool timed = fields.Length == 6 && values[5] > values[4];
                double from = timed ? cue.Start + values[4] / 1000 : cue.Start;
                double until = timed ? cue.Start + values[5] / 1000 : cue.End;
                if (until > from)
                    move = new(from, until, values[2] / width, values[3] / height);
            }
            return new(cue.Start, cue.End, values[0] / width, values[1] / height, 2) { Pinned = true, Move = move };
        }
    }
}
