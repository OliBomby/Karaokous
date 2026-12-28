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

        // Editors can put shared B lines ahead of the first player marker.
        // Changes inside a singer's own section stay local to that part.
        int firstRow = Array.FindIndex(rows, row => !string.IsNullOrWhiteSpace(row) && row[0] is not ('#' or 'B'));
        if (firstRow < 0) throw new InvalidDataException("No vocal lines");
        int headerLength = rows[firstRow].StartsWith('P') ? firstRow : 0;
        int start = headerLength;
        for (int i = start; i <= rows.Length; i++)
        {
            if (i < rows.Length && !rows[i].StartsWith('P') && !rows[i].StartsWith('E')) continue;
            ReadPart(rows.AsSpan(start, i - start));
            if (i == rows.Length || rows[i].StartsWith('E')) break;

            int n = int.Parse(rows[i][1..].Split(':')[0]);
            // P3 can mean a third singer or a shared phrase for P1 and P2.
            active = Singer(n) != null ? [n] :
                Enumerable.Range(1, 31).Where(i => (n & (1 << (i - 1))) != 0).ToArray();
            start = i + 1;
        }

        void ReadPart(ReadOnlySpan<string> part)
        {
            if (part.IsEmpty) return;
            var tempo = new TempoMap(initial, gap, part, rows.AsSpan(0, headerLength));
            double shift = 0;
            bool first = true;
            foreach (string row in part)
            {
                if (string.IsNullOrWhiteSpace(row) || row[0] is '#' or 'B') continue;
                if (row[0] == '-')
                {
                    FinishLine();
                    if (relative) shift += Number(row[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
                    continue;
                }

                var m = Note.Match(row);
                if (!m.Success) throw new InvalidDataException($"Invalid UltraStar row: {row}");
                double tick = Number(m.Groups[1].Value) + shift;
                double length = Math.Max(1, Number(m.Groups[2].Value));
                line.Add(new(tempo.Time(tick), tempo.Time(tick + length), m.Groups[4].Value, Number(m.Groups[3].Value)));

                if (relative && first) shift = tick;
                first = false;
            }
            FinishLine();
        }

        var parts = voices.Select(v => new Part(Singer(v.Key) ?? $"P{v.Key}",
            v.Value.OrderBy(p => p.Start).ToArray())).ToArray();
        return new(parts, []);
    }
}
