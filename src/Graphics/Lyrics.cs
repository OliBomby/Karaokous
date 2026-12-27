namespace Karaoke;

// A phrase can span several display rows. Choose all breaks together so
// the last word doesn't end up alone on screen for a fraction of a second.
internal static class Wrap
{
    public static IEnumerable<Syllable[]> Rows(Syllable[] notes, double[] widths, double available)
    {
        if (widths.Sum() <= available)
        {
            yield return notes;
            yield break;
        }

        var points = new List<int> { 0 };
        bool space = false;
        for (int i = 0; i < notes.Length; i++)
        {
            var word = notes[i].Text;
            if (!string.IsNullOrWhiteSpace(word))
            {
                if (i > 0 && (space || char.IsWhiteSpace(word[0]))) points.Add(i);
                space = false;
            }
            space |= word.Length > 0 && char.IsWhiteSpace(word[^1]);
        }
        points.Add(notes.Length);

        var sum = new double[notes.Length + 1];
        for (int i = 0; i < notes.Length; i++) sum[i + 1] = sum[i] + widths[i];
        var cost = new (double Shrink, int Count, double Slack)[points.Count];
        var next = new int[points.Count];
        for (int i = points.Count - 2; i >= 0; i--)
        {
            int start = points[i];
            cost[i] = (double.PositiveInfinity, 0, 0);
            next[i] = points.Count - 1;
            for (int j = i + 1; j < points.Count; j++)
            {
                int end = points[j];
                var tail = notes[end - 1];
                if (tail.End - notes[start].Start < .5) continue;
                double used = (sum[end] - sum[start]) / available;
                double overflow = Math.Pow(Math.Max(0, used - 1), 2);
                if (overflow > cost[i].Shrink) break;
                double reward = end == notes.Length ? 0 :
                    .6 * Math.Clamp(notes[end].Start - tail.End, 0, .5) + .2 * Math.Clamp(tail.End - tail.Start, 0, 1);
                var score = (cost[j].Shrink + overflow, cost[j].Count + 1, cost[j].Slack + Math.Pow(1 - used, 2) - reward);
                if (score.CompareTo(cost[i]) >= 0) continue;
                cost[i] = score;
                next[i] = j;
            }
        }
        for (int i = 0; i < points.Count - 1; i = next[i])
            yield return notes[points[i]..points[next[i]]];
    }
}

internal sealed class Lyrics(Canvas canvas, Part[] parts, Settings settings) : IDisposable
{
    record Shape(double[] Centers, double Scale, double HalfWidth);
    record Row(Syllable[] Notes, Shape Now, Shape Next, double PreviousEnd);
    readonly Style current = canvas.Text.StyleFor("sing_lyricscurrent");
    readonly Style preview = canvas.Text.StyleFor("sing_lyricsnext");
    readonly Style highlight = canvas.Text.StyleFor("sing_lyricshighlight");
    Style? active;
    readonly Shadow shadow = new(canvas);
    Row[][] rows = [];
    double width;

    Shape Measure(Syllable[] notes, Style style)
    {
        var metrics = canvas.Text.Measure(notes, style);
        double mid = metrics.Max(m => m.X + m.Width) / 2;
        var centers = metrics.Select(m => m.X + m.Width / 2 - mid).ToArray();
        double edge = metrics.Select((m, i) => Math.Abs(centers[i]) + .55 * m.Width).Max();
        double scale = Math.Min(1, .48 * width / Math.Max(1, edge));
        return new(centers, scale, edge * scale);
    }

    Row[] Arrange(Part part)
    {
        var result = new List<Row>();
        double end = 0;
        foreach (var phrase in part.Lines)
        {
            var notes = phrase.Notes;
            IEnumerable<Syllable[]> lines = [notes];
            if (settings.Wrap)
            {
                var a = canvas.Text.Measure(notes, current);
                var b = canvas.Text.Measure(notes, preview);
                var widths = a.Zip(b, (x, y) => Math.Max(x.Width, y.Width)).ToArray();
                lines = Wrap.Rows(notes, widths, width * .96);
            }
            foreach (var line in lines)
            {
                result.Add(new(line, Measure(line, current), Measure(line, preview), end));
                end = line[^1].End;
            }
        }
        return result.ToArray();
    }

