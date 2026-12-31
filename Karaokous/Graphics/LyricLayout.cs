namespace Karaokous;

/// <summary>
/// Measures phrases once and places one pair of lyric rows per singer as the viewport
/// changes.
/// </summary>
internal sealed class LyricLayout(TextPainter text, Part[] parts, Settings settings,
    VocalArrangement? arrangement = null, bool center = false)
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

    readonly LyricStyles styles = new(text, settings.Lyrics);
    readonly LyricPreferences options = settings.Lyrics;
    public Style Current { get => field ??= styles.Theme(false); }
    public Style Preview { get => field ??= styles.Theme(true); }

    readonly bool[] hasReadings = parts.Select(p => settings.Lyrics.Furigana &&
        settings.Lyrics.Primary != PrimaryText.Reading &&
        p.Lines.Any(l => settings.Lyrics.Main(l).Any(n => n.Reading.Length > 0))).ToArray();
    readonly bool secondary = settings.Lyrics.RomanizationBelow && settings.Lyrics.Primary != PrimaryText.Romanization &&
        parts.Any(p => p.Lines.Any(l => l.Romanization.Length > 0));
    public const double RomanizationScale = .65;

    public double ReadingHeight => hasReadings.Contains(true)
        ? Current.Size * (options.ReadingSize / 100d + .12) : 0;
    public double ExtraHeight => secondary ? Current.Size * (RomanizationScale + .18) : 0;
    public double Spacing => RowSpacing * options.Spacing / 100;

    // Reserve room for the tallest slide, but only add space above lines that show readings.
    double BlockHeight(double readingHeight) => (Spacing + readingHeight) * (options.Upcoming + 2) + ExtraHeight;

    /// <summary>Horizontal syllable centers, fitted scale and half-width for one text style.</summary>
    internal record Shape(double[] Centers, double Scale, double HalfWidth)
    {
        public LyricStyles.Ink[] Inks { get; init; } = [];
        public double[][] Readings { get; init; } = [];
    }

    /// <summary>A timed line with separate metrics for the current and upcoming styles.</summary>
    internal record Row(Syllable[] Notes, Shape Current, Shape Preview, double PreviousEnd)
    {
        public bool Everyone { get; init; }
        public string Subtitle { get; init; } = "";
        public double ReadingHeight { get; init; }
        public double Start => Notes[0].Start;
        public double End => Notes[^1].End;
    }

    Row[][] rows = [];
    double width;
    public double Width => width * UsableWidth;

    /// <summary>Wrapped rows and the position and scale assigned to one singer.</summary>
    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale);

    readonly Panel[] panels = new Panel[parts.Length];

    /// <summary>
    /// Reuses measured rows until the viewport or lyric size changes the available width.
    /// </summary>
    /// <param name="height">Available height in the stage's logical coordinate system.</param>
    public ReadOnlySpan<Panel> Panels(double height)
    {
        // Combined streams stack at a single full-width anchor. The current cues
        // determine the height of that stack, even if a song has backing parts.
        int count = arrangement?.Combined == true ? 1 : parts.Length;
        var grid = VoiceGrid.Fit(count, height);

        double size = settings.LyricSize / 100d;
        double scale = count switch
        {
            // A centered line needs room for two rows and half a glyph below it.
            1 => Math.Min(size, height / ((center || settings.Centered) ? 5 * RowSpacing : SlidingHeight)),
            2 => size * Math.Clamp(height / 2 / (VoiceGrid.PairHeight + BottomMargin), .05, 1),
            _ => Math.Min(size * grid.Scale, grid.CellHeight / SlidingHeight)
        };

        double tallest = BlockHeight(ReadingHeight);
        if (tallest > SlidingHeight)
            scale = Math.Min(scale, grid.CellHeight / (tallest + ReadingHeight + 20));

        double available = Canvas.Width * (grid.Columns == 1 ? 1 : ColumnWidthFraction) / grid.Columns / scale;

        if (width != available)
        {
            width = available;
            rows = parts.Select(Arrange).ToArray();
        }

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale, height, tallest);
            panels[i] = new Panel(rows[i], x, y, scale);
        }

        return panels;
    }

    /// <summary>Converts a singer's grid cell to the anchor of the two lyric rows.</summary>
    (double X, double Y) PanelCenter(VoiceGrid grid, int index, double scale, double height, double tallest)
    {
        double middle = height / 2;
        double reading = grid.Count == 1 || hasReadings[index] ? ReadingHeight : 0;
        double block = BlockHeight(reading);

        if (grid.Count <= 2)
        {
            // Let enlarged rows grow upward, keeping the slide clear of the song title.
            double margin = scale <= 1 ? BottomMargin * scale : BottomMargin + SlidingHeight * (scale - 1);
            double baseline = height - margin - Math.Max(0, block - SlidingHeight) * scale;

            if (grid.Count == 1 && (center || settings.Centered))
                baseline = Math.Min(baseline, middle);
            else if (grid.Count == 2 && index == 0)
                baseline = Math.Min(middle, baseline - Math.Max(SlidingHeight, tallest) * scale);

            return (Canvas.Width / 2d, baseline);
        }

        var (x, y) = grid.Offset(index, (double)Canvas.Width / grid.Columns, grid.CellHeight);

        // Place the current and preview lines on opposite sides of the center.
        double span = (Spacing + reading) * options.Upcoming + ExtraHeight - reading;
        return (Canvas.Width / 2d + x, middle + y - span / 2 * scale);
    }

    /// <summary>Wraps one vocal part and records the preceding end time for row transitions.</summary>
    Row[] Arrange(Part part)
    {
        var result = new List<Row>();
        double previousEnd = 0;

        foreach (var phrase in part.Lines)
        {
            var notes = LyricText.ForDisplay(options.Main(phrase));
            string subtitle = secondary ? string.Concat(phrase.Romanization.Select(n => n.Text)) : "";

            var current = Metrics(notes, Current, phrase);
            var preview = Metrics(notes, Preview, phrase);
            IEnumerable<Syllable[]> lines = [notes];
            if (settings.Wrap)
            {
                var widths = current.Bounds.Zip(preview.Bounds, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
                lines = Wrap.Rows(notes, widths, width * UsableWidth);
            }

            foreach (var line in lines)
            {
                Shape Measure(Style style, Measurements full) =>
                    Fit(line == notes ? full : Metrics(line, style, phrase));
                var row = new Row(line, Measure(Current, current), Measure(Preview, preview), previousEnd)
                {
                    Everyone = arrangement?.Everyone(phrase) == true,
                    Subtitle = subtitle,
                    ReadingHeight = line.Any(n => n.Reading.Length > 0) ? ReadingHeight : 0
                };
                result.Add(row);
                previousEnd = row.End;
            }
        }

        // A singer can start during a wrapped line from another singer.
        return arrangement?.Combined == true ? result.OrderBy(row => row.Start).ToArray() : result.ToArray();
    }

    sealed record Measurements((double X, double Width)[] Bounds, LyricStyles.Ink[] Inks, double[][] Readings);

    // Keep a wide reading glued to its base even when a phrase wraps between two kanji.
    Measurements Metrics(Syllable[] notes, Style style, Phrase phrase)
    {
        var accent = arrangement?.Accent(phrase);
        bool preview = ReferenceEquals(style, Preview);
        bool combined = arrangement?.Combined == true;
        var inks = notes.Select(n => styles.Resolve(accent, combined, n, style, preview)).ToArray();
        var bounds = text.Measure(notes, style);
        var readings = new double[notes.Length][];
        double shift = 0;
        for (int i = 0; i < notes.Length; i++)
        {
            var font = inks[i].Normal;
            double advance = bounds[i].Width;
            if (font.Weight != style.Weight)
                advance = text.Measure([notes[i]], font)[0].Width;

            var reading = notes[i].Reading;
            if (reading.Length > 0 && ReadingHeight > 0)
            {
                var kana = text.Measure(reading, font);
                double span = kana.Max(k => k.X + k.Width);
                readings[i] = kana.Select(k => k.X + k.Width / 2 - span / 2).ToArray();
                advance = Math.Max(advance, span * options.ReadingSize / 100 + 3);
            }

            double x = bounds[i].X + shift;
            shift += advance - bounds[i].Width;
            bounds[i] = (x, advance);
        }
        return new(bounds, inks, readings);
    }

    Shape Fit(Measurements measured)
    {
        var metrics = measured.Bounds;
        double middle = metrics.Max(note => note.X + note.Width) / 2;
        var centers = metrics.Select(note => note.X + note.Width / 2 - middle).ToArray();
        double zoom = options.Zoom / 100d;
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + zoom / 2 * note.Width).Max();
        double scale = Math.Min(1, UsableWidth / 2 * width / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale) { Inks = measured.Inks, Readings = measured.Readings };
    }
}
