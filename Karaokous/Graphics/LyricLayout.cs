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

    readonly LyricStyles styles = new(text, settings.Lyrics);
    readonly LyricPreferences options = settings.Lyrics;
    public Style Current { get => field ??= styles.Theme(false); }
    public Style Preview { get => field ??= styles.Theme(true); }

    readonly bool[] hasReadings = parts.Select(p => settings.Lyrics.Furigana &&
        settings.Lyrics.Primary != PrimaryText.Reading &&
        p.Lines.Any(l => settings.Lyrics.Main(l).Any(n => n.Reading.Length > 0))).ToArray();
    readonly bool secondary = settings.Lyrics.Secondary != SecondaryText.Off && parts.Any(p =>
        p.Lines.Any(l => settings.Lyrics.Alternative(l, settings.Lyrics.Secondary == SecondaryText.Romanization) != null));

    public double ReadingHeight => hasReadings.Contains(true)
        ? Current.Size * (options.ReadingSize / 100d + .12) : 0;
    public double ExtraHeight => secondary ? Current.Size * (options.SecondarySize / 100d + .18) : 0;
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
        var grid = VoiceGrid.Fit(parts.Length, height);

        double size = settings.LyricSize / 100d;
        double scale = parts.Length switch
        {
            // A centered line needs room for two rows and half a glyph below it.
            1 => Math.Min(size, height / (settings.Centered ? 5 * RowSpacing : SlidingHeight)),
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
        double reading = hasReadings[index] ? ReadingHeight : 0;
        double block = BlockHeight(reading);

        if (parts.Length <= 2)
        {
            // Let enlarged rows grow upward, keeping the slide clear of the song title.
            double margin = scale <= 1 ? BottomMargin * scale : BottomMargin + SlidingHeight * (scale - 1);
            double baseline = height - margin - Math.Max(0, block - SlidingHeight) * scale;

            if (parts.Length == 1 && settings.Centered)
                baseline = Math.Min(baseline, middle);
            else if (parts.Length == 2 && index == 0)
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
            if (notes.Any(n => n.Text.Contains('\n')))
                notes = notes.Select(n => n with { Text = n.Text.Replace('\n', ' ') }).ToArray();
            string subtitle = Subtitle(phrase);

            var current = Metrics(notes, Current, part, phrase.Shared);
            var preview = Metrics(notes, Preview, part, phrase.Shared);
            IEnumerable<Syllable[]> lines = [notes];
            if (settings.Wrap)
            {
                var widths = current.Bounds.Zip(preview.Bounds, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
                lines = Wrap.Rows(notes, widths, width * UsableWidth);
            }

            foreach (var line in lines)
            {
                Shape Measure(Style style, Measurements full) =>
                    Fit(line == notes ? full : Metrics(line, style, part, phrase.Shared), Width);
                var row = new Row(line, Measure(Current, current), Measure(Preview, preview), previousEnd)
                {
                    Subtitle = subtitle,
                    ReadingHeight = line.Any(n => n.Reading.Length > 0) ? ReadingHeight : 0
                };
                result.Add(row);
                previousEnd = row.End;
            }
        }

        return result.ToArray();
    }

    string Subtitle(Phrase phrase)
    {
        var extra = options.Secondary == SecondaryText.Off ? null :
            options.Alternative(phrase, options.Secondary == SecondaryText.Romanization);
        return extra == null || options.Primary == PrimaryText.Romanization && extra.Romanized
            ? "" : string.Concat(extra.Notes.Select(n => n.Text)).Replace('\n', ' ');
    }

    // Chart events occupy one block for their entire display window. Preserve hard
    // breaks and fit each row to the region without introducing timed wrap points.
    public Row[] ChartRows(Part part, Phrase phrase, double available, double previousEnd)
    {
        var notes = LyricText.ForDisplay(options.Main(phrase));
        var result = new List<Row>();
        foreach (var line in HardBreaks(notes))
        {
            var shape = Fit(Metrics(line, Current, part, phrase.Shared), available);
            result.Add(new Row(line, shape, shape, previousEnd)
            {
                ReadingHeight = line.Any(n => n.Reading.Length > 0) ? ReadingHeight : 0
            });
        }
        if (result.Count > 0)
            result[^1] = result[^1] with { Subtitle = Subtitle(phrase) };
        return result.ToArray();
    }

    static IEnumerable<Syllable[]> HardBreaks(Syllable[] notes)
    {
        if (!notes.Any(n => n.Text.Contains('\n')))
        {
            yield return notes;
            yield break;
        }
        var line = new List<Syllable>();
        foreach (var note in notes)
        {
            var words = note.Text.Split('\n');
            for (int i = 0; i < words.Length; i++)
            {
                if (i > 0 && line.Count > 0)
                {
                    yield return line.ToArray();
                    line.Clear();
                }
                if (words[i].Length > 0)
                    line.Add(note with { Text = words[i] });
            }
        }
        if (line.Count > 0)
            yield return line.ToArray();
    }

    sealed record Measurements((double X, double Width)[] Bounds, LyricStyles.Ink[] Inks, double[][] Readings);

    // Keep a wide reading glued to its base even when a phrase wraps between two kanji.
    Measurements Metrics(Syllable[] notes, Style style, Part part, bool shared)
    {
        var inks = notes.Select(n => styles.Resolve(part, shared, n, style)).ToArray();
        // Shape a chart line with its own typeface and space widths across
        // syllable boundaries. Only inline changes need separate measurements.
        if (inks.Length > 0 && inks[0].Normal.ChartFont)
            style = inks[0].Normal;
        var bounds = text.Measure(notes, style);
        var readings = new double[notes.Length][];
        double shift = 0;
        for (int i = 0; i < notes.Length; i++)
        {
            var font = inks[i].Normal;
            double advance = bounds[i].Width;
            if (font.Family != style.Family || font.Weight != style.Weight ||
                font.Border != style.Border || font.ChartFont != style.ChartFont)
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

    Shape Fit(Measurements measured, double available)
    {
        var metrics = measured.Bounds;
        double middle = metrics.Max(note => note.X + note.Width) / 2;
        var centers = metrics.Select(note => note.X + note.Width / 2 - middle).ToArray();
        double zoom = options.Zoom / 100d;
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + zoom / 2 * note.Width).Max();
        double scale = Math.Min(1, available / 2 / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale) { Inks = measured.Inks, Readings = measured.Readings };
    }
}
