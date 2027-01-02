namespace Karaokous;

/// <summary>
/// Keeps singer positions consistent between the part picker and the live lyric panels.
/// </summary>
/// <param name="Count">Number of occupied cells.</param>
/// <param name="Columns">Maximum cells across a row.</param>
/// <param name="Rows">Number of vertical slots.</param>
/// <param name="CellHeight">Height of a single cell in stage units.</param>
/// <param name="Scale">Largest text scale allowed by the grid.</param>
internal readonly record struct VoiceGrid(int Count, int Columns, int Rows, double CellHeight, double Scale)
{
    // Performous sizes the two-line lyric panel relative to the window width.
    // Reserve room above and below for the clock and song title.
    const double PanelWidthFraction = .56;

    /// <summary>Height reserved for a standard pair of lyric rows.</summary>
    public const double PairHeight = .175 * Canvas.Width;
    const double StageMargins = .08 * Canvas.Width;
    const double MinimumHeight = .01 * Canvas.Width;

    /// <summary>Largest scale supported by the column width.</summary>
    public double WidthScale => FitWidth(Columns);

    /// <summary>Fits the theme's nominal panel width into equal columns.</summary>
    /// <param name="columns">Number of columns.</param>
    /// <returns>Scale capped at the original size.</returns>
    static double FitWidth(int columns) => Math.Min(1, 1 / (PanelWidthFraction * columns));

    /// <summary>
    /// Stacks small groups vertically and finds the largest legible grid for larger groups.
    /// </summary>
    /// <param name="count">Number of singers to place.</param>
    /// <param name="height">Available stage height in theme coordinates.</param>
    /// <returns>The grid with the largest usable scale for the requested singers.</returns>
    public static VoiceGrid Fit(int count, double height)
    {
        double availableHeight = Math.Max(MinimumHeight, height - StageMargins);

        // Stack duets and trios vertically. Larger groups use the grid
        // with the largest scale that still fits two lyric rows per singer.
        if (count < 4)
            return Layout(count, 1, availableHeight);

        return Enumerable.Range(2, count - 1)
            .Select(columns => Layout(count, columns, availableHeight))
            .MaxBy(grid => grid.Scale);
    }

    /// <summary>Evaluates one candidate for a separate layout.</summary>
    /// <param name="count">Number of singers.</param>
    /// <param name="columns">Requested column count.</param>
    /// <param name="availableHeight">Stage height after subtracting the margins.</param>
    /// <returns>Cell dimensions and scale for the candidate.</returns>
    static VoiceGrid Layout(int count, int columns, double availableHeight)
    {
        int rows = (count + columns - 1) / columns;
        double panelHeight = availableHeight / rows;
        double fitHeight = panelHeight / PairHeight;

        return new VoiceGrid(count, columns, rows, panelHeight, Math.Min(FitWidth(columns), fitHeight));
    }

    /// <summary>Chooses a full-width lead and enough outer cells for overlapping voices.</summary>
    /// <param name="count">Number of panels including the lead.</param>
    /// <param name="height">Available stage height in theme units.</param>
    /// <param name="blockHeight">Minimum unscaled height needed by a panel.</param>
    /// <returns>Grid with the best fitting combined scale.</returns>
    public static VoiceGrid Combined(int count, double height, double blockHeight)
    {
        double available = Math.Max(MinimumHeight, height - StageMargins);
        VoiceGrid best = default;
        for (int pairs = 1; pairs <= count / 2; pairs++)
        {
            int rows = 2 * pairs + 1;
            int columns = (int)Math.Ceiling((count - 1d) / (2 * pairs));
            double cellHeight = available / rows;
            double scale = Math.Min(cellHeight / blockHeight, FitWidth(columns));
            if (scale > best.Scale)
                best = new(count, columns, rows, cellHeight, scale);
            if (columns == 1)
                break;
        }
        // An empty row above a duet can make even the solo lines in its
        // passage very small. Keep the full-width lead and fit the other
        // voice below it. A crowded trio can share that lower row.
        if (count == 2 || count == 3 && best.Scale < .7)
        {
            int columns = count - 1;
            double cellHeight = available / 2;
            double scale = Math.Min(cellHeight / blockHeight, FitWidth(columns));
            if (scale > best.Scale)
                return new(count, columns, 2, cellHeight, scale);
        }
        return best;
    }

    /// <summary>Alternates supporting panels below and above the lead.</summary>
    /// <param name="index">Panel index with the lead at zero.</param>
    /// <param name="pitch">Vertical distance between rows.</param>
    /// <returns>Displacement from the lead in stage units.</returns>
    public (double X, double Y) CombinedOffset(int index, double pitch)
    {
        if (index == 0)
            return (0, 0);

        if (Rows == 2)
            return ((index - .5 - Columns / 2d) * Canvas.Width / Columns, pitch);

        int side = index % 2 == 1 ? 1 : -1;
        int slot = (index - 1) / 2;
        int row = slot / Columns;
        int onSide = side == 1 ? Count / 2 : (Count - 1) / 2;
        int occupied = Math.Min(Columns, onSide - row * Columns);
        double x = (slot % Columns + .5 - occupied / 2d) * Canvas.Width / Columns;
        return (x, side * (row + 1) * pitch);
    }

    /// <summary>Returns the displacement of one singer's cell from the center of the grid.</summary>
    /// <param name="index">Zero-based panel index.</param>
    /// <param name="width">Width of one cell.</param>
    /// <param name="height">Height of one cell.</param>
    /// <returns>Horizontal and vertical offsets in stage units.</returns>
    public (double X, double Y) Offset(int index, double width, double height)
    {
        // Center the last row even if it has fewer singers than the others.
        int row = index / Columns;
        int occupied = Math.Min(Columns, Count - row * Columns);
        double x = (index % Columns + .5 - occupied / 2d) * width;
        double y = (row + .5 - Rows / 2d) * height;

        return (x, y);
    }
}
