using SkiaSharp;
using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active lines and previews for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Settings settings, VocalArrangement arrangement) : IDisposable
{
    const double JumpLeadSeconds = 1.5;
    readonly LyricTimeline timeline = new(settings.Lyrics);

    readonly LyricLayout[] layouts = arrangement.Passages.Select(p =>
        new LyricLayout(canvas.Text, p.Panels, settings, arrangement)).ToArray();
    readonly LyricLayout? chorus = arrangement.Chorus.Length == 0 ? null
        : new(canvas.Text, arrangement.Chorus, settings, arrangement, center: true);
    readonly LyricPreferences options = settings.Lyrics;
    readonly List<Shadow> shadows = [];
    readonly Row?[] prepared = new Row?[Math.Max(arrangement.Passages.Max(p => p.Panels.Length), arrangement.Chorus.Length)];

    readonly TranslationDisplay? translation;

    public Lyrics(Canvas canvas, Part[] parts, Settings settings, Translation[]? translations = null)
        : this(canvas, settings, new VocalArrangement(parts, settings.Lyrics,
            new LyricStyles(canvas.Text, settings.Lyrics)))
    {
        if (settings.Lyrics.TranslationAbove && translations is { Length: > 0 })
            translation = new(canvas, settings, translations);
    }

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
        double tail = options.Transition == LineTransition.Fade ? LyricTimeline.FadeSeconds : 0;
        while (passage + 1 < layouts.Length && time >= arrangement.Passages[passage + 1].From + tail)
            passage++;

        double inset = translation?.Inset ?? 0;
        double height = canvas.Height - inset;
        double shift = options.TranslationPosition == TranslationPosition.Top ? inset : 0;
        var layout = layouts[passage];
        if (chorus != null && CanCenterChorus(layout.Panels(height, canvas.Scale), time))
            layout = chorus;
        DrawPanels(layout, time, height, shift);

        foreach (var line in textLines)
        {
            DrawLine(line.Row, line.Shape, line.X, line.Y, line.Scale, time, line.Opacity, layout.MaxLift);
            if (line.Row.RomanShape is not { } roman)
                continue;
            double scale = line.Scale * RomanizationScale * roman.Scale;
            double y = line.Y + line.Row.RomanOffset * line.Scale;
            for (int i = 0; i < line.Row.Romanization.Length; i++)
            {
                var note = line.Row.Romanization[i];
                if (!string.IsNullOrWhiteSpace(note.Text))
                    DrawNote(note, note.Text, roman.Inks[i], line.X + roman.Centers[i] * scale,
                        y, scale, time, line.Opacity);
            }
        }
        textLines.Clear();
        translation?.Draw(time);
    }

    void DrawPanels(LyricLayout layout, double time, double height, double shift)
    {
        var panels = layout.Panels(height, canvas.Scale);
        bool canPrepare = true;
        bool slide = options.Transition == LineTransition.Slide;
        bool shadowsEnabled = settings.Shadow && options.ShadowOpacity > 0;
        int shadow = 0;
        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            var rows = panel.Rows;
            var geometry = new LyricTimeline.Geometry(layout.Bottom, panel.Pitch, panel.Scale, layout.Spacing, layout.PreviewLimit);
            int begin = textLines.Count;
            int lastCurrent = begin;
            foreach (var position in timeline.At(rows, geometry, time))
            {
                var row = rows[position.Index];
                if (position.Current)
                    lastCurrent = textLines.Count;
                var shape = position.Current ? row.Current : row.Preview;
                var line = new PlacedLine(row, shape, panel.X, panel.Y + shift + position.Offset, panel.Scale, position.Opacity);
                if (shadowsEnabled && !slide)
                    ShadowFor(shadow++).Draw(line.X, line.Y, line.Scale, line.Opacity, line.Band());
                textLines.Add(line);
            }

            if (shadowsEnabled && slide)
                DrawSlideShadows(begin, lastCurrent, ref shadow);

            if (!canPrepare)
                continue;
            int index = timeline.PreparationIndex(rows, time);
            if (index < 0 || prepared[i] == rows[index])
                continue;
            if (PrepareTransition(layout, rows, index))
                canPrepare = false;
            else
                prepared[i] = rows[index];
        }
    }

    // Paint all shadows before the text so an adjacent shadow can't dim another singer.
    readonly record struct PlacedLine(Row Row, Shape Shape, double X, double Y, double Scale, double Opacity)
    {
        public Shadow.Band Band(double top = 0, double fade = 1) => new(
            Math.Max(Shape.HalfWidth, (Row.RomanShape?.HalfWidth ?? 0) * RomanizationScale),
            top - Row.ReadingHeight, top + Row.RomanOffset, fade);
    }
    readonly List<PlacedLine> textLines = [];

    // The center panel replaces the whole grid. Keep the singers' panels if
    // any individual line needs to be visible before the shared cue ends.
    bool CanCenterChorus(ReadOnlySpan<Panel> panels, double time)
    {
        double chorusStart = double.PositiveInfinity;
        double chorusEnd = double.NegativeInfinity;
        double lastSolo = double.NegativeInfinity;
        double soloNeededBy = double.PositiveInfinity;
        for (int i = 0; i < panels.Length; i++)
        {
            if (arrangement.Passages[0].Panels[i].Backing)
                continue;
            foreach (var row in panels[i].Rows)
            {
                if (time >= row.End)
                {
                    // Don't move a held chorus to the center when a nested solo ends.
                    if (!row.Everyone)
                        lastSolo = Math.Max(lastSolo, row.End);
                }
                else if (!row.Everyone)
                {
                    // A solo inside a held chorus needs its own panel even
                    // when it is still too far ahead in the preview sequence.
                    double lead = row.PreviewFrom <= time ? options.PreviewSeconds : 0;
                    soloNeededBy = Math.Min(soloNeededBy, row.Start - lead);
                    break;
                }
                else if (row.CurrentFrom <= time && row.Start <= time + options.PreviewSeconds)
                {
                    chorusStart = Math.Min(chorusStart, row.Start);
                    chorusEnd = Math.Max(chorusEnd, row.End);
                }
            }
        }
        return double.IsFinite(chorusEnd) && lastSolo <= chorusStart && soloNeededBy >= chorusEnd;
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

        bool Prepare(Row row, Style style, Shape shape) =>
            text.PrepareLyric(row.Notes, style, shape.Inks) ||
            row.RomanShape is { } roman && text.PrepareLyric(row.Romanization, layout.Preview, roman.Inks);

        bool Current(Row row) => Prepare(row, layout.Current, row.Current);
        bool Preview(Row row) => Prepare(row, layout.Preview, row.Preview);

        if (Current(rows[index]))
            return true;
        if (index + 1 < rows.Length && (Preview(rows[index + 1]) || Current(rows[index + 1])))
            return true;

        return index + 2 < rows.Length && Preview(rows[index + 2]);
    }

    // A mask holds three bands. Group the last active row with its
    // previews, then cover any additional previews opened by overlaps.
    void DrawSlideShadows(int begin, int lastCurrent, ref int shadow)
    {
        for (int i = begin; i < textLines.Count;)
        {
            var line = textLines[i];
            int count = i < lastCurrent ? 1 : Math.Min(3, textLines.Count - i);
            Shadow.Band Upcoming(int distance)
            {
                if (distance >= count)
                    return default;
                var next = textLines[i + distance];
                double top = (next.Y - line.Y) / line.Scale;
                return next.Band(top, next.Opacity);
            }
            ShadowFor(shadow++).Draw(line.X, line.Y, line.Scale, line.Opacity, line.Band(), Upcoming(1), Upcoming(2));
            i += count;
        }
    }

    void DrawLine(Row row, Shape shape, double x, double y, double scale, double time, double opacity, double maxLift)
    {
        scale *= shape.Scale;
        var words = SKRect.Empty;

        for (int i = 0; i < row.Notes.Length; i++)
        {
            var note = row.Notes[i];
            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            bool jump = settings.LyricJump == LyricJumpMode.EverySyllable ||
                settings.LyricJump == LyricJumpMode.GapsOnly && i == 0 && row.Start - Math.Max(0, row.PreviousEnd) >= JumpLeadSeconds;
            double lift = jump ? Math.Min(maxLift, Lift(note.Start - time, settings.LyricJumpHeight) / canvas.Scale) : 0;
            double center = x + shape.Centers[i] * scale;
            double zoom = options.Zoom == 100 ? 1 :
                1 + (Zoom(note, time, settings.Progressive) - 1) * ((options.Zoom - 100) / 10d);

            var ink = shape.Inks[i];
            var glyph = DrawNote(note, note.Text, ink, center, y - lift, scale * zoom, time, opacity);
            if (shape.Label != null)
                words.Union(glyph.InkBounds);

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

        // Align visible shapes at rest, independent of fallback font metrics, jumps and furigana.
        if (shape.Label is { } label)
        {
            foreach (var mark in label.Marks)
            {
                var glyph = canvas.Text.Raster(mark.Text, label.Style, true);
                double center = x + (label.Left + mark.Center) * scale;
                canvas.Text.Draw(glyph, center, y + (words.MidY - glyph.InkBounds.MidY) * scale, scale, opacity);
            }
        }
    }

    // Highlight state is independent of motion, including when zoom is 100%.
    Glyph DrawNote(Syllable note, string value, LyricStyles.Ink ink, double x, double y,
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
        {
            var normal = text.Raster(value, ink.Normal, true, ink.Italic);
            text.Draw(normal, x, y, scale, opacity);
            if (progress <= 0)
                return normal;
        }

        var glyph = text.Raster(value, ink.Active, true, ink.Italic);
        if (progress < 1 && transition == HighlightTransition.Wipe)
            canvas.Wipe(glyph, x, y, scale, opacity, progress);
        else
            text.Draw(glyph, x, y, scale, opacity * progress);
        return glyph;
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
