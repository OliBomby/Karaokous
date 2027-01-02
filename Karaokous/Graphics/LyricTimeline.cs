namespace Karaokous;

/// <summary>Schedules overlapping lyrics and computes their positions directly from playback time.</summary>
internal sealed class LyricTimeline(LyricPreferences options)
{
    const double SlideSeconds = .5;
    public const double FadeSeconds = .3;
    const double FadePerSecond = .6;
    public const double PreviewFadeDistance = 16;

    /// <summary>Schedule once after wrapping. Seeking never changes a cue's assigned slot.</summary>
    internal record Cue(double Start, double End)
    {
        public double RomanHeight { get; init; }
        public double ReadingHeight { get; init; }
        public double PreviousEnd { get; set; }
        public double CurrentFrom => Math.Min(PreviousEnd, Start);
        public double PreviewFrom { get; set; } = double.NegativeInfinity;
        public double VisibleFrom(double previewSeconds) => Math.Max(PreviewFrom, Start - previewSeconds);
        public int Slot { get; set; }
        public int ExtraRows { get; set; }
        public double PreviousSlotEnd { get; set; } = double.NegativeInfinity;
        public double NextSlotStart { get; set; } = double.PositiveInfinity;
    }

    // Lines start in order but can end out of order. An echo finishing during
    // a hold frees a row for the next preview, even while the hold continues.
    internal sealed class ActiveLines
    {
        readonly PriorityQueue<double, double> ends = new();
        public double LastFinished { get; private set; } = double.NegativeInfinity;
        public double LastEnd { get; private set; } = double.NegativeInfinity;
        public int Peak { get; private set; } = 1;
        public int Count => ends.Count;

        public void FinishThrough(double time)
        {
            while (ends.TryPeek(out double previous, out _) && previous <= time)
                LastFinished = ends.Dequeue();
        }

        public void Add(double start, double end)
        {
            FinishThrough(start);
            ends.Enqueue(end, end);
            LastEnd = Math.Max(LastEnd, end);
            Peak = Math.Max(Peak, ends.Count);
        }
    }

