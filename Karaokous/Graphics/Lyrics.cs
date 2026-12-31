using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active line and preview for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Settings settings, VocalArrangement arrangement) : IDisposable
{
    const double LookAheadSeconds = 4;
    const double SlideSeconds = .5;
    const double JumpLeadSeconds = 1.5;
    const double FadePerSecond = .6;

    readonly LyricLayout layout = new(canvas.Text, arrangement.Panels, settings, arrangement);
    readonly LyricLayout? chorus = arrangement.Chorus.Length == 0 ? null
        : new(canvas.Text, arrangement.Chorus, settings, arrangement, center: true);
    readonly LyricPreferences options = settings.Lyrics;
    readonly List<Shadow> shadows = [];
    readonly Row?[] prepared = new Row?[Math.Max(arrangement.Panels.Length, arrangement.Chorus.Length)];

    public Lyrics(Canvas canvas, Part[] parts, Settings settings, Part[]? allParts = null)
        : this(canvas, settings, new VocalArrangement(parts, settings.Lyrics,
            new LyricStyles(canvas.Text, settings.Lyrics), allParts))
    { }

    Shadow ShadowFor(int index)
    {
        while (shadows.Count <= index)
            shadows.Add(new Shadow(canvas, options));
        return shadows[index];
    }

    /// <summary>Paints all panels at the supplied lyric time in seconds.</summary>
    /// <param name="time">Playback position in seconds with the lyric offset applied.</param>
    public void Draw(double time)
    {
        var panels = layout.Panels(canvas.Height);
        if (arrangement.Combined)
            DrawCombined(panels, time);
        else
            DrawSeparate(panels, time);

        foreach (var line in textLines)
        {
            DrawLine(line.Row, line.Shape, line.X, line.Y, line.Scale, time, line.Opacity);
            if (line.Subtitle.Glyph != null)
                canvas.Text.Draw(line.Subtitle.Glyph, line.X, line.Y + line.Subtitle.Offset * line.Scale,
                    line.Scale * line.Subtitle.Scale, line.Opacity);
        }
        textLines.Clear();
    }

    void DrawSeparate(ReadOnlySpan<Panel> panels, double time)
    {
        bool showChorus = chorus != null && ChorusFirst(panels, time);
        if (showChorus)
            panels = chorus!.Panels(canvas.Height);
        bool canPrepare = true;

        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            int index = 0;

            while (index < panel.Rows.Length && time > panel.Rows[index].End)
                index++;

            if (index == panel.Rows.Length)
                continue;

            var row = panel.Rows[index];

            if (row.Start < time + LookAheadSeconds)
                PlaceBlock(WithPreviews(panel.Rows, index, time), panel.X, panel.Y, panel.Scale,
                    i, time, showChorus ? chorus!.Width : layout.Width);

            // Share one extra rasterization per frame across all singers.
            // Keep the slide itself free of work for future rows.
            if (!canPrepare || prepared[i] == row || (index > 0 && time < row.PreviousEnd + SlideSeconds))
                continue;

            if (PrepareTransition(panel.Rows, index))
                canPrepare = false;
            else
                prepared[i] = row;
        }
    }

    readonly record struct Block(Row Current, Row? Next, Row? Later, bool Transition);
    readonly List<Block> stack = [];

    // Draw the text after all shadows in a stack. Otherwise the shadow from
    // an upper row can dim the white highlight on the row below.
    readonly record struct PlacedLine(Row Row, Shape Shape, double X, double Y, double Scale,
        double Opacity, Subtitle Subtitle = default);
    readonly List<PlacedLine> textLines = [];

    Block WithPreviews(Row[] rows, int index, double time, int? previewStart = null)
    {
        Row? Preview(int distance)
        {
            int target = (previewStart ?? index + 1) + distance - 1;
            return options.Upcoming >= distance && target < rows.Length &&
                rows[target].Start < time + LookAheadSeconds ? rows[target] : null;
        }
        return new(rows[index], Preview(1), Preview(2), index > 0);
    }

    // One stack grows upward from the solo anchor. Concurrent singers stay on
    // adjacent lines and share the preview beneath the newest active line.
    void DrawCombined(ReadOnlySpan<Panel> panels, double time)
    {
        stack.Clear();
        bool canPrepare = true;
        for (int i = 0; i < panels.Length; i++)
        {
            var rows = panels[i].Rows;
            int first = 0;
            while (first < rows.Length && rows[first].End <= time)
                first++;
            if (first == rows.Length)
                continue;

            int last = first;
            double onset = Math.Max(time, rows[first].Start);
            while (last + 1 < rows.Length && rows[last + 1].Start <= onset)
                last++;

            // A short interjection may already have ended while an earlier
            // singer is still holding a note. Never replay it as a preview.
            int previewStart = last + 1;
            while (last > first && rows[last].End <= time)
                last--;

            if (canPrepare && prepared[i] != rows[last])
            {
                if (PrepareTransition(rows, last))
                    canPrepare = false;
                else
                    prepared[i] = rows[last];
            }

            if (rows[first].Start >= time + LookAheadSeconds)
                continue;

            var block = WithPreviews(rows, last, time, previewStart);
            stack.Add(block with { Transition = block.Transition && rows[last].PreviousEnd <= rows[last].Start });
            for (int j = last - 1; j >= first; j--)
                if (rows[j].End > time)
                    stack.Add(new(rows[j], null, null, false));
        }

        if (stack.Count == 0)
            return;

        var anchor = panels[0];
        double y = stack[0].Current.Everyone ? Math.Min(canvas.Height / 2, anchor.Y) : anchor.Y;
        double scale = anchor.Scale;
        if (stack.Count > 1)
        {
            double above = stack[0].Current.ReadingHeight + RowSpacing;
            for (int i = 1; i < stack.Count; i++)
                above += BlockHeight(stack[i]);
            scale = Math.Min(scale, Math.Max(1, y - RowSpacing / 2) / above);
        }

        for (int i = 0; i < stack.Count; i++)
        {
            var block = stack[i];
            if (i > 0)
            {
                // Sliding an upper line down would cover the singer below.
                y -= (stack[i - 1].Current.ReadingHeight + BlockHeight(block) - block.Current.ReadingHeight) * scale;
                block = block with { Transition = false };
            }
            PlaceBlock(block, anchor.X, y, scale, i, time, layout.Width);
        }
    }

    double BlockHeight(Block block)
    {
        double height = layout.Spacing + block.Current.ReadingHeight;
        if (block.Current.Subtitle.Length > 0)
            height += layout.ExtraHeight;
        if (block.Next != null)
            height += layout.Spacing + block.Next.ReadingHeight;
        if (block.Later != null)
            height += layout.Spacing + block.Later.ReadingHeight;
        return height;
    }

    // When everyone sings the next line, replace the grid with one full-size
    // center panel. Retain the grid while any soloist is still singing.
    bool ChorusFirst(ReadOnlySpan<Panel> panels, double time)
    {
        double group = double.PositiveInfinity, solo = double.PositiveInfinity;
        for (int i = 0; i < panels.Length; i++)
        {
            if (arrangement.Panels[i].Backing)
                continue;
            foreach (var row in panels[i].Rows)
            {
                if (row.End < time)
                    continue;
                if (row.Everyone)
                    group = Math.Min(group, row.Start);
                else
                    solo = Math.Min(solo, row.Start);
                break;
            }
        }
        return group < time + LookAheadSeconds && group < solo && solo > time;
    }

    readonly record struct Subtitle(Glyph? Glyph, double Scale, double Offset)
    {
        public Shadow.Band Band(Row row) => new(Math.Max(row.Current.HalfWidth,
            (Glyph?.Advance ?? 0) * Scale / 2), -row.ReadingHeight, Offset);
    }

    Subtitle MeasureSubtitle(Row row, double width)
    {
        if (row.Subtitle.Length == 0)
            return default;
        var glyph = canvas.Text.Raster(row.Subtitle, layout.Preview, true);
        double scale = Math.Min(RomanizationScale, width / Math.Max(1, glyph.Advance));
        return new(glyph, scale, (RowSpacing + layout.ExtraHeight) / 2);
    }

    /// <summary>Spreads rasterization across the frames leading up to a line change.</summary>
    /// <param name="rows">Timed rows for one singer.</param>
    /// <param name="index">Current row, followed by up to two rows needed during the slide.</param>
    /// <returns>True if a syllable was prepared, false if all required styles are cached.</returns>
    bool PrepareTransition(Row[] rows, int index)
    {
        // The preview changes style as it slides up, and the following
        // row may become visible on that same frame.
        var text = canvas.Text;

        bool Current(Row row) => text.PrepareLyric(row.Notes, layout.Current, row.Current.Inks);
        bool Preview(Row row) => text.PrepareLyric(row.Notes, layout.Preview, row.Preview.Inks);

        if (Current(rows[index]))
            return true;
        if (index + 1 < rows.Length && (Preview(rows[index + 1]) || Current(rows[index + 1])))
            return true;

        return index + 2 < rows.Length && Preview(rows[index + 2]);
    }

    /// <summary>Draws the current row and its previews with a matching shadow.</summary>
    void PlaceBlock(Block block, double x, double y, double scale, int voice, double time, double width)
    {
        var (row, next, later, transition) = block;
        double gap = row.Start - row.PreviousEnd;
        double remaining = 0;
        if (transition && gap < LookAheadSeconds && options.Transition != LineTransition.Instant)
        {
            double duration = Math.Clamp(row.End - row.PreviousEnd, .001, SlideSeconds);
            remaining = Math.Clamp(1 - (time - row.PreviousEnd) / duration, 0, 1);
            if (options.Transition == LineTransition.Slide && options.Upcoming > 0)
                y += (layout.Spacing + row.ReadingHeight) * scale * remaining;
        }

        double Opacity(Row line) => options.Transition == LineTransition.Instant
            ? 1 : Math.Clamp((time - line.Start + LookAheadSeconds) * FadePerSecond, 0, 1);
        double opacity = Opacity(row);
        if (options.Transition == LineTransition.Fade)
            opacity *= 1 - remaining;

        var subtitle = MeasureSubtitle(row, width);
        double extra = subtitle.Glyph == null ? 0 : layout.ExtraHeight;

        double nextOffset = extra + layout.Spacing + (next?.ReadingHeight ?? 0);
        double laterOffset = nextOffset + layout.Spacing + (later?.ReadingHeight ?? 0);
        double previewOpacity = next == null ? 0 : Opacity(next);
        double laterOpacity = later == null ? 0 : Opacity(later);

        if (settings.Shadow && options.ShadowOpacity > 0)
        {
            static Shadow.Band Upcoming(Row? line, double offset, double fade) => line == null ? default :
                new(line.Preview.HalfWidth, offset - line.ReadingHeight, offset, fade);

            ShadowFor(voice).Draw(x, y, scale, opacity, subtitle.Band(row),
                Upcoming(next, nextOffset, previewOpacity),
                Upcoming(later, laterOffset, laterOpacity));
        }

        textLines.Add(new(row, row.Current, x, y, scale, opacity, subtitle));
        if (next != null)
            textLines.Add(new(next, next.Preview, x, y + nextOffset * scale, scale, previewOpacity));
        if (later != null)
            textLines.Add(new(later, later.Preview, x, y + laterOffset * scale, scale, laterOpacity));
    }

    void DrawLine(Row row, Shape shape, double x, double y, double scale, double time, double opacity)
    {
        scale *= shape.Scale;
        for (int i = 0; i < row.Notes.Length; i++)
        {
            var note = row.Notes[i];
            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            bool jump = settings.LyricJump == LyricJumpMode.EverySyllable ||
                settings.LyricJump == LyricJumpMode.GapsOnly && i == 0 && row.Start - row.PreviousEnd >= JumpLeadSeconds;
            double lift = jump ? Lift(note.Start - time, settings.LyricJumpHeight) / canvas.Scale : 0;
            double center = x + shape.Centers[i] * scale;
            double zoom = options.Zoom == 100 ? 1 :
                1 + (Zoom(note, time, settings.Progressive) - 1) * ((options.Zoom - 100) / 10d);

            var ink = shape.Inks[i];
            DrawNote(note, note.Text, ink, center, y - lift, scale * zoom, time, opacity);

            if (shape.Readings[i] is not { } positions)
                continue;
            double size = scale * options.ReadingSize / 100d;
            if (LyricStyles.Parse(options.ReadingColor) is { } color)
                ink = ink with { Normal = ink.Normal with { Fill = color } };
            for (int j = 0; j < note.Reading.Length; j++)
            {
                var kana = note.Reading[j];
                var timing = options.ReadingHighlight == ReadingMode.FollowParent ? note : kana;
                double clock = options.ReadingHighlight == ReadingMode.Static ? double.NegativeInfinity : time;
                DrawNote(timing, kana.Text, ink, center + positions[j] * size,
                    y - lift - (ink.Normal.Size * zoom + row.ReadingHeight) * scale / 2, size, clock, opacity);
            }
        }
    }

    // Highlight state is independent of motion, including when zoom is 100%.
    void DrawNote(Syllable note, string value, LyricStyles.Ink ink, double x, double y,
        double scale, double time, double opacity)
    {
        bool active = time >= note.Start && note.End > note.Start && (settings.Progressive || time < note.End);
        var transition = options.Highlighting;
        double progress = active ? Math.Clamp((time - note.Start) / (note.End - note.Start), 0, 1) : 0;
        if (transition == HighlightTransition.Instant)
            progress = active ? 1 : 0;
        else if (transition == HighlightTransition.Fade && active)
            progress = Math.Min(1, (time - note.Start) / Math.Min(.18, note.End - note.Start));

        var text = canvas.Text;
        if (progress < 1)
            text.Draw(text.Raster(value, ink.Normal, true, ink.Italic), x, y, scale, opacity);
        if (progress <= 0)
            return;

        var glyph = text.Raster(value, ink.Active, true, ink.Italic);
        if (progress < 1 && transition == HighlightTransition.Wipe)
            canvas.Wipe(glyph, x, y, scale, opacity, progress);
        else
            text.Draw(glyph, x, y, scale, opacity * progress);
    }

    /// <summary>
    /// Returns the lift in pixels as each syllable approaches its cue.
    /// </summary>
    static double Lift(double secondsUntilStart, double liftPixels)
    {
        const double riseSeconds = 1.13;
        const double settleSeconds = .28;
        const double settleExponent = 2.25;

        if (secondsUntilStart is < 0 or >= JumpLeadSeconds)
            return 0;

        if (secondsUntilStart < settleSeconds)
        {
            double progress = 1 - secondsUntilStart / settleSeconds;
            return liftPixels * (1 - Math.Pow(progress, settleExponent));
        }

        // Ease into a short hold at full height before settling.
        double rise = Math.Min(1, (JumpLeadSeconds - secondsUntilStart) / riseSeconds);

        return liftPixels * rise * rise * (3 - 2 * rise);
    }

    /// <summary>
    /// Returns the scale of a syllable at a particular instant, including the hold after
    /// progressive growth.
    /// </summary>
    /// <param name="note">Syllable whose start and end define the animation interval.</param>
    /// <param name="time">Current lyric time in seconds, after applying the song offset.</param>
    /// <param name="progressive">True to grow and hold the syllable, false to shrink it toward normal size.</param>
    internal static double Zoom(Syllable note, double time, bool progressive)
    {
        if (time < note.Start || note.End <= note.Start)
            return 1;

        // Asian highlighting stays on after the syllable. Western
        // highlighting starts at full size and contracts as the note ends.
        double fraction = (time - note.Start) / (note.End - note.Start);
        const double growthPerNote = .15;
        const double shrinkPerNote = .10;

        if (progressive)
            return Math.Min(MaxZoom, 1 + growthPerNote * fraction);

        return Math.Max(1, MaxZoom - shrinkPerNote * fraction);
    }

    public void Dispose()
    {
        foreach (var shadow in shadows)
            shadow.Dispose();
    }
}
