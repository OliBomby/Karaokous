namespace Karaokous.Tests;

public sealed class ChartTests
{
    [Fact]
    public void ResolvesAudioAndPreservesSyllableBoundaries()
    {
        using var profile = new TestProfile();
        var audio = profile.Audio;
        var (song, chart) = profile.CreateSong();

        Assert.True(song.Audio.Equals(audio, StringComparison.OrdinalIgnoreCase) && song.Matches("ete") && !song.Matches("no-match"), "Unicode and file lookup");
        var line = chart.Parts.Single().Lines.Single();
        Assert.True(line.Start == .25 && line.End == 1.75 && line.Notes[1].Text == " again", "gap, BPM change and spaces");
        Assert.True(song.Id is > 0 and < 9007199254740992, "safe chart ID");
        Assert.True(Lyrics.Zoom(line.Notes[0], 1, true) == 1.1 && Lyrics.Zoom(line.Notes[0], 1, false) == 1, "progressive highlight");
        Assert.True(Wrap.Rows(line.Notes, [100, 100], 160).Count() == 2, "wrap at a word");
        Assert.True(Wrap.Rows([new(0, .1, "X"), new(.1, 1, " Y")], [100, 100], 160).Count() == 1, "avoid a flashing short row");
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
        catalog.Scan([root, root]);
        Assert.True(catalog.Songs.Length == 4, "overlapping roots and malformed file isolation");
        catalog.Scan([root]);
        Assert.True(catalog.Songs.Single(s => s.File == main) == song, "catalog cache round trip");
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
}
