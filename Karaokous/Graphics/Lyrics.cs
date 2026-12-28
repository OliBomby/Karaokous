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
    readonly Style highlight = canvas.Text.StyleFor("sing_lyricshighlight");

    // Keep each singer's mask between frames, even in a duet.
    readonly Shadow[] shadows = parts.Select(_ => new Shadow(canvas)).ToArray();
    readonly Row?[] prepared = new Row?[parts.Length];
    Style? active;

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
                DrawPair(panel, index, shadows[i], time);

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

        if (text.PrepareLyric(rows[index].Notes, layout.Current))
            return true;

        if (index + 1 < rows.Length)
        {
            var next = rows[index + 1].Notes;

            if (text.PrepareLyric(next, layout.Preview) || text.PrepareLyric(next, layout.Current))
                return true;
        }

        return index + 2 < rows.Length && text.PrepareLyric(rows[index + 2].Notes, layout.Preview);
    }

    /// <summary>Chooses the visible rows for one singer and fades their shared shadow.</summary>
    /// <param name="panel">Layout and timed rows belonging to one singer.</param>
    /// <param name="index">Index of the current row in the panel.</param>
    /// <param name="shadow">Reusable mask owned by that singer's panel.</param>
    /// <param name="time">Current lyric time in seconds.</param>
    void DrawPair(Panel panel, int index, Shadow shadow, double time)
    {
        var (lines, x, y, scale) = panel;
        var row = lines[index];
        Row? next = null;

        if (index + 1 < lines.Length && lines[index + 1].Start < time + LookAheadSeconds)
            next = lines[index + 1];

        double spacing = RowSpacing * scale;
        double gap = row.Start - row.PreviousEnd;

        if (index > 0 && gap < LookAheadSeconds)
        {
            // The former preview slides up, finishing before this row ends.
            double duration = Math.Clamp(row.End - row.PreviousEnd, .001, SlideSeconds);
            double remaining = Math.Clamp(1 - (time - row.PreviousEnd) / duration, 0, 1);
            y += spacing * remaining;
        }

        double opacity = FadeIn(row, time);
        double previewOpacity = next == null ? 0 : FadeIn(next, time);

        if (settings.Shadow)
            shadow.Draw(x, y, scale, row.Current.HalfWidth, next?.Preview.HalfWidth ?? 0, opacity, previewOpacity);

        DrawLine(row, row.Current, layout.Current, x, y, scale, time, opacity);

        if (next != null)
            DrawLine(next, next.Preview, layout.Preview, x, y + spacing, scale, time, previewOpacity);
    }

    /// <summary>Computes the new line's opacity across the preceding gap.</summary>
    static double FadeIn(Row row, double time) =>
        Math.Clamp((time - row.Start + LookAheadSeconds) * FadePerSecond, 0, 1);

    /// <summary>
    /// Draws syllables around their measured centers so independent scaling preserves word
    /// spacing.
    /// </summary>
    void DrawLine(Row row, Shape shape, Style style, double x, double y,
        double scale, double time, double opacity)
    {
        scale *= shape.Scale;
        var notes = row.Notes;
        int jumpingNotes = settings.LyricJump switch
        {
            LyricJumpMode.EverySyllable => notes.Length,
            LyricJumpMode.GapsOnly when row.Start - row.PreviousEnd >= JumpLeadSeconds => 1,
            _ => 0
        };

        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];

            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            double zoom = Zoom(note, time, settings.Progressive);
            active ??= layout.Current with { Fill = highlight.Fill, Stroke = highlight.Stroke };

            var glyph = canvas.Text.Raster(note.Text, zoom > 1 ? active : style, lyric: true, italic: note.Freestyle);
            double lift = i < jumpingNotes ? Lift(note.Start - time, settings.LyricJumpHeight) / canvas.Scale : 0;
            double center = x + shape.Centers[i] * scale;

            canvas.Text.Draw(glyph, center, y - lift, scale * zoom, opacity);
        }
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
