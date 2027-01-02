using System.Globalization;

namespace Karaokous;

/// <summary>
/// Measures phrases once and fits each singer’s active lines and previews in one cell.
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
    // Keep the usual gap beneath a two-line lyric block for the song caption.
    const double CaptionSpace = BottomMargin - 1.5 * RowSpacing;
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
    public const double PreviewFadeDistance = 16;
    // Maximum offset of an entering preview from its cell's anchor, before scaling.
    public double PreviewLimit { get; private set; } = double.PositiveInfinity;
    public double Spacing => RowSpacing * options.Spacing / 100;
    public bool Bottom => parts.Length == 1 && !center && !settings.Centered;
    double HalfLine => Math.Max(RowSpacing, Current.Size * options.Zoom / 100d + 2 * Current.Border) / 2;

    // A fixed slot reserves its readings and romanization from the first preview.
    public double FixedPitch(int voice) => Spacing + (hasReadings[voice] ? ReadingHeight : 0) + ExtraHeight;
    double SubtitleSpace => ExtraHeight * (options.Upcoming + 1);
    double BlockHeight(double readingHeight) => (Spacing + readingHeight) * (options.Upcoming + 2) + SubtitleSpace;

    internal sealed record SingerLabel((string Text, double Center)[] Marks, Style Style, double Width, double Left = 0);

    /// <summary>Horizontal syllable centers, fitted scale and half-width for one text style.</summary>
    internal record Shape(double[] Centers, double Scale, double HalfWidth)
    {
        public SingerLabel? Label { get; init; }
        public LyricStyles.Ink[] Inks { get; init; } = [];
        public double[][] Readings { get; init; } = [];
    }

    /// <summary>A timed line with separate metrics for the current and upcoming styles.</summary>
    internal record Row(Syllable[] Notes, Shape Current, Shape Preview)
    {
        public bool Everyone { get; init; }
        public Syllable[] Romanization { get; init; } = [];
        public Shape? RomanShape { get; init; }
        public double RomanHeight { get; init; }
        public double RomanOffset => RomanHeight == 0 ? 0 : (RowSpacing + RomanHeight) / 2;
        public double ReadingHeight { get; init; }
        public double Start => Notes[0].Start;
        public double End => Notes[^1].End;

        public double PreviousEnd { get; set; }
        public double CurrentFrom => Math.Min(PreviousEnd, Start);
        public double PreviewFrom { get; set; } = double.NegativeInfinity;
        public double VisibleFrom(double previewSeconds) => Math.Max(PreviewFrom, Start - previewSeconds);
        public int Slot { get; set; }
        public int ExtraRows { get; set; }
        public double PreviousSlotEnd { get; set; } = double.NegativeInfinity;
        public double NextSlotStart { get; set; } = double.PositiveInfinity;
    }

    /// <summary>One sequence in singing order, including any overlapping and wrapped lines.</summary>
    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale, double Width, double Pitch);

    readonly Panel[] panels = new Panel[parts.Length];
    (int Extra, int Total)? rowLimits;
    (int Extra, int Total) RowLimits => rowLimits ??= MeasureRowLimits();

    // Lines start in order but can end out of order. An echo finishing during
    // a hold frees a row for the next preview, even while the hold continues.
    sealed class ActiveLines
    {
        readonly PriorityQueue<double, double> ends = new();
        public double LastFinished { get; private set; } = double.NegativeInfinity;
        public double LastEnd { get; private set; } = double.NegativeInfinity;
        public int Peak { get; private set; } = 1;
        public int Count => ends.Count;

        public void FinishThrough(double time)
        {
            while (ends.TryPeek(out double previous, out _) && previous <= time)
                LastFinished = ends.Dequeue();
        }

        public void Add(double start, double end)
        {
            FinishThrough(start);
            ends.Enqueue(end, end);
            LastEnd = Math.Max(LastEnd, end);
            Peak = Math.Max(Peak, ends.Count);
        }
    }

    // Size the grid before wrapping. Wrapping a phrase never creates another voice.
    (int Extra, int Total) MeasureRowLimits()
    {
        int extra = 0, total = 0;
        foreach (var part in parts)
        {
            var active = new ActiveLines();
            int rows = 0;
            foreach (var phrase in part.Lines)
            {
                var notes = options.Main(phrase);
                active.Add(notes[0].Start, notes[^1].End);
                rows += settings.Wrap ? notes.Length : 1;
            }
            extra = Math.Max(extra, active.Peak - 1);
            total = Math.Max(total, rows);
        }
        return (extra, total);
    }

    // The final preview can enter as the others move up. Only its travel
    // is optional. Active lines, readings and their previews must always fit.
    readonly record struct Bounds(double Above, double Below, double Travel)
    {
        public double MinimumBelow => Below + Math.Min(Travel, PreviewFadeDistance);
        public double FullBelow => Below + Travel;
    }

    Bounds Extents()
    {
        // When several lines end together, each leaves a gap until the rows
        // below it have slid up. Keep those rows clear of the next singer.
        var (extra, total) = RowLimits;
        bool slide = options.Transition == LineTransition.Slide;
        int steps = Math.Min(options.Upcoming + extra + (slide ? extra : 0), Math.Max(0, total - 1));
        double pitch = Spacing + ReadingHeight + ExtraHeight;
        double travel = slide && options.Upcoming > 0 && total > steps + 1 ? pitch : 0;
        double above = ReadingHeight + HalfLine;
        double below = pitch * steps + ExtraHeight + HalfLine;
        return new(above, below, travel);
    }

    double FitHeight(double cellHeight, double pixelScale, double above, double below)
    {
        MaxLift = settings.LyricJump == LyricJumpMode.Off ? 0
            : Math.Min(settings.LyricJumpHeight / pixelScale, cellHeight / 4);
        return (cellHeight - MaxLift) / (above + below);
    }

    (double Scale, double Below) FitCells(VoiceGrid grid, double pixelScale, Bounds bounds)
    {
        double requested = settings.LyricSize / 100d * grid.WidthScale;
        double fit = FitHeight(grid.CellHeight, pixelScale, bounds.Above, bounds.MinimumBelow);
        double scale = Math.Min(requested, fit);
        double available = (grid.CellHeight - MaxLift) / scale - bounds.Above;
        // Keep the anchors and size constant throughout the passage. When
        // space is tight, fade in the entering preview inside its own cell.
        if (bounds.Travel > 0 && available < bounds.FullBelow)
            PreviewLimit = available - HalfLine - ExtraHeight;
        return (scale, Math.Min(bounds.FullBelow, available));
    }

    /// <summary>
    /// Reuses measured rows until the viewport or lyric size changes the available width.
    /// </summary>
    /// <param name="height">Available height in the stage's logical coordinate system.</param>
    /// <param name="pixelScale">Pixels per logical unit, for the jump height.</param>
    public ReadOnlySpan<Panel> Panels(double height, double pixelScale = 1)
    {
        PreviewLimit = double.PositiveInfinity;
        if (arrangement?.Combined == true && parts.Length > 1)
            return CombinedPanels(height, pixelScale);

        int count = parts.Length;
        var grid = VoiceGrid.Fit(count, height);
        double size = settings.LyricSize / 100d;
        if (Bottom)
            return BottomPanel(height, pixelScale, grid.CellHeight, size);

        double tallest = BlockHeight(ReadingHeight);
        double fullHeight = tallest + ReadingHeight + 20;
        double scale, above = 0, below = 0;
        bool crowded = tallest > SlidingHeight && size * fullHeight > grid.CellHeight;
        if (count > 1 && (secondary || RowLimits.Extra > 0 || crowded))
        {
            var bounds = Extents();
            above = bounds.Above;
            (scale, below) = FitCells(grid, pixelScale, bounds);
        }
        else if (count == 1)
        {
            // A centered line needs room for two rows and half a glyph below it.
            scale = Math.Min(size, height / (5 * RowSpacing));
            if (crowded)
                scale = Math.Min(scale, grid.CellHeight / fullHeight);
            if (RowLimits.Extra > 0 || secondary && options.Transition == LineTransition.Slide)
            {
                var bounds = Extents();
                above = bounds.Above;
                below = bounds.FullBelow;
                scale = Math.Min(scale, FitHeight(grid.CellHeight, pixelScale, above, below));
            }
        }
        else if (count == 2)
            scale = size * Math.Clamp(height / 2 / (VoiceGrid.PairHeight + BottomMargin), .05, 1);
        else
            scale = Math.Min(size * grid.Scale, grid.CellHeight / SlidingHeight);

        double available = Canvas.Width * (grid.Columns == 1 ? 1 : ColumnWidthFraction) / grid.Columns / scale;

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale, height, tallest);
            if (above > 0)
            {
                // Stay inside the cell even with large text or a short viewport.
                double top = (height - grid.Rows * grid.CellHeight) / 2 + i / grid.Columns * grid.CellHeight;
                double bottom = top + grid.CellHeight - below * scale;
                y = Math.Clamp(y, Math.Min(bottom, top + above * scale + MaxLift), bottom);
            }
            SetPanel(i, x, y, scale, available);
        }

        return panels;
    }

    ReadOnlySpan<Panel> BottomPanel(double height, double pixelScale, double cellHeight, double size)
    {
        // Fit the busiest passage, but anchor only the ordinary previews.
        // Overlaps borrow space above them when they occur.
        var (extra, total) = RowLimits;
        int steps = Math.Min(options.Upcoming, Math.Max(0, total - 1)) + extra;
        double below = HalfLine + ExtraHeight + steps * FixedPitch(0);
        double scale = Math.Min(size, FitHeight(cellHeight, pixelScale, ReadingHeight + HalfLine, below));
        double width = Canvas.Width * UsableWidth / scale;
        var rows = RowsFor(0, width);
        int previews = Math.Min(options.Upcoming, Math.Max(0, rows.Length - 1));
        double pitch = FixedPitch(0) * scale;
        double y = height - CaptionSpace - (HalfLine + ExtraHeight) * scale - previews * pitch;
        panels[0] = new Panel(rows, Canvas.Width / 2d, y, scale, width, pitch);
        return panels;
    }

    ReadOnlySpan<Panel> CombinedPanels(double height, double pixelScale)
    {
        var bounds = Extents();
        var grid = VoiceGrid.Combined(parts.Length, height, bounds.Above + bounds.MinimumBelow);
        var (scale, below) = FitCells(grid, pixelScale, bounds);

        // Keep the main line at mid-screen when possible. Move the outer rows
        // closer before shifting the whole grid to fit a tall preview.
        int pairs = grid.Rows / 2;
        double halfHeight = grid.Rows * grid.CellHeight / 2;
        double top = bounds.Above * scale + MaxLift;
        double bottom = below * scale;
        int aboveLead = grid.Rows == 2 ? 0 : pairs;
        double centeredPitch = (halfHeight - (aboveLead == 0 ? bottom : Math.Max(top, bottom))) / pairs;
        double pitch = Math.Clamp(centeredPitch, Math.Min(top + bottom, grid.CellHeight), grid.CellHeight);
        double first = height / 2 - halfHeight + aboveLead * pitch + top;
        double last = height / 2 + halfHeight - pairs * pitch - bottom;
        double baseline = Math.Clamp(height / 2, Math.Min(first, last), last);

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = grid.CombinedOffset(i, pitch);
            double width = i == 0 || grid.Columns == 1 ? Canvas.Width : Canvas.Width * ColumnWidthFraction / grid.Columns;
            SetPanel(i, Canvas.Width / 2d + x, baseline + y, scale, width / scale);
        }
        return panels;
    }

    Row[] RowsFor(int index, double width) =>
        panels[index].Width == width ? panels[index].Rows : Arrange(parts[index].Lines, width);

    void SetPanel(int index, double x, double y, double scale, double available)
    {
        double width = available * UsableWidth;
        panels[index] = new Panel(RowsFor(index, width), x, y, scale, width, FixedPitch(index) * scale);
    }

    /// <summary>Converts a singer's grid cell to the anchor of its main lyric row.</summary>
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

            if (grid.Count == 1)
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

    /// <summary>Wraps a sequence of phrases and records the preceding end time for row transitions.</summary>
    Row[] Arrange(Phrase[] phrases, double width)
    {
        var result = new List<Row>();

        foreach (var phrase in phrases)
        {
            var notes = LyricText.ForDisplay(options.Main(phrase));
            var roman = secondary ? LyricText.ForDisplay(phrase.Romanization) : [];

            var current = Metrics(notes, Current, phrase);
            var preview = Metrics(notes, Preview, phrase);
            var currentLabel = LabelFor(phrase, Current);
            var previewLabel = LabelFor(phrase, Preview);
            IEnumerable<Syllable[]> lines = [notes];
            if (settings.Wrap)
            {
                var widths = current.Bounds.Zip(preview.Bounds, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
                double labelWidth = Math.Max(currentLabel?.Width ?? 0, previewLabel?.Width ?? 0);
                lines = Wrap.Rows(notes, widths, Math.Max(1, width - labelWidth));
            }

            int consumed = 0, firstRoman = 0;
            foreach (var line in lines)
            {
                // A wrap may cut a word in the other script. Assign each cue once by onset.
                consumed += line.Length;
                int next = firstRoman;
                while (next < roman.Length && (consumed == notes.Length || roman[next].Start < notes[consumed].Start - .001))
                    next++;
                var below = roman[firstRoman..next];
                firstRoman = next;
                Shape Measure(Style style, Measurements full, SingerLabel? label) =>
                    Fit(line == notes ? full : Metrics(line, style, phrase), width, label);
                var row = new Row(line, Measure(Current, current, currentLabel), Measure(Preview, preview, previewLabel))
                {
                    Everyone = arrangement?.Everyone(phrase) == true,
                    Romanization = below,
                    RomanShape = below.Length == 0 ? null : Fit(Metrics(below, Preview, phrase), width / RomanizationScale, null),
                    RomanHeight = below.Length == 0 ? 0 : ExtraHeight,
                    ReadingHeight = line.Any(n => n.Reading.Length > 0) ? ReadingHeight : 0
                };
                result.Add(row);
            }
        }

        // An interjection may start between two wrapped pieces of the same phrase.
        var rows = result.OrderBy(row => row.Start).ToArray();
        Schedule(rows);
        return rows;
    }

    // Give each entrance its normal look-ahead. For lines sung together, open
    // their previews together too, so a quick response doesn't conceal the next one.
    void Schedule(Row[] rows)
    {
        int upcoming = options.Upcoming;
        var active = new ActiveLines();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            row.PreviousEnd = active.LastEnd;
            active.Add(row.Start, row.End);
            if (upcoming == 0)
                row.PreviewFrom = row.CurrentFrom;
            else if (i + upcoming < rows.Length)
                rows[i + upcoming].PreviewFrom = active.LastFinished;
        }
        bool overlaps = parts.Length == 1 && active.Peak > 1;
        if (options.Transition == LineTransition.Slide)
        {
            if (overlaps)
                ReserveSlideRows(rows);
        }
        else
        {
            AssignSlots(rows, upcoming + 1, options.PreviewSeconds);
            if (overlaps && upcoming == 0)
                ReserveFixedRows(rows);
        }
    }

    // Without previews each overlapping group starts in slot zero. Keep the
    // entire group in singing order until its last line ends.
    static void ReserveFixedRows(Row[] rows)
    {
        for (int first = 0, next; first < rows.Length; first = next)
        {
            int lastSlot = 0;
            next = first + 1;
            while (next < rows.Length && rows[next].Start < rows[next].PreviousEnd)
                lastSlot = Math.Max(lastSlot, rows[next++].Slot);
            for (int i = first; i < next; i++)
                rows[i].ExtraRows = lastSlot;
        }
    }

    // Reserve room only while this line leads. Repeated short echoes under
    // one hold reuse the same row, even when they end out of order.
    static void ReserveSlideRows(Row[] rows)
    {
        var active = new ActiveLines();
        int index = 0;
        foreach (var lead in rows)
        {
            if (lead.End <= lead.PreviousEnd)
                continue;
            active.FinishThrough(lead.PreviousEnd);
            int peak = active.Count;
            while (index < rows.Length && rows[index].Start < lead.End)
            {
                var row = rows[index++];
                active.Add(row.Start, row.End);
                peak = Math.Max(peak, active.Count);
            }
            lead.ExtraRows = Math.Max(0, peak - 1);
        }
    }

    // Rotate through the normal positions first. Borrow an extra slot only
    // while all of them are occupied, without moving any visible preview.
    static void AssignSlots(Row[] rows, int rotation, double previewSeconds)
    {
        int cursor = 0;
        var slots = new List<Row?>(new Row?[rotation]);
        foreach (var row in rows)
        {
            double enter = row.VisibleFrom(previewSeconds);
            int slot = cursor;
            for (int j = 0; j < rotation && slots[slot]?.End > enter; j++)
                slot = (slot + 1) % rotation;
            if (slots[slot]?.End > enter)
            {
                slot = rotation;
                while (slot < slots.Count && slots[slot]?.End > enter)
                    slot++;
                if (slot == slots.Count)
                    slots.Add(null);
            }
            else
                cursor = (slot + 1) % rotation;

            if (slots[slot] is { } previous)
            {
                row.PreviousSlotEnd = previous.End;
                previous.NextSlotStart = row.Start;
            }
            row.Slot = slot;
            slots[slot] = row;
        }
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

    // Reserve room on every wrapped row without changing the syllables or their onsets.
    SingerLabel? LabelFor(Phrase phrase, Style style)
    {
        if (arrangement?.Symbols(phrase) is not { } symbols)
            return null;
        if (arrangement.Accent(phrase) is { } color)
            style = style with { Fill = color };

        // Center each mark independently, keeping emoji sequences and variation selectors intact.
        var elements = StringInfo.GetTextElementEnumerator(symbols);
        var pieces = new List<Syllable>();
        while (elements.MoveNext())
            pieces.Add(new(0, 0, elements.GetTextElement()));
        pieces.Add(new(0, 0, " "));
        var bounds = text.Measure([.. pieces], style);
        var marks = pieces.Select((piece, i) => (piece.Text, Center: bounds[i].X + bounds[i].Width / 2))
            .Where(mark => !string.IsNullOrWhiteSpace(mark.Text)).ToArray();
        return new(marks, style, bounds[^1].X + bounds[^1].Width);
    }

    Shape Fit(Measurements measured, double width, SingerLabel? label)
    {
        var metrics = measured.Bounds;
        double prefix = label?.Width ?? 0;
        double middle = (prefix + metrics.Max(note => note.X + note.Width)) / 2;
        var centers = metrics.Select(note => prefix + note.X + note.Width / 2 - middle).ToArray();
        double zoom = options.Zoom / 100d;
        double edge = metrics.Select((note, i) => Math.Abs(centers[i]) + zoom / 2 * note.Width).Max();
        if (label != null)
        {
            edge = Math.Max(edge, middle);
            label = label with { Left = -middle };
        }
        double scale = Math.Min(1, width / 2 / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale) { Inks = measured.Inks, Readings = measured.Readings, Label = label };
    }
}
