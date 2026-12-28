namespace Karaokous.Tests;

public sealed class LyricTextTests
{
    [Fact]
    public void NormalizesLookalikesOnlyInMixedWords()
    {
        Syllable[] Notes(params string[] pieces) =>
            pieces.Select((text, i) => new Syllable(i, i + 1, text, i + 10)).ToArray();

        var notes = Notes("M", "о", "", "on", " С", "afé", " 🌙 Noёl!");
        var display = LyricText.ForDisplay(notes);
        Assert.True(display.SequenceEqual(Notes("M", "o", "", "on", " C", "afé", " 🌙 Noël!")),
            "repair across notes without changing timing, pitch or empty syllables");
        Assert.True(notes[1].Text == "\u043e" && notes[4].Text == " \u0421", "preserve original chart text");

        var unchanged = Notes("СОС мир ", "ЯзыкA ", "歌оx ", "αоx ", "о-hey ", "сосна");
        Assert.True(LyricText.ForDisplay(unchanged) == unchanged,
            "leave Cyrillic words, other scripts and punctuation boundaries alone");

        var letters = Notes("zАӒВСЕЁНІЇЈКМОӦРЅТХаӓсеёіїјоӧрѕху");
        Assert.True(LyricText.ForDisplay(letters).Single().Text == "zAÄBCEËHIÏJKMOÖPSTXaäceëiïjoöpsxy",
            "all 32 visual equivalents from Performous");
        Assert.True(LyricText.ForDisplay(Notes("É", "о")).Last().Text == "o", "recognize accented Latin letters");
    }
}
