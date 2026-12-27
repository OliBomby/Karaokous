using System.Text.RegularExpressions;
using static Karaokous.Charts;

namespace Karaokous;

internal static class UltraStar
{
    // One delimiter after pitch belongs to the format. Further spaces belong
    // to the lyric, including spaces at the end of a word.
    static readonly Regex Note = new(@"^[:*FGR]\s*(\d+)\s+(\d+)\s+([-+\d.,]+)\s?(.*)$");

    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        var rows = text.Replace("\r", "").Split('\n');
        foreach (var row in rows.Where(r => r.StartsWith('#')))
        {
            int colon = row.IndexOf(':');
            if (colon > 1) tags[row[1..colon].Trim()] = row[(colon + 1)..].Trim();
        }

        var gap = Number(tags.GetValueOrDefault("GAP")) / 1000;
        var relative = tags.GetValueOrDefault("RELATIVE")?.ToLowerInvariant() is "yes" or "1";
        var initial = Number(tags.GetValueOrDefault("BPM"));
        var voices = new SortedDictionary<int, List<Phrase>>();
        var active = new[] { 1 };
        var line = new List<Syllable>();
        var shift = 0d;
        var origin = 0d;
        var seconds = gap;
        var bpm = initial;

        double Time(double tick) => bpm > 0 ? seconds + (tick - origin) * 15 / bpm
            : throw new InvalidDataException("Missing or invalid tempo");

        string? Singer(int n) => tags.GetValueOrDefault($"P{n}") ?? tags.GetValueOrDefault($"DUETSINGERP{n}");

        void FinishLine()
        {
            if (line.Count == 0) return;
            var phrase = new Phrase(line.ToArray());
            foreach (int id in active)
            {
                if (!voices.ContainsKey(id)) voices.Add(id, []);
                voices[id].Add(phrase);
            }
            line.Clear();
        }

        foreach (string row in rows)
        {
            if (string.IsNullOrWhiteSpace(row) || row[0] == '#') continue;
            if (row[0] == 'E') break;

            if (row[0] == 'P')
            {
                FinishLine();
                int n = int.Parse(row[1..].Split(':')[0]);
                // P3 can mean a third singer or a shared phrase for P1 and P2.
                active = Singer(n) != null ? [n] :
                    Enumerable.Range(1, 31).Where(i => (n & (1 << (i - 1))) != 0).ToArray();
                (origin, seconds, bpm, shift) = (0, gap, initial, 0);
            }
            else if (row[0] == 'B')
            {
                var fields = row[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                double tick = Number(fields[0]);
                seconds = tick == 0 ? gap : Time(tick);
                origin = tick;
                bpm = Number(fields[1]);
            }
            else if (row[0] == '-')
            {
                FinishLine();
                if (relative) shift += Number(row[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
            }
            else
            {
                var m = Note.Match(row);
                if (!m.Success) throw new InvalidDataException($"Invalid UltraStar row: {row}");
                double tick = Number(m.Groups[1].Value) + shift;
                double length = Math.Max(1, Number(m.Groups[2].Value));
                line.Add(new(Time(tick), Time(tick + length), m.Groups[4].Value, Number(m.Groups[3].Value)));
            }
        }

        FinishLine();
        var parts = voices.Select(v => new Part(Singer(v.Key) ?? $"P{v.Key}",
            v.Value.OrderBy(p => p.Start).ToArray())).ToArray();
        return new(parts, []);
    }
}
