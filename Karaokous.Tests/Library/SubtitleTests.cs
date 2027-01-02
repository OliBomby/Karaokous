using System.IO.Compression;

namespace Karaokous.Tests;

/// <summary>Checks how subtitle readers preserve sung text, timing and singer identities.</summary>
public sealed class SubtitleTests
{
    [Fact]
    public void TtmlBreakBetweenPlainWordsPreservesTheParagraphAndItsTiming()
    {
        var chart = Ttml.Read("""<tt><body><div><p begin="1s" end="3s">One<br/>Two</p></div></body></tt>""", new());
        var line = Assert.Single(Assert.Single(chart.Parts).Lines);
        Assert.Equal("One\nTwo", string.Concat(line.Notes.Select(n => n.Text)));
        Assert.Equal(1, line.Start);
        Assert.Equal(3, line.End);
    }

    [Fact]
    public void AssUsesTheSingerLegendAndRenderedSymbolsWithTheOriginalSyllableClock()
    {
        const string script = """
            [V4+ Styles]
            Format: Name, PrimaryColour, SecondaryColour
            Style: Blue,&H00FFFFFF,&H00FF843C
            Style: BlueChoir,&H00FFFFFF,&H00FF843C
            Style: Gold,&H00FFFFFF,&H00008AFF
            Style: Pair,&H00FFFFFF,&H00EB4DC1
            [Events]
            Comment: 0,0:00:00.10,0:00:06.00,who,,0,0,0,karaoke,{\k9999999}{\2c&HFFFFFF&}♣ {\rBlue}First Singer   {\2c&HFFFFFF&}♦ {\rGold}Second Singer\N{\2c&HFFFFFF&}♣ ♦{\rPair} Duet
            Comment: 0,0:00:02.00,0:00:03.00,Blue,C-1,0,0,0,karaoke,{\k50}A{\k50}B
            Comment: 0,0:00:03.00,0:00:04.00,Gold,D-2 (keep together),0,0,0,karaoke,{\k100}C
            Comment: 0,0:00:04.00,0:00:05.00,BlueChoir,A-2,0,0,0,karaoke,{\k100}D
            Comment: 0,0:00:05.00,0:00:06.00,Pair,D-3,0,0,0,karaoke,{\k100}E
            Dialogue: 0,0:00:01.10,0:00:03.25,Blue,C-1,0,0,0,fx,{\k90\fad(300,250)}♣ {\k100}AB
            Dialogue: 0,0:00:02.10,0:00:04.25,Gold,D-2 (keep together),0,0,0,fx,{\k90}♦ {\k100}C
            Dialogue: 0,0:00:03.10,0:00:05.25,BlueChoir,A-2,0,0,0,fx,{\k90}♣ {\k100}D
            Dialogue: 0,0:00:04.10,0:00:06.25,Pair,D-3,0,0,0,fx,{\k90}♣ ♦ {\k100}E
            """;

        var chart = Ass.Read(script, new());
        Assert.Equal(script, chart.Subtitles!.Text);
        Assert.Equal(["First Singer", "Second Singer"], chart.Parts.Select(p => p.Name));
        Assert.Equal(["#3C84FF", "#FF8A00"], chart.Parts.Select(p => p.Color));
        var first = chart.Parts[0].Lines;
        Assert.Equal([2, 4, 5], first.Select(l => l.Start));
        Assert.Equal([2, 2.5], first[0].Notes.Select(n => n.Start));
        Assert.Equal(["♣", "♣", "♣ ♦"], first.Select(l => l.SingerSymbols));
        Assert.Equal(["♦", "♣ ♦"], chart.Parts[1].Lines.Select(l => l.SingerSymbols));
        Assert.All(chart.Parts, part =>
        {
            Assert.False(part.Backing);
            Assert.Equal("#C14DEB", Assert.Single(part.Lines, l => l.Shared).GroupColor);
        });
    }

