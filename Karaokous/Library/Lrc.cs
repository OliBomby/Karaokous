using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Reads both repeated line timestamps and enhanced LRC word timestamps.</summary>
internal static class Lrc
{
    static readonly Regex Stamp = new(@"\[(\d+:\d+(?:[.:]\d+)?)\]");
    static readonly Regex Word = new(@"<(\d+:\d+(?:\.\d+)?)>");
    static readonly Regex Header = new(@"^\[(\w+):(.*)\]$");

    /// <summary>Parses line and word timestamps with the file's timing offset.</summary>
    /// <param name="text">LRC contents.</param>
    /// <param name="tags">Metadata dictionary updated with fields present in the chart.</param>
    /// <param name="duration">Recording duration in seconds for the final line, or zero when unknown.</param>
    /// <returns>Timed chart with repeated timestamps expanded.</returns>
    public static Chart Read(string text, Dictionary<string, string> tags, double duration)
    {
        var lines = new List<(double Start, string Text)>();
        double offset = 0;
        foreach (var row in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            var header = Header.Match(row);
            string value = header.Groups[2].Value;
            switch (header.Groups[1].Value.ToLowerInvariant())
            {
                case "ar":
                    tags["ARTIST"] = value;
                    continue;
                case "ti":
                    tags["TITLE"] = value;
                    continue;
                case "al":
                    tags["EDITION"] = value;
                    continue;
                case "by":
                    tags["CREATOR"] = value;
                    continue;
                case "offset":
                    offset = Charts.Number(value) / 1000;
                    continue;
            }

            string lyric = Stamp.Replace(row, "");
            foreach (Match stamp in Stamp.Matches(row))
            {
                string clock = stamp.Groups[1].Value;
                if (clock.Count(c => c == ':') == 2)
                    clock = clock[..clock.LastIndexOf(':')] + "." + clock.Split(':')[^1];
                lines.Add((TimedLyrics.Time(clock), lyric));
            }
        }

        var ordered = lines.OrderBy(l => l.Start).ToArray();
        var result = new TimedLyrics();
        for (int i = 0; i < ordered.Length; i++)
        {
            var (start, lyric) = ordered[i];
            double end = i + 1 < ordered.Length ? ordered[i + 1].Start : duration;
            if (end <= start)
                end = start + 4;

            var notes = new List<Syllable>();
            int pos = 0;
            foreach (Match word in Word.Matches(lyric))
            {
                double next = TimedLyrics.Time(word.Groups[1].Value);
                if (word.Index > pos)
                    notes.Add(new(start - offset, next - offset, lyric[pos..word.Index]));
                start = next;
                pos = word.Index + word.Length;
            }
            if (pos < lyric.Length)
                notes.Add(new(start - offset, Math.Max(start, end) - offset, lyric[pos..]));
            result.Add("P1", new(notes.ToArray()));
        }
        return result.Build();
    }
}
