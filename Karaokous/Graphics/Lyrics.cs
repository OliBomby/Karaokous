using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active line and preview for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Part[] parts, Settings settings, string file = "") : IDisposable
{
    const double LookAheadSeconds = 4;
    const double SlideSeconds = .5;
    const double JumpLeadSeconds = 1.5;
    const double FadePerSecond = .6;

    readonly LyricLayout layout = new(canvas.Text, parts, settings, file);
    readonly LyricPreferences options = settings.Lyrics;

    // Keep each singer's mask between frames, even in a duet.
    readonly Shadow[] shadows = parts.Select(_ => new Shadow(canvas)).ToArray();
    readonly Row?[] prepared = new Row?[parts.Length];


    /// <summary>Paints all panels at the supplied lyric time in seconds.</summary>
    /// <param name="time">Playback position in seconds with the lyric offset applied.</param>
    public void Draw(double time)
    {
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

    /// <summary>Chooses the visible rows for one singer and fades their shared shadow.</summary>
    /// <param name="panel">Layout and timed rows belonging to one singer.</param>
    /// <param name="index">Index of the current row in the panel.</param>
    /// <param name="voice">Singer and shadow index.</param>
    /// <param name="time">Current lyric time in seconds.</param>
    void DrawPair(Panel panel, int index, int voice, double time)
    {
        var (lines, x, y, scale) = panel;
        var row = lines[index];
        var part = parts[voice];
        if (part.Backing && options.Backing == BackingMode.Show)
            scale *= .72;

        double spacing = layout.Spacing * scale;
        double gap = row.Start - row.PreviousEnd;
        double remaining = 0;
        if (index > 0 && gap < LookAheadSeconds && !options.ReducedMotion)
        {
            double duration = Math.Clamp(row.End - row.PreviousEnd, .001, SlideSeconds);
            remaining = Math.Clamp(1 - (time - row.PreviousEnd) / duration, 0, 1);
            if (options.Transition == LineTransition.Slide && options.Upcoming > 0)
                y += spacing * remaining;
        }

        double Opacity(Row line) => options.Transition == LineTransition.Instant || options.ReducedMotion
            ? 1 : Math.Clamp((time - line.Start + LookAheadSeconds) * FadePerSecond, 0, 1);
        double opacity = Opacity(row);
        if (options.Transition == LineTransition.Fade)
            opacity *= 1 - remaining;

        int previews = part.Backing && options.Backing == BackingMode.Show ? 0 : options.Upcoming;
        Row? Preview(int distance) => previews >= distance && index + distance < lines.Length &&
            lines[index + distance].Start < time + LookAheadSeconds ? lines[index + distance] : null;
        var next = Preview(1);
        var later = Preview(2);
        double extra = layout.ExtraHeight * scale;
        double previewOpacity = next == null ? 0 : Opacity(next);

        if (settings.Shadow)
        {
            var shadow = shadows[voice];
            double strength = options.ShadowOpacity / 100d;
            if (layout.Spacing == RowSpacing && extra == 0 && later == null)
                shadow.Draw(x, y, scale, row.Current.HalfWidth, next?.Preview.HalfWidth ?? 0, opacity * strength, previewOpacity);
            else
            {
                double half = Math.Max(row.Current.HalfWidth, Math.Max(next?.Preview.HalfWidth ?? 0, later?.Preview.HalfWidth ?? 0));
                if (row.Subtitle.Length > 0)
                    half = Math.Max(half, Math.Min(layout.Width / 2, canvas.Text.Raster(row.Subtitle, layout.Preview, true).Advance * options.SecondarySize / 200));
                double top = y - layout.ReadingHeight * scale;
                double bottom = y + extra + spacing * (later != null ? 2 : next != null ? 1 : 0);
                shadow.Draw(x, top, scale, half, half, opacity * strength, 1, (bottom - top) / scale);
            }
        }

        if (parts.Length > 1 && (options.Names == NameDisplay.Always ||
            options.Names == NameDisplay.Changes && (index == 0 || gap >= JumpLeadSeconds || lines[index - 1].Shared != row.Shared)))
        {
            var label = canvas.Text.Raster(row.Shared ? "Together" : part.Name, row.Current.Inks[0].Active, true);
            canvas.Text.Draw(label, x, y - (layout.ReadingHeight + 40) * scale,
                Math.Min(.5, layout.Width / Math.Max(1, label.Advance)) * scale, opacity);
        }

        DrawLine(row, row.Current, x, y, scale, time, opacity);
        if (row.Subtitle.Length > 0)
        {
            var subtitle = canvas.Text.Raster(row.Subtitle, layout.Preview, true);
            double size = Math.Min(options.SecondarySize / 100d, layout.Width / Math.Max(1, subtitle.Advance));
            canvas.Text.Draw(subtitle, x, y + (RowSpacing * scale + extra) * .5, scale * size, opacity);
        }
        if (next != null)
            DrawLine(next, next.Preview, x, y + spacing + extra, scale, time, previewOpacity);
        if (later != null)
            DrawLine(later, later.Preview, x, y + 2 * spacing + extra, scale, time, Opacity(later));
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
            double lift = jump && !options.ReducedMotion ? Lift(note.Start - time, settings.LyricJumpHeight) / canvas.Scale : 0;
            double center = x + shape.Centers[i] * scale;
            double zoom = options.ReducedMotion || options.Zoom == 100 ? 1 :
                1 + (Zoom(note, time, settings.Progressive) - 1) * ((options.Zoom - 100) / 10d);

            var ink = shape.Inks[i];
            DrawNote(note, note.Text, ink, center, y - lift, scale * zoom, time, opacity);

            if (shape.Readings[i] is not { } positions)
                continue;
            double size = scale * options.ReadingSize / 100d;
            if (options.Scheme != ColorScheme.HighContrast && LyricStyles.Parse(options.ReadingColor) is { } color)
                ink = ink with { Normal = ink.Normal with { Fill = color } };
            for (int j = 0; j < note.Reading.Length; j++)
            {
                var kana = note.Reading[j];
                var timing = options.ReadingHighlight == ReadingMode.FollowParent ? note : kana;
                double clock = options.ReadingHighlight == ReadingMode.Static ? double.NegativeInfinity : time;
                DrawNote(timing, kana.Text, ink, center + positions[j] * size,
                    y - lift - (ink.Normal.Size * zoom + layout.ReadingHeight) * scale / 2, size, clock, opacity);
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
        if (options.ReducedMotion || transition == HighlightTransition.Instant)
            progress = active ? 1 : 0;
        else if (transition == HighlightTransition.Fade && active)
            progress = Math.Min(1, (time - note.Start) / Math.Min(.18, note.End - note.Start));

        var text = canvas.Text;
        if (progress < 1)
            text.Draw(text.Raster(value, ink.Normal, true, ink.Italic), x, y, scale, opacity);
        if (progress <= 0)
            return;

        var glyph = text.Raster(value, ink.Active, true, ink.Italic);
        if (note.Golden && options.Golden != GoldenEffect.Off && time <= note.End && !options.ReducedMotion)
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
