namespace Karaokous;

/// <summary>Collects cues in media seconds and builds one timeline per voice.</summary>
internal sealed class TimedLyrics
{
    const double TimingPrecision = .001;
    const double RoundingTolerance = .05;

    /// <summary>A validated phrase awaiting distribution to a vocal track.</summary>
    /// <param name="Voice">Singer or backing role.</param>
    /// <param name="Phrase">Timed line including alternate text.</param>
    /// <param name="Backing">Whether the line belongs to a backing track.</param>
    /// <param name="Color">Optional chart accent.</param>
    readonly record struct Cue(string Voice, Phrase Phrase, bool Backing, string? Color);

    readonly List<Cue> cues = [];
    readonly List<Phrase> shared = [];
    string? sharedColor;

    /// <summary>Distinct section starts in recording seconds, used for skipping.</summary>
    public SortedSet<double> Sections { get; } = [];

    /// <summary>Recognizes ASS flags and named or numeric font weights.</summary>
    /// <param name="weight">Weight from a subtitle style or override.</param>
    /// <returns>True when the source requests bold text.</returns>
    public static bool Bold(string? weight) =>
        weight is "-1" or "1" or "bold" || int.TryParse(weight, out int value) && value >= 600;

    /// <summary>Moves sustained choir passages with little lead overlap into the shared chorus.</summary>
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

    /// <summary>Validates one phrase and retains its singer assignment until all voices are known.</summary>
    /// <param name="voice">Singer name, ignored for a full chorus.</param>
    /// <param name="phrase">Timed words and optional alternate text.</param>
    /// <param name="backing">Whether the voice is a backing part.</param>
    /// <param name="color">Optional singer accent.</param>
    /// <param name="everyone">Whether every lead should receive this phrase.</param>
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
            cues.Add(new(voice, phrase, backing, color));
    }

    /// <summary>Assembles vocal timelines and removes uniform bold styling while retaining local emphasis.</summary>
    /// <param name="singers">Additional named singers who may appear only in shared lines.</param>
    /// <param name="overlapTolerance">Maximum time in seconds to trim from a hold at the next entrance.</param>
    /// <returns>Chart with leads first, followed by backing parts and sorted section markers.</returns>
    public Chart Build(IEnumerable<string>? singers = null, double overlapTolerance = 0)
    {
        // Whole-chart bold is a typeface choice. Preserve local changes as emphasis.
        var notes = cues.Select(c => c.Phrase).Concat(shared).SelectMany(p => p.Notes);
        bool uniformBold = notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).All(n => n.Bold);
        var normalized = uniformBold ? new Dictionary<Phrase, Phrase>(ReferenceEqualityComparer.Instance) : null;

        var parts = new List<Part>();
        var tracks = cues.ToLookup(c => (c.Voice, c.Backing));
        var leads = tracks.Where(t => !t.Key.Backing).Select(t => t.Key.Voice);
        if (shared.Count > 0)
            leads = leads.Union(singers ?? []).DefaultIfEmpty("P1");
        var backing = tracks.Where(t => t.Key.Backing).Select(t => t.Key.Voice);

        // A group cue is part of every lead's timeline, including singers with no solo lines.
        var voices = leads.Select(name => (name, false)).Concat(backing.Select(name => (name, true)));
        foreach (var (name, isBacking) in voices)
        {
            if (parts.Count >= 64)
                throw new InvalidDataException("Too many vocal parts");

            parts.Add(BuildPart(name, isBacking, tracks[(name, isBacking)], normalized, overlapTolerance));
        }

        return new Chart(parts.ToArray(), Sections.ToArray());
    }

    /// <summary>Merges shared lines into a lead and trims holds on its own timeline.</summary>
    /// <param name="name">Singer or backing role.</param>
    /// <param name="backing">True to exclude full-chorus lines.</param>
    /// <param name="voice">Cues assigned to this track.</param>
    /// <param name="normalized">Shared cache of copies with uniform bold removed, or null to retain emphasis.</param>
    /// <param name="tolerance">Maximum overlap to trim in seconds.</param>
    /// <returns>Timed part with a singer-specific accent when available.</returns>
    Part BuildPart(string name, bool backing, IEnumerable<Cue> voice, Dictionary<Phrase, Phrase>? normalized,
        double tolerance)
    {
        var phrases = voice.Select(cue => cue.Phrase);
        if (!backing)
            phrases = phrases.Concat(shared);

        var lines = phrases.OrderBy(phrase => phrase.Start).ToArray();
        if (normalized != null)
        {
            for (int i = 0; i < lines.Length; i++)
                lines[i] = WithoutBold(lines[i], normalized);
        }

        TrimHolds(lines, tolerance);

        return new Part(name, lines)
        {
            Color = voice.FirstOrDefault(cue => !cue.Phrase.Shared && cue.Color != null).Color ??
                (!backing && !voice.Any() ? sharedColor : null),
            Backing = backing
        };
    }

    /// <summary>Reuses the same normalized copy of a shared phrase across singers.</summary>
    /// <param name="line">Original uniformly bold phrase.</param>
    /// <param name="normalized">Normalized copies keyed by original phrase identity.</param>
    /// <returns>Copy whose base syllables have normal weight.</returns>
    static Phrase WithoutBold(Phrase line, Dictionary<Phrase, Phrase> normalized)
    {
        if (!normalized.TryGetValue(line, out var result))
        {
            result = line with { Notes = line.Notes.Select(note => note with { Bold = false }).ToArray() };
            normalized.Add(line, result);
        }

        return result;
    }

    /// <summary>Checks overlapping lines even when an intervening response has already ended.</summary>
    /// <param name="lines">Ordered track updated with shortened phrases.</param>
    /// <param name="tolerance">Maximum trimmable overlap in seconds.</param>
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

    /// <summary>Distinguishes a held ending from an intentional overlap.</summary>
    /// <param name="previous">Earlier phrase still sounding.</param>
    /// <param name="next">Incoming phrase.</param>
    /// <param name="tolerance">Maximum overlap allowed in seconds.</param>
    /// <returns>True if the entrance can follow without cutting off a new syllable or reading.</returns>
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

    /// <summary>Shortens only the final syllable and any reading that extends beyond the cutoff.</summary>
    /// <param name="previous">Phrase whose hold can safely be shortened.</param>
    /// <param name="start">Onset of the next phrase in seconds.</param>
    /// <returns>Copy of the phrase with the new release time.</returns>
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

    /// <summary>Parses colon-separated clock fields, seconds or milliseconds.</summary>
    /// <param name="value">Chart timestamp with up to three fields.</param>
    /// <returns>Timestamp in recording seconds.</returns>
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

    /// <summary>Fills missing artist and title fields from a standalone filename.</summary>
    /// <param name="file">Path to the chart.</param>
    /// <param name="tags">Metadata dictionary updated with fields present in the chart.</param>
    public static void DefaultTags(string file, Dictionary<string, string> tags)
    {
        var names = Path.GetFileNameWithoutExtension(file).Split(" - ", 2);
        tags.TryAdd("ARTIST", names.Length == 2 ? names[0] : "Unknown artist");
        tags.TryAdd("TITLE", names[^1]);
    }
}
