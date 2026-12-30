namespace Karaokous.Tests;

public sealed class ChartLayoutTests
{
    [Fact]
    public void AssUsesStyleAndEventMarginsInScriptCoordinates()
    {
        var chart = Ass.Read("""
            [Script Info]
            PlayResX: 1000
            PlayResY: 500
            [V4+ Styles]
            Format: Name, Alignment, MarginL, MarginR, MarginV
            Style: Lead,7,30,50,10
            [Events]
            Dialogue: 0,0:00:00.00,0:00:01.00,Lead,,0,0,20,,Top
            Dialogue: 0,0:00:01.00,0:00:02.00,Lead,,0,70,0,,{\an3}Bottom
            Dialogue: 0,0:00:02.00,0:00:03.00,Lead,,0,0,0,,{\a10}Center
            """, new());

        var lines = Assert.Single(chart.Parts).Lines;
        Assert.Equal((.03, .04), lines[0].Position!.At(0));
        Assert.Equal(.92, lines[0].Position!.Width, 6);
        Assert.Equal(3, lines[1].Position!.Alignment);
        Assert.Equal(.93, lines[1].Position!.X, 6);
        Assert.Equal(.98, lines[1].Position!.Y, 6);
        Assert.Equal(5, lines[2].Position!.Alignment);
        Assert.Equal(.49, lines[2].Position!.X, 6);
        Assert.Equal(.5, lines[2].Position!.Y);
    }

    [Fact]
    public void ExplicitCoordinatesAndTimedMovementRespectAlignmentAndTheEventClock()
    {
        var chart = Ass.Read("""
            [Script Info]
            PlayResX: 0
            PlayResY: 0
            [Events]
            Dialogue: 4,0:00:00.00,0:00:01.00,Default,,0,0,0,,{\pos(96,216)\an5}Fixed
            Dialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,{\an8\move(0,0,384,288,500,1500)}Moving
            Dialogue: 0,0:00:04.00,0:00:05.00,Default,,0,0,0,,{\pos(NaN,10)}Invalid
            """, new());

        var lines = Assert.Single(chart.Parts).Lines;
        var pinned = lines[0].Position!;
        Assert.True(pinned.Pinned);
        Assert.Equal(4, pinned.Layer);
        Assert.Equal(5, pinned.Alignment);
        Assert.Equal((.25, .75), pinned.At(.5));
        var moving = lines[1].Position!;
        Assert.Equal((0d, 0d), moving.At(1.4));
        Assert.Equal((.5, .5), moving.At(2));
        Assert.Equal((1d, 1d), moving.At(2.6));
        Assert.Null(lines[2].Position);
    }

    [Fact]
    public void MugenUsesTheMatchingDisplayWindowAndKeepsSourceSyllablesAndHardBreaks()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read("""
            [Events]
            Comment: 1,0:00:02.00,0:00:04.00,Sample KM [Up],,0,0,0,karaoke,{\k100}A\N{\k100}B
            Dialogue: 0,0:00:01.00,0:00:04.20,Sample KM [Up],,0,0,0,fx,Other
            Dialogue: 0,0:00:01.10,0:00:04.20,Sample KM [Up],,0,0,0,fx,{\k90}{\k100}A\N{\k100}B
            """, new());

        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var positions = new ChartLayout(chart.Parts, settings);
        Assert.Empty(positions.Visible(layout, 768, 1.05));
        var lines = positions.Visible(layout, 768, 1.2);
        Assert.Equal(2, lines.Count);
        Assert.Equal("A", lines[0].Row.Notes[0].Text);
        Assert.Equal(2, lines[0].Row.Start);
        Assert.Equal(3, lines[1].Row.Start);
        Assert.True(lines[0].Y < lines[1].Y);
        Assert.Equal(2, positions.Visible(layout, 768, 4.1).Count);
        Assert.Empty(positions.Visible(layout, 768, 4.2));

