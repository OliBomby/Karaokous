using System.Text;
using HarfBuzzSharp;

namespace Karaokous;

/// <summary>
/// Resolves visually identical Cyrillic letters in otherwise Latin words without changing the
/// saved chart.
/// </summary>
internal static class LyricText
{
    static readonly Dictionary<char, char> Lookalikes = new()
    {
        ['А'] = 'A',
        ['Ӓ'] = 'Ä',
        ['В'] = 'B',
        ['С'] = 'C',
        ['Е'] = 'E',
        ['Ё'] = 'Ë',
        ['Н'] = 'H',
        ['І'] = 'I',
        ['Ї'] = 'Ï',
        ['Ј'] = 'J',
        ['К'] = 'K',
        ['М'] = 'M',
        ['О'] = 'O',
        ['Ӧ'] = 'Ö',
        ['Р'] = 'P',
        ['Ѕ'] = 'S',
        ['Т'] = 'T',
        ['Х'] = 'X',
        ['а'] = 'a',
        ['ӓ'] = 'ä',
        ['с'] = 'c',
        ['е'] = 'e',
        ['ё'] = 'ë',
        ['і'] = 'i',
        ['ї'] = 'ï',
        ['ј'] = 'j',
        ['о'] = 'o',
        ['ӧ'] = 'ö',
        ['р'] = 'p',
        ['ѕ'] = 's',
        ['х'] = 'x',
        ['у'] = 'y'
    };

    /// <summary>
    /// Examines whole words across note boundaries and preserves each syllable's timing.
    /// </summary>
    public static Syllable[] ForDisplay(Syllable[] notes)
    {
        if (!notes.Any(note => note.Text.AsSpan().ContainsAnyInRange('\u0400', '\u04ff')))
            return notes;

        // A word can span several notes. Correct it once, before wrapping,
        // so measurement, preview and highlighting see the same letters.
        string text = string.Concat(notes.Select(note => note.Text));
        var display = text.ToCharArray();
        int start = 0;
        int offset = 0;

        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune))
            {
                CorrectWord(display.AsSpan(start, offset - start));
                start = offset + rune.Utf16SequenceLength;
            }

            offset += rune.Utf16SequenceLength;
        }

        CorrectWord(display.AsSpan(start));

        // Every replacement is one UTF-16 unit. Keep the chart and its
        // timing untouched, including empty notes inside a word.
        if (text.AsSpan().SequenceEqual(display))
            return notes;

        var result = (Syllable[])notes.Clone();
        offset = 0;

        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            var part = display.AsSpan(offset, note.Text.Length);

            if (!part.SequenceEqual(note.Text))
                result[i] = note with { Text = new string(part) };

            offset += part.Length;
        }

        return result;
    }

    /// <summary>Applies the lookalike table only when the word contains Latin text.</summary>
    static void CorrectWord(Span<char> word)
    {
        bool hasLatin = false;

        foreach (var letter in word.EnumerateRunes())
        {
            if (letter.IsAscii || UnicodeFunctions.Default.GetScript(letter.Value).Equals(Script.Latin))
                hasLatin = true;
            else if (!letter.IsBmp || !Lookalikes.ContainsKey((char)letter.Value))
                return; // A different script or a real Cyrillic word.
        }

        if (!hasLatin)
            return;

        foreach (ref char letter in word)
            if (Lookalikes.TryGetValue(letter, out char latin))
                letter = latin;
    }
}
