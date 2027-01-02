using System.Runtime.InteropServices;
using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>
/// Collects the visible lines at one playback time. All shadows are painted before any
/// words so the edge of a neighboring panel cannot dim another singer's lyrics.
/// </summary>
/// <param name="canvas">Stage that owns the glyph cache and shadow textures.</param>
/// <param name="settings">Transition and shadow preferences for the performance.</param>
/// <param name="panelCount">Largest number of panels visible in any passage.</param>
internal sealed class LyricFrame(Canvas canvas, Settings settings, int panelCount) : IDisposable
{
    readonly LyricTimeline timeline = new(settings.Lyrics);
    readonly LyricPreferences options = settings.Lyrics;
    readonly Row?[] prepared = new Row?[panelCount];
    readonly List<PlacedLine> lines = [];
    readonly List<Shadow> shadows = [];
    int nextShadow;

    /// <summary>A visible row with its current style, position and fade applied.</summary>
    /// <param name="Row">Timed lyrics and any alternate text.</param>
    /// <param name="Shape">Metrics for the selected style.</param>
    /// <param name="X">Horizontal anchor in stage units.</param>
    /// <param name="Y">Vertical anchor in stage units.</param>
    /// <param name="Scale">Scale applied to the entire panel.</param>
    /// <param name="Opacity">Visibility from zero to one.</param>
    internal readonly record struct PlacedLine(Row Row, Shape Shape, double X, double Y, double Scale, double Opacity)
    {
        /// <summary>Includes the reading above the line and any wider romanization below it.</summary>
        /// <param name="top">Offset from the first line in this shadow, before scaling.</param>
        /// <param name="fade">Strength of this band relative to the whole mask.</param>
        /// <returns>The area of the mask occupied by this line.</returns>
        public Shadow.Band Band(double top = 0, double fade = 1) => new(
            Math.Max(Shape.HalfWidth, (Row.RomanShape?.HalfWidth ?? 0) * RomanizationScale),
            top - Row.ReadingHeight, top + Row.RomanOffset, fade);
    }

    /// <summary>Positions the visible rows, draws their shadows and prepares at most one new glyph.</summary>
    /// <param name="layout">Panel layout for the current passage.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <param name="height">Stage height left after reserving translation space.</param>
    /// <param name="shift">Space above the lyrics for top-aligned translations.</param>
    /// <returns>Lines in drawing order, valid until the next frame.</returns>
    public ReadOnlySpan<PlacedLine> Prepare(LyricLayout layout, double time, double height, double shift)
    {
        lines.Clear();
        nextShadow = 0;
        bool preparedGlyph = false;
        var panels = layout.Panels(height, canvas.Scale);

        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            int begin = lines.Count;
            int lastCurrent = PlaceLines(layout, panel, time, shift);

            if (settings.Shadow && options.ShadowOpacity > 0)
                DrawShadows(begin, lastCurrent);

            if (!preparedGlyph)
                preparedGlyph = PrepareTransition(layout, panel.Rows, i, time);
        }

        return CollectionsMarshal.AsSpan(lines);
    }

    /// <summary>Converts timeline offsets into stage coordinates for one panel.</summary>
    /// <param name="layout">Spacing and preview limits for the passage.</param>
    /// <param name="panel">Rows and anchor assigned to this cell.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <param name="shift">Vertical inset in stage units.</param>
    /// <returns>Index of the last active line, or the start of this panel if all lines are previews.</returns>
    int PlaceLines(LyricLayout layout, Panel panel, double time, double shift)
    {
        var geometry = new LyricTimeline.Geometry(layout.Bottom, panel.Pitch, panel.Scale,
            layout.Spacing, layout.PreviewLimit);
        int lastCurrent = lines.Count;

        foreach (var position in timeline.At(panel.Rows, geometry, time))
        {
            if (position.Current)
                lastCurrent = lines.Count;

            var row = panel.Rows[position.Index];
            var shape = position.Current ? row.Current : row.Preview;
            double y = panel.Y + shift + position.Offset;
            lines.Add(new(row, shape, panel.X, y, panel.Scale, position.Opacity));
        }

        return lastCurrent;
    }

    /// <summary>Groups a sliding line with up to two previews. Stationary rows fade independently.</summary>
    /// <param name="begin">First visible line in the newly added panel.</param>
    /// <param name="lastCurrent">Last active line that can share a mask with its previews.</param>
    void DrawShadows(int begin, int lastCurrent)
    {
        for (int i = begin; i < lines.Count;)
        {
            var line = lines[i];
            bool group = options.Transition == LineTransition.Slide && i >= lastCurrent;
            int count = group ? Math.Min(3, lines.Count - i) : 1;
            var next = count > 1 ? PreviewBand(line, lines[i + 1]) : default;
            var later = count > 2 ? PreviewBand(line, lines[i + 2]) : default;

            if (nextShadow == shadows.Count)
                shadows.Add(new Shadow(canvas, options));

            shadows[nextShadow++].Draw(line.X, line.Y, line.Scale, line.Opacity, line.Band(), next, later);
            i += count;
        }
    }

    /// <summary>Positions an entering preview within a shared shadow mask.</summary>
    /// <param name="first">Line at the origin of the mask.</param>
    /// <param name="preview">Following line that is sliding into view.</param>
    /// <returns>The preview band relative to the first line, including its fade.</returns>
    static Shadow.Band PreviewBand(PlacedLine first, PlacedLine preview) =>
        preview.Band((preview.Y - first.Y) / first.Scale, preview.Opacity);

    /// <summary>Warms both styles of the next row and the preview that can appear as it slides up.</summary>
    /// <param name="layout">Styles of the visible passage.</param>
    /// <param name="rows">Scheduled rows in one panel.</param>
    /// <param name="panel">Index of the panel whose preparation progress is being tracked.</param>
    /// <param name="time">Playback position in lyric seconds.</param>
    /// <returns>True when a new glyph consumed this frame's preparation budget.</returns>
    bool PrepareTransition(LyricLayout layout, Row[] rows, int panel, double time)
    {
        int index = timeline.PreparationIndex(rows, time);
        if (index < 0 || prepared[panel] == rows[index])
            return false;

        if (PrepareRow(layout, rows[index], preview: false))
            return true;

        if (index + 1 < rows.Length)
        {
            var next = rows[index + 1];
            if (PrepareRow(layout, next, preview: true) || PrepareRow(layout, next, preview: false))
                return true;
        }

        if (index + 2 < rows.Length && PrepareRow(layout, rows[index + 2], preview: true))
            return true;

        prepared[panel] = rows[index];
        return false;
    }

    /// <summary>Prepares the main script first and the romanization in preview style second.</summary>
    /// <param name="layout">Current and preview fonts for the passage.</param>
    /// <param name="row">Line whose glyphs will be needed.</param>
    /// <param name="preview">True to use the preview style for the main script.</param>
    /// <returns>True if the text cache had to rasterize a syllable.</returns>
    bool PrepareRow(LyricLayout layout, Row row, bool preview)
    {
        var shape = preview ? row.Preview : row.Current;
        var style = preview ? layout.Preview : layout.Current;

        if (canvas.Text.PrepareLyric(row.Notes, style, shape.Inks))
            return true;

        return row.RomanShape is { } roman && canvas.Text.PrepareLyric(row.Romanization, layout.Preview, roman.Inks);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var shadow in shadows)
            shadow.Dispose();
    }
}
