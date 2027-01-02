namespace Karaokous;

/// <summary>Plan the cells before playback so a preview and its sung line always occupy the same cell.</summary>
internal static class CombinedGrid
{
    // A short handoff inside a duet should not send either singer back to the middle.
    const double GraceSeconds = 2;
    const double RoundingSeconds = .05;

    internal readonly record struct Cue(Part? Singer, Phrase Line);
    internal sealed record Passage(double From, Part[] Panels);

    public static Passage[] Plan(Cue[] cues)
    {
        if (cues.Length == 0)
            return [new(double.NegativeInfinity, [])];

        // A singer keeps one cell until all of their simultaneous lines finish.
        // The layout inside the cell handles the individual start and end times.
        var runs = cues.GroupBy(c => c.Singer).SelectMany(Runs).OrderBy(r => r.Start).ToArray();

        // Only change the grid geometry in a rest shared by every voice. Within
        // a passage the center cell stays put as the other cells appear and clear.
        var passages = new List<Passage>();
        var preferred = new Dictionary<Part, int>();
        double from = double.NegativeInfinity;
        for (int first = 0; first < runs.Length;)
        {
            double end = runs[first].End;
            int next = first + 1;
            while (next < runs.Length && runs[next].Start - end < GraceSeconds)
                end = Math.Max(end, runs[next++].End);

            passages.Add(new(from, Assign(runs.AsSpan(first, next - first), preferred)));
            from = end;
            first = next;
        }
        return passages.ToArray();
    }

    sealed record Run(Part? Singer, List<Phrase> Lines, double End)
    {
        public double Start => Lines[0].Start;
    }

    static IEnumerable<Run> Runs(IGrouping<Part?, Cue> singer)
    {
        var lines = new List<Phrase>();
        double end = double.NegativeInfinity;
        foreach (var cue in singer)
        {
            if (lines.Count > 0 && cue.Line.Start >= end)
            {
                yield return new Run(singer.Key, lines, end);
                lines = [];
            }
            lines.Add(cue.Line);
            end = Math.Max(end, cue.Line.End);
        }
        yield return new Run(singer.Key, lines, end);
    }

    // Only ignore timing noise at the end of a hold. Never drop a short
    // response or trim the source chart used by the part picker and playback.
    public static Cue[] Timeline(IEnumerable<Cue> lines)
    {
        var cues = lines.OrderBy(c => c.Line.Start).ToArray();
        int next = 0;
        for (int i = 0; i < cues.Length; i++)
        {
            // Simultaneous singers may both hold the same final syllable.
            var line = cues[i].Line;
            while (next < cues.Length && cues[next].Line.Start <= line.Start)
                next++;
            if (next == cues.Length)
                break;

            var entrance = cues[next].Line;
            if (line.End > entrance.Start && line.End <= entrance.End && line.Notes[^1].Start < entrance.Start &&
                TimedLyrics.CanFollow(line, entrance, RoundingSeconds))
                cues[i] = cues[i] with { Line = TimedLyrics.TrimHold(line, entrance.Start) };
        }
        return cues;
    }

    sealed class Cell(int index)
    {
        public int Index => index;
        public readonly List<Phrase> Lines = [];
        public double End = double.NegativeInfinity;
    }

    // Make all available cells known before the first entrance. A returning
    // singer may have used the third cell even if they enter first this time.
    static int PeakVoices(ReadOnlySpan<Run> runs)
    {
        var active = new LyricTimeline.ActiveLines();
        foreach (var run in runs)
            active.Add(run.Start, run.End);
        return active.Peak;
    }

    static Part[] Assign(ReadOnlySpan<Run> runs, Dictionary<Part, int> preferred)
    {
        var cells = Enumerable.Range(0, PeakVoices(runs)).Select(i => new Cell(i)).ToList();
        var incoming = new HashSet<int>();
        double holdUntil = double.NegativeInfinity;
        Part? lastSolo = null;

        for (int i = 0; i < runs.Length; i++)
        {
            var run = runs[i];
            var later = runs[(i + 1)..];
            bool joins = !later.IsEmpty && later[0].Start < run.End;
            if (joins || cells.Any(c => c.End > run.Start))
                holdUntil = Math.Max(holdUntil, run.End + GraceSeconds);

            Cell cell;
            if (run.Singer is { } singer && run.End <= holdUntil)
            {
                bool reserveCenter = FindReservations(later, run.End);
                cell = ChooseCell(singer, run.Start, reserveCenter);
                preferred[singer] = cell.Index;
            }
            else
            {
                // A solo or chorus uses the center without changing duet positions.
                lastSolo = run.Singer;
                cell = cells[0];
            }
            cell.Lines.AddRange(run.Lines);
            cell.End = run.End;
        }
        return cells.Select(c => new Part("", c.Lines.ToArray())).ToArray();

        // Leave the center free for a chorus starting during this hold.
        // Other singers' preferred cells can be borrowed if necessary.
        bool FindReservations(ReadOnlySpan<Run> later, double end)
        {
            incoming.Clear();
            bool reserveCenter = false;
            foreach (var next in later)
            {
                if (next.Start >= end)
                    break;
                if (next.Singer is not { } singer)
                    reserveCenter = true;
                else if (preferred.TryGetValue(singer, out int index))
                    incoming.Add(index);
                else if (singer == lastSolo)
                    incoming.Add(0);
            }
            return reserveCenter;
        }

        Cell ChooseCell(Part singer, double start, bool reserveCenter)
        {
            var free = cells.Where(c => c.End <= start && (!reserveCenter || c.Index != 0));
            if (preferred.TryGetValue(singer, out int index) && free.FirstOrDefault(c => c.Index == index) is { } usual)
                return usual;

            var available = free.Where(c => !incoming.Contains(c.Index));
            var cell = singer.Backing ? available.LastOrDefault() : available.FirstOrDefault();
            cell ??= free.FirstOrDefault();
            if (cell != null)
                return cell;

            // All outer cells are busy and the chorus needs the center.
            var extra = new Cell(cells.Count);
            cells.Add(extra);
            return extra;
        }
    }
}
