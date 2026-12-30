using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active line and preview for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Part[] parts, Settings settings) : IDisposable
{
    const double LookAheadSeconds = 4;
    const double SlideSeconds = .5;
    const double JumpLeadSeconds = 1.5;
    const double FadePerSecond = .6;

    readonly LyricLayout layout = new(canvas.Text, parts, settings);
    readonly LyricPreferences options = settings.Lyrics;
    readonly ChartLayout? chart = settings.Lyrics.ChartPositions &&
        parts.Any(p => p.Lines.Any(l => l.Position != null)) ? new(parts, settings) : null;

    // Chart events can overlap even when they belong to the same singer.
    readonly List<Shadow> shadows = [];
    readonly Row?[] prepared = new Row?[parts.Length];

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
        if (chart != null)
        {
            DrawChart(chart.Visible(layout, canvas.Height, time), time);
            return;
        }

        var panels = layout.Panels(canvas.Height);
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
                DrawPair(panel, index, i, time);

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
        double scale = Math.Min(options.SecondarySize / 100d, width / Math.Max(1, glyph.Advance));
        return new(glyph, scale, (RowSpacing + layout.ExtraHeight) / 2);
    }

    void DrawChart(IReadOnlyList<ChartLayout.Line> lines, double time)
    {
        // Paint all shadows first so tightly spaced lines cannot darken one another's text.
        if (settings.Shadow && options.ShadowOpacity > 0)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                var (row, x, y, scale, width) = lines[i];
                ShadowFor(i).Draw(x, y, scale, 1, MeasureSubtitle(row, width).Band(row));
            }
        }
        for (int i = 0; i < lines.Count; i++)
        {
            var (row, x, y, scale, width) = lines[i];
            DrawCurrent(row, MeasureSubtitle(row, width), x, y, scale, time, 1);
        }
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

    /// <summary>Positions the visible rows for one singer and fades their shadows with the text.</summary>
    /// <param name="panel">Layout and timed rows belonging to one singer.</param>
    /// <param name="index">Index of the current row in the panel.</param>
    /// <param name="voice">Singer and shadow index.</param>
    /// <param name="time">Current lyric time in seconds.</param>
    void DrawPair(Panel panel, int index, int voice, double time)
    {
        var (lines, x, y, scale) = panel;
        var row = lines[index];
        double gap = row.Start - row.PreviousEnd;
        double remaining = 0;
        if (index > 0 && gap < LookAheadSeconds && options.Transition != LineTransition.Instant)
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

        Row? Preview(int distance) => options.Upcoming >= distance && index + distance < lines.Length &&
            lines[index + distance].Start < time + LookAheadSeconds ? lines[index + distance] : null;
        var next = Preview(1);
        var later = Preview(2);
        var subtitle = MeasureSubtitle(row, layout.Width);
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

        DrawCurrent(row, subtitle, x, y, scale, time, opacity);
        if (next != null)
            DrawLine(next, next.Preview, x, y + nextOffset * scale, scale, time, previewOpacity);
        if (later != null)
            DrawLine(later, later.Preview, x, y + laterOffset * scale, scale, time, laterOpacity);
    }

    void DrawCurrent(Row row, Subtitle subtitle, double x, double y, double scale, double time, double opacity)
    {
        DrawLine(row, row.Current, x, y, scale, time, opacity);
        if (subtitle.Glyph != null)
            canvas.Text.Draw(subtitle.Glyph, x, y + subtitle.Offset * scale, scale * subtitle.Scale, opacity);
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
                settings.LyricJump == LyricJumpMode.GapsOnly && i == 0 && row.Start - row.PreviousEnd >= JumpLeadSeconds ||
                options.ChartAnimations && note.Hints?.Jump == true;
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
        var transition = options.ChartHighlight ? note.Hints?.Transition ?? options.Highlighting : options.Highlighting;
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
        if (note.Golden && options.Golden != GoldenEffect.Off && time <= note.End)
            canvas.Golden(glyph, x, y, scale, opacity, (time - note.Start) / (note.End - note.Start),
                options.Golden == GoldenEffect.Sparkle);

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
