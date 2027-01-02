using System.Text.RegularExpressions;
using static Karaokous.Charts;

namespace Karaokous;

/// <summary>
/// Parses UltraStar text charts, including relative timing and shared or singer-specific
/// rows.
/// </summary>
internal static class UltraStar
{
    // One delimiter after pitch belongs to the format. Further spaces belong
    // to the lyric, including spaces at the end of a word.
    static readonly Regex Note = new(@"^[:*FGR]\s*(\d+)\s+(\d+)\s+([-+\d.,]+)\s?(.*)$");

    /// <summary>Reads the chart header and collects each singer's phrases in playback order.</summary>
    /// <param name="text">Decoded contents of one UltraStar chart.</param>
    /// <param name="tags">Case-insensitive dictionary populated with the chart's metadata.</param>
    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        var rows = text.Replace("\r", "").Split('\n');

        foreach (var row in rows.Where(row => row.StartsWith('#')))
        {
            int colon = row.IndexOf(':');

            if (colon > 1)
                tags[row[1..colon].Trim()] = row[(colon + 1)..].Trim();
        }

        double gap = Number(tags.GetValueOrDefault("GAP")) / 1000;
        double bpm = Number(tags.GetValueOrDefault("BPM"));
        bool relative = tags.GetValueOrDefault("RELATIVE")?.ToLowerInvariant() is "yes" or "1";

        string? Singer(int id) => tags.GetValueOrDefault($"P{id}") ?? tags.GetValueOrDefault($"DUETSINGERP{id}");

        var voices = new SortedDictionary<int, List<Phrase>>();
        int headerLength = SharedHeaderLength(rows);
        int start = headerLength;
        int[] active = [1];

        // A P marker starts a new section. Apply this section's tempo map to
        // all of its notes before switching to the next set of singers.
        for (int end = start; end <= rows.Length; end++)
        {
            bool finished = end == rows.Length || rows[end].StartsWith('E');

            if (!finished && !rows[end].StartsWith('P'))
                continue;

            if (end > start)
            {
                var section = rows.AsSpan(start, end - start);
                var tempo = new TempoMap(bpm, gap, section, rows.AsSpan(0, headerLength));
                var phrases = ReadPhrases(section, tempo, relative);

                AddToVoices(voices, active, phrases);
            }

            if (finished)
                break;

            // P3 can mean a named third singer or a shared phrase for P1 and P2.
            int marker = int.Parse(rows[end][1..].Split(':')[0]);
            active = Singer(marker) != null ? [marker] : SingersInMask(marker);
            start = end + 1;
        }

        var parts = voices.Select(voice => new Part(
            Singer(voice.Key) ?? $"P{voice.Key}",
            voice.Value.OrderBy(line => line.Start).ToArray()));

        return new Chart(parts.ToArray(), []);
    }

    /// <summary>Assigns shared lines to every active singer without creating empty parts.</summary>
    /// <param name="voices">Destination phrase lists by singer number.</param>
    /// <param name="active">Singers named by the current player marker.</param>
    /// <param name="phrases">Lines since the previous player marker.</param>
    static void AddToVoices(SortedDictionary<int, List<Phrase>> voices, int[] active, List<Phrase> phrases)
    {
        if (phrases.Count == 0)
            return;

        if (active.Length > 1)
            phrases = phrases.Select(line => line with { Shared = true }).ToList();

        foreach (int singer in active)
        {
            if (voices.TryGetValue(singer, out var existing))
                existing.AddRange(phrases);
            else
                voices.Add(singer, [.. phrases]);
        }
    }

    /// <summary>Shares leading tempo changes only when the chart opens with a player marker.</summary>
    static int SharedHeaderLength(string[] rows)
    {
        int first = Array.FindIndex(rows, row => !string.IsNullOrWhiteSpace(row) && row[0] is not ('#' or 'B'));

        if (first < 0)
            throw new InvalidDataException("No vocal lines");

        return rows[first].StartsWith('P') ? first : 0;
    }

    /// <summary>Decodes a shared player marker. The lowest bit represents the first singer.</summary>
    static int[] SingersInMask(int marker) =>
        Enumerable.Range(1, 31).Where(id => (marker & (1 << (id - 1))) != 0).ToArray();

    /// <summary>Groups notes into phrases between two consecutive player markers.</summary>
    /// <param name="rows">Chart rows for this section, excluding the player markers.</param>
    /// <param name="tempo">Absolute tick-to-second mapping for this section.</param>
    /// <param name="relative">Whether note ticks are relative to the preceding line break.</param>
    /// <returns>Timed phrases from the current singer section.</returns>
    static List<Phrase> ReadPhrases(ReadOnlySpan<string> rows, TempoMap tempo, bool relative)
    {
        var phrases = new List<Phrase>();
        var line = new List<Syllable>();
        double shift = 0;
        bool first = true;

        void FinishLine()
        {
            if (line.Count == 0)
                return;

            phrases.Add(new Phrase(line.ToArray()));
            line.Clear();
        }

        foreach (string row in rows)
        {
            if (string.IsNullOrWhiteSpace(row) || row[0] is '#' or 'B')
                continue;

            if (row[0] == '-')
            {
                FinishLine();

                if (relative)
                {
                    var fields = row[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    shift += Number(fields.LastOrDefault());
                }

                continue;
            }

            var note = Note.Match(row);

            if (!note.Success)
                throw new InvalidDataException($"Invalid UltraStar row: {row}");

            double tick = Number(note.Groups[1].Value) + shift;
            double length = Math.Max(1, Number(note.Groups[2].Value));
            _ = Number(note.Groups[3].ValueSpan); // Validate the required pitch column.
            string lyric = note.Groups[4].Value;

            // A tempo change can fall inside the note. Convert both boundaries independently.
            // G is golden rap. Gold has no visual meaning in the normalized chart.
            line.Add(new Syllable(tempo.Time(tick), tempo.Time(tick + length), lyric,
                Italic: row[0] is 'F' or 'R' or 'G'));

            if (relative && first)
                shift = tick;

            first = false;
        }

        FinishLine();

        return phrases;
    }
}
