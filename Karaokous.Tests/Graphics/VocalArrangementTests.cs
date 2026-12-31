namespace Karaokous.Tests;

public sealed class VocalArrangementTests
{
    static readonly Part[] Singers = [
        new("One", [new([new(0, 1, "First")])]) { Color = "#FF5566" },
        new("Two", [new([new(1, 2, "Second")])]) { Color = "#FF5566" },
        new("Three", [new([new(1.4, 3, "Third")])])
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CombinedColorsAreVisibleBeforeTheCueAndSeparateColorsOnlyDuringIt(bool combined)
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var p = settings.Lyrics;
        p.SingerColors = SingerColorMode.Chart;
        p.Layout = combined ? SingerLayout.Combined : SingerLayout.Separate;
        p.Current = "#FFFFFF";
        p.Highlight = "#FFFF00";
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, p);
        var arrangement = new VocalArrangement(Singers, p, styles);
        Assert.Equal(combined, arrangement.Combined);
        Assert.Equal(combined ? 1 : 3, arrangement.Panels.Length);
        Assert.Equal(combined ? 3 : 1, arrangement.Panels[0].Lines.Length);
        var colors = Singers.Select(s => arrangement.Accent(s.Lines[0])!.Value).ToArray();
        Assert.Equal(LyricStyles.Parse("#FF5566"), colors[0]);
        Assert.Equal(3, colors.Distinct().Count());
        var layout = new LyricLayout(canvas.Text, arrangement.Panels, settings, arrangement);
        var row = layout.Panels(768)[0].Rows[0];
        var ink = row.Current.Inks[0];
        Assert.Equal(combined ? colors[0] : LyricStyles.Parse(p.Current), ink.Normal.Fill);
        Assert.Equal(combined ? System.Drawing.Color.White : colors[0], ink.Active.Fill);
        Assert.NotEqual(ink.Normal.Fill, row.Preview.Inks[0].Normal.Fill);
    }

    [Fact]
    public void AutomaticCombinesLargerCastsWithColorsAndKeepsOneCentralGroupLine()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var p = settings.Lyrics;
        var styles = new LyricStyles(canvas.Text, p);
        var group = new Phrase([new(4, 6, "All")]) { Shared = true };
        var parts = Singers.Select(s => s with { Lines = [.. s.Lines, group] }).ToArray();
        VocalArrangement Arrange(Part[] voices) => new(voices, p, styles);
        Assert.False(Arrange(parts).Combined);
        p.SingerColors = SingerColorMode.Automatic;
        Assert.False(Arrange(parts[..2]).Combined);
        var arrangement = Arrange(parts);
        Assert.True(arrangement.Combined);
        var timeline = Assert.Single(arrangement.Panels);
        var shared = Assert.Single(timeline.Lines, l => l.Shared);
        Assert.True(arrangement.Everyone(shared));
        Assert.Null(arrangement.Accent(shared));
        p.Highlight = "#FFFF00";
        var layout = new LyricLayout(canvas.Text, arrangement.Panels, settings, arrangement);
        var row = layout.Panels(768)[0].Rows[^1];
        Assert.Equal(LyricStyles.Parse(p.Highlight), row.Current.Inks[0].Active.Fill);
    }

    [Fact]
    public void CombinedOnlyStacksVoicesWhileTheyOverlapAndRestoresTheSoloAnchorOnSeek()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Layout = SingerLayout.Combined;
        settings.Lyrics.Upcoming = 0;
        settings.Lyrics.Zoom = 100;
        settings.Lyrics.Transition = LineTransition.Instant;
        settings.Lyrics.Highlight = "#FFFF00";
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        Part[] parts = [
            new("First", [new([new(0, 7, "Hold")])]),
            new("Second", [new([new(2, 4, "Echo")])]),
            new("Backing", [new([new(12, 14, "Later")])]) { Backing = true }
        ];
        using var lyrics = new Lyrics(canvas, parts, settings);
        int[] WhitePixels(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Select((c, i) => (c, i))
                .Where(p => p.c.Red > 220 && p.c.Green > 220 && p.c.Blue > 220).Select(p => p.i).ToArray();
        }

        var solo = WhitePixels(1);
        Assert.NotEmpty(solo);
        Assert.True(solo.Min() / Canvas.Width > 550);
        var both = WhitePixels(3);
        Assert.True(both.Min() / Canvas.Width < solo.Min() / Canvas.Width - 40);
        Assert.Equal(solo, WhitePixels(5));
        Assert.Equal(both, WhitePixels(3));
    }

    [Fact]
    public void CombinedTrimsBriefHoldsAcrossSingersWithoutEditingTheChart()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Layout = SingerLayout.Combined;
        using var canvas = new Canvas(settings);
        var parts = new Part[] {
            new("First", [new([new(0, 2.04, "First")])]),
            new("Next", [new([new(2, 4, "Next")])])
        };
        var arrangement = new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics));
        var lines = Assert.Single(arrangement.Panels).Lines;
        Assert.Equal(2, lines[0].End);
        Assert.Equal(2.04, parts[0].Lines[0].End);
        Assert.NotNull(arrangement.Accent(lines[0]));
        Assert.NotEqual(arrangement.Accent(lines[0]), arrangement.Accent(lines[1]));
    }

    [Fact]
    public void SeparatePanelsRenderEveryoneOnceAtFullSizeAndKeepSubgroupsDistinct()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var group = new Phrase([new(4, 6, "All")]) { Shared = true };
        var parts = Singers.Select(s => s with { Lines = [.. s.Lines, group] }).ToArray();
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);

        byte[] Draw(Part[] singers)
        {
            using var lyrics = new Lyrics(canvas, singers, settings);
            surface.Begin();
            lyrics.Draw(5);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        settings.Lyrics.Layout = SingerLayout.Separate;
        var actual = Draw(parts);
        settings.Lyrics.Layout = SingerLayout.Combined;
        Assert.Equal(actual, Draw(parts));
        settings.Lyrics.SingerColors = SingerColorMode.Off;
        settings.Centered = true;
        Assert.Equal(Draw([new Part("Group", [group])]), actual);

        parts[2] = Singers[2];
        settings.Lyrics.Layout = SingerLayout.Combined;
        var arrangement = new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics));
        Assert.Empty(arrangement.Chorus);
        var pair = arrangement.Panels.SelectMany(p => p.Lines).Where(p => p.Shared);
        Assert.Equal(2, pair.Select(arrangement.Accent).Distinct().Count());
    }

    [Fact]
    public void MugenKeepsDistinctChartShadesAndUsesEstablishedSingerStylesForConflictingActors()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Layout = SingerLayout.Combined;
        options.SingerColors = SingerColorMode.Chart;
        using var canvas = new Canvas(settings);
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, PrimaryColour, SecondaryColour
            Style: Singer A,&H00FFFFFF,&H00FFA52B
            Style: Singer A-furigana,&H00FFFFFF,&H00FFA52B
            Style: Singer B,&H00FFFFFF,&H00FF7000
            Style: Singer B-furigana,&H00FFFFFF,&H00FF7000
            [Events]
            Comment: 0,0:00:00.00,0:00:01.00,Singer A,Singer A,0,0,0,karaoke,One
            Comment: 0,0:00:01.00,0:00:02.00,Singer B,Singer B,0,0,0,karaoke,Two
            Comment: 0,0:00:02.00,0:00:03.00,Singer B,Singer A,0,0,0,karaoke,Three
            Comment: 0,0:00:03.00,0:00:04.00,Singer A,Singer A effect,0,0,0,karaoke,Four
            """, new());

        Assert.Equal(["Singer A", "Singer B"], chart.Parts.Select(p => p.Name));
        var arrangement = new VocalArrangement(chart.Parts, options, new LyricStyles(canvas.Text, options));
        var lines = Assert.Single(arrangement.Panels).Lines;
        Assert.Equal(["#2BA5FF", "#0070FF", "#0070FF", "#2BA5FF"],
            lines.Select(line => $"#{arrangement.Accent(line)!.Value.ToArgb() & 0xFFFFFF:X6}"));
    }

    [Fact]
    public void EmphasisCanBeDisabledAsOneSetting()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Weight = 400;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, settings.Lyrics);
        var note = new Syllable(0, 1, "Test", Italic: true, Bold: true, Underline: true);
        LyricStyles.Ink Resolve() => styles.Resolve(null, false, note, styles.Theme(false), false);
        var marked = Resolve();
        Assert.True(marked.Italic && marked.Normal.Underline && marked.Active.Underline);
        Assert.Equal(700, marked.Normal.Weight);
        settings.Lyrics.TextEmphasis = false;
        var plain = Resolve();
        Assert.False(plain.Italic || plain.Normal.Underline || plain.Active.Underline);
        Assert.Equal(400, plain.Normal.Weight);
    }
}
