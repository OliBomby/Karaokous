namespace Karaokous;

/// <summary>Schedules overlapping lyrics and computes their positions directly from playback time.</summary>
/// <param name="options">Lyric display preferences for the performance.</param>
internal sealed class LyricTimeline(LyricPreferences options)
{
    const double SlideSeconds = .5;

    /// <summary>Maximum duration in seconds of each stationary fade.</summary>
    public const double FadeSeconds = .3;
    const double FadePerSecond = .6;

    /// <summary>Travel distance over which an entering preview becomes opaque.</summary>
    public const double PreviewFadeDistance = 16;

    /// <summary>Timing and slot assignment for one wrapped row. Seeking preserves the slot.</summary>
    /// <param name="Start">First syllable onset in seconds.</param>
    /// <param name="End">Last syllable release in seconds.</param>
    internal record Cue(double Start, double End)
    {
        /// <summary>Unscaled space needed for the second script below this row.</summary>
        public double RomanHeight { get; init; }

        /// <summary>Unscaled space needed for pronunciation guides above this row.</summary>
        public double ReadingHeight { get; init; }

        /// <summary>Latest end among all earlier rows, or negative infinity for the first row.</summary>
        public double PreviousEnd { get; set; }

        /// <summary>Time when the preview switches to the active style.</summary>
        public double CurrentFrom => Math.Min(PreviousEnd, Start);

        /// <summary>Earliest time a previous row allows this cue to enter.</summary>
        public double PreviewFrom { get; set; } = double.NegativeInfinity;

        /// <summary>Combines the preview window with the preceding rows' release times.</summary>
        /// <param name="previewSeconds">Maximum lead time before the onset.</param>
        /// <returns>Earliest visible time in seconds.</returns>
        public double VisibleFrom(double previewSeconds) => Math.Max(PreviewFrom, Start - previewSeconds);

        /// <summary>Stationary row assigned for the lifetime of the cue.</summary>
        public int Slot { get; set; }

        /// <summary>Additional rows reserved above the normal bottom anchor for overlaps.</summary>
        public int ExtraRows { get; set; }

        /// <summary>Release time of the prior occupant, or negative infinity for a new slot.</summary>
        public double PreviousSlotEnd { get; set; } = double.NegativeInfinity;

        /// <summary>Onset of the next occupant, or positive infinity for the final one.</summary>
        public double NextSlotStart { get; set; } = double.PositiveInfinity;
    }

    /// <summary>Tracks simultaneous lines by end time so short responses can finish before a held note.</summary>
    internal sealed class ActiveLines
    {
        readonly PriorityQueue<double, double> ends = new();

        /// <summary>Latest end removed from the queue, or negative infinity before any release.</summary>
        public double LastFinished { get; private set; } = double.NegativeInfinity;

        /// <summary>Latest release among all lines added so far.</summary>
        public double LastEnd { get; private set; } = double.NegativeInfinity;

        /// <summary>Largest number of simultaneous lines, with a minimum of one.</summary>
        public int Peak { get; private set; } = 1;

        /// <summary>Number of lines still sounding.</summary>
        public int Count => ends.Count;

        /// <summary>Releases lines ending at or before the supplied time.</summary>
        /// <param name="time">Cutoff in seconds.</param>
        public void FinishThrough(double time)
        {
            while (ends.TryPeek(out double previous, out _) && previous <= time)
                LastFinished = ends.Dequeue();
        }

        /// <summary>Updates the active set and peak overlap in onset order.</summary>
        /// <param name="start">Line onset in seconds.</param>
        /// <param name="end">Line release in seconds.</param>
        public void Add(double start, double end)
        {
            FinishThrough(start);
            ends.Enqueue(end, end);
            LastEnd = Math.Max(LastEnd, end);
            Peak = Math.Max(Peak, ends.Count);
        }
    }

    /// <summary>Computes preview times, overlap reservations and stationary slots once after wrapping.</summary>
    /// <remarks>
    /// Give each entrance its normal look-ahead. For lines sung together, open
    /// their previews together too, so a quick response doesn't conceal the next one.
    /// </remarks>
    /// <param name="rows">Rows in onset order, updated in place.</param>
    /// <param name="options">Lyric display preferences for the performance.</param>
    /// <param name="singlePanel">Whether a single panel can borrow space for overlapping rows.</param>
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

    /// <summary>Reserves enough slots for each overlapping group when previews are disabled.</summary>
    /// <param name="rows">Rows with stationary slots, updated in place.</param>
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