        var ordinary = Assert.Single(layout.Panels(768)[0].Rows);
        Assert.Equal("A B", string.Concat(ordinary.Notes.Select(n => n.Text)));
    }

    [Fact]
    public void TtmlInheritsRegionAndTextAlignmentWithPixelAndPercentageUnits()
    {
        var chart = Ttml.Read("""
            <tt xmlns:tts="urn:tts" tts:extent="1000px 500px">
              <head>
                <styling><style xml:id="box" tts:origin="100px 100px" tts:extent="50% 40%"/></styling>
                <layout><region xml:id="right" style="box" tts:displayAlign="after"/></layout>
              </head>
              <body><div region="right" tts:textAlign="end">
                <p begin="1s" end="2s">One</p>
                <p begin="2s" end="3s" tts:textAlign="center">Two</p>
              </div></body>
            </tt>
            """, new());
        var lines = Assert.Single(chart.Parts).Lines;
        var first = lines[0].Position!;
        Assert.Equal(3, first.Alignment);
        Assert.Equal(.5, first.Width);
        Assert.Equal(.6, first.X, 6);
        Assert.Equal(.6, first.Y, 6);
        Assert.Equal(2, lines[1].Position!.Alignment);
        Assert.Equal(.35, lines[1].Position!.X, 6);
    }

    [Fact]
    public void SharedEventsRenderOnceAndOverlappingAlignedLinesStackWithoutChangingOnSeek()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, Alignment
            Style: [Voice 1 & 2],8
            Style: [Voice 1],8
            Style: [Voice 2],8
            [Events]
            Dialogue: 0,0:00:00.00,0:00:02.00,[Voice 1 & 2],,0,0,0,,Together
            Dialogue: 0,0:00:01.80,0:00:03.00,[Voice 1],,0,0,0,,Solo
            Dialogue: 0,0:00:01.80,0:00:03.00,[Voice 2],,0,0,0,,{\an5\pos(192,144)}Pinned
            """, new());

        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var positions = new ChartLayout(chart.Parts, settings);
        Assert.Equal(2, chart.Parts.Length);
        Assert.Single(positions.Visible(layout, 768, 1));
        var overlap = positions.Visible(layout, 768, 1.9).ToArray();
        Assert.Equal(3, overlap.Length);
        Assert.True(overlap[0].Y < overlap[1].Y);
        Assert.Equal((Canvas.Width / 2d, 384d), (overlap[2].X, overlap[2].Y));
        Assert.Equal(overlap[1].Y, positions.Visible(layout, 768, 2.5)[0].Y);
        Assert.Equal(overlap, positions.Visible(layout, 768, 1.9).ToArray());
        settings.LyricSize = 150;
        Assert.Equal(1.5, positions.Visible(layout, 360, 1.9)[0].Scale);
    }

    [Fact]
    public void ChartPositionsReplaceSingerPanelsOnlyWhenAvailableAndEnabled()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        var phrase = new Phrase([new(1, 3, "Together")]) { Shared = true };
        var positioned = phrase with { Position = new(1, 3, .25, .25, 5) };
        byte[] Draw(Phrase cue, bool chart, double time)
        {
            settings.Lyrics.ChartPositions = chart;
            using var lyrics = new Lyrics(canvas, [new Part("P1", [cue]), new Part("P2", [cue])], settings);
            surface.Begin(SkiaSharp.SKColors.White);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        Assert.False(settings.Lyrics.ChartPositions);
        var standard = Draw(phrase, false, 1.5);
        Assert.Equal(standard, Draw(positioned, false, 1.5));
        Assert.Equal(standard, Draw(phrase, true, 1.5));
        Assert.DoesNotContain(Draw(positioned, true, .5), b => b != 255);
        var placed = Draw(positioned, true, 1.5);
        Assert.NotEqual(standard, placed);
        int half = surface.Bitmap.RowBytes / 2;
        int y = surface.Bitmap.Height / 4 * surface.Bitmap.RowBytes;
        Assert.Contains(placed[y..(y + half)], b => b < 255);
        Assert.DoesNotContain(placed[(placed.Length / 2)..], b => b < 255);
    }

    [Fact]
    public void ChoirReceivesTheSameSizeAndUpcomingLinesAsALead()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        var part = new Part("Singer", [new([new(0, 2, "First")]), new([new(2, 4, "Next")])]);
        byte[] Draw(bool backing)
        {
            using var lyrics = new Lyrics(canvas, [part, part with { Backing = backing }], settings);
            surface.Begin();
            lyrics.Draw(1.5);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }
        Assert.Equal(Draw(false), Draw(true));
    }
}
