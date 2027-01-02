namespace Karaokous;

/// <summary>Collects cues in media seconds and builds one timeline per voice.</summary>
internal sealed class TimedLyrics
{
    const double TimingPrecision = .001;
    const double RoundingTolerance = .05;

    readonly List<(string Voice, Phrase Phrase, bool Backing, string? Color)> cues = [];
    readonly List<Phrase> shared = [];
    string? sharedColor;
    public SortedSet<double> Sections { get; } = [];

    public static bool Bold(string? weight) =>
        weight is "-1" or "1" or "bold" || int.TryParse(weight, out int value) && value >= 600;

    // Mugen's Choir style can mean a response over the lead, or a full chorus.
    // Only reassign sustained passages with very little simultaneous lead singing.
    public void ClassifyChoir()
    {
        var choir = cues.Where(c => c.Backing && c.Voice == "Choir").Select(c => c.Phrase)
            .OrderBy(p => p.Start).ToArray();
        if (choir.Length == 0)
            return;

        var leads = cues.Where(c => !c.Backing).Select(c => c.Phrase).Concat(shared).OrderBy(p => p.Start);
        var intervals = new List<(double Start, double End)>();
        foreach (var line in leads)
        {
            if (intervals.Count > 0 && line.Start <= intervals[^1].End)
                intervals[^1] = (intervals[^1].Start, Math.Max(intervals[^1].End, line.End));
            else
                intervals.Add((line.Start, line.End));
        }

        var chorus = new HashSet<Phrase>(ReferenceEqualityComparer.Instance);
        int lead = 0;
        for (int first = 0, next; first < choir.Length; first = next)
        {
            double duration = 0, overlap = 0, end = choir[first].Start;
            next = first;
            while (next < choir.Length && choir[next].Start <= end + .8 && choir[next].Start >= end - .5)
            {
                var line = choir[next++];
                double start = Math.Max(end, line.Start);
                end = Math.Max(end, line.End);
                duration += end - start;
                while (lead < intervals.Count && intervals[lead].End <= start)
                    lead++;
                for (int i = lead; i < intervals.Count && intervals[i].Start < end; i++)
                    overlap += Math.Min(end, intervals[i].End) - Math.Max(start, intervals[i].Start);
            }
            if (next - first >= 2 && duration >= 3 && overlap <= .15 * duration)
                foreach (var line in choir[first..next])
                {
                    chorus.Add(line);
                    shared.Add(line with { Shared = true });
                }
        }
        cues.RemoveAll(c => chorus.Contains(c.Phrase));
    }

    public void Add(string voice, Phrase phrase, bool backing = false, string? color = null, bool everyone = false)
    {
        if (phrase.Notes.Length == 0 || !phrase.Notes.Any(n => !string.IsNullOrWhiteSpace(n.Text)))
            return;

        if (phrase.Notes.Length > 4096 || phrase.Notes.Any(n => !double.IsFinite(n.Start) ||
            !double.IsFinite(n.End) || n.End < n.Start || n.Text.Length > 8192))
            throw new InvalidDataException("Invalid lyric timing or length");

        if (everyone)
        {
            sharedColor ??= color;
            shared.Add(phrase with { Shared = true });
        }
        else
            cues.Add((voice, phrase, backing, color));
    }

    public Chart Build(IEnumerable<string>? singers = null, double overlapTolerance = 0)
    {
        // Whole-chart bold is a typeface choice. Preserve local changes as emphasis.
        var notes = cues.Select(c => c.Phrase).Concat(shared).SelectMany(p => p.Notes);
        bool uniformBold = notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).All(n => n.Bold);
        var normalized = new Dictionary<Phrase, Phrase>(ReferenceEqualityComparer.Instance);

        Phrase Normalize(Phrase line)
        {
            if (!uniformBold)
                return line;
            if (!normalized.TryGetValue(line, out var result))
            {
                result = line with { Notes = line.Notes.Select(n => n with { Bold = false }).ToArray() };
                normalized.Add(line, result);
            }
            return result;
        }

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
            if (parts.Count >= 64)
                throw new InvalidDataException("Too many vocal parts");

            var voice = tracks[(name, isBacking)];
            var phrases = voice.Select(c => c.Phrase);
            if (!isBacking)
                phrases = phrases.Concat(shared);

            var lines = phrases.OrderBy(p => p.Start).Select(Normalize).ToArray();
            TrimHolds(lines, overlapTolerance);
            parts.Add(new Part(name, lines)
            {
                Color = voice.FirstOrDefault(c => !c.Phrase.Shared && c.Color != null).Color ??
                    (!isBacking && !voice.Any() ? sharedColor : null),
                Backing = isBacking
            });
        }
    }

    // A short response can end before the held line that surrounds it.
    // Check the still-sounding lines, even when the last one has finished.
    static void TrimHolds(Phrase[] lines, double tolerance)
    {
        var active = new List<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            for (int j = active.Count - 1; j >= 0; j--)
                if (lines[active[j]].End <= line.Start + TimingPrecision)
                    active.RemoveAt(j);

            for (int j = 0; j < active.Count && tolerance > 0; j++)
            {
                int previous = active[j];
                if (!CanFollow(lines[previous], line, tolerance))
                    continue;

                lines[previous] = TrimHold(lines[previous], line.Start);
                active.RemoveAt(j);
                break;
            }
            if (active.Count >= 64)
                throw new InvalidDataException("Too many simultaneous lines");
            active.Add(i);
        }
    }

    internal static bool CanFollow(Phrase previous, Phrase next, double tolerance)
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
    internal static Phrase TrimHold(Phrase previous, double start)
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
            return Charts.Number(value.AsSpan()[..^2]) / 1000;
        var stamp = value.AsSpan().TrimEnd('s');
        double seconds = 0;
        int fields = 0;
        foreach (var range in stamp.Split(':'))
        {
            if (++fields > 3 || stamp[range].IsWhiteSpace())
                throw new InvalidDataException("Invalid timestamp");
            seconds = 60 * seconds + Charts.Number(stamp[range]);
        }
        return seconds;
    }

    public static void DefaultTags(string file, Dictionary<string, string> tags)
    {
        var names = Path.GetFileNameWithoutExtension(file).Split(" - ", 2);
        tags.TryAdd("ARTIST", names.Length == 2 ? names[0] : "Unknown artist");
        tags.TryAdd("TITLE", names[^1]);
    }
}
