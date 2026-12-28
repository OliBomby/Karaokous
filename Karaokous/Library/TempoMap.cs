namespace Karaokous;

/// <summary>
/// Converts absolute UltraStar ticks to elapsed seconds across tempo changes for one singer.
/// </summary>
/// <remarks>
/// UltraStar counts four ticks per beat. A B line names an absolute tick,
/// even when the notes themselves use relative positions.
/// </remarks>
internal sealed class TempoMap
{
    /// <summary>
    /// A constant-tempo interval anchored to its absolute starting tick and time in seconds.
    /// </summary>
    readonly record struct Segment(double Tick, double Start, double SecondsPerTick)
    {
        public double Time(double tick) => Start + (tick - Tick) * SecondsPerTick;
    }

    readonly List<Segment> segments = [];

    /// <summary>
    /// Builds the ordered timing segments for one singer, including changes inside held
    /// syllables.
    /// </summary>
    /// <param name="bpm">Initial tempo in beats per minute.</param>
    /// <param name="gap">Initial lyric offset in seconds.</param>
    /// <param name="rows">Rows for this singer, including inline tempo changes.</param>
    /// <param name="shared">Rows preceding the first singer marker that apply to every part.</param>
    public TempoMap(double bpm, double gap, ReadOnlySpan<string> rows, ReadOnlySpan<string> shared = default)
    {
        // Some editors group tempo changes before the first note. Others
        // place them between notes, possibly in the middle of a held note.
        var changes = new SortedDictionary<double, double> { [0] = bpm };

        ReadChanges(shared);
        ReadChanges(rows);

        void ReadChanges(ReadOnlySpan<string> lines)
        {
            foreach (string row in lines)
            {
                if (!row.StartsWith('B'))
                    continue;

                var fields = row[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

                if (fields.Length < 2)
                    throw new InvalidDataException("Invalid BPM change");

                changes[Charts.Number(fields[0])] = Charts.Number(fields[1]);
            }
        }

        foreach (var (tick, tempo) in changes)
        {
            if (tick < 0 || tempo <= 0)
                throw new InvalidDataException("Missing or invalid tempo");

            double start = tick == 0 ? gap : segments[^1].Time(tick);
            segments.Add(new(tick, start, 15 / tempo));
        }
    }

    /// <summary>
    /// Returns the song time for a tick independently of previous lookups or seek direction.
    /// </summary>
    /// <param name="tick">Absolute chart tick, with four ticks per beat.</param>
    /// <returns>Time in seconds, including the chart gap.</returns>
    public double Time(double tick)
    {
        // Find the last change at or before this tick. Both ends of a
        // syllable are looked up independently, without a playback cursor.
        int first = 0, last = segments.Count;

        while (first + 1 < last)
        {
            int middle = (first + last) / 2;

            if (segments[middle].Tick <= tick)
                first = middle;
            else
                last = middle;
        }

        return segments[first].Time(tick);
    }
}
