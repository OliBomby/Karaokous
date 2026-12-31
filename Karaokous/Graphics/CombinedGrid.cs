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

        // Only change the grid geometry in a rest shared by every voice. Within
        // a passage the center cell stays put as the other cells appear and clear.
        var passages = new List<Passage>();
        var preferred = new Dictionary<Part, int>();
        double from = double.NegativeInfinity;
        for (int first = 0; first < cues.Length;)
        {
            double end = cues[first].Line.End;
            int next = first + 1;
            while (next < cues.Length && cues[next].Line.Start - end < GraceSeconds)
                end = Math.Max(end, cues[next++].Line.End);

            passages.Add(new(from, Assign(cues.AsSpan(first, next - first), preferred)));
            from = end;
            first = next;
        }
        return passages.ToArray();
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
        public double End => Lines.Count == 0 ? double.NegativeInfinity : Lines[^1].End;
    }

    // Make all available cells known before the first entrance. A returning
    // singer may have used the third cell even if they enter first this time.
    static int PeakVoices(ReadOnlySpan<Cue> cues)
    {
        var ends = new PriorityQueue<double, double>();
        int peak = 0;
        foreach (var cue in cues)
        {
            while (ends.TryPeek(out double end, out _) && end <= cue.Line.Start)
                ends.Dequeue();
            ends.Enqueue(cue.Line.End, cue.Line.End);
            peak = Math.Max(peak, ends.Count);
        }
        return peak;
    }

    static Part[] Assign(ReadOnlySpan<Cue> cues, Dictionary<Part, int> preferred)
    {
        var cells = Enumerable.Range(0, PeakVoices(cues)).Select(i => new Cell(i)).ToList();
        var incoming = new HashSet<int>();
        double holdUntil = double.NegativeInfinity;
        Part? lastSolo = null;

        for (int i = 0; i < cues.Length; i++)
        {
            var (singer, line) = cues[i];
            // A null singer represents everyone. Reserve the middle even if
            // the chorus starts partway through a soloist's sustained line.
            incoming.Clear();
            bool reserveCenter = false;
            for (int j = i + 1; j < cues.Length && cues[j].Line.Start < line.End; j++)
            {
                if (cues[j].Singer is not { } other)
                    reserveCenter = true;
                else if (preferred.TryGetValue(other, out int index))
                    incoming.Add(index);
                else if (other == lastSolo)
                    incoming.Add(0);
            }

            bool joins = i + 1 < cues.Length && cues[i + 1].Line.Start < line.End;
            if (joins || cells.Any(c => c.End > line.Start))
                holdUntil = Math.Max(holdUntil, line.End + GraceSeconds);

            var free = cells.Where(c => c.End <= line.Start);
            Cell? cell = null;
            if (singer != null && line.End <= holdUntil)
            {
                if (reserveCenter)
                    free = free.Where(c => c.Index != 0);

                // Keep a preference per singer across rests and intervening
                // voices. A center-only passage doesn't erase a duet position.
                if (preferred.TryGetValue(singer, out int index))
                    cell = free.FirstOrDefault(c => c.Index == index);

                var available = free.Where(c => !incoming.Contains(c.Index));
                cell ??= singer.Backing ? available.LastOrDefault() : available.FirstOrDefault();
            }
            else
                lastSolo = singer;

            cell ??= free.FirstOrDefault();
            if (cell == null)
            {
                // All outer cells are busy and the chorus needs the center.
                cell = new Cell(cells.Count);
                cells.Add(cell);
            }
            cell.Lines.Add(line);
            if (singer != null && line.End <= holdUntil)
                preferred[singer] = cell.Index;
        }
        return cells.Select(c => new Part("", c.Lines.ToArray())).ToArray();
    }
}