    /// <summary>Reserves additional rows only for the time each held line leads.</summary>
    /// <remarks>
    /// Reserve room only while this line leads. Repeated short echoes under
    /// one hold reuse the same row, even when they end out of order.
    /// </remarks>
    /// <param name="rows">Rows with preceding end times, updated in place.</param>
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

    /// <summary>Rotates through normal slots before borrowing a free extra slot.</summary>
    /// <param name="rows">Rows to assign in onset order.</param>
    /// <param name="rotation">Number of regular slots, including the active row.</param>
    /// <param name="previewSeconds">Maximum preview lead time in seconds.</param>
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

    /// <summary>Panel measurements used to position scheduled rows.</summary>
    /// <param name="Bottom">Whether overlaps can extend upward.</param>
    /// <param name="Pitch">Scaled distance between fixed rows.</param>
    /// <param name="Scale">Scale applied to the entire panel.</param>
    /// <param name="Spacing">Unscaled distance between main lines.</param>
    /// <param name="PreviewLimit">Maximum unscaled offset of a sliding preview.</param>
    public readonly record struct Geometry(bool Bottom, double Pitch, double Scale, double Spacing, double PreviewLimit)
    {
        /// <summary>Distance between stationary slots before panel scaling.</summary>
        public double FixedPitch => Pitch / Scale;
    }

    /// <summary>Placement of one visible row at the requested time.</summary>
    /// <param name="Index">Index into the scheduled rows.</param>
    /// <param name="Current">True for the active style, false for preview.</param>
    /// <param name="Offset">Vertical displacement from the anchor in stage units.</param>
    /// <param name="Opacity">Visibility from zero to one.</param>
    public readonly record struct Position(int Index, bool Current, double Offset, double Opacity);
    readonly List<Position> visible = [];

    /// <summary>Positions relative to the panel origin. Reuse the buffer for each panel and frame.</summary>
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="layout">Panel spacing, scale and preview limits.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>Visible positions in drawing order, valid until the next call.</returns>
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
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>Row to prepare next, or -1 during a slide or after the last row.</returns>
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

    /// <summary>Finds the earliest row that has not finished.</summary>
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>Row index, or the row count after all releases.</returns>
    static int CurrentRow(Cue[] rows, double time)
    {
        int index = 0;
        while (index < rows.Length && time >= rows[index].End)
            index++;
        return index;
    }

    /// <summary>Shares a short gap between the outgoing and incoming fades.</summary>
    /// <param name="end">Release time in seconds.</param>
    /// <param name="next">Onset of the next occupant.</param>
    /// <param name="fade">Whether to allow a fade after the release.</param>
    /// <returns>Time at which the slot is free again.</returns>
    static double Release(double end, double next, bool fade) =>
        fade ? end + Math.Clamp((next - end) / 2, 0, FadeSeconds) : end;

    /// <summary>Adds stationary rows visible at the requested time to the frame buffer.</summary>
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="layout">Panel spacing, scale and preview limits.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    void Fixed(Cue[] rows, Geometry layout, double time)
    {
        bool fade = options.Transition == LineTransition.Fade;

        int first = CurrentRow(rows, fade ? time - FadeSeconds : time);
        for (int i = first; i < rows.Length; i++)
        {
            var row = rows[i];
            double enter = row.VisibleFrom(options.PreviewSeconds);
            if (time < enter)
                break;
            enter = Math.Max(enter, Release(row.PreviousSlotEnd, row.Start, fade));
            double leave = Release(row.End, row.NextSlotStart, fade);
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

    /// <summary>Brings a preview to full opacity by its first syllable.</summary>
    /// <param name="row">Entering row.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>Visibility from zero to one.</returns>
    double Opacity(Cue row, double time)
    {
        double lead = options.PreviewSeconds;
        if (time >= row.Start || lead == 0)
            return 1;
        return Math.Clamp((time - row.Start + lead) / Math.Min(lead, 1 / FadePerSecond), 0, 1);
    }

    /// <summary>Positions visible rows while closing gaps left by finished lines.</summary>
    /// <remarks>
    /// Walk in singing order. Only rows below a finished line slide up, so
    /// short responses can come and go without moving a sustained lyric.
    /// </remarks>
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="layout">Panel spacing, scale and preview limits.</param>
    /// <param name="first">Index of the first unfinished row.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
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

    /// <summary>Keeps an incoming row continuous as the previous row leaves.</summary>
    /// <param name="layout">Panel spacing, scale and preview limits.</param>
    /// <param name="rows">Scheduled rows in onset order.</param>
    /// <param name="index">Index of the departing row.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>Remaining unscaled displacement due to this release.</returns>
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
