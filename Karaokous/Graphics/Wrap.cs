namespace Karaokous;

// Choose the breaks for the whole phrase together. A greedy break at the
// right edge can strand the last word on screen for a fraction of a second.
internal static class Wrap
{
    const double MinimumRowSeconds = .5;

    public static IEnumerable<Syllable[]> Rows(Syllable[] notes, double[] widths, double available)
    {
        if (widths.Sum() <= available)
        {
            yield return notes;
            yield break;
        }

        int[] breaks = WordBoundaries(notes).ToArray();
        int[] next = ChooseBreaks(notes, widths, available, breaks);
        for (int i = 0; i < breaks.Length - 1; i = next[i])
            yield return notes[breaks[i]..breaks[next[i]]];
    }

    static IEnumerable<int> WordBoundaries(Syllable[] notes)
    {
        // Charts can put a space at the end of one syllable, at the beginning
        // of the next, or in a syllable of its own.
        yield return 0;
        bool afterSpace = false;
        for (int i = 0; i < notes.Length; i++)
        {
            string text = notes[i].Text;
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (i > 0 && (afterSpace || char.IsWhiteSpace(text[0]))) yield return i;
                afterSpace = false;
            }

            if (text.Length > 0 && char.IsWhiteSpace(text[^1])) afterSpace = true;
        }

        yield return notes.Length;
    }

    static int[] ChooseBreaks(Syllable[] notes, double[] widths, double available, int[] breaks)
    {
        // Prefix widths make it cheap to measure any proposed row.
        var prefix = new double[notes.Length + 1];
        for (int i = 0; i < notes.Length; i++)
            prefix[i + 1] = prefix[i] + widths[i];

        // Work backwards. At every boundary the best layout for the rest
        // of the phrase is already known. Tuple comparison minimizes shrink
        // first, then the number of rows, then unused space and awkward breaks.
        var best = new (double Shrink, int Rows, double Slack)[breaks.Length];
        var next = new int[breaks.Length];

        for (int i = breaks.Length - 2; i >= 0; i--)
        {
            int start = breaks[i];
            best[i] = (double.PositiveInfinity, 0, 0);
            next[i] = breaks.Length - 1; // Keep a very short phrase intact.

            for (int j = i + 1; j < breaks.Length; j++)
            {
                int end = breaks[j];
                if (notes[end - 1].End - notes[start].Start < MinimumRowSeconds) continue;

                double used = (prefix[end] - prefix[start]) / available;
                double overflow = Math.Pow(Math.Max(0, used - 1), 2);
                if (overflow > best[i].Shrink) break;

                var rest = best[j];
                var candidate = (
                    rest.Shrink + overflow,
                    rest.Rows + 1,
                    rest.Slack + Math.Pow(1 - used, 2) - BreakReward(notes, end));

                if (candidate.CompareTo(best[i]) >= 0) continue;
                best[i] = candidate;
                next[i] = j;
            }
        }

        return next;
    }

    static double BreakReward(Syllable[] notes, int end)
    {
        if (end == notes.Length) return 0;

        // Prefer breathing space between words, then a sustained final syllable.
        var last = notes[end - 1];
        double pause = Math.Clamp(notes[end].Start - last.End, 0, .5);
        double sustain = Math.Clamp(last.End - last.Start, 0, 1);
        return .6 * pause + .2 * sustain;
    }
}
