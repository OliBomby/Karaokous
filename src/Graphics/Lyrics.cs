namespace Karaokous;

internal sealed class Lyrics(Canvas canvas, Part[] parts, Settings settings) : IDisposable
{
    const double LookAheadSeconds = 4;
    const double PauseBeforeLift = 3;
    const double RowSpacing = .04 * Canvas.Width;
    const double UsableWidth = .96;

    // A row can use different fonts as it moves from preview to current.
    // Measure both once, then animate their positions from the audio clock.
    record Shape(double[] Centers, double Scale, double HalfWidth);
    record Row(Syllable[] Notes, Shape Current, Shape Preview, double PreviousEnd)
    {
        public double Start => Notes[0].Start;
        public double End => Notes[^1].End;
    }

    readonly Style current = canvas.Text.StyleFor("sing_lyricscurrent");
    readonly Style preview = canvas.Text.StyleFor("sing_lyricsnext");
    readonly Style highlight = canvas.Text.StyleFor("sing_lyricshighlight");
    readonly Shadow shadow = new(canvas);
    Style? active;
    Row[][] rows = [];
    double width;

    public void Draw(double time)
    {
        var grid = ChooseGrid(parts.Length, canvas.Height);
        double scale = parts.Length == 1 ? 1 : Math.Max(.05, grid.Scale);
        double available = Canvas.Width * (grid.Columns == 1 ? 1 : .94) / grid.Columns / scale;

        if (width != available)
        {
            width = available;
            rows = parts.Select(Arrange).ToArray();
        }

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale);
            DrawPair(rows[i], time, x, y, scale);
        }
    }

    readonly record struct Grid(int Columns, double Rows, double CellHeight, double Scale);

    static Grid ChooseGrid(int count, double height)
    {
        // Stack duets and trios vertically. Larger groups use the grid
        // with the largest scale that still fits two lyric rows per singer.
        Grid Layout(int columns)
        {
            double rows = Math.Ceiling((double)count / columns);
            double panelHeight = Math.Max(.01 * Canvas.Width, height - .08 * Canvas.Width) / rows;
            double fitWidth = 1 / (.56 * columns);
            double fitHeight = panelHeight / (.175 * Canvas.Width);
            return new Grid(columns, rows, panelHeight, Math.Min(1, Math.Min(fitWidth, fitHeight)));
        }

        if (count < 4) return Layout(1);
        return Enumerable.Range(2, count - 1).Select(Layout).MaxBy(grid => grid.Scale);
    }

    (double X, double Y) PanelCenter(Grid grid, int index, double scale)
    {
        double middle = canvas.Height / 2;
        if (parts.Length == 1)
        {
            double baseline = settings.Centered ? middle : canvas.Height - .094 * Canvas.Width;
            return (Canvas.Width / 2d, baseline);
        }

        // Center the last row even if it has fewer singers than the others.
        int row = index / grid.Columns;
        int column = index % grid.Columns;
        int occupied = Math.Min(grid.Columns, parts.Length - row * grid.Columns);
        double x = Canvas.Width / 2d + (column + .5 - occupied / 2d) * Canvas.Width / grid.Columns;
        double y = middle + (row + .5 - grid.Rows / 2) * grid.CellHeight - .02 * Canvas.Width * scale;
        return (x, y);
    }

    Row[] Arrange(Part part)
    {
        var result = new List<Row>();
        double previousEnd = 0;
        foreach (var phrase in part.Lines)
        {
            var notes = LyricText.ForDisplay(phrase.Notes);
            foreach (var line in SplitPhrase(notes))
            {
                var row = new Row(line, Measure(line, current), Measure(line, preview), previousEnd);
                result.Add(row);
                previousEnd = row.End;
            }
        }

        return result.ToArray();
    }

    IEnumerable<Syllable[]> SplitPhrase(Syllable[] notes)
    {
        if (!settings.Wrap) return [notes];

        var currentSize = canvas.Text.Measure(notes, current);
        var previewSize = canvas.Text.Measure(notes, preview);
        var widths = currentSize.Zip(previewSize, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
        return Wrap.Rows(notes, widths, width * UsableWidth);
    }

    Shape Measure(Syllable[] notes, Style style)
    {
        var metrics = canvas.Text.Measure(notes, style);
        double middle = metrics.Max(note => note.X + note.Width) / 2;
        var centers = metrics.Select(note => note.X + note.Width / 2 - middle).ToArray();

        // Leave room for the 10% highlight zoom on either edge of the row.
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + .55 * note.Width).Max();
        double scale = Math.Min(1, UsableWidth / 2 * width / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale);
    }

    void DrawPair(Row[] lines, double time, double x, double y, double scale)
    {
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

        DrawLine(row.Notes, row.Current, current, x, y, scale, time, opacity, liftFirst: gap >= PauseBeforeLift);
        if (next != null)
            DrawLine(next.Notes, next.Preview, preview, x, y + spacing, scale, time, previewOpacity, liftFirst: false);
    }

    static double FadeIn(Row row, double time) =>
        Math.Clamp((time - row.Start + LookAheadSeconds) * .6, 0, 1);

    void DrawLine(Syllable[] notes, Shape shape, Style style, double x, double y,
        double scale, double time, double opacity, bool liftFirst)
    {
        scale *= shape.Scale;
        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            if (string.IsNullOrWhiteSpace(note.Text)) continue;

            double zoom = Zoom(note, time, settings.Progressive);
            active ??= current with { Fill = highlight.Fill, Stroke = highlight.Stroke };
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
        if (secondsUntilStart is < 0 or >= 1.5) return 0;
        if (secondsUntilStart < .28)
            return 4 * (1 - Math.Pow(1 - secondsUntilStart / .28, 2.25));

        double progress = Math.Min(1, (1.5 - secondsUntilStart) / 1.13);
        return 4 * progress * progress * (3 - 2 * progress);
    }

    internal static double Zoom(Syllable note, double time, bool progressive)
    {
        if (time < note.Start || note.End <= note.Start) return 1;

        // Asian highlighting stays on after the syllable. Western
        // highlighting starts at full size and contracts as the note ends.
        double fraction = (time - note.Start) / (note.End - note.Start);
        if (progressive) return Math.Min(1.1, 1 + .15 * fraction);
        return Math.Max(1, 1.1 - .1 * fraction);
    }

    public void Dispose() => shadow.Dispose();
}
