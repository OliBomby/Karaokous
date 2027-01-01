namespace Karaokous.Tests;

/// <summary>Checks chart parsing, recording lookup and catalog refreshes across all supported formats.</summary>
public sealed class ChartTests
{
    [Theory]
    [InlineData("", "1.25", "2.5")]
    [InlineData("#VERSION:1.0.0", "1.25", "2.5")]
    [InlineData("#VERSION:2.0.0", "1250", "2500")]
    public void UltraStarTimeHeadersUseSecondsInternally(string version, string start, string preview)
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        var headers = $"{version}\n#START:{start}\n#PREVIEWSTART:{preview}\n#END:180000\n";
        File.WriteAllText(profile.Main, headers + File.ReadAllText(profile.Main));
        var song = Charts.Read(profile.Main).Song;
        Assert.Equal(1.25, song.Start);
        Assert.Equal(2.5, song.Preview);
        Assert.Equal(180, song.End);
    }

    [Fact]
    public void UltraStarRapAndFreestyleAreItalicAndGoldIsIgnored()
    {
        var chart = UltraStar.Read("""
            #BPM:120
            : 0 4 5 Sing
            F 4 4 5  freely
            * 8 4 5  here
            R 12 4 5  and
            G 16 4 5  there
            E
            """, new());

        var notes = chart.Parts.Single().Lines.Single().Notes;
        Assert.Equal([false, true, false, true, true], notes.Select(note => note.Italic));
        Assert.All(notes, n => Assert.False(n.Bold || n.Underline));
        Assert.Equal(new Syllable(.5, 1, " freely", 5, Italic: true), notes[1]);
    }

    [Fact]
    public void KeywordSearchFoldsAccentsAndWidthAndTracksChangesToMetadata()
    {
        var song = new Song("folder/demo.txt", "Ａｒｔｉｓｔ", "Été", "")
        {
            Genre = "Pop",
            Language = "French",
            Edition = "Live",
            Collection = "Summer",
            Year = "2024",
            Creator = "Mira",
            ProvidedBy = "Studio",
            Comment = "Bonus"
        };
        Assert.True(song.Matches("ete ＰＯＰ artist   ÉTÉ"));
        Assert.True(song.Matches("summer live french 2024 mira bonus studio demo"));
        Assert.True(song.Matches("   "));
        var changed = song with { Title = "Winter" };
        Assert.False(changed.Matches("ete artist"));
        Assert.True(changed.Matches("ART winter"));
        var international = song with { Artist = "Søren", Title = "Straße" };
        Assert.True(international.Matches("strasse soren"));
    }

    [Fact]
    public void ResolvesAudioAndPreservesSyllableBoundaries()
    {
        using var profile = new TestProfile();
        var audio = profile.Audio;
        var (song, chart) = profile.CreateSong();

        Assert.Equal(audio, song.Audio);
        Assert.True(song.Matches("ete"));
        Assert.False(song.Matches("no-match"));
        Assert.InRange(song.Id, 1, 9007199254740991);

        var line = Assert.Single(Assert.Single(chart.Parts).Lines);

        Assert.Equal(.25, line.Start);
        Assert.Equal(1.75, line.End);
        Assert.Equal(" again", line.Notes[1].Text);
    }

    [Fact]
    public void ScansOverlappingRootsAndReloadsCache()
    {
        using var profile = new TestProfile();
        var root = profile.Songs;
        var main = profile.Main;
        var song = profile.CreateSong().Song;

        profile.AddOtherFormats();

        var catalog = new Catalog();

        catalog.Scan([root, root], token: TestContext.Current.CancellationToken);
        Assert.True(catalog.Songs.Length == 4, "overlapping roots and malformed file isolation");
        catalog.Scan([root], token: TestContext.Current.CancellationToken);
        Assert.Equal(song, catalog.Songs.Single(s => s.File == main));
    }

    [Fact]
    public void DuetIncludesSharedLine()
    {
        using var profile = new TestProfile();
        var root = profile.Songs;

        profile.CreateSong();
        profile.AddOtherFormats();

        var duet = Path.Combine(root, "duet.txt");
        var parts = Charts.Read(duet).Chart.Parts;

        Assert.True(parts.Length == 2 && parts.All(p => p.Lines.Length == 2), "duet shared line");
        Assert.True(parts[0].Name == "One" && parts[1].Lines[0].Notes[0].Text == "二", "part identity");
    }

    [Fact]
    public void SingStarAccountsForRests()
    {
        using var profile = new TestProfile();
        var root = profile.Songs;

        profile.CreateSong();
        profile.AddOtherFormats();

        var xml = Path.Combine(root, "song.xml");
        var parsed = Charts.Read(xml);

        Assert.True(parsed.Chart.Sections.Single() == 0 && parsed.Chart.Parts.Single().Lines[0].Start == .5, "SingStar rests and sections");
    }

    [Fact]
    public void MidiStartsAtTickZero()
    {
        using var profile = new TestProfile();
        var root = profile.Songs;

        profile.CreateSong();
        profile.AddOtherFormats();

        var ini = Path.Combine(root, "song.ini");
        var vocal = Charts.Read(ini);

        Assert.True(vocal.Song.Preview == 1.5 && vocal.Chart.Parts.Single().Lines[0].Notes[0].Text == "Test ", "MIDI note at tick zero");
    }

    [Fact]
    public void SingStarDuetKeepsBothSingersOnTheSameTimeline()
    {
        var chart = SingStar.Read("""
            <MELODY Tempo="120" Resolution="Semiquaver">
              <TRACK Name="First"/>
              <TRACK Name="Second"/>
              <SENTENCE Singer="Solo 1">
                <NOTE Duration="4" MidiNote="60" Lyric="Test -"/>
              </SENTENCE>
              <SENTENCE Singer="Solo 2">
                <NOTE Duration="4" MidiNote="61" Lyric="Hold-"/>
              </SENTENCE>
              <SENTENCE Singer="Both">
                <NOTE Duration="4" MidiNote="62" Lyric="Together"/>
              </SENTENCE>
            </MELODY>
            """, new());

        Assert.Equal("Test", chart.Parts[0].Lines[0].Notes[0].Text);
        Assert.Equal("Hold~", chart.Parts[1].Lines[0].Notes[0].Text);
        Assert.Equal(.5, chart.Parts[1].Lines[0].Start);
        Assert.All(chart.Parts, part => Assert.Equal(1, part.Lines[1].Start));
    }
}