    [Fact]
    public void RenderedAssSeparatesSingerMarkersFromWordsWithoutMovingTheFirstCue()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,Default,One,0,0,0,,{\k90}★ {\k100}A
            Dialogue: 0,0:00:03.00,0:00:04.00,Default,Two,0,0,0,,{\k100}☆ B
            Dialogue: 0,0:00:04.00,0:00:06.00,Default,,0,0,0,,{\k90}★☆ {\k100}C
            """, new());
        Assert.Equal(["One", "Two"], chart.Parts.Select(p => p.Name));
        Assert.Equal(1.9, chart.Parts[0].Lines[0].Start, 6);
        Assert.Equal("A", Assert.Single(chart.Parts[0].Lines[0].Notes).Text);
        Assert.Equal("B", Assert.Single(chart.Parts[1].Lines[0].Notes).Text);
        Assert.All(chart.Parts, p => Assert.Equal("★ ☆", Assert.Single(p.Lines, l => l.Shared).SingerSymbols));
    }

    [Fact]
    public void UnrelatedSymbolsInOrdinaryAssStayInTheLyrics()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:02.00,Verse,,0,0,0,,♪ A
            Dialogue: 0,0:00:02.00,0:00:03.00,Verse,,0,0,0,,B
            Dialogue: 0,0:00:03.00,0:00:04.00,Chorus,,0,0,0,,♫ C
            Dialogue: 0,0:00:04.00,0:00:05.00,Chorus,,0,0,0,,D
            """, new());
        var lines = Assert.Single(chart.Parts).Lines;
        Assert.Equal(["♪ A", "B", "♫ C", "D"], lines.Select(l => l.Notes[0].Text));
        Assert.All(lines, line => Assert.Empty(line.SingerSymbols));
    }

    [Fact]
    public void AssReadsReorderedFieldsAndMixedOverridesWithoutLosingTimingOrText()
    {
        var chart = Ass.Read("""
            [Events]
            Format: Name, Start, End, Style, Text
            Dialogue: Lead,0:01:02.00,0:01:05.00,Default,{\kt 25\kf 50\i1}One,\h{\i0\K75}two{\ko50}三｜さん
            """, new());
        var part = Assert.Single(chart.Parts);
        Assert.Equal("Lead", part.Name);
        var notes = Assert.Single(part.Lines).Notes;
        Assert.Equal(["One, ", "two", "三"], notes.Select(n => n.Text));
        Assert.Equal([62.25, 62.75, 63.5], notes.Select(n => n.Start));
        Assert.Equal([true, false, false], notes.Select(n => n.Italic));
        Assert.Equal("さん", Assert.Single(notes[^1].Reading).Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1::2")]
    [InlineData("1:2:3:4")]
    [InlineData("00:01:")]
    public void MissingOrExtraTimestampFieldsAreRejected(string value) =>
        Assert.Throws<InvalidDataException>(() => TimedLyrics.Time(value));

    [Fact]
    public void AssUsesSourceTimingAndSkipsAutomationAndDrawings()
    {
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, Fontname, PrimaryColour, SecondaryColour, Bold, Italic
            Style: [Voice 1],Arial,&H00FFFFFF,&H000055FF,-1,0
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Comment: 0,0:00:02.30,0:00:05.00,[Voice 1],,0,0,0,karaoke,{\k50}{\kf20}青|あ{\K30}#|お{\ko50}い
            Dialogue: 0,0:00:02.00,0:00:05.00,Default,,0,0,0,fx,ignored
            Dialogue: 0,0:00:04.50,0:00:05.00,Default,,0,0,0,,{\p1}m 1 1 l 8 8
            Dialogue: 0,0:00:05.00,0:00:07.00,[Voice 2],,0,0,0,,{\kt10\k50}B
            Dialogue: 0,0:00:08.00,0:00:09.00,[Voice 1 & 2],,0,0,0,,Both
            """, new());

        Assert.Equal(["Voice 1", "Voice 2"], chart.Parts.Select(p => p.Name));
        var lead = chart.Parts[0].Lines[0].Notes;
        Assert.Equal(["青", "い"], lead.Select(n => n.Text));
        Assert.Equal(["あ", "お"], lead[0].Reading.Select(n => n.Text));
        Assert.Equal(2.8, lead[0].Start, 6);
        Assert.Equal(3.3, lead[0].End, 6);
        Assert.Null(lead[0].Pitch);
        Assert.True(lead[0].Bold);
        Assert.Equal("#FF5500", chart.Parts[0].Color);
        Assert.Contains("fx,ignored", chart.Subtitles!.Text);
        Assert.Equal(3.3, lead[1].Start, 6);
        Assert.Equal(3.8, lead[1].End, 6);
        Assert.Equal(5.1, chart.Parts[1].Lines[0].Start);
        Assert.All(chart.Parts, p => Assert.True(p.Lines[1].Shared));
    }

    [Fact]
    public void AssKeepsLocalEmphasisAndIgnoresWholeChartBold()
    {
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, Bold, Italic, Underline
            Style: Default,-1,0,0
            [Events]
            Dialogue: 0,0:00:00.00,0:00:04.00,Default,,0,0,0,,{\k100}A{\k100\i1}B{\k100\u1}C{\k100\r}D
            """, new());

        var notes = Assert.Single(Assert.Single(chart.Parts).Lines).Notes;
        Assert.All(notes, n => Assert.False(n.Bold));
        Assert.Equal([false, true, true, false], notes.Select(n => n.Italic));
        Assert.Equal([false, false, true, false], notes.Select(n => n.Underline));
        var plain = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:00.00,0:00:04.00,Default,,0,0,0,,Plain {\b1}loud{\r} quiet
            """, new());
        Assert.Equal([false, true, false], plain.Parts.Single().Lines.Single().Notes.Select(n => n.Bold));
    }

    [Fact]
    public void SustainedChoirWithoutALeadIsSharedButShortAndOverlappingResponsesAreBacking()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:04.00,Default,One,0,0,0,,Lead
            Dialogue: 0,0:00:04.00,0:00:06.00,Default,Two,0,0,0,,Solo
            Dialogue: 0,0:00:01.00,0:00:03.00,Choir,,0,0,0,,Echo
            Dialogue: 0,0:00:03.00,0:00:05.00,Choir,,0,0,0,,Echo
            Dialogue: 0,0:00:08.00,0:00:10.00,Choir,,0,0,0,,Together
            Dialogue: 0,0:00:10.40,0:00:12.40,Choir,,0,0,0,,Again
            Dialogue: 0,0:00:14.00,0:00:15.00,Choir,,0,0,0,,Response
            """, new());
        Assert.Equal(3, chart.Parts.Length);
        Assert.All(chart.Parts.Take(2), p =>
            Assert.Equal(["Together", "Again"], p.Lines.Where(l => l.Shared).Select(l => l.Notes[0].Text)));
        var backing = Assert.Single(chart.Parts, p => p.Backing);
        Assert.Equal(["Echo", "Echo", "Response"], backing.Lines.Select(l => l.Notes[0].Text));
    }

    [Fact]
    public void MugenKeepsNamedSolosTogetherAndSharesOnlyTheUnassignedLeadLines()
    {
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, SecondaryColour
            Style: Viola,&H000000FF
            Style: Viola-furigana,&H000000FF
            Style: Robin,&H00FF0000
            Style: Robin-furigana,&H00FF0000
            [Events]
            Comment: 0,0:00:01.00,0:00:02.03,Viola,,0,0,0,karaoke,{\k103}One
            Comment: 0,0:00:02.00,0:00:03.00,Viola,,0,0,0,karaoke,{\k50}Tw{\k250}o
            Comment: 0,0:00:02.50,0:00:03.00,Robin,,0,0,0,karaoke,{\k50}Echo
            Comment: 0,0:00:03.20,0:00:04.20,Sample KM [Up],,0,0,0,karaoke,{\k100}All
            Comment: 0,0:00:03.30,0:00:04.30,Sample KM [Choir],,0,0,0,karaoke,{\k100}Backing
            Comment: 0,0:00:04.29,0:00:05.29,Sample KM [Choir],,0,0,0,karaoke,{\k100}Again
            Dialogue: 0,0:00:00.10,0:00:02.23,Viola,,0,0,0,fx,Generated copy
            """, new());

        Assert.Equal(["Viola", "Robin", "Choir"], chart.Parts.Select(p => p.Name));
        var first = chart.Parts[0];
        Assert.Equal(["#FF0000", "#0000FF"], chart.Parts.Take(2).Select(p => p.Color));
        Assert.Equal(2, first.Lines[0].End);
        Assert.Equal(2.5, first.Lines[1].Notes[^1].Start);
        Assert.Equal(3, first.Lines[1].End);
        Assert.Equal([3, 2, 2], chart.Parts.Select(p => p.Lines.Length));
        Assert.All(chart.Parts.Take(2), part =>
        {
            Assert.True(part.Lines[^1].Shared);
            Assert.Equal("All", part.Lines[^1].Notes[0].Text);
        });
        Assert.True(chart.Parts[2].Backing);
        Assert.All(chart.Parts[2].Lines, line => Assert.False(line.Shared));
    }

    [Fact]
    public void MugenKeepsSequentialLinesTogetherWhenTheFinalSyllableHasAFixedHold()
    {
        var chart = Ass.Read("""
            [Events]
            Comment: 0,0:00:01.00,0:00:03.00,Sample KM [Up],,0,0,0,karaoke,{\k140}First {\k60}hold
            Comment: 0,0:00:02.56,0:00:04.56,Sample KM [Up],,0,0,0,karaoke,{\k140}Second {\k60}hold
            Comment: 0,0:00:04.33,0:00:06.33,Sample KM [Up],,0,0,0,karaoke,{\k140}Third {\k60}hold
            Comment: 0,0:00:06.27,0:00:08.27,Sample KM [Up],,0,0,0,karaoke,{\k200}Last
            """, new());

        var part = Assert.Single(chart.Parts);
        Assert.Equal([1, 2.56, 4.33, 6.27], part.Lines.Select(l => l.Start));
        Assert.Equal([2.56, 4.33, 6.27, 8.27], part.Lines.Select(l => l.End));
        Assert.Equal(2.4, part.Lines[0].Notes[^1].Start, 6);
    }

    [Fact]
    public void AssTrimsHoldsAcrossNestedResponsesOnTheSamePart()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,Main
            Dialogue: 0,0:00:02.00,0:00:03.00,Default,,0,0,0,,Echo
            Dialogue: 0,0:00:03.96,0:00:06.00,Default,,0,0,0,,Next
            Dialogue: 0,0:00:05.77,0:00:08.00,Default,,0,0,0,,Last
            """, new());

        var part = Assert.Single(chart.Parts);
        Assert.Equal([3.96, 3, 5.77, 8], part.Lines.Select(l => l.End));
        Assert.Equal("Echo", part.Lines[1].Notes[0].Text);
    }

    [Fact]
    public void AssTrimsSharedHoldsAndReadingsOnlyForTheSingerWhoContinues()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,[Voice 1 & 2],,0,0,0,,{\k140}A{\k60}B|b
            Dialogue: 0,0:00:02.60,0:00:04.00,[Voice 1],,0,0,0,,Solo
            """, new());

        Assert.Equal([2.6, 3], chart.Parts.Select(p => p.Lines[0].End));
        Assert.Equal([2.6, 3], chart.Parts.Select(p => p.Lines[0].Notes[^1].Reading[0].End));
    }

    [Theory]
    [InlineData("02.49", "04.00", "Held")] // More than half a second.
    [InlineData("02.60", "02.80", "Held")] // Short interjection inside the hold.
    [InlineData("02.60", "04.00", @"{\k180}First{\k20}Last")] // Another syllable still to sing.
    [InlineData("02.60", "04.00", @"{\k180}A|a{\k20}#|b")] // Another reading still to sing.
    public void AssPreservesConcurrentVocals(string start, string end, string first)
    {
        var chart = Ass.Read($"""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,{first}
            Dialogue: 0,0:00:{start},0:00:{end},Default,,0,0,0,,Other
            """, new());

        var part = Assert.Single(chart.Parts);
        Assert.Equal(2, part.Lines.Length);
        Assert.Equal(3, part.Lines[0].End);
        Assert.True(part.Lines[1].Start < part.Lines[0].End);
    }

    [Fact]
    public void AssKeepsRealOverlapsAndRespectsActorNamesAndOrdinaryFormatting()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,Red,,0,0,0,,One
            Dialogue: 0,0:00:03.00,0:00:05.00,Blue,,0,0,0,,Two
            Dialogue: 0,0:00:04.00,0:00:06.00,Blue,,0,0,0,,Counterpoint
            Dialogue: 0,0:00:06.00,0:00:07.00,Sample KM [Up] - Robin,,0,0,0,,Named
            Dialogue: 0,0:00:07.00,0:00:08.00,Sample KM [Up] - Robin,Viola,0,0,0,,Actor
            """, new());
        Assert.Equal(["P1", "Robin", "Viola"], chart.Parts.Select(p => p.Name));
        Assert.All(chart.Parts, p => Assert.False(p.Backing));
        Assert.Equal([1, 3, 4], chart.Parts[0].Lines.Select(l => l.Start));
    }

    [Fact]
    public void ConcurrentChoirLinesShareOneBackingPart()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:01.00,0:00:02.00,Default,Choir,0,0,0,,Solo
            Dialogue: 0,0:00:03.00,0:00:05.00,Sample KM [cHoIr],Robin,0,0,0,,First
            Dialogue: 0,0:00:04.00,0:00:06.00,Choir,,0,0,0,,Second
            """, new());

        Assert.Equal([false, true], chart.Parts.Select(p => p.Backing));
        Assert.Equal([3, 4], chart.Parts[1].Lines.Select(l => l.Start));
    }

    [Fact]
    public void DuetInATrioOnlyUsesTheNamedParts()
    {
        var chart = Ass.Read("""
            [Events]
            Dialogue: 0,0:00:00.00,0:00:01.00,[Voice 1 & 2],,0,0,0,,{\bord2\blur1\k100}A
            Dialogue: 0,0:00:01.00,0:00:02.00,[Voice 3],,0,0,0,,B
            """, new());
        Assert.Equal(3, chart.Parts.Length);
        Assert.True(chart.Parts[0].Lines[0].Shared);
        Assert.False(chart.Parts[0].Lines[0].Notes[0].Bold);
        Assert.False(Assert.Single(chart.Parts[2].Lines).Shared);
    }

    [Fact]
    public void TtmlGroupsAndExplicitPairsAreDistributedToTheirSingers()
    {
        var chart = Ttml.Read("""
            <tt xmlns:m="urn:metadata">
              <head><metadata>
                <m:agent xml:id="v1" type="person"><m:name>One</m:name></m:agent>
                <m:agent xml:id="v2" type="person"><m:name>Two</m:name></m:agent>
                <m:agent xml:id="v3" type="person"><m:name>Three</m:name></m:agent>
                <m:agent xml:id="all" type="group"/>
              </metadata></head>
              <body><div>
                <p m:agent="v1 v2" begin="1s" end="2s">Pair</p>
                <p m:agent="all" begin="3s" end="4s">Chorus</p>
              </div></body>
            </tt>
            """, new());

        Assert.Equal(["One", "Two", "Three"], chart.Parts.Select(p => p.Name));
        Assert.Equal([2, 2, 1], chart.Parts.Select(p => p.Lines.Length));
        Assert.All(chart.Parts, p => Assert.Equal("Chorus", p.Lines[^1].Notes[0].Text));
    }

    [Fact]
    public void TtmlInheritsSingerColorAndKeepsLocalEmphasis()
    {
        var chart = Ttml.Read("""
            <tt xmlns:tts="http://www.w3.org/ns/ttml#styling">
              <head><styling><style xml:id="strong" tts:fontWeight="bold" tts:textDecoration="underline"/></styling></head>
              <body tts:color="#8855AA"><div><p begin="1s" end="3s"><span style="strong" end="2s">One</span>
                <span tts:fontStyle="italic" begin="2s">Two</span></p></div></body>
            </tt>
            """, new());
        var part = Assert.Single(chart.Parts);
        Assert.Equal("#8855AA", part.Color);
        var notes = Assert.Single(part.Lines).Notes;
        Assert.True(notes[0].Bold && notes[0].Underline);
        Assert.False(notes[1].Bold || notes[1].Underline);
        Assert.True(notes[1].Italic);
    }

    [Fact]
    public void TtmlReadsPictographicAliasesAndSeparateTranslationLines()
    {
        var chart = Ttml.Read("""
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:m="http://www.w3.org/ns/ttml#metadata">
              <head><metadata>
                <m:agent xml:id="one" type="character"><m:name type="alias">★</m:name><m:name type="full">A</m:name></m:agent>
                <m:agent xml:id="two" type="person"><m:name>B</m:name><m:name type="alias">Bee</m:name></m:agent>
              </metadata></head>
              <body><div>
                <p m:agent="one two" begin="1s" end="3s">Hola</p>
                <p m:role="x-translation" xml:lang="en" begin="0.5s" end="2s">Hello<br/>there!</p>
              </div></body>
            </tt>
            """, new());
        Assert.Equal(["A", "B"], chart.Parts.Select(p => p.Name));
        Assert.All(chart.Parts, p => Assert.Equal("★", Assert.Single(p.Lines).SingerSymbols));
        Assert.Equal(new Translation(.5, 2, "en", "Hello\nthere!"), Assert.Single(chart.Translations));
    }

    [Fact]
    public void TtmlSeparatesTranslationsFromPronunciationBackingAndSingers()
    {
        var tags = new Dictionary<string, string>();
        var chart = Ttml.Read("""
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:m="urn:metadata" xmlns:s="urn:styling"
                xmlns:i="urn:itunes" xml:lang="ja">
              <head><metadata>
                <m:agent xml:id="v1"><m:name>Lead</m:name></m:agent>
                <m:meta key="musicName" value="Colors"/>
                <translation xml:lang="de"><text for="L1">Blau</text></translation>
              </metadata></head>
              <body><div i:song-part="verse">
                <p i:key="L1" m:agent="v1" begin="00:02.0" end="4s">
                  <span s:ruby="container"><span s:ruby="base">青</span><span s:ruby="text" begin="2s" end="2400ms">あ</span><span s:ruby="text" begin="2.4s" end="3s">お</span></span> <span begin="3s" dur="1s">空</span>
                  <span m:role="x-translation" xml:lang="en">Blue</span>
                  <span m:role="x-roman">ao</span>
                  <span m:role="x-bg" begin="2.5s" end="3.5s">Echo</span>
                </p>
              </div></body>
            </tt>
            """, tags);
        Assert.Equal("Colors", tags["TITLE"]);
        Assert.Equal(["Lead", "Backing"], chart.Parts.Select(p => p.Name));
        Assert.True(chart.Parts[1].Backing);
        Assert.Equal([2d], chart.Sections);
        var line = Assert.Single(chart.Parts[0].Lines);
        Assert.Equal(["青 ", "空"], line.Notes.Select(n => n.Text));
        Assert.Equal(2.4, line.Notes[0].Reading[1].Start);
        Assert.Equal(4, line.End);
        var display = new LyricPreferences { Primary = PrimaryText.Romanization };
        Assert.Equal("ao", Assert.Single(display.Main(line)).Text);
        Assert.Contains(new Translation(2, 4, "de", "Blau"), chart.Translations);
        Assert.Contains(new Translation(2, 4, "en", "Blue"), chart.Translations);
        Assert.Single(line.Romanization);
        display.Primary = PrimaryText.Reading;
        Assert.Equal("あお 空", string.Concat(display.Main(line).Select(n => n.Text)));
    }

    [Fact]
    public void EnhancedLrcAppliesTheOffsetToWordsAndRepeatedLines()
    {
        var chart = Lrc.Read("""
            [offset:100]
            [00:01.00]<00:01.00>One <00:01.60>two<00:02.50>
            [00:03.00][00:04.00]Echo
            """, new(), 6);

        var rows = Assert.Single(chart.Parts).Lines;
        Assert.Equal(3, rows.Length);
        Assert.Equal(.9, rows[0].Start);
        Assert.Equal(1.5, rows[0].Notes[1].Start);
        Assert.Equal(2.4, rows[0].End);
        Assert.Equal(5.9, rows[2].End);
    }

    [Fact]
    public void StandaloneChartsUseMatchingVideoForBothStreams()
    {
        using var profile = new TestProfile();
        string file = Path.Combine(profile.Songs, "Studio - Sample.ass");
        string movie = Path.ChangeExtension(file, ".mp4");
        File.WriteAllBytes(profile.Audio, []);
        File.WriteAllBytes(movie, []);
        File.WriteAllText(file, "[Events]\nDialogue: 0,0:00:00.50,0:00:01.80,Default,,0,0,0,,Cue");
        var (song, chart) = Charts.Read(file);
        Assert.Equal("Studio", song.Artist);
        Assert.Equal(movie, song.Audio);
        Assert.Equal(movie, song.Video);
        Assert.Null(chart.Parts[0].Lines[0].Notes[0].Pitch);
    }

    [Fact]
    public void KbpIgnoresStaticCaptionsAndKeepsSyncTimes()
    {
        var chart = KaraokeBuilder.Read("""
            PAGEV2
            C/a/0/0/0/0/0
            Title/10/20/0
            L/A/1/1/5/5/0
            One /50/100/0
            two/100/130/0
            """, new());
        var line = Assert.Single(Assert.Single(chart.Parts).Lines);
        Assert.Equal(.5, line.Start);
        Assert.Equal(1.3, line.End);
        Assert.Equal("One two", string.Concat(line.Notes.Select(n => n.Text)));

    }

    [Fact]
    public void KfnExtractsOnlyRecognizedTracksUnderTheProfile()
    {
        using var profile = new TestProfile();
        string project = Path.Combine(profile.Songs, "test.kfn");
        using (var zip = ZipFile.Open(project, ZipArchiveMode.Create))
        {
            using (var text = new StreamWriter(zip.CreateEntry("Song.ini").Open()))
                text.Write("[General]\nTitle=Test\n[Eff1]\nText0=Test/ing one\nSync0=50,75,100,200");
            using (var stream = zip.CreateEntry("../audio.mp3").Open())
                stream.WriteByte(42);
            zip.CreateEntry("../unknown.exe");
        }
        var (song, chart) = Charts.Read(project);
        Assert.StartsWith(Path.Combine(Storage.Home, "kfn"), song.Audio);
        Assert.Equal("Test", song.Title);
        Assert.Equal([.5, .75, 1], chart.Parts[0].Lines[0].Notes.Select(n => n.Start));
        Assert.False(File.Exists(Path.Combine(Storage.Home, "unknown.exe")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BinaryKfnRequiresUnprotectedEntries(bool protectedEntry)
    {
        using var profile = new TestProfile();
        string path = Path.Combine(profile.Songs, "sample.kfn");
        byte[] ini = "[Eff1]\nText0=Test\nSync0=50,100"u8.ToArray();
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            void Entry(string name, int size, int offset)
            {
                writer.Write(name.Length);
                writer.Write(System.Text.Encoding.ASCII.GetBytes(name));
                writer.Write(0);
                writer.Write(size);
                writer.Write(offset);
                writer.Write(size);
                writer.Write(protectedEntry ? 1 : 0);
            }

            writer.Write("KFNBENDH"u8);
            writer.Write((byte)1);
            writer.Write(0);
            writer.Write(2);
            Entry("Song.ini", ini.Length, 0);
            Entry("main.mp3", 1, ini.Length);
            writer.Write(ini);
            writer.Write((byte)42);
        }

        if (protectedEntry)
        {
            Assert.Throws<InvalidDataException>(() => Charts.Read(path));
            Assert.False(Directory.Exists(Path.Combine(Storage.Home, "kfn")));
        }
        else
        {
            var (song, chart) = Charts.Read(path);
            Assert.Equal(42, File.ReadAllBytes(song.Audio).Single());
            Assert.Equal(.5, chart.Parts[0].Lines[0].Start);
        }
    }
}
