namespace Karaokous;

/// <summary>Plan the cells before playback so a preview and its sung line always occupy the same cell.</summary>
internal static class CombinedGrid
{
    // A short handoff inside a duet should not send either singer back to the middle.
    const double GraceSeconds = 2;
    const double RoundingSeconds = .05;

    /// <summary>A phrase before its panel is chosen.</summary>
    /// <param name="Singer">Original singer, or null for a full chorus.</param>
    /// <param name="Line">Phrase to display.</param>
    internal readonly record struct Cue(Part? Singer, Phrase Line);

    /// <summary>A stretch of the song that uses one panel arrangement.</summary>
    /// <param name="From">Previous passage's end in seconds, or negative infinity for the first passage.</param>
    /// <param name="Panels">Parts assembled by cell, with the lead first.</param>
    internal sealed record Passage(double From, Part[] Panels);

    /// <summary>Changes the grid only during rests shared by every voice.</summary>
    /// <param name="cues">Cues ordered by onset after trimming small overlaps.</param>
    /// <returns>Passages in playback order, including an empty passage for an empty chart.</returns>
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

            var passage = runs.AsSpan(first, next - first);
            var placement = new Placement(PeakVoices(passage), preferred);
            passages.Add(new(from, placement.Assign(passage)));
            from = end;
            first = next;
        }
        return passages.ToArray();
    }

    /// <summary>A singer's overlapping lines that must stay in the same cell.</summary>
    /// <param name="Singer">Original singer, or null for a chorus.</param>
    /// <param name="Lines">Overlapping phrases in onset order.</param>
    /// <param name="End">Latest release in seconds.</param>
    sealed record Run(Part? Singer, List<Phrase> Lines, double End)
    {
        /// <summary>First onset in this run, in seconds.</summary>
        public double Start => Lines[0].Start;
    }

    /// <summary>Groups overlapping phrases from one singer.</summary>
    /// <param name="singer">All cues for one singer or for the chorus.</param>
    /// <returns>One run per uninterrupted overlap, in onset order.</returns>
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

    /// <summary>Sorts entrances and trims small timing overlaps on copies of held notes.</summary>
    /// <param name="lines">Solo, shared and backing cues.</param>
    /// <returns>Cues ordered by onset with the original singer identities.</returns>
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

    /// <summary>Accumulates the phrases assigned to one panel.</summary>
    /// <param name="index">Position in the passage with zero at the center.</param>
    sealed class Cell(int index)
    {
        /// <summary>Panel index in the resulting passage.</summary>
        public int Index => index;

        /// <summary>Phrases assigned to this cell so far.</summary>
        public readonly List<Phrase> Lines = [];

        /// <summary>Time in seconds when the cell becomes free.</summary>
        public double End = double.NegativeInfinity;
    }

    /// <summary>Counts simultaneous singers before assigning any cells.</summary>
    /// <remarks>
    /// Make all available cells known before the first entrance. A returning
    /// singer may have used the third cell even if they enter first this time.
    /// </remarks>
    /// <param name="runs">Runs in onset order.</param>
    /// <returns>Maximum number of runs active at once.</returns>
    static int PeakVoices(ReadOnlySpan<Run> runs)
    {
        var active = new LyricTimeline.ActiveLines();
        foreach (var run in runs)
            active.Add(run.Start, run.End);
        return active.Peak;
    }

    /// <summary>Tracks cell occupancy for one passage and remembers the last position of each singer.</summary>
    /// <param name="count">Initial number of cells based on peak overlap.</param>
    /// <param name="preferred">Last cell used by each singer across passages, updated on assignment.</param>
    sealed class Placement(int count, Dictionary<Part, int> preferred)
    {
        readonly List<Cell> cells = Enumerable.Range(0, count).Select(i => new Cell(i)).ToList();
        readonly HashSet<int> incoming = [];
        double holdUntil = double.NegativeInfinity;
        Part? lastSolo;

        /// <summary>Places all runs in singing order.</summary>
        /// <param name="runs">Runs belonging to this passage.</param>
        /// <returns>One display part for each cell in this passage.</returns>
        public Part[] Assign(ReadOnlySpan<Run> runs)
        {
            for (int i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                var cell = Place(run, runs[(i + 1)..]);
                cell.Lines.AddRange(run.Lines);
                cell.End = run.End;
            }

            return cells.Select(cell => new Part("", cell.Lines.ToArray())).ToArray();
        }

        /// <summary>Keeps duet positions during short handoffs and returns solos to the center.</summary>
        /// <param name="run">Incoming run.</param>
        /// <param name="later">Remaining runs in onset order.</param>
        /// <returns>Cell to receive the run's phrases.</returns>
        Cell Place(Run run, ReadOnlySpan<Run> later)
        {
            bool joins = !later.IsEmpty && later[0].Start < run.End;
            if (joins || cells.Any(cell => cell.End > run.Start))
                holdUntil = Math.Max(holdUntil, run.End + GraceSeconds);

            if (run.Singer is not { } singer || run.End > holdUntil)
            {
                lastSolo = run.Singer;
                return cells[0];
            }

            bool reserveCenter = FindReservations(later, run.End);
            var cell = ChooseCell(singer, run.Start, reserveCenter);
            preferred[singer] = cell.Index;
            return cell;
        }

        /// <summary>Records preferred cells of singers who will join the current hold.</summary>
        /// <param name="later">Remaining runs in onset order.</param>
        /// <param name="end">End of the current hold in seconds.</param>
        /// <returns>True if a chorus needs the center during this hold.</returns>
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

        /// <summary>Tries the singer's usual cell before borrowing another free position.</summary>
        /// <param name="singer">Singer entering the passage.</param>
        /// <param name="start">Entrance time in seconds.</param>
        /// <param name="reserveCenter">Whether to leave the center free for a chorus.</param>
        /// <returns>An available cell, adding an outer one when the center is reserved.</returns>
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
