namespace Karaokous;

// Geometry depends on the panel size and fonts. Playback time affects
// animation only, so a frame can normally reuse every measured row.
internal sealed class LyricLayout(TextPainter text, Part[] parts, Settings settings)
{
    // Row spacing and the solo baseline are fractions of the theme width.
    // The clipping bounds must fit the largest highlighted syllable.
    public const double RowSpacingFraction = .04;
    public const double RowSpacing = RowSpacingFraction * Canvas.Width;
    public const double MaxZoom = 1.1;
    const double SoloBottomMargin = .094 * Canvas.Width;
    const double ColumnWidthFraction = .94;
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
        var grid = VoiceGrid.Fit(parts.Length, height);
        double scale = parts.Length == 1 ? 1 : Math.Max(.05, grid.Scale);
        double available = Canvas.Width * (grid.Columns == 1 ? 1 : ColumnWidthFraction) / grid.Columns / scale;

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

    (double X, double Y) PanelCenter(VoiceGrid grid, int index, double scale, double height)
    {
        double middle = height / 2;
        if (parts.Length == 1)
        {
            double baseline = settings.Centered ? middle : height - SoloBottomMargin;
            return (Canvas.Width / 2d, baseline);
        }

        var (x, y) = grid.Offset(index, (double)Canvas.Width / grid.Columns, grid.CellHeight);
        // Place the current and preview lines on opposite sides of the center.
        return (Canvas.Width / 2d + x, middle + y - RowSpacing / 2 * scale);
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
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + MaxZoom / 2 * note.Width).Max();
        double scale = Math.Min(1, UsableWidth / 2 * width / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale);
    }
}
