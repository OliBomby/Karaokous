using SkiaSharp;
using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active lines and previews for each singer using the current stage clock.</summary>
internal sealed class Lyrics(Canvas canvas, Settings settings, VocalArrangement arrangement) : IDisposable
{
    const double SlideSeconds = .5;
    const double PreviewFadeDistance = 16;
    const double FadeSeconds = .3;
    const double JumpLeadSeconds = 1.5;
    const double FadePerSecond = .6;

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
        double tail = options.Transition == LineTransition.Fade ? FadeSeconds : 0;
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
        int shadow = 0;
        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i] with { Y = panels[i].Y + shift };
            var rows = panel.Rows;
            int first = CurrentRow(rows, time);
            if (slide)
                PlaceSlide(layout, panel, first, ref shadow, time);
            else
                PlaceFixedRows(layout, panel, ref shadow, time);

            // Prepare the next words even if a much earlier row is still held.
            if (!canPrepare || first == rows.Length)
                continue;
            int index = first;
            while (index + 1 < rows.Length && rows[index + 1].CurrentFrom <= time)
                index++;
            var row = rows[index];
            if (prepared[i] == row || (slide && time >= row.PreviousEnd && time < row.PreviousEnd + SlideSeconds))
                continue;

            if (PrepareTransition(layout, rows, index))
                canPrepare = false;
            else
                prepared[i] = row;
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

    static int CurrentRow(Row[] rows, double time)
    {
        int index = 0;
        while (index < rows.Length && time >= rows[index].End)
            index++;
        return index;
    }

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

    // Each line stays in its assigned position from preview through fade-out.
    void PlaceFixedRows(LyricLayout layout, Panel panel, ref int shadow, double time)
    {
        var (rows, x, y, scale, _, pitch) = panel;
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
            double top = y + slot * pitch;
            var shape = time >= row.CurrentFrom ? row.Current : row.Preview;
            var line = new PlacedLine(row, shape, x, top, scale, opacity);
            if (settings.Shadow && options.ShadowOpacity > 0)
                ShadowFor(shadow++).Draw(x, top, scale, opacity, line.Band());
            textLines.Add(line);
        }
    }

    // Short previews must still reach full opacity by the first syllable.
    double Opacity(Row row, double time)
    {
        double lead = options.PreviewSeconds;
        if (time >= row.Start || lead == 0)
            return 1;
        return Math.Clamp((time - row.Start + lead) / Math.Min(lead, 1 / FadePerSecond), 0, 1);
    }

    // Walk in singing order. Only rows below a finished line slide up, so
    // short responses can come and go without moving a sustained lyric.
    void PlaceSlide(LyricLayout layout, Panel panel, int first, ref int shadow, double time)
    {
        var (rows, x, y, scale, _, pitch) = panel;
        if (first == rows.Length || rows[first].Start > time + options.PreviewSeconds)
            return;

        int begin = textLines.Count;
        int lastCurrent = begin;
        double offset = layout.Bottom ? -rows[first].ExtraRows * layout.FixedPitch(0) : 0;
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
            if (textLines.Count > begin)
                offset += previousExtra + layout.Spacing + row.ReadingHeight;
            previousExtra = row.RomanHeight;
            if (current)
                lastCurrent = textLines.Count;
            double opacity = Opacity(row, time);
            if (layout.Bottom && !current)
            {
                // Fade the new preview in as the departing line frees space,
                // keeping both the lyric and its romanization clear of the caption.
                double overflow = offset * scale - options.Upcoming * pitch;
                opacity *= Math.Clamp(1 - overflow / PreviewFadeDistance, 0, 1);
            }
            textLines.Add(new(row, current ? row.Current : row.Preview, x, y + offset * scale, scale, opacity));
        }

        if (settings.Shadow && options.ShadowOpacity > 0)
            DrawSlideShadows(begin, lastCurrent, ref shadow);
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

    double SlideSpace(LyricLayout layout, Row[] rows, int index, double time)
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
        if (layout.Bottom && next + 1 < rows.Length)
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
            distance += (incoming.ExtraRows - rows[index].ExtraRows) * layout.FixedPitch(0);
        return distance * remaining;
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