    // Give each entrance its normal look-ahead. For lines sung together, open
    // their previews together too, so a quick response doesn't conceal the next one.
    public static void Schedule(Cue[] rows, LyricPreferences options, bool singlePanel)
    {
        int upcoming = options.Upcoming;
        var active = new ActiveLines();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            row.PreviousEnd = active.LastEnd;
            active.Add(row.Start, row.End);
            if (upcoming == 0)
                row.PreviewFrom = row.CurrentFrom;
            else if (i + upcoming < rows.Length)
                rows[i + upcoming].PreviewFrom = active.LastFinished;
        }
        bool overlaps = singlePanel && active.Peak > 1;
        if (options.Transition == LineTransition.Slide)
        {
            if (overlaps)
                ReserveSlideRows(rows);
        }
        else
        {
            AssignSlots(rows, upcoming + 1, options.PreviewSeconds);
            if (overlaps && upcoming == 0)
                ReserveFixedRows(rows);
        }
    }

    // Without previews each overlapping group starts in slot zero. Keep the
    // entire group in singing order until its last line ends.
    static void ReserveFixedRows(Cue[] rows)
    {
        for (int first = 0, next; first < rows.Length; first = next)
        {
            int lastSlot = 0;
            next = first + 1;
            while (next < rows.Length && rows[next].Start < rows[next].PreviousEnd)
                lastSlot = Math.Max(lastSlot, rows[next++].Slot);
            for (int i = first; i < next; i++)
                rows[i].ExtraRows = lastSlot;
        }
    }

    // Reserve room only while this line leads. Repeated short echoes under
    // one hold reuse the same row, even when they end out of order.
    static void ReserveSlideRows(Cue[] rows)
    {
        var active = new ActiveLines();
        int index = 0;
        foreach (var lead in rows)
        {
            if (lead.End <= lead.PreviousEnd)
                continue;
            active.FinishThrough(lead.PreviousEnd);
            int peak = active.Count;
            while (index < rows.Length && rows[index].Start < lead.End)
            {
                var row = rows[index++];
                active.Add(row.Start, row.End);
                peak = Math.Max(peak, active.Count);
            }
            lead.ExtraRows = Math.Max(0, peak - 1);
        }
    }

    // Rotate through the normal positions first. Borrow an extra slot only
    // while all of them are occupied, without moving any visible preview.
    static void AssignSlots(Cue[] rows, int rotation, double previewSeconds)
    {
        int cursor = 0;
        var slots = new List<Cue?>(new Cue?[rotation]);
        foreach (var row in rows)
        {
            double enter = row.VisibleFrom(previewSeconds);
            int slot = cursor;
            for (int j = 0; j < rotation && slots[slot]?.End > enter; j++)
                slot = (slot + 1) % rotation;
            if (slots[slot]?.End > enter)
            {
                slot = rotation;
                while (slot < slots.Count && slots[slot]?.End > enter)
                    slot++;
                if (slot == slots.Count)
                    slots.Add(null);
            }
            else
                cursor = (slot + 1) % rotation;

            if (slots[slot] is { } previous)
            {
                row.PreviousSlotEnd = previous.End;
                previous.NextSlotStart = row.Start;
            }
            row.Slot = slot;
            slots[slot] = row;
        }
    }

    public readonly record struct Geometry(bool Bottom, double Pitch, double Scale, double Spacing, double PreviewLimit)
    {
        public double FixedPitch => Pitch / Scale;
    }

    public readonly record struct Position(int Index, bool Current, double Offset, double Opacity);
    readonly List<Position> visible = [];

    /// <summary>Positions relative to the panel origin. Reuse the buffer for each panel and frame.</summary>
    public ReadOnlySpan<Position> At(Cue[] rows, Geometry layout, double time)
    {
        visible.Clear();
        if (options.Transition == LineTransition.Slide)
            Slide(rows, layout, CurrentRow(rows, time), time);
        else
            Fixed(rows, layout, time);
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(visible);
    }

    /// <summary>Prepare the next words even if a much earlier row is still held.</summary>
    public int PreparationIndex(Cue[] rows, double time)
    {
        int index = CurrentRow(rows, time);
        if (index == rows.Length)
            return -1;
        while (index + 1 < rows.Length && rows[index + 1].CurrentFrom <= time)
            index++;
        double end = rows[index].PreviousEnd;
        return options.Transition == LineTransition.Slide && time >= end && time < end + SlideSeconds ? -1 : index;
    }

    static int CurrentRow(Cue[] rows, double time)
    {
        int index = 0;
        while (index < rows.Length && time >= rows[index].End)
            index++;
        return index;
    }

    // Each line stays in its assigned position from preview through fade-out.
    void Fixed(Cue[] rows, Geometry layout, double time)
    {
        bool fade = options.Transition == LineTransition.Fade;

        // A quick exchange shares the available gap between its two fades.
        double Release(double end, double next) =>
            fade ? end + Math.Clamp((next - end) / 2, 0, FadeSeconds) : end;

        int first = CurrentRow(rows, fade ? time - FadeSeconds : time);
        for (int i = first; i < rows.Length; i++)
        {
            var row = rows[i];
            double enter = row.VisibleFrom(options.PreviewSeconds);
            if (time < enter)
                break;
            enter = Math.Max(enter, Release(row.PreviousSlotEnd, row.Start));
            double leave = Release(row.End, row.NextSlotStart);
            if (time < enter || time >= leave)
                continue;

            double opacity = 1;
            if (fade)
            {
                double duration = Math.Clamp((leave - enter) / 2, .001, FadeSeconds);
                double fadeIn = Math.Min(duration, row.Start - enter);
                double fadeOut = leave > row.End ? Math.Min(duration, leave - row.End) : duration;
                double incoming = fadeIn > 0 ? Math.Min(1, (time - enter) / fadeIn) : 1;
                opacity = Math.Min(incoming, (leave - time) / fadeOut);
            }

            int slot = row.Slot;
            if (layout.Bottom)
            {
                // Keep the normal rotation stationary. Borrow slots above it
                // so that an extra preview never pushes a visible line up.
                if (options.Upcoming == 0)
                    slot -= row.ExtraRows;
                else if (slot > options.Upcoming)
                    slot = options.Upcoming - slot;
            }
            visible.Add(new(i, time >= row.CurrentFrom, slot * layout.Pitch, opacity));
        }
    }

    // Short previews must still reach full opacity by the first syllable.
    double Opacity(Cue row, double time)
    {
        double lead = options.PreviewSeconds;
        if (time >= row.Start || lead == 0)
            return 1;
        return Math.Clamp((time - row.Start + lead) / Math.Min(lead, 1 / FadePerSecond), 0, 1);
    }

    // Walk in singing order. Only rows below a finished line slide up, so
    // short responses can come and go without moving a sustained lyric.
    void Slide(Cue[] rows, Geometry layout, int first, double time)
    {
        if (first == rows.Length || rows[first].Start > time + options.PreviewSeconds)
            return;

        double offset = layout.Bottom ? -rows[first].ExtraRows * layout.FixedPitch : 0;
        double previousExtra = 0;
        int recent = CurrentRow(rows, time - SlideSeconds);
        for (int i = recent; i < rows.Length; i++)
        {
            var row = rows[i];
            if (time < row.VisibleFrom(options.PreviewSeconds))
                break;

            if (time >= row.End)
            {
                offset += SlideSpace(layout, rows, i, time);
                continue;
            }

            bool current = i == first || row.Start <= time;
            if (visible.Count > 0)
                offset += previousExtra + layout.Spacing + row.ReadingHeight;
            previousExtra = row.RomanHeight;
            double opacity = Opacity(row, time);
            if (!current)
            {
                double room = layout.Bottom
                    ? options.Upcoming * layout.Pitch + PreviewFadeDistance - offset * layout.Scale
                    : layout.PreviewLimit - offset;
                opacity *= Math.Clamp(room / PreviewFadeDistance, 0, 1);
            }
            visible.Add(new(i, current, offset * layout.Scale, opacity));
        }
    }

    double SlideSpace(Geometry layout, Cue[] rows, int index, double time)
    {
        double end = rows[index].End;
        if (time >= end + SlideSeconds)
            return 0;

        // A nested line may already be gone by the time the hold ends.
        int next = index + 1;
        while (next < rows.Length && rows[next].End <= end)
            next++;
        if (next == rows.Length)
            return 0;
        var incoming = rows[next];
        if (incoming.Start >= end && (options.Upcoming == 0 || incoming.Start - end >= options.PreviewSeconds))
            return 0;

        double duration = Math.Clamp(incoming.End - end, .001, SlideSeconds);
        if ((layout.Bottom || double.IsFinite(layout.PreviewLimit)) && next + 1 < rows.Length)
        {
            // On quick exchanges leave at least half the lead-in to read
            // the new preview after it has cleared the bottom edge.
            double lead = rows[next + 1].Start - end;
            if (lead <= 0)
                return 0;
            duration = Math.Min(duration, lead / 2);
        }
        double remaining = Math.Clamp(1 - (time - end) / duration, 0, 1);
        double distance = layout.Spacing + rows[index].RomanHeight + incoming.ReadingHeight;
        // Only a departing lead changes the anchor. Start its successor at
        // the position it already occupied as a preview or response.
        if (layout.Bottom && end > rows[index].PreviousEnd)
            distance += (incoming.ExtraRows - rows[index].ExtraRows) * layout.FixedPitch;
        return distance * remaining;
    }
}
