namespace Karaokous;

// Geometry depends on the panel size and fonts. Playback time affects
// animation only, so a frame can normally reuse every measured row.
internal sealed class LyricLayout(TextPainter text, Part[] parts, Settings settings)
{
    const double UsableWidth = .96;

    public Style Current { get; } = text.StyleFor("sing_lyricscurrent");
    public Style Preview { get; } = text.StyleFor("sing_lyricsnext");

    // A row can use different fonts as it moves from preview to current.
    // Measure both once, then animate their positions from the audio clock.
    internal record Shape(double[] Centers, double Scale, double HalfWidth);
    internal record Row(Syllable[] Notes, Shape Current, Shape Preview, double PreviousEnd)
    {
        public double Start => Notes[0].Start;
        public double End => Notes[^1].End;
    }

    Row[][] rows = [];
    double width;

    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale);
    readonly Panel[] panels = new Panel[parts.Length];

    public ReadOnlySpan<Panel> Panels(double height)
    {
        var grid = ChooseGrid(parts.Length, height);
        double scale = parts.Length == 1 ? 1 : Math.Max(.05, grid.Scale);
        double available = Canvas.Width * (grid.Columns == 1 ? 1 : .94) / grid.Columns / scale;

        if (width != available)
        {
            width = available;
            rows = parts.Select(Arrange).ToArray();
        }

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale, height);
            panels[i] = new Panel(rows[i], x, y, scale);
        }
        return panels;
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

    (double X, double Y) PanelCenter(Grid grid, int index, double scale, double height)
    {
        double middle = height / 2;
        if (parts.Length == 1)
        {
            double baseline = settings.Centered ? middle : height - .094 * Canvas.Width;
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
                var row = new Row(line, Measure(line, Current), Measure(line, Preview), previousEnd);
                result.Add(row);
                previousEnd = row.End;
            }
        }

        return result.ToArray();
    }

    IEnumerable<Syllable[]> SplitPhrase(Syllable[] notes)
    {
        if (!settings.Wrap) return [notes];

        var currentSize = text.Measure(notes, Current);
        var previewSize = text.Measure(notes, Preview);
        var widths = currentSize.Zip(previewSize, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
        return Wrap.Rows(notes, widths, width * UsableWidth);
    }

    Shape Measure(Syllable[] notes, Style style)
    {
        var metrics = text.Measure(notes, style);
        double middle = metrics.Max(note => note.X + note.Width) / 2;
        var centers = metrics.Select(note => note.X + note.Width / 2 - middle).ToArray();

        // Leave room for the 10% highlight zoom on either edge of the row.
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + .55 * note.Width).Max();
        double scale = Math.Min(1, UsableWidth / 2 * width / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale);
    }
}
