using SkiaSharp;
using static Karaokous.LyricFrame;
using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Draws the active words, readings, singer marks and translations for a performance.</summary>
internal sealed class Lyrics : IDisposable
{
    const double JumpLeadSeconds = 1.5;

    readonly Canvas canvas;
    readonly Settings settings;
    readonly LyricPreferences options;
    readonly VocalArrangement arrangement;
    readonly LyricLayout[] layouts;
    readonly LyricFrame frame;
    readonly TranslationDisplay? translation;

    /// <summary>Sets up the passage layouts and optional translation track for a song.</summary>
    /// <param name="canvas">Stage and glyph cache used throughout playback.</param>
    /// <param name="parts">Selected singers and backing parts in picker order.</param>
    /// <param name="settings">Display and animation preferences.</param>
    /// <param name="translations">Available timed captions, or null when the chart has none.</param>
    public Lyrics(Canvas canvas, Part[] parts, Settings settings, Translation[]? translations = null)
        : this(canvas, settings, new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics)))
    {
        if (options.TranslationAbove && translations is { Length: > 0 })
            translation = new(canvas, settings, translations);
    }

    /// <summary>Creates one reusable panel layout per passage in a prepared arrangement.</summary>
    /// <param name="canvas">Stage and glyph cache used throughout playback.</param>
    /// <param name="settings">Display and animation preferences.</param>
    /// <param name="arrangement">Panel assignments and singer styles for the selected parts.</param>
    public Lyrics(Canvas canvas, Settings settings, VocalArrangement arrangement)
    {
        this.canvas = canvas;
        this.settings = settings;
        this.arrangement = arrangement;
        options = settings.Lyrics;

        layouts = arrangement.Passages.Select(passage =>
            new LyricLayout(canvas.Text, passage.Panels, settings, arrangement)).ToArray();
        frame = new LyricFrame(canvas, settings, arrangement.Passages.Max(passage => passage.Panels.Length));
    }

    /// <summary>Paints shadows first, followed by the sung lines and any translations.</summary>
    /// <param name="time">Playback position in seconds with the lyric offset applied.</param>
    public void Draw(double time)
    {
        var layout = LayoutAt(time);
        double inset = translation?.Inset ?? 0;
        double shift = options.TranslationPosition == TranslationPosition.Top ? inset : 0;

        foreach (var line in frame.Prepare(layout, time, canvas.Height - inset, shift))
        {
            DrawLine(line, time, layout.MaxLift);

            if (line.Row.RomanShape is { } roman)
                DrawRomanization(line, roman, time);
        }

        translation?.Draw(time);
    }

    /// <summary>Lets the last line finish fading before switching panels during a rest.</summary>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>The layout of the passage still visible at this time.</returns>
    LyricLayout LayoutAt(double time)
    {
        double tail = options.Transition == LineTransition.Fade ? LyricTimeline.FadeSeconds : 0;
        int passage = 0;

        while (passage + 1 < layouts.Length && time >= arrangement.Passages[passage + 1].From + tail)
            passage++;

        return layouts[passage];
    }

    /// <summary>Highlights the second script on its own syllable timings below the main text.</summary>
    /// <param name="line">Main line that supplies the anchor and opacity.</param>
    /// <param name="roman">Measured positions of the romanized syllables.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    void DrawRomanization(PlacedLine line, Shape roman, double time)
    {
        double scale = line.Scale * RomanizationScale * roman.Scale;
        double y = line.Y + line.Row.RomanOffset * line.Scale;

        for (int i = 0; i < line.Row.Romanization.Length; i++)
        {
            var note = line.Row.Romanization[i];
            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            double x = line.X + roman.Centers[i] * scale;
            DrawNote(note, note.Text, roman.Inks[i], x, y, scale, time, line.Opacity);
        }
    }

    /// <summary>Draws the main syllables and collects their resting ink bounds for label alignment.</summary>
    /// <param name="line">Positioned line with the active or preview style already selected.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <param name="maxLift">Maximum jump height allowed by the panel in stage units.</param>
    void DrawLine(PlacedLine line, double time, double maxLift)
    {
        var row = line.Row;
        var shape = line.Shape;
        double scale = line.Scale * shape.Scale;
        var words = SKRect.Empty;

        for (int i = 0; i < row.Notes.Length; i++)
        {
            var note = row.Notes[i];
            if (string.IsNullOrWhiteSpace(note.Text))
                continue;

            double x = line.X + shape.Centers[i] * scale;
            double y = line.Y - JumpHeight(row, i, time, maxLift);
            double zoom = options.Zoom == 100 ? 1 :
                1 + (Zoom(note, time, settings.Progressive) - 1) * ((options.Zoom - 100) / 10d);

            var glyph = DrawNote(note, note.Text, shape.Inks[i], x, y, scale * zoom, time, line.Opacity);

            if (shape.Label != null)
                words.Union(glyph.InkBounds);

            if (shape.Readings[i] != null)
                DrawReading(line, i, x, y, zoom, time);
        }

        if (shape.Label is { } label)
            DrawLabel(line, label, words.MidY, scale);
    }

    /// <summary>Applies the configured jump to every syllable or only to entrances after a long gap.</summary>
    /// <param name="row">Line with the preceding end time from the timeline.</param>
    /// <param name="index">Syllable within the line.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <param name="limit">Maximum lift in stage units.</param>
    /// <returns>Upward displacement in stage units, or zero when no jump applies.</returns>
    double JumpHeight(Row row, int index, double time, double limit)
    {
        bool afterGap = index == 0 && row.Start - Math.Max(0, row.PreviousEnd) >= JumpLeadSeconds;
        bool jump = settings.LyricJump == LyricJumpMode.EverySyllable ||
            settings.LyricJump == LyricJumpMode.GapsOnly && afterGap;

        return jump ? Math.Min(limit, Lift(row.Notes[index].Start - time, settings.LyricJumpHeight) / canvas.Scale) : 0;
    }

    /// <summary>Keeps the reading above its moving base syllable while applying the chosen highlight clock.</summary>
    /// <param name="line">Line containing the reading and its measured offsets.</param>
    /// <param name="index">Index of the base syllable.</param>
    /// <param name="x">Horizontal center of the base syllable in stage units.</param>
    /// <param name="y">Vertical center after applying the jump.</param>
    /// <param name="zoom">Current magnification of the base syllable.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    void DrawReading(PlacedLine line, int index, double x, double y, double zoom, double time)
    {
        var note = line.Row.Notes[index];
        var positions = line.Shape.Readings[index];
        var ink = line.Shape.Inks[index];

        if (LyricStyles.Parse(options.ReadingColor) is { } color)
            ink = ink with { Normal = ink.Normal with { Fill = color } };

        double scale = line.Scale * line.Shape.Scale;
        double size = scale * options.ReadingSize / 100d;
        double top = y - (ink.Normal.Size * zoom + line.Row.ReadingHeight) * scale / 2;
        double clock = options.ReadingHighlight == ReadingMode.Static ? double.NegativeInfinity : time;

        for (int i = 0; i < note.Reading.Length; i++)
        {
            var kana = note.Reading[i];
            var timing = options.ReadingHighlight == ReadingMode.FollowParent ? note : kana;
            DrawNote(timing, kana.Text, ink, x + positions[i] * size, top, size, clock, line.Opacity);
        }
    }

    /// <summary>Aligns the visible marks with the letters at rest, independent of fallback font metrics.</summary>
    /// <param name="line">Position and opacity of the lyric row.</param>
    /// <param name="label">Singer marks and their horizontal offsets.</param>
    /// <param name="middle">Vertical center of the unscaled word ink.</param>
    /// <param name="scale">Combined scale of the panel and row.</param>
    void DrawLabel(PlacedLine line, SingerLabel label, double middle, double scale)
    {
        foreach (var mark in label.Marks)
        {
            var glyph = canvas.Text.Raster(mark.Text, label.Style, true);
            double x = line.X + (label.Left + mark.Center) * scale;
            double y = line.Y + (middle - glyph.InkBounds.MidY) * scale;
            canvas.Text.Draw(glyph, x, y, scale, line.Opacity);
        }
    }

    /// <summary>Blends or wipes the active glyph over its normal style independently of motion.</summary>
    /// <param name="note">Syllable that controls the highlight timing.</param>
    /// <param name="value">Text to draw, which can be a reading of the timed syllable.</param>
    /// <param name="ink">Normal and active colors, font and emphasis.</param>
    /// <param name="x">Horizontal center in stage units.</param>
    /// <param name="y">Vertical center in stage units.</param>
    /// <param name="scale">Combined panel, row and animation scale.</param>
    /// <param name="time">Highlight clock in seconds, or negative infinity for static readings.</param>
    /// <param name="opacity">Line opacity from zero to one.</param>
    /// <returns>The last drawn glyph, used to align singer marks.</returns>
    Glyph DrawNote(Syllable note, string value, LyricStyles.Ink ink, double x, double y,
        double scale, double time, double opacity)
    {
        double progress = HighlightProgress(note, time);
        var text = canvas.Text;

        if (progress < 1)
        {
            var normal = text.Raster(value, ink.Normal, true, ink.Italic);
            text.Draw(normal, x, y, scale, opacity);

            if (progress <= 0)
                return normal;
        }

        var glyph = text.Raster(value, ink.Active, true, ink.Italic);

        if (progress < 1 && options.Highlighting == HighlightTransition.Wipe)
            canvas.Wipe(glyph, x, y, scale, opacity, progress);
        else
            text.Draw(glyph, x, y, scale, opacity * progress);

        return glyph;
    }

    /// <summary>Progressive highlighting stays on after a syllable ends.</summary>
    /// <param name="note">Syllable whose interval determines the transition.</param>
    /// <param name="time">Highlight clock in seconds.</param>
    /// <returns>Fraction of the active style to show, from zero to one.</returns>
    double HighlightProgress(Syllable note, double time)
    {
        if (time < note.Start || note.End <= note.Start || !settings.Progressive && time >= note.End)
            return 0;

        if (options.Highlighting == HighlightTransition.Instant)
            return 1;

        double duration = note.End - note.Start;
        if (options.Highlighting == HighlightTransition.Fade)
            duration = Math.Min(.18, duration);

        return Math.Clamp((time - note.Start) / duration, 0, 1);
    }

    /// <summary>
    /// Returns the lift in pixels as each syllable approaches its cue.
    /// </summary>
    /// <param name="secondsUntilStart">Seconds remaining until the syllable begins.</param>
    /// <param name="liftPixels">Requested peak height in screen pixels.</param>
    /// <returns>Height above the resting position, or zero outside the lead-in.</returns>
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
    /// <returns>Scale from 1 to 1.1 before applying the user's zoom preference.</returns>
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

    /// <inheritdoc/>
    public void Dispose() => frame.Dispose();
}
