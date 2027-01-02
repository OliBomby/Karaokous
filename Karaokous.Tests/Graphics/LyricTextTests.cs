namespace Karaokous.Tests;

/// <summary>Checks syllable boundaries, mixed scripts, highlighting and line wrapping.</summary>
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

    [Fact]
    public void ProgressiveHighlightHoldsWhileTheOtherModeShrinks()
    {
        var note = new Syllable(.25, .75, "Test");

        Assert.Equal(1.1, Lyrics.Zoom(note, 1, progressive: true));
        Assert.Equal(1, Lyrics.Zoom(note, 1, progressive: false));
    }

    [Fact]
    public void WrappingAvoidsAFlashingShortRow()
    {
        Syllable[] words = [new(.25, .75, "Test"), new(.75, 1.75, " again")];
        Syllable[] brief = [new(0, .1, "X"), new(.1, 1, " Y")];

        Assert.Collection(Wrap.Rows(words, [100, 100], 160), row => Assert.Single(row), row => Assert.Single(row));
        Assert.Single(Wrap.Rows(brief, [100, 100], 160));
    }

    [Theory]
    [InlineData("あ", "さ", 2)]
    [InlineData("カ", "ラ", 2)]
    [InlineData("明", "日", 2)]
    [InlineData("空", "。", 1)]
    [InlineData("hel", "lo", 1)]
    public void WrappingWithoutSpacesAllowsKanaAndHanBreaksButKeepsPunctuation(string first, string second, int rows)
    {
        Syllable[] notes = [new(0, 1, first), new(1, 2, second)];

        Assert.Equal(rows, Wrap.Rows(notes, [100, 100], 160).Count());
    }
}