    static double Lift(double seconds)
    {
        if (seconds is < 0 or >= 1.5) return 0;
        if (seconds < .28) return 4 * (1 - Math.Pow(1 - seconds / .28, 2.25));
        var t = Math.Min(1, (1.5 - seconds) / 1.13);
        return 4 * t * t * (3 - 2 * t);
    }

    internal static double Zoom(Syllable n, double t, bool progressive)
    {
        if (t < n.Start || n.End <= n.Start) return 1;
        double fraction = (t - n.Start) / (n.End - n.Start);
        return progressive ? Math.Min(1.1, 1 + .15 * fraction) : Math.Max(1, 1.1 - .1 * fraction);
    }

    public void Draw(double time)
    {
        const double unit = Canvas.Width;
        var height = canvas.Height;
        int count = parts.Length;
        // Duets and trios always stack vertically. For larger groups choose
        // the grid that keeps each pair of lines at the largest readable size.
        var columns = count < 4 ? [1] : Enumerable.Range(2, count - 1);
        var grid = columns.Select(c =>
        {
            double rows = Math.Ceiling((double)count / c);
            double cell = Math.Max(.01 * unit, height - .08 * unit) / rows;
            return (Columns: c, Rows: rows, Cell: cell, Scale: Math.Min(1, Math.Min(1 / (.56 * c), cell / (.175 * unit))));
        }).MaxBy(g => g.Scale);
        double scale = count == 1 ? 1 : Math.Max(.05, grid.Scale);
        double available = unit * (grid.Columns == 1 ? 1 : .94) / grid.Columns / scale;
        if (width != available)
        {
            width = available;
            rows = parts.Select(Arrange).ToArray();
        }

        for (int i = 0; i < count; i++)
        {
            int row = i / grid.Columns;
            int occupied = Math.Min(grid.Columns, count - row * grid.Columns);
            double x = unit / 2 + (i % grid.Columns + .5 - occupied / 2d) * unit / grid.Columns;
            double y = settings.Centered ? height / 2 : height - .094 * unit;
            if (count > 1) y = height / 2 + (row + .5 - grid.Rows / 2) * grid.Cell - .02 * unit * scale;
            DrawPair(rows[i], time, x, y, scale);
        }
    }

    void DrawPair(Row[] lines, double time, double x, double y, double scale)
    {
        int i = 0;
        while (i < lines.Length && time > lines[i].Notes[^1].End) i++;
        if (i == lines.Length || lines[i].Notes[0].Start >= time + 4) return;

        var row = lines[i];
        var next = i + 1 < lines.Length && lines[i + 1].Notes[0].Start < time + 4 ? lines[i + 1] : null;
        var spacing = .04 * Canvas.Width * scale;
        var first = row.Notes[0].Start;
        var previous = row.PreviousEnd;
        if (i > 0 && first - previous < 4)
        {
            var seconds = Math.Clamp(row.Notes[^1].End - previous, .001, .5);
            y += spacing * Math.Clamp(1 - (time - previous) / seconds, 0, 1);
        }

        double alpha = Math.Clamp((time - first + 4) * .6, 0, 1);
        double fade = next == null ? 0 : Math.Clamp((time - next.Notes[0].Start + 4) * .6, 0, 1);
        if (settings.Shadow)
            shadow.Draw(x, y, scale, row.Now.HalfWidth, next?.Next.HalfWidth ?? 0, alpha, fade);
        DrawLine(row.Notes, row.Now, current, x, y, scale, time, alpha, first - previous >= 3);
        if (next != null) DrawLine(next.Notes, next.Next, preview, x, y + spacing, scale, time, fade, false);
    }

    void DrawLine(Syllable[] notes, Shape shape, Style style, double x, double y, double scale, double time, double alpha, bool bounce)
    {
        scale *= shape.Scale;
        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            if (string.IsNullOrWhiteSpace(note.Text)) continue;
            var zoom = Zoom(note, time, settings.Progressive);
            active ??= current with { Fill = highlight.Fill, Stroke = highlight.Stroke };
            var paint = zoom > 1 ? active : style;
            var glyph = canvas.Text.Raster(note.Text, paint, true);
            var lift = i == 0 && bounce ? Lift(note.Start - time) / canvas.Scale : 0;
            canvas.Text.Draw(glyph, x + shape.Centers[i] * scale, y - lift, scale * zoom, alpha);
        }
    }

    public void Dispose() => shadow.Dispose();
}
