namespace Karaokous;

/// <summary>
/// Keeps singer positions consistent between the part picker and the live lyric panels.
/// </summary>
internal readonly record struct VoiceGrid(int Count, int Columns, int Rows, double CellHeight, double Scale)
{
    // Performous sizes the two-line lyric panel relative to the window width.
    // Reserve room above and below for the clock and song title.
    const double PanelWidthFraction = .56;
    public const double PairHeight = .175 * Canvas.Width;
    const double StageMargins = .08 * Canvas.Width;
    const double MinimumHeight = .01 * Canvas.Width;

    // The lyric renderer fits the actual row heights separately.
    public double WidthScale => FitWidth(Columns);
    static double FitWidth(int columns) => Math.Min(1, 1 / (PanelWidthFraction * columns));

    /// <summary>
    /// Stacks small groups vertically and finds the largest legible grid for larger groups.
    /// </summary>
    /// <param name="count">Number of singers to place.</param>
    /// <param name="height">Available stage height in theme coordinates.</param>
    public static VoiceGrid Fit(int count, double height)
    {
        double availableHeight = Math.Max(MinimumHeight, height - StageMargins);

        // Stack duets and trios vertically. Larger groups use the grid
        // with the largest scale that still fits two lyric rows per singer.
        VoiceGrid Layout(int columns)
        {
            int rows = (count + columns - 1) / columns;
            double panelHeight = availableHeight / rows;
            double fitHeight = panelHeight / PairHeight;

            return new VoiceGrid(count, columns, rows, panelHeight, Math.Min(FitWidth(columns), fitHeight));
        }

        if (count < 4)
            return Layout(1);

        return Enumerable.Range(2, count - 1).Select(Layout).MaxBy(grid => grid.Scale);
    }

    // Leave the central row at full width. Add pairs of rows below and above
    // it, splitting the outer rows into columns only for larger ensembles.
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
