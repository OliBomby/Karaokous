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
    public Style Preview { get => field ??= PreviewStyle(); }

    // Some themes use a larger preview font. A stationary line may change
    // color as its turn arrives, but its glyphs must keep their positions.
    Style PreviewStyle()
    {
        var preview = styles.Theme(true);
        return options.Transition == LineTransition.Slide ? preview : Current with { Fill = preview.Fill };
    }

    readonly bool[] hasReadings = parts.Select(p => settings.Lyrics.Furigana &&
        settings.Lyrics.Primary != PrimaryText.Reading &&
        p.Lines.Any(l => settings.Lyrics.Main(l).Any(n => n.Reading.Length > 0))).ToArray();
    readonly bool secondary = settings.Lyrics.RomanizationBelow && settings.Lyrics.Primary != PrimaryText.Romanization &&
        parts.Any(p => p.Lines.Any(l => l.Romanization.Length > 0));
    public const double RomanizationScale = .65;

    public double ReadingHeight => hasReadings.Contains(true)
        ? Current.Size * (options.ReadingSize / 100d + .12) : 0;
    public double ExtraHeight => secondary ? Current.Size * (RomanizationScale + .18) : 0;
    public double MaxLift { get; private set; } = double.PositiveInfinity;
    public double Spacing => RowSpacing * options.Spacing / 100;

    // A fixed slot reserves its readings and romanization from the first preview.
    public double FixedPitch(int voice) => Spacing + (hasReadings[voice] ? ReadingHeight : 0) + ExtraHeight;
    double SubtitleSpace => ExtraHeight * (options.Transition == LineTransition.Slide ? 1 : options.Upcoming + 1);
    double BlockHeight(double readingHeight) => (Spacing + readingHeight) * (options.Upcoming + 2) + SubtitleSpace;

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

    /// <summary>Wrapped rows and the position, scale and available text width for one cell.</summary>
    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale, double Width);

    readonly Panel[] panels = new Panel[parts.Length];

    /// <summary>
    /// Reuses measured rows until the viewport or lyric size changes the available width.
    /// </summary>
    /// <param name="height">Available height in the stage's logical coordinate system.</param>
    /// <param name="pixelScale">Pixels per logical unit, for the jump height.</param>
    public ReadOnlySpan<Panel> Panels(double height, double pixelScale = 1)
    {
        if (arrangement?.Combined == true && parts.Length > 1)
            return CombinedPanels(height, pixelScale);

        int count = parts.Length;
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

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale, height, tallest);
            SetPanel(i, x, y, scale, available);
        }

        return panels;
    }

    ReadOnlySpan<Panel> CombinedPanels(double height, double pixelScale)
    {
        // Reserve the entire moving block, even when previews are temporarily
        // empty. A singer's entrance must never push a held line out of its cell.
        int slide = options.Transition == LineTransition.Slide && options.Upcoming > 0 ? 1 : 0;
        double halfLine = Math.Max(RowSpacing, Current.Size * options.Zoom / 100d + 2 * Current.Border) / 2;
        double above = ReadingHeight + halfLine;
        double below = (Spacing + ReadingHeight) * (options.Upcoming + slide) + SubtitleSpace + halfLine;
        var grid = VoiceGrid.Combined(parts.Length, height, above + below);
        MaxLift = settings.LyricJump == LyricJumpMode.Off ? 0
            : Math.Min(settings.LyricJumpHeight / pixelScale, grid.CellHeight / 4);
        double scale = Math.Min(settings.LyricSize / 100d * grid.Scale, (grid.CellHeight - MaxLift) / (above + below));

        // Keep the main line at mid-screen when possible. Move the outer rows
        // closer before shifting the whole grid to fit a tall preview.
        int pairs = grid.Rows / 2;
        double halfHeight = grid.Rows * grid.CellHeight / 2;
        double top = above * scale + MaxLift;
        double bottom = below * scale;
        double centeredPitch = (halfHeight - Math.Max(top, bottom)) / pairs;
        double pitch = Math.Clamp(centeredPitch, Math.Min(top + bottom, grid.CellHeight), grid.CellHeight);
        double margin = halfHeight - pairs * pitch;
        double baseline = height / 2 + Math.Max(0, top - margin) - Math.Max(0, bottom - margin);

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = grid.CombinedOffset(i, pitch);
            double width = i == 0 || grid.Columns == 1 ? Canvas.Width : Canvas.Width * ColumnWidthFraction / grid.Columns;
            SetPanel(i, Canvas.Width / 2d + x, baseline + y, scale, width / scale);
        }
        return panels;
    }

    void SetPanel(int index, double x, double y, double scale, double available)
    {
        double width = available * UsableWidth;
        var rows = panels[index].Width == width ? panels[index].Rows : Arrange(parts[index], width);
        panels[index] = new Panel(rows, x, y, scale, width);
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
        double span = (Spacing + reading) * options.Upcoming + SubtitleSpace - reading;
        return (Canvas.Width / 2d + x, middle + y - span / 2 * scale);
    }

    /// <summary>Wraps one vocal part and records the preceding end time for row transitions.</summary>
    Row[] Arrange(Part part, double width)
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
                lines = Wrap.Rows(notes, widths, width);
            }

            foreach (var line in lines)
            {
                Shape Measure(Style style, Measurements full) =>
                    Fit(line == notes ? full : Metrics(line, style, phrase), width);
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

        return result.ToArray();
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

    Shape Fit(Measurements measured, double width)
    {
        var metrics = measured.Bounds;
        double middle = metrics.Max(note => note.X + note.Width) / 2;
        var centers = metrics.Select(note => note.X + note.Width / 2 - middle).ToArray();
        double zoom = options.Zoom / 100d;
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + zoom / 2 * note.Width).Max();
        double scale = Math.Min(1, width / 2 / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale) { Inks = measured.Inks, Readings = measured.Readings };
    }
}
