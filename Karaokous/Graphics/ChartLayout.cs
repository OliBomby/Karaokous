using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Places subtitle events on the whole stage, independent of the singer grid.</summary>
internal sealed class ChartLayout(Part[] parts, Settings settings)
{
    internal readonly record struct Line(Row Row, double X, double Y, double Scale, double Width);

    sealed record Block(ChartPosition Position, Row[] Rows, double Left, double Top, double Width, double Height)
    {
        public double Bottom => Top + Height;
        public bool Intersects(Block other) => Position.Layer == other.Position.Layer &&
            Left < other.Left + other.Width && Left + Width > other.Left &&
            Top < other.Bottom - .001 && Bottom > other.Top + .001;
    }

    readonly List<Line> visible = [];
    Block[] blocks = [];
    double stageHeight;
    double scale;

    public IReadOnlyList<Line> Visible(LyricLayout layout, double height, double time)
    {
        if (height != stageHeight || scale != settings.LyricSize / 100d)
        {
            stageHeight = height;
            scale = settings.LyricSize / 100d;
            blocks = Arrange(layout);
        }

        visible.Clear();
        foreach (var block in blocks)
        {
            var position = block.Position;
            if (time < position.From || time >= position.Until)
                continue;

            var (x, y) = position.At(time);
            double top = block.Top + (y - position.Y) * height;
            foreach (var row in block.Rows)
            {
                double offset = (1 - position.Horizontal) * row.Current.HalfWidth * scale;
                double center = top + (row.ReadingHeight + RowSpacing / 2) * scale;
                visible.Add(new(row, x * Canvas.Width + offset, center, scale, position.Width * Canvas.Width / scale));
                top += (row.ReadingHeight + layout.Spacing) * scale;
            }
        }
        return visible;
    }

    Block[] Arrange(LyricLayout layout)
    {
        var result = new List<Block>();
        // Copies of a group phrase share one position, even after a singer's final hold is trimmed.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var part in parts)
        {
            double previous = 0;
            foreach (var phrase in part.Lines)
            {
                if (!phrase.Shared || seen.Add((object?)phrase.Position ?? phrase))
                {
                    var position = phrase.Position ?? new ChartPosition(phrase.Start, phrase.End, .5, .95, 2);
                    var rows = layout.ChartRows(part, phrase, position.Width * Canvas.Width / scale, previous);
                    if (rows.Length > 0)
                        result.Add(Measure(layout, position, rows));
                }
                previous = phrase.End;
            }
        }
        return StackEvents(result).OrderBy(b => b.Position.Layer).ToArray();
    }

    Block Measure(LyricLayout layout, ChartPosition position, Row[] rows)
    {
        double width = rows.Max(row => row.Current.HalfWidth) * 2 * scale;
        double height = RowSpacing + layout.Spacing * (rows.Length - 1) + rows.Sum(r => r.ReadingHeight);
        if (rows[^1].Subtitle.Length > 0)
            height += layout.ExtraHeight;
        height *= scale;
        double left = position.X * Canvas.Width - position.Horizontal * width / 2;
        double top = position.Y * stageHeight - (2 - position.Vertical) * height / 2;
        return new(position, rows, left, top, width, height);
    }

    // Stack overlapping, automatically aligned events toward the inside of the frame.
    // Resolve once in time order so seeking gives the same positions as continuous playback.
    IEnumerable<Block> StackEvents(List<Block> events)
    {
        var active = new List<Block>();
        foreach (var original in events.OrderBy(b => b.Position.From))
        {
            if (original.Position.Pinned)
            {
                yield return original;
                continue;
            }

            active.RemoveAll(b => b.Position.Until <= original.Position.From);
            bool upward = original.Position.Vertical == 0;
            var block = original;
            while (active.Find(block.Intersects) is { } collision)
            {
                double top = upward ? collision.Top - block.Height : collision.Bottom;
                if (top < 0 || top + block.Height > stageHeight)
                    break;
                block = block with { Top = top };
            }
            active.Add(block);
            yield return block;
        }
    }
}
