namespace Karaokous;

/// <summary>
/// Fits the panels of one passage to the available stage height. Each panel keeps its
/// anchor throughout the passage, including during overlaps and preview transitions.
/// <see cref="LyricRows"/> measures the text once the width of each panel is known.
/// </summary>
/// <param name="text">Stage text measurer and source of theme styles.</param>
/// <param name="parts">Vocal panels in this passage, in display order.</param>
/// <param name="settings">Presentation and wrapping preferences.</param>
/// <param name="arrangement">Source of per-phrase colors and symbols, or null for plain lyrics.</param>
internal sealed class LyricLayout(TextPainter text, Part[] parts, Settings settings,
    VocalArrangement? arrangement = null)
{
    /// <summary>Default distance between lyric rows in theme units.</summary>
    public const double RowSpacing = RowSpacingFraction * Canvas.Width;

    /// <summary>Distance between default rows relative to the reference canvas width.</summary>
    public const double RowSpacingFraction = .04;

    /// <summary>Peak scale of the reference highlight before applying the zoom preference.</summary>
    public const double MaxZoom = 1.1;

    /// <summary>Size of the second script relative to the main text.</summary>
    public const double RomanizationScale = .65;

    // The preview moves up by one row as the following line comes into view.
    const double SlidingHeight = 3 * RowSpacing;
    const double BottomMargin = .094 * Canvas.Width;
    const double CaptionSpace = BottomMargin - 1.5 * RowSpacing;
    const double ColumnWidthFraction = .94;
    const double UsableWidth = .96;

    readonly LyricRows lyrics = new(text, parts, settings, arrangement);
    readonly LyricPreferences options = settings.Lyrics;
    readonly Panel[] panels = new Panel[parts.Length];

    /// <summary>Text style used for active rows.</summary>
    public Style Current => lyrics.Current;

    /// <summary>Text style used while a row is waiting for its turn.</summary>
    public Style Preview => lyrics.Preview;

    /// <summary>Maximum space reserved above a line for readings, before scaling.</summary>
    public double ReadingHeight => lyrics.ReadingHeight;

    /// <summary>Space reserved below a line for romanization, before scaling.</summary>
    public double ExtraHeight => lyrics.RomanHeight;

    /// <summary>Maximum jump in stage units after fitting the panels to the viewport.</summary>
    public double MaxLift { get; private set; } = double.PositiveInfinity;

    /// <summary>Maximum offset of an entering preview from its cell's anchor, before scaling.</summary>
    public double PreviewLimit { get; private set; } = double.PositiveInfinity;

    /// <summary>Unscaled distance between main lines without readings or romanization.</summary>
    public double Spacing => RowSpacing * options.Spacing / 100;

    /// <summary>Whether the passage is anchored above the song caption.</summary>
    public bool Bottom => parts.Length == 1 && !settings.Centered;

    /// <summary>Reserves readings and romanization from the first preview of a stationary row.</summary>
    /// <param name="voice">Zero-based panel index.</param>
    /// <returns>Unscaled distance between successive stationary rows.</returns>
    public double FixedPitch(int voice) => Spacing + lyrics.ReadingHeightFor(voice) + ExtraHeight;

    double HalfLine => Math.Max(RowSpacing, Current.Size * options.Zoom / 100d + 2 * Current.Border) / 2;
    double SubtitleSpace => ExtraHeight * (options.Upcoming + 1);

    /// <summary>Includes room for the line sliding out of view.</summary>
    /// <param name="readingHeight">Space above each line for readings.</param>
    /// <returns>Unscaled height of the lyric block.</returns>
    double BlockHeight(double readingHeight) => (Spacing + readingHeight) * (options.Upcoming + 2) + SubtitleSpace;

    /// <summary>Individual singer marks and the space they occupy before the first syllable.</summary>
    /// <param name="Marks">Text elements with centers relative to the label's left edge.</param>
    /// <param name="Style">Style of the marks.</param>
    /// <param name="Width">Total advance including the gap before the words.</param>
    /// <param name="Left">Left edge relative to the centered line.</param>
    internal sealed record SingerLabel((string Text, double Center)[] Marks, Style Style, double Width, double Left = 0);

    /// <summary>Horizontal syllable centers, fitted scale and half-width for one text style.</summary>
    /// <param name="Centers">Horizontal centers relative to the row anchor.</param>
    /// <param name="Scale">Shrink factor needed to fit the row.</param>
    /// <param name="HalfWidth">Scaled distance from the center to the furthest edge.</param>
    internal record Shape(double[] Centers, double Scale, double HalfWidth)
    {
        /// <summary>Singer marks before this row, if any.</summary>
        public SingerLabel? Label { get; init; }

        /// <summary>Normal and highlighted styles indexed by syllable.</summary>
        public LyricStyles.Ink[] Inks { get; init; } = [];

        /// <summary>Offsets from each syllable's center, with null entries for syllables without readings.</summary>
        public double[][] Readings { get; init; } = [];
    }

    /// <summary>A timed line with separate metrics for the current and upcoming styles.</summary>
    /// <param name="Notes">Main syllables after wrapping.</param>
    /// <param name="Current">Metrics while singing.</param>
    /// <param name="Preview">Metrics before the line becomes current.</param>
    internal sealed record Row(Syllable[] Notes, Shape Current, Shape Preview) : LyricTimeline.Cue(Notes[0].Start, Notes[^1].End)
    {
        /// <summary>Second-script cues whose onsets belong to this wrapped row.</summary>
        public Syllable[] Romanization { get; init; } = [];

        /// <summary>Metrics for the second script, or null when it is hidden.</summary>
        public Shape? RomanShape { get; init; }

        /// <summary>Unscaled distance from the main row to the center of the second script.</summary>
        public double RomanOffset => RomanHeight == 0 ? 0 : (RowSpacing + RomanHeight) / 2;
    }

    /// <summary>One sequence in singing order, including any overlapping and wrapped lines.</summary>
    /// <param name="Rows">Scheduled rows in onset order.</param>
    /// <param name="X">Horizontal anchor in stage units.</param>
    /// <param name="Y">Vertical anchor in stage units.</param>
    /// <param name="Scale">Scale applied to the entire panel.</param>
    /// <param name="Width">Unscaled width used to cache wrapped rows.</param>
    /// <param name="Pitch">Distance between fixed rows in stage units.</param>
    public readonly record struct Panel(Row[] Rows, double X, double Y, double Scale, double Width, double Pitch);

    (int Extra, int Total)? rowLimits;
    (int Extra, int Total) RowLimits => rowLimits ??= MeasureRowLimits();

    /// <summary>Counts overlapping lines and the upper bound on row count before wrapping.</summary>
    /// <returns>Maximum extra simultaneous lines and maximum possible rows in any one panel.</returns>
    (int Extra, int Total) MeasureRowLimits()
    {
        int extra = 0, total = 0;

        foreach (var part in parts)
        {
            var active = new LyricTimeline.ActiveLines();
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

    /// <summary>Required space around a panel anchor and optional travel for an entering preview.</summary>
    /// <param name="Above">Required height above the main line.</param>
    /// <param name="Below">Required height below the main line.</param>
    /// <param name="Travel">Additional space for a sliding preview.</param>
    readonly record struct Bounds(double Above, double Below, double Travel)
    {
        /// <summary>Lower extent with only enough travel to fade the preview in.</summary>
        public double MinimumBelow => Below + Math.Min(Travel, LyricTimeline.PreviewFadeDistance);

        /// <summary>Lower extent including the entire slide.</summary>
        public double FullBelow => Below + Travel;
    }

    /// <summary>Allows for gaps left by lines that finish together while the lower rows slide up.</summary>
    /// <returns>Unscaled space needed for the busiest part of the passage.</returns>
    Bounds Extents()
    {
        var (extra, total) = RowLimits;
        bool slide = options.Transition == LineTransition.Slide;
        int steps = Math.Min(options.Upcoming + extra + (slide ? extra : 0), Math.Max(0, total - 1));

        double pitch = Spacing + ReadingHeight + ExtraHeight;
        double travel = slide && options.Upcoming > 0 && total > steps + 1 ? pitch : 0;
        double above = ReadingHeight + HalfLine;
        double below = pitch * steps + ExtraHeight + HalfLine;

        return new(above, below, travel);
    }

    /// <summary>Reserves jump height in screen pixels before scaling the text.</summary>
    /// <param name="cellHeight">Height of a single cell in stage units.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <param name="above">Unscaled extent above the anchor.</param>
    /// <param name="below">Unscaled extent below the anchor.</param>
    /// <returns>Largest scale that fits the remaining height.</returns>
    double FitHeight(double cellHeight, double pixelScale, double above, double below)
    {
        MaxLift = settings.LyricJump == LyricJumpMode.Off ? 0
            : Math.Min(settings.LyricJumpHeight / pixelScale, cellHeight / 4);

        return (cellHeight - MaxLift) / (above + below);
    }

    /// <summary>Limits preview travel before shrinking all the singers in a crowded grid.</summary>
    /// <param name="grid">Grid of cells available to this passage.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <param name="bounds">Required extents and optional preview travel.</param>
    /// <returns>Panel scale and unscaled space available below the anchor.</returns>
    (double Scale, double Below) FitCells(VoiceGrid grid, double pixelScale, Bounds bounds)
    {
        double requested = settings.LyricSize / 100d * grid.WidthScale;
        double fit = FitHeight(grid.CellHeight, pixelScale, bounds.Above, bounds.MinimumBelow);
        double scale = Math.Min(requested, fit);
        double available = (grid.CellHeight - MaxLift) / scale - bounds.Above;

        if (bounds.Travel > 0 && available < bounds.FullBelow)
            PreviewLimit = available - HalfLine - ExtraHeight;

        return (scale, Math.Min(bounds.FullBelow, available));
    }

    /// <summary>
    /// Reuses measured rows until the viewport or lyric size changes the available width.
    /// </summary>
    /// <param name="height">Available height in the stage's logical coordinate system.</param>
    /// <param name="pixelScale">Pixels per logical unit, for the jump height.</param>
    /// <returns>Positioned panels backed by a buffer reused on the next call.</returns>
    public ReadOnlySpan<Panel> Panels(double height, double pixelScale = 1)
    {
        PreviewLimit = double.PositiveInfinity;

        if (arrangement?.Combined == true && parts.Length > 1)
            return CombinedPanels(height, pixelScale);

        var grid = VoiceGrid.Fit(parts.Length, height);
        if (Bottom)
            return BottomPanel(height, pixelScale, grid.CellHeight);

        return SeparatePanels(grid, height, pixelScale);
    }

    /// <summary>Places each singer inside a fixed cell, clamping tall passages to its edges.</summary>
    /// <param name="grid">Grid of cells available to this passage.</param>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <returns>One panel per part in picker order.</returns>
    ReadOnlySpan<Panel> SeparatePanels(VoiceGrid grid, double height, double pixelScale)
    {
        double tallest = BlockHeight(ReadingHeight);
        var (scale, above, below) = FitSeparate(grid, height, pixelScale, tallest);
        double available = Canvas.Width * (grid.Columns == 1 ? 1 : ColumnWidthFraction) / grid.Columns / scale;

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = PanelCenter(grid, i, scale, height, tallest);

            if (above > 0)
            {
                double top = (height - grid.Rows * grid.CellHeight) / 2 + i / grid.Columns * grid.CellHeight;
                double bottom = top + grid.CellHeight - below * scale;
                y = Math.Clamp(y, Math.Min(bottom, top + above * scale + MaxLift), bottom);
            }

            SetPanel(i, x, y, scale, available);
        }

        return panels;
    }

    /// <summary>Uses the theme's normal scale unless extra rows or alternate text require tighter bounds.</summary>
    /// <param name="grid">Grid of cells available to this passage.</param>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <param name="tallest">Height of the tallest block including previews and readings.</param>
    /// <returns>Scale and vertical extents, with zero extents when no clamping is needed.</returns>
    (double Scale, double Above, double Below) FitSeparate(VoiceGrid grid, double height, double pixelScale, double tallest)
    {
        double size = settings.LyricSize / 100d;
        double fullHeight = tallest + ReadingHeight + 20;
        bool crowded = tallest > SlidingHeight && size * fullHeight > grid.CellHeight;

        if (grid.Count == 1)
        {
            // A centered line needs room for two rows and half a glyph below it.
            double scale = Math.Min(size, height / (5 * RowSpacing));
            if (crowded)
                scale = Math.Min(scale, grid.CellHeight / fullHeight);

            bool slidingSubtitle = lyrics.ShowRomanization && options.Transition == LineTransition.Slide;
            if (RowLimits.Extra == 0 && !slidingSubtitle)
                return (scale, 0, 0);

            var bounds = Extents();
            double fit = FitHeight(grid.CellHeight, pixelScale, bounds.Above, bounds.FullBelow);
            return (Math.Min(scale, fit), bounds.Above, bounds.FullBelow);
        }

        if (lyrics.ShowRomanization || RowLimits.Extra > 0 || crowded)
        {
            var bounds = Extents();
            var (scale, below) = FitCells(grid, pixelScale, bounds);
            return (scale, bounds.Above, below);
        }

        double normal = grid.Count == 2
            ? size * Math.Clamp(height / 2 / (VoiceGrid.PairHeight + BottomMargin), .05, 1)
            : Math.Min(size * grid.Scale, grid.CellHeight / SlidingHeight);

        return (normal, 0, 0);
    }

    /// <summary>Anchors ordinary previews above the caption. Overlaps borrow space above the main line.</summary>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <param name="cellHeight">Height of a single cell in stage units.</param>
    /// <returns>One panel anchored above the song caption.</returns>
    ReadOnlySpan<Panel> BottomPanel(double height, double pixelScale, double cellHeight)
    {
        double size = settings.LyricSize / 100d;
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

    /// <summary>Keeps the lead full width and centers the surrounding rows around it.</summary>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="pixelScale">Pixels per stage unit, used to convert jump height.</param>
    /// <returns>The full-width lead followed by the surrounding panels.</returns>
    ReadOnlySpan<Panel> CombinedPanels(double height, double pixelScale)
    {
        var bounds = Extents();
        var grid = VoiceGrid.Combined(parts.Length, height, bounds.Above + bounds.MinimumBelow);
        var (scale, below) = FitCells(grid, pixelScale, bounds);

        var (baseline, pitch) = CombinedAnchor(grid, height, bounds.Above * scale + MaxLift, below * scale);

        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = grid.CombinedOffset(i, pitch);
            double width = i == 0 || grid.Columns == 1 ? Canvas.Width : Canvas.Width * ColumnWidthFraction / grid.Columns;
            SetPanel(i, Canvas.Width / 2d + x, baseline + y, scale, width / scale);
        }

        return panels;
    }

    /// <summary>Brings outer rows closer before shifting the lead away from mid-screen.</summary>
    /// <param name="grid">Grid of cells available to this passage.</param>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="top">Scaled space above each anchor including jumps.</param>
    /// <param name="bottom">Scaled space below each anchor including previews.</param>
    /// <returns>Vertical anchor of the lead and distance between panel rows in stage units.</returns>
    static (double Baseline, double Pitch) CombinedAnchor(VoiceGrid grid, double height, double top, double bottom)
    {
        int pairs = grid.Rows / 2;
        int aboveLead = grid.Rows == 2 ? 0 : pairs;
        double halfHeight = grid.Rows * grid.CellHeight / 2;
        double centeredPitch = (halfHeight - (aboveLead == 0 ? bottom : Math.Max(top, bottom))) / pairs;
        double pitch = Math.Clamp(centeredPitch, Math.Min(top + bottom, grid.CellHeight), grid.CellHeight);

        double first = height / 2 - halfHeight + aboveLead * pitch + top;
        double last = height / 2 + halfHeight - pairs * pitch - bottom;
        double baseline = Math.Clamp(height / 2, Math.Min(first, last), last);

        return (baseline, pitch);
    }

    /// <summary>Reuses the scheduled rows while a panel keeps its available width.</summary>
    /// <param name="index">Zero-based panel index.</param>
    /// <param name="width">Available line width before scaling.</param>
    /// <returns>Cached rows or a new schedule at the requested width.</returns>
    Row[] RowsFor(int index, double width) =>
        panels[index].Width == width ? panels[index].Rows : lyrics.Arrange(parts[index].Lines, width);

    /// <summary>Applies the side margins and stores the fitted panel for reuse.</summary>
    /// <param name="index">Zero-based panel index.</param>
    /// <param name="x">Horizontal anchor in stage units.</param>
    /// <param name="y">Vertical anchor in stage units.</param>
    /// <param name="scale">Scale applied to the entire panel.</param>
    /// <param name="available">Unscaled column width before side margins.</param>
    void SetPanel(int index, double x, double y, double scale, double available)
    {
        double width = available * UsableWidth;
        panels[index] = new Panel(RowsFor(index, width), x, y, scale, width, FixedPitch(index) * scale);
    }

    /// <summary>Converts a singer's grid cell to the anchor of its main lyric row.</summary>
    /// <param name="grid">Grid of cells available to this passage.</param>
    /// <param name="index">Zero-based panel index.</param>
    /// <param name="scale">Scale applied to the entire panel.</param>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="tallest">Height of the tallest block including previews and readings.</param>
    /// <returns>Horizontal and vertical coordinates of the main line in stage units.</returns>
    (double X, double Y) PanelCenter(VoiceGrid grid, int index, double scale, double height, double tallest)
    {
        double middle = height / 2;
        double reading = lyrics.ReadingHeightFor(index);
        double block = BlockHeight(reading);

        if (grid.Count <= 2)
        {
            // Let enlarged rows grow upward, keeping the slide clear of the song title.
            double margin = scale <= 1 ? BottomMargin * scale : BottomMargin + SlidingHeight * (scale - 1);
            double baseline = height - margin - Math.Max(0, block - SlidingHeight) * scale;

            if (grid.Count == 1)
                baseline = Math.Min(baseline, middle);
            else if (index == 0)
                baseline = Math.Min(middle, baseline - Math.Max(SlidingHeight, tallest) * scale);

            return (Canvas.Width / 2d, baseline);
        }

        var (x, y) = grid.Offset(index, (double)Canvas.Width / grid.Columns, grid.CellHeight);

        // Place the current and preview lines on opposite sides of the center.
        double span = (Spacing + reading) * options.Upcoming + SubtitleSpace - reading;
        return (Canvas.Width / 2d + x, middle + y - span / 2 * scale);
    }
}
