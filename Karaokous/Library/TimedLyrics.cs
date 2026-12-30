using System.Globalization;

namespace Karaokous;

/// <summary>Collects cues in media seconds. Overlapping vocals need independent rows on stage.</summary>
internal sealed class TimedLyrics
{
    const double TimingPrecision = .001;
    const double RoundingTolerance = .05;

    readonly List<(string Voice, Phrase Phrase, bool Backing, string? Color)> cues = [];
    readonly List<Phrase> shared = [];
    public SortedSet<double> Sections { get; } = [];

    // Missing weight and explicit regular weight have different meanings in a bold theme.
    public static int? FontWeight(string? value) => value switch
    {
        "-1" or "1" or "bold" => 700,
        "0" or "normal" => 400,
        _ when int.TryParse(value, out int weight) && weight is >= 100 and <= 900 => weight,
        _ => null
    };

    public static double? Length(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            && double.IsFinite(n) && n >= 0 ? n : null;

    public void Add(string voice, Phrase phrase, bool backing = false, string? color = null, bool everyone = false)
    {
        if (phrase.Notes.Length == 0 || !phrase.Notes.Any(n => !string.IsNullOrWhiteSpace(n.Text)))
            return;

        if (phrase.Notes.Length > 4096 || phrase.Notes.Any(n => !double.IsFinite(n.Start) ||
            !double.IsFinite(n.End) || n.End < n.Start || n.Text.Length > 8192))
            throw new InvalidDataException("Invalid lyric timing or length");

        if (everyone)
            shared.Add(phrase with { Shared = true });
        else
            cues.Add((voice, phrase, backing, color));
    }

    public Chart Build(IEnumerable<string>? singers = null, double overlapTolerance = 0)
    {
        var parts = new List<Part>();
        var tracks = cues.ToLookup(c => (c.Voice, c.Backing));
        var leads = tracks.Where(t => !t.Key.Backing).Select(t => t.Key.Voice);
        if (shared.Count > 0)
            leads = leads.Union(singers ?? []).DefaultIfEmpty("P1");
        var backing = tracks.Where(t => t.Key.Backing).Select(t => t.Key.Voice);

        // A group cue is part of every lead's timeline, including singers with no solo lines.
        foreach (var voice in leads)
            AddPart(voice, false);
        foreach (var voice in backing)
            AddPart(voice, true);

        return new Chart(parts.ToArray(), Sections.ToArray());

        void AddPart(string name, bool isBacking)
        {
            var voice = tracks[(name, isBacking)];
            var lanes = new List<List<Phrase>>();
            var phrases = voice.Select(c => c.Phrase);
            if (!isBacking)
                phrases = phrases.Concat(shared);

            foreach (var line in phrases.OrderBy(p => p.Start))
            {
                // Try a short hold on the main track before reusing a free overlap track.
                var lane = lanes.FirstOrDefault(l => CanFollow(l[^1], line, overlapTolerance));
                if (lane == null)
                {
                    if (parts.Count + lanes.Count >= 64)
                        throw new InvalidDataException("Too many concurrent voices");
                    lane = [];
                    lanes.Add(lane);
                }
                else if (lane[^1].End > line.Start + TimingPrecision)
                    lane[^1] = TrimHold(lane[^1], line.Start);
                lane.Add(line);
            }

            for (int i = 0; i < lanes.Count; i++)
                parts.Add(new Part(name, lanes[i].ToArray())
                {
                    OverlapIndex = lanes.Count > 1 ? i : null,
                    Color = voice.FirstOrDefault(c => !c.Phrase.Shared).Color,
                    Backing = isBacking
                });
        }
    }

    static bool CanFollow(Phrase previous, Phrase next, double tolerance)
    {
        if (previous.End <= next.Start + TimingPrecision)
            return true;
        var last = previous.Notes[^1];
        double lastStart = last.Reading.Length > 0 ? last.Reading[^1].Start : last.Start;
        if (lastStart >= next.Start - TimingPrecision)
            return false;

        // Keep short interjections and near-simultaneous lines separate. Beyond
        // rounding errors, the hold must cover at most half of either line.
        double shorter = Math.Min(previous.End - previous.Start, next.End - next.Start);
        double allowed = Math.Min(tolerance, Math.Max(RoundingTolerance, shorter / 2));
        return previous.End <= next.Start + allowed + TimingPrecision;
    }

    // A group line can end at different times for each singer. Only shorten
    // the copy on this track, including any reading of the held syllable.
    static Phrase TrimHold(Phrase previous, double start)
    {
        var notes = previous.Notes.ToArray();
        var last = notes[^1];
        var reading = last.Reading;
        if (reading.Length > 0 && reading[^1].End > start)
        {
            reading = reading.ToArray();
            reading[^1] = reading[^1] with { End = start };
        }
        notes[^1] = last with { End = start, Reading = reading };
        return previous with { Notes = notes };
    }

    public static double Time(string value)
    {
        if (value.EndsWith("ms"))
            return Charts.Number(value[..^2]) / 1000;
        var fields = value.TrimEnd('s').Split(':');
        if (fields.Length is < 1 or > 3 || fields.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid timestamp");
        return fields.Aggregate(0d, (time, field) => 60 * time + Charts.Number(field));
    }

    public static void DefaultTags(string file, Dictionary<string, string> tags)
    {
        var names = Path.GetFileNameWithoutExtension(file).Split(" - ", 2);
        tags.TryAdd("ARTIST", names.Length == 2 ? names[0] : "Unknown artist");
        tags.TryAdd("TITLE", names[^1]);
    }
}
