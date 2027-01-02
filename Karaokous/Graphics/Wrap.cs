namespace Karaokous;

/// <summary>
/// Chooses line breaks across an entire phrase to avoid stranding a word in a briefly visible
/// row.
/// </summary>
internal static class Wrap
{
    const double MinimumRowSeconds = .5;

    /// <summary>
    /// Splits a wide phrase at word boundaries or between eligible unspaced syllables.
    /// </summary>
    /// <param name="notes">Timed syllables in chart order.</param>
    /// <param name="widths">One measured advance per syllable, in the same units as the available width.</param>
    /// <param name="available">Maximum width of one displayed line.</param>
    /// <returns>Rows in singing order, or the original phrase if it already fits.</returns>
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

    /// <summary>
    /// Allows breaks at spaces or after kana and Han characters in unspaced lyrics.
    /// A break inferred from the script must keep following punctuation on the same row.
    /// </summary>
    /// <param name="notes">Syllables in singing order.</param>
    /// <returns>Candidate break indices including zero and the phrase length.</returns>
    static IEnumerable<int> WordBoundaries(Syllable[] notes)
    {
        // Charts can put a space at the end of one syllable, at the beginning
        // of the next, or in a syllable of its own.
        yield return 0;
        bool afterSpace = false;
        bool previousEndsInKanaOrHan = false;

        for (int i = 0; i < notes.Length; i++)
        {
            string text = notes[i].Text;

            if (!string.IsNullOrWhiteSpace(text))
            {
                bool spaceBetween = afterSpace || char.IsWhiteSpace(text[0]);
                bool canBreakWithoutSpace = previousEndsInKanaOrHan && !char.IsPunctuation(text[0]);

                if (i > 0 && (spaceBetween || canBreakWithoutSpace))
                    yield return i;

                afterSpace = false;
                previousEndsInKanaOrHan = IsKanaOrHan(text[^1]);
            }

            if (text.Length > 0 && char.IsWhiteSpace(text[^1]))
                afterSpace = true;
        }

        yield return notes.Length;
    }

    /// <summary>
    /// Matches the Hiragana and Katakana blocks (U+3040–U+30FF) and the range from
    /// CJK Unified Ideographs Extension A through the main Han block (U+3400–U+9FFF).
    /// </summary>
    /// <param name="character">Last character of the preceding nonblank syllable.</param>
    /// <returns>True if a break can follow this character without a space.</returns>
    static bool IsKanaOrHan(char character) =>
        character is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF';

    /// <summary>
    /// Scores candidate rows from the end of the phrase so each break accounts for the rows that
    /// follow.
    /// </summary>
    /// <param name="notes">Syllables in singing order.</param>
    /// <param name="widths">Measured width of each syllable.</param>
    /// <param name="available">Width available for one row.</param>
    /// <param name="breaks">Candidate boundary indices, including the end of the phrase.</param>
    /// <returns>The next boundary to use from each candidate starting position.</returns>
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

                if (notes[end - 1].End - notes[start].Start < MinimumRowSeconds)
                    continue;

                double used = (prefix[end] - prefix[start]) / available;
                double overflow = Math.Pow(Math.Max(0, used - 1), 2);

                if (overflow > best[i].Shrink)
                    break;

                var rest = best[j];
                var candidate = (
                    rest.Shrink + overflow,
                    rest.Rows + 1,
                    rest.Slack + Math.Pow(1 - used, 2) - BreakReward(notes, end));

                if (candidate.CompareTo(best[i]) >= 0)
                    continue;

                best[i] = candidate;
                next[i] = j;
            }
        }

        return next;
    }

    /// <summary>
    /// Favors breathing space between words and a sustained syllable at the end of a row.
    /// </summary>
    /// <param name="notes">Syllables of the original phrase.</param>
    /// <param name="end">Exclusive end index of the proposed row.</param>
    /// <returns>Reduction in the row's penalty, zero at the end of the phrase.</returns>
    static double BreakReward(Syllable[] notes, int end)
    {
        if (end == notes.Length)
            return 0;

        // Prefer breathing space between words, then a sustained final syllable.
        var last = notes[end - 1];
        double pause = Math.Clamp(notes[end].Start - last.End, 0, .5);
        double sustain = Math.Clamp(last.End - last.Start, 0, 1);

        return .6 * pause + .2 * sustain;
    }
}
