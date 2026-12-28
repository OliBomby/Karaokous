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
            double fitWidth = 1 / (PanelWidthFraction * columns);
            double fitHeight = panelHeight / PairHeight;

            return new VoiceGrid(count, columns, rows, panelHeight, Math.Min(1, Math.Min(fitWidth, fitHeight)));
        }

        if (count < 4)
            return Layout(1);

        return Enumerable.Range(2, count - 1).Select(Layout).MaxBy(grid => grid.Scale);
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
