using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active line and preview for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Settings settings, VocalArrangement arrangement) : IDisposable
{
    const double LookAheadSeconds = 4;
    const double SlideSeconds = .5;
    const double FadeSeconds = .3;
    const double JumpLeadSeconds = 1.5;
    const double FadePerSecond = .6;

    readonly LyricLayout[] layouts = arrangement.Passages.Select(p =>
        new LyricLayout(canvas.Text, p.Panels, settings, arrangement, center: arrangement.Combined)).ToArray();
    readonly LyricLayout? chorus = arrangement.Chorus.Length == 0 ? null
        : new(canvas.Text, arrangement.Chorus, settings, arrangement, center: true);
    readonly LyricPreferences options = settings.Lyrics;
    readonly List<Shadow> shadows = [];
    readonly Row?[] prepared = new Row?[Math.Max(arrangement.Passages.Max(p => p.Panels.Length), arrangement.Chorus.Length)];

    public Lyrics(Canvas canvas, Part[] parts, Settings settings)
        : this(canvas, settings, new VocalArrangement(parts, settings.Lyrics,
            new LyricStyles(canvas.Text, settings.Lyrics)))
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
        int passage = 0;
        // A combined passage changes only in a rest. Let its final line finish fading.
        double tail = options.Transition == LineTransition.Fade ? FadeSeconds : 0;
        while (passage + 1 < layouts.Length && time >= arrangement.Passages[passage + 1].From + tail)
            passage++;

        var layout = layouts[passage];
        if (chorus != null && CanCenterChorus(layout.Panels(canvas.Height), time))
            layout = chorus;
        DrawPanels(layout, time);

        foreach (var line in textLines)
        {
            DrawLine(line.Row, line.Shape, line.X, line.Y, line.Scale, time, line.Opacity, layout.MaxLift);
            if (line.Subtitle.Glyph != null)
                canvas.Text.Draw(line.Subtitle.Glyph, line.X, line.Y + line.Subtitle.Offset * line.Scale,
                    line.Scale * line.Subtitle.Scale, line.Opacity);
        }
        textLines.Clear();
    }

    void DrawPanels(LyricLayout layout, double time)
    {
        var panels = layout.Panels(canvas.Height, canvas.Scale);
        bool canPrepare = true;
        bool slide = options.Transition == LineTransition.Slide;

        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            int index = CurrentRow(panel.Rows, time);

            if (!slide)
                PlaceFixedRows(layout, panel, index, i, time);

            if (index == panel.Rows.Length)
                continue;

            var row = panel.Rows[index];

            if (slide && row.Start < time + LookAheadSeconds)
                PlaceSlide(layout, panel, index, i, time);

            // Share one extra rasterization per frame across all singers.
            // Keep the slide itself free of work for future rows.
            if (!canPrepare || prepared[i] == row || (slide && index > 0 && time < row.PreviousEnd + SlideSeconds))
                continue;

            if (PrepareTransition(layout, panel.Rows, index))
                canPrepare = false;
            else
                prepared[i] = row;
        }
    }

    // Paint all shadows before the text so an adjacent shadow can't dim another singer.
    readonly record struct PlacedLine(Row Row, Shape Shape, double X, double Y, double Scale,
        double Opacity, Subtitle Subtitle = default);
    readonly List<PlacedLine> textLines = [];

    int CurrentRow(Row[] rows, double time)
    {
        bool slide = options.Transition == LineTransition.Slide;
        int index = 0;
        while (index < rows.Length && (slide ? time > rows[index].End : time >= rows[index].End))
            index++;
        return index;
    }

    // The center panel replaces the whole grid. Keep the singers' panels if
    // any individual line needs to be visible before the shared cue ends.
    bool CanCenterChorus(ReadOnlySpan<Panel> panels, double time)
    {
        double chorusEnd = double.NegativeInfinity;
        double nextSolo = double.PositiveInfinity;
        for (int i = 0; i < panels.Length; i++)
        {
            if (arrangement.Passages[0].Panels[i].Backing)
                continue;
            var rows = panels[i].Rows;
            int current = CurrentRow(rows, time);
            if (current == rows.Length)
                continue;

            var row = rows[current];
            if (row.Everyone && row.Start < time + LookAheadSeconds)
                chorusEnd = Math.Max(chorusEnd, row.End);

            for (int j = current; j < rows.Length && j <= current + options.Upcoming; j++)
            {
                if (rows[j].Everyone)
                    continue;
                nextSolo = Math.Min(nextSolo, rows[j].Start);
                break;
            }
        }
        return double.IsFinite(chorusEnd) && nextSolo >= chorusEnd + LookAheadSeconds;
    }

    readonly record struct Subtitle(Glyph? Glyph, double Scale, double Offset)
    {
        public Shadow.Band Band(Row row) => new(Math.Max(row.Current.HalfWidth,
            (Glyph?.Advance ?? 0) * Scale / 2), -row.ReadingHeight, Offset);
    }

    Subtitle MeasureSubtitle(LyricLayout layout, Row row, double width)
    {
        if (row.Subtitle.Length == 0)
            return default;
        var glyph = canvas.Text.Raster(row.Subtitle, layout.Preview, true);
        double scale = Math.Min(RomanizationScale, width / Math.Max(1, glyph.Advance));
        return new(glyph, scale, (RowSpacing + layout.ExtraHeight) / 2);
    }

    /// <summary>Spreads rasterization across the frames leading up to a line change.</summary>
    /// <param name="layout">Visible grid and styles.</param>
    /// <param name="rows">Timed rows for one singer.</param>
    /// <param name="index">Current row, followed by up to two rows needed during the slide.</param>
    /// <returns>True if a syllable was prepared, false if all required styles are cached.</returns>
    bool PrepareTransition(LyricLayout layout, Row[] rows, int index)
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

    // A row owns the same slot from its first preview until it disappears.
    // Use the chart index so a seek always reconstructs the same rotation.
    void PlaceFixedRows(LyricLayout layout, Panel panel, int index, int voice, double time)
    {
        var (rows, x, y, scale, width) = panel;
        int slots = options.Upcoming + 1;
        double pitch = layout.FixedPitch(voice) * scale;
        bool fade = options.Transition == LineTransition.Fade;

        // Leave the entire last syllable visible when there is time. If two
        // lines need the same slot in quick succession, split the gap evenly.
        double Release(int i)
        {
            double end = rows[i].End;
            if (!fade)
                return end;
            if (i + slots >= rows.Length)
                return end + FadeSeconds;
            return end + Math.Clamp((rows[i + slots].Start - end) / 2, 0, FadeSeconds);
        }

        // Include outgoing lines until their individual fades have finished.
        int first = fade ? Math.Max(0, index - slots) : index;
        for (int i = first; i < Math.Min(rows.Length, index + slots); i++)
        {
            var row = rows[i];
            double enter = row.Start - LookAheadSeconds;
            if (i >= slots)
                enter = Math.Max(enter, Release(i - slots));
            double leave = Release(i);
            if (time < enter || time >= leave)
                continue;

            double opacity = 1;
            if (fade)
            {
                // Compress the fades for fast exchanges so a short preview
                // reaches full strength by the first syllable.
                double duration = Math.Clamp((leave - enter) / 2, .001, FadeSeconds);
                double fadeIn = enter < row.Start ? Math.Min(duration, row.Start - enter) : duration;
                double fadeOut = leave > row.End ? Math.Min(duration, leave - row.End) : duration;
                opacity = Math.Min(1, Math.Min((time - enter) / fadeIn, (leave - time) / fadeOut));
            }

            int slot = i % slots;
            double top = y + slot * pitch;
            var shape = i <= index ? row.Current : row.Preview;
            var subtitle = MeasureSubtitle(layout, row, width);
            if (settings.Shadow && options.ShadowOpacity > 0)
                ShadowFor(voice * slots + slot).Draw(x, top, scale, opacity, subtitle.Band(row));
            textLines.Add(new(row, shape, x, top, scale, opacity, subtitle));
        }
    }

    /// <summary>Draws the current row and its previews with a matching shadow.</summary>
    void PlaceSlide(LyricLayout layout, Panel panel, int index, int voice, double time)
    {
        var (rows, x, y, scale, width) = panel;
        Row? Preview(int distance) => options.Upcoming >= distance && index + distance < rows.Length &&
            rows[index + distance].Start < time + LookAheadSeconds ? rows[index + distance] : null;

        var row = rows[index];
        var next = Preview(1);
        var later = Preview(2);
        double gap = row.Start - row.PreviousEnd;
        if (index > 0 && gap < LookAheadSeconds && options.Upcoming > 0)
        {
            double duration = Math.Clamp(row.End - row.PreviousEnd, .001, SlideSeconds);
            double remaining = Math.Clamp(1 - (time - row.PreviousEnd) / duration, 0, 1);
            y += (layout.Spacing + row.ReadingHeight) * scale * remaining;
        }

        double Opacity(Row line) => Math.Clamp((time - line.Start + LookAheadSeconds) * FadePerSecond, 0, 1);
        double opacity = Opacity(row);

        var subtitle = MeasureSubtitle(layout, row, width);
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

    void DrawLine(Row row, Shape shape, double x, double y, double scale, double time, double opacity, double maxLift)
    {
        scale *= shape.Scale;
        for (int i = 0; i < row.Notes.Length; i++)
        {
            var note = row.Notes[i];
            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            bool jump = settings.LyricJump == LyricJumpMode.EverySyllable ||
                settings.LyricJump == LyricJumpMode.GapsOnly && i == 0 && row.Start - row.PreviousEnd >= JumpLeadSeconds;
            double lift = jump ? Math.Min(maxLift, Lift(note.Start - time, settings.LyricJumpHeight) / canvas.Scale) : 0;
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
