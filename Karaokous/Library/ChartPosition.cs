namespace Karaokous;

/// <summary>
/// An event's display window can start before its first sung syllable. Coordinates are fractions
/// of the stage. Alignment uses the numeric keypad, with 7 at top left and 3 at bottom right.
/// </summary>
internal sealed record ChartPosition(double From, double Until, double X, double Y, int Alignment)
{
    public double Width { get; init; } = 1;
    public int Layer { get; init; }
    public bool Pinned { get; init; }
    public Movement? Move { get; init; }

    public int Horizontal => (Alignment - 1) % 3;
    public int Vertical => (Alignment - 1) / 3;

    public sealed record Movement(double From, double Until, double X, double Y);

    public (double X, double Y) At(double time)
    {
        if (Move == null)
            return (X, Y);
        double progress = Math.Clamp((time - Move.From) / (Move.Until - Move.From), 0, 1);
        return (X + (Move.X - X) * progress, Y + (Move.Y - Y) * progress);
    }
}
