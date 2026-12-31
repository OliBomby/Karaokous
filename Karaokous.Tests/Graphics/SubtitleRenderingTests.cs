using SkiaSharp;

namespace Karaokous.Tests;

public sealed class SubtitleRenderingTests
{
    const string Script = """
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 640
        PlayResY: 360
        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
        Style: Default,Arial,40,&H000000FF,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,1,0,7,10,10,10,1
        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Dialogue: 0,0:00:01.00,0:00:05.00,Default,Lead,0,0,0,,{\move(20,40,500,40)}Test
        """;

    [Fact]
    public void LiveSwitchUsesOriginalMovementAtCurrentTimeAndLeavesPreferenceAlone()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read(Script, new());
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(640, 360);
        using var display = new LyricDisplay(canvas, settings, chart, chart.Parts, false);

        SKColor[] At(double time)
        {
            surface.Begin(SKColors.Black);
            display.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels;
        }

        Assert.Equal(RenderingMode.Karaokous, display.Mode);
        var original = At(1.25);
        Assert.Equal("Subtitles", display.Toggle());
        var first = At(1.25);
        Assert.Contains(first[..(640 * 150)], c => c.Red > 200 && c.Green < 20);
        Assert.DoesNotContain(first.Skip(640 * 150), c => c.Red > 0);
        static double Center(SKColor[] pixels) => pixels.Select((color, i) => (color, i))
            .Where(p => p.color.Red > 200).Average(p => p.i % 640);
        Assert.True(Center(first) < 160);
        Assert.True(Center(At(4.75)) > 480);
        Assert.DoesNotContain(At(5.1), c => c.Red > 0);
        Assert.Equal(first, At(1.25));
        Assert.Equal(RenderingMode.Karaokous, settings.Lyrics.Rendering);
        Assert.Equal("Karaokous", display.Toggle());
        Assert.Equal(original, At(1.25));
        display.Toggle();
        surface.Resize(1280, 720);
        Assert.True(At(1.25).Count(c => c.Red > 200) > 2 * first.Count(c => c.Red > 200));
    }

    [Fact]
    public void FilteredAndUnsupportedChartsStayInKaraokousMode()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read(Script, new());
        var settings = new Settings();
        settings.Lyrics.Rendering = RenderingMode.Subtitles;
        using var canvas = new Canvas(settings);
        using var selected = new LyricDisplay(canvas, settings, chart, chart.Parts, true);
        Assert.Contains("Single singer", selected.Toggle());
        Assert.Equal(RenderingMode.Karaokous, selected.Mode);
        using var plain = new LyricDisplay(canvas, settings, chart with { Subtitles = null }, chart.Parts, false);
        Assert.Contains("unavailable", plain.Toggle());
        Assert.Equal(RenderingMode.Karaokous, plain.Mode);
        using var full = new LyricDisplay(canvas, settings, chart, chart.Parts, false);
        Assert.Equal(RenderingMode.Subtitles, full.Mode);
    }

    [Fact]
    public void TtmlConversionKeepsKaraokeTimingAndFallsBackForUnmatchedContent()
    {
        using var profile = new TestProfile();
        var chart = Ttml.Read("""
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:tts="http://www.w3.org/ns/ttml#styling">
              <body><div><p begin="0:00:01.000" end="0:00:04.000" tts:color="blue"><span begin="0:00:01.000" end="0:00:02.500">Test</span> <span begin="0:00:02.500" end="0:00:04.000">Line</span></p></div></body>
            </tt>
            """, new());
        var script = chart.Subtitles!.ToAss(chart.Parts);
        Assert.NotNull(script);
        Assert.Contains(@"\k150", script);
        Assert.Contains("0:00:01.00,0:00:04.00", script);
        Assert.Null(chart.Subtitles.ToAss([new("Other", [new([new(1, 4, "Missing")])])]));

        var settings = new Settings();
        settings.Lyrics.Rendering = RenderingMode.Subtitles;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var display = new LyricDisplay(canvas, settings, chart, chart.Parts, false);
        Assert.Equal(RenderingMode.Subtitles, display.Mode);
        int HighlightedPixels(double time)
        {
            surface.Begin(SKColors.Black);
            display.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Count(c => c.Blue > 150 && c.Red < 100);
        }

        Assert.True(HighlightedPixels(1.5) > 0);
        Assert.True(HighlightedPixels(3.5) > HighlightedPixels(1.5));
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
