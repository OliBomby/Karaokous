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
        Assert.Equal(combined ? 2 : 3, arrangement.Panels.Length);
        Assert.Equal(combined ? 2 : 1, arrangement.Panels[0].Lines.Length);
        var colors = Singers.Select(s => arrangement.Accent(s.Lines[0])!.Value).ToArray();
        Assert.Equal(LyricStyles.Parse("#FF5566"), colors[0]);
        Assert.Equal(3, colors.Distinct().Count());
        var layout = new LyricLayout(canvas.Text, arrangement.Panels, settings, arrangement);
        var row = layout.Panels(768)[0].Rows[0];
        var ink = row.Current.Inks[0];
        Assert.Equal(combined ? colors[0] : LyricStyles.Parse(p.Current), ink.Normal.Fill);
        Assert.Equal(combined ? LyricStyles.Parse(p.Highlight) : colors[0], ink.Active.Fill);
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
        Assert.Null(arrangement.Accent(group));
        Assert.Equal(group, Assert.Single(Assert.Single(arrangement.Chorus).Lines));
        var layout = new LyricLayout(canvas.Text, arrangement.Chorus, settings, arrangement, center: true);
        var panel = layout.Panels(768)[0];
        Assert.Equal(384, panel.Y);
        Assert.Equal(1, panel.Scale);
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
