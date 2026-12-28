namespace Karaokous;

/// <summary>
/// Measures phrases once and places one pair of lyric rows per singer as the viewport
/// changes.
/// </summary>
internal sealed class LyricLayout(TextPainter text, Part[] parts, Settings settings)
{
    // Row spacing and the bottom margin are fractions of the theme width.
    // The clipping bounds must fit the largest highlighted syllable.
    public const double RowSpacingFraction = .04;
    public const double RowSpacing = RowSpacingFraction * Canvas.Width;
    public const double MaxZoom = 1.1;
    // The preview moves up by one row as the following line comes into view.
    const double SlidingHeight = 3 * RowSpacing;
    const double BottomMargin = .094 * Canvas.Width;
    const double ColumnWidthFraction = .94;
    const double UsableWidth = .96;

    public Style Current { get; } = text.StyleFor("sing_lyricscurrent");
    public Style Preview { get; } = text.StyleFor("sing_lyricsnext");

    /// <summary>Horizontal syllable centers, fitted scale and half-width for one text style.</summary>
    internal record Shape(double[] Centers, double Scale, double HalfWidth);

    /// <summary>A timed line with separate metrics for the current and upcoming styles.</summary>
    internal record Row(Syllable[] Notes, Shape Current, Shape Preview, double PreviousEnd)
    {
        public double Start => Notes[0].Start;
        public double End => Notes[^1].End;
    }

    Row[][] rows = [];
    double width;

    /// <summary>Wrapped rows and the position and scale assigned to one singer.</summary>
    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale);

    readonly Panel[] panels = new Panel[parts.Length];

    /// <summary>
    /// Reuses measured rows until the viewport or lyric size changes the available width.
    /// </summary>
    /// <param name="height">Available height in the stage's logical coordinate system.</param>
    public ReadOnlySpan<Panel> Panels(double height)
    {
        var grid = VoiceGrid.Fit(parts.Length, height);

        double size = settings.LyricSize / 100d;
        double scale = parts.Length switch
        {
            // A centered line needs room for two rows and half a glyph below it.
            1 => Math.Min(size, height / (settings.Centered ? 5 * RowSpacing : SlidingHeight)),
            2 => size * Math.Clamp(height / 2 / (VoiceGrid.PairHeight + BottomMargin), .05, 1),
            _ => Math.Min(size * grid.Scale, grid.CellHeight / SlidingHeight)
        };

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

    /// <summary>Converts a singer's grid cell to the anchor of the two lyric rows.</summary>
    (double X, double Y) PanelCenter(VoiceGrid grid, int index, double scale, double height)
    {
        double middle = height / 2;

        if (parts.Length <= 2)
        {
            // Let enlarged rows grow upward, keeping the slide clear of the song title.
            double margin = scale <= 1 ? BottomMargin * scale : BottomMargin + SlidingHeight * (scale - 1);
            double baseline = height - margin;

            if (parts.Length == 1 && settings.Centered)
                baseline = middle;
            else if (parts.Length == 2 && index == 0)
                baseline = Math.Min(middle, baseline - SlidingHeight * scale);

            return (Canvas.Width / 2d, baseline);
        }

        var (x, y) = grid.Offset(index, (double)Canvas.Width / grid.Columns, grid.CellHeight);

        // Place the current and preview lines on opposite sides of the center.
        return (Canvas.Width / 2d + x, middle + y - RowSpacing / 2 * scale);
    }

    /// <summary>Wraps one vocal part and records the preceding end time for row transitions.</summary>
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

    /// <summary>Applies the word wrapping preference before measuring the displayed rows.</summary>
    IEnumerable<Syllable[]> SplitPhrase(Syllable[] notes)
    {
        if (!settings.Wrap)
            return [notes];

        var currentSize = text.Measure(notes, Current);
        var previewSize = text.Measure(notes, Preview);
        var widths = currentSize.Zip(previewSize, (a, b) => Math.Max(a.Width, b.Width)).ToArray();

        return Wrap.Rows(notes, widths, width * UsableWidth);
    }

    /// <summary>Computes syllable centers and the scale needed to fit the row within its panel.</summary>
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
