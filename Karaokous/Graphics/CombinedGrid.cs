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
        double from = double.NegativeInfinity;
        for (int first = 0; first < cues.Length;)
        {
            double end = cues[first].Line.End;
            int next = first + 1;
            while (next < cues.Length && cues[next].Line.Start - end < GraceSeconds)
                end = Math.Max(end, cues[next++].Line.End);

            passages.Add(new(from, Assign(cues.AsSpan(first, next - first))));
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

    sealed class Cell
    {
        public Part? Singer;
        public readonly List<Phrase> Lines = [];
        public double End => Lines.Count == 0 ? double.NegativeInfinity : Lines[^1].End;
    }

    static Part[] Assign(ReadOnlySpan<Cue> cues)
    {
        var cells = new List<Cell>();
        double holdUntil = double.NegativeInfinity;
        for (int i = 0; i < cues.Length; i++)
        {
            var (singer, line) = cues[i];
            bool joins = i + 1 < cues.Length && cues[i + 1].Line.Start < line.End;
            bool overlaps = joins || cells.Any(c => c.End > line.Start);
            if (overlaps)
                holdUntil = Math.Max(holdUntil, line.End + GraceSeconds);

            // Book the second cell before an incoming duet so the returning
            // singer can keep their side, even when the entrance order flips.
            while (joins && cells.Count < 2)
                cells.Add(new Cell());

            var free = cells.Where(c => c.End <= line.Start);
            Cell? cell = null;
            if (singer != null && line.End <= holdUntil)
                cell = free.FirstOrDefault(c => c.Singer == singer);

            if (cell == null && joins && singer != null)
            {
                var incoming = cues[i + 1].Singer;
                cell = singer.Backing ? free.LastOrDefault() : free.FirstOrDefault(c => c.Singer != incoming);
            }
            cell ??= free.FirstOrDefault();
            if (cell == null)
            {
                cell = new Cell();
                cells.Add(cell);
            }
            cell.Singer = singer;
            cell.Lines.Add(line);
        }
        return cells.Select(c => new Part("", c.Lines.ToArray())).ToArray();
    }
}
