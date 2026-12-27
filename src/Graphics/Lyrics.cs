using static Karaokous.LyricLayout;

namespace Karaokous;

internal sealed class Lyrics(Canvas canvas, Part[] parts, Settings settings) : IDisposable
{
    const double LookAheadSeconds = 4;
    const double PauseBeforeLift = 3;
    const double FadePerSecond = .6;

    readonly LyricLayout layout = new(canvas.Text, parts, settings);
    readonly Style highlight = canvas.Text.StyleFor("sing_lyricshighlight");
    // Keep each singer's scaled mask between frames, even in a duet.
    readonly Shadow[] shadows = parts.Select(_ => new Shadow(canvas)).ToArray();
    Style? active;

    public void Draw(double time)
    {
        var panels = layout.Panels(canvas.Height);
        for (int i = 0; i < panels.Length; i++)
            DrawPair(panels[i], shadows[i], time);
    }

    void DrawPair(Panel panel, Shadow shadow, double time)
    {
        var (lines, x, y, scale) = panel;
        int index = 0;
        while (index < lines.Length && time > lines[index].End) index++;
        if (index == lines.Length || lines[index].Start >= time + LookAheadSeconds) return;

        var row = lines[index];
        Row? next = null;
        if (index + 1 < lines.Length && lines[index + 1].Start < time + LookAheadSeconds)
            next = lines[index + 1];

        double spacing = RowSpacing * scale;
        double gap = row.Start - row.PreviousEnd;
        if (index > 0 && gap < LookAheadSeconds)
        {
            // The former preview slides up, finishing before this row ends.
            double duration = Math.Clamp(row.End - row.PreviousEnd, .001, .5);
            double remaining = Math.Clamp(1 - (time - row.PreviousEnd) / duration, 0, 1);
            y += spacing * remaining;
        }

        double opacity = FadeIn(row, time);
        double previewOpacity = next == null ? 0 : FadeIn(next, time);
        if (settings.Shadow)
            shadow.Draw(x, y, scale, row.Current.HalfWidth, next?.Preview.HalfWidth ?? 0, opacity, previewOpacity);

        DrawLine(row.Notes, row.Current, layout.Current, x, y, scale, time, opacity, liftFirst: gap >= PauseBeforeLift);
        if (next != null)
            DrawLine(next.Notes, next.Preview, layout.Preview, x, y + spacing, scale, time, previewOpacity, liftFirst: false);
    }

    static double FadeIn(Row row, double time) =>
        Math.Clamp((time - row.Start + LookAheadSeconds) * FadePerSecond, 0, 1);

    void DrawLine(Syllable[] notes, Shape shape, Style style, double x, double y,
        double scale, double time, double opacity, bool liftFirst)
    {
        scale *= shape.Scale;
        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            if (string.IsNullOrWhiteSpace(note.Text)) continue;

            double zoom = Zoom(note, time, settings.Progressive);
            active ??= layout.Current with { Fill = highlight.Fill, Stroke = highlight.Stroke };
            var glyph = canvas.Text.Raster(note.Text, zoom > 1 ? active : style, lyric: true);
            double lift = i == 0 && liftFirst ? Lift(note.Start - time) / canvas.Scale : 0;
            double center = x + shape.Centers[i] * scale;
            canvas.Text.Draw(glyph, center, y - lift, scale * zoom, opacity);
        }
    }

    // After a long gap the first syllable rises four screen pixels and
    // settles back on the baseline as the singer comes in.
    static double Lift(double secondsUntilStart)
    {
        const double liftPixels = 4;
        const double leadSeconds = 1.5;
        const double riseSeconds = 1.13;
        const double settleSeconds = .28;
        const double settleExponent = 2.25;

        if (secondsUntilStart is < 0 or >= leadSeconds) return 0;
        if (secondsUntilStart < settleSeconds)
        {
            double progress = 1 - secondsUntilStart / settleSeconds;
            return liftPixels * (1 - Math.Pow(progress, settleExponent));
        }

        // Ease into a short hold at full height before settling.
        double rise = Math.Min(1, (leadSeconds - secondsUntilStart) / riseSeconds);
        return liftPixels * rise * rise * (3 - 2 * rise);
    }

    internal static double Zoom(Syllable note, double time, bool progressive)
    {
        if (time < note.Start || note.End <= note.Start) return 1;

        // Asian highlighting stays on after the syllable. Western
        // highlighting starts at full size and contracts as the note ends.
        double fraction = (time - note.Start) / (note.End - note.Start);
        const double growthPerNote = .15;
        const double shrinkPerNote = .10;
        if (progressive) return Math.Min(MaxZoom, 1 + growthPerNote * fraction);
        return Math.Max(1, MaxZoom - shrinkPerNote * fraction);
    }

    public void Dispose()
    {
        foreach (var shadow in shadows) shadow.Dispose();
    }
}
