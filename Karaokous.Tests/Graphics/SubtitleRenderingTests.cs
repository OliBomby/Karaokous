using SkiaSharp;

namespace Karaokous.Tests;

/// <summary>Checks layout and timing for alternate scripts and translations.</summary>
public sealed class SubtitleRenderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LongLineTimedLyricsAndTranslationsFitWithinTheBitmapLimit(bool wrap)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Wrap = wrap, Shadow = false };
        settings.Lyrics.TranslationAbove = true;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        string line = string.Join(" ", Enumerable.Repeat("Long", 60));
        Chart[] charts = [
            Lrc.Read("[00:01.00]" + line, new(), 10),
            Ttml.Read($"""<tt><body><div><p begin="1s" end="3s">{line}</p></div></body></tt>""", new()),
            Ass.Read($"""
                [Events]
                Dialogue: 0,0:00:01.00,0:00:04.00,Default,Lead,0,0,0,,One
                Comment: 0,0:00:01.00,0:00:04.00,Caption,,0,0,0,translation:en,{line}
                """, new())
        ];

        foreach (var chart in charts)
        {
            using var lyrics = new Lyrics(canvas, chart.Parts, settings, chart.Translations);
            surface.Begin();
            lyrics.Draw(2);
            canvas.End();
            Assert.Contains(surface.Bitmap.Pixels, pixel => pixel.Red > 0);
        }
    }

    const string Multilingual = """
        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Comment: 0,0:00:01.00,0:00:03.00,Voice,A,0,0,0,karaoke,{\k100}空|そ{\k100}#|ら
        Comment: 0,0:00:01.00,0:00:03.00,Voice,A,0,0,0,romanization,{\kf100}so{\kf100}ra
        Comment: 0,0:00:00.50,0:00:02.30,Caption,,0,0,0,translation:en,{\an8}Blue\Nsky
        Comment: 0,0:00:00.50,0:00:02.30,Caption,,0,0,0,translation:de,Himmel
        """;

    [Fact]
    public void AlternateScriptsKeepTheirClocksWithoutAddingSingers()
    {
        var chart = Ass.Read(Multilingual, new());
        var part = Assert.Single(chart.Parts);
        var phrase = Assert.Single(part.Lines);
        Assert.Equal("A", part.Name);
        Assert.Equal(2, Assert.Single(phrase.Notes).Reading.Length);
        Assert.Equal(["so", "ra"], phrase.Romanization.Select(s => s.Text));
        Assert.Equal([1d, 2d], phrase.Romanization.Select(s => s.Start));
        Assert.Equal(new Translation(.5, 2.3, "en", "Blue\nsky"), chart.Translations[0]);
        Assert.Null(chart.Subtitles);
    }

    [Fact]
    public void TranslationIsOptionalAndFollowsLanguagePositionAndSize()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read(Multilingual, new());
        var settings = new Settings();
        var p = settings.Lyrics;
        Assert.False(p.TranslationAbove);
        Assert.Equal("en", p.TranslationLanguage);
        Assert.Equal(TranslationPosition.Top, p.TranslationPosition);
        p.PreviewSeconds = 0;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(960, 540);
        int Ink(double time, bool top = true)
        {
            using var display = new LyricDisplay(canvas, settings, chart, chart.Parts, true);
            surface.Begin(SKColors.Black);
            display.Draw(time);
            canvas.End();
            int half = 960 * 270;
            return surface.Bitmap.Pixels.Skip(top ? 0 : half).Take(half).Count(c => c.Red > 10);
        }

        Assert.Equal(0, Ink(.6));
        p.TranslationAbove = true;
        int original = Ink(.6);
        Assert.True(original > 0);
        Assert.Equal(0, Ink(.4));
        p.TranslationSize = 40;
        Assert.InRange(Ink(.6), 1, original - 1);
        p.TranslationPosition = TranslationPosition.Bottom;
        Assert.Equal(0, Ink(.6));
        Assert.True(Ink(.6, false) > 0);
        p.TranslationLanguage = "fr";
        Assert.Equal(0, Ink(.6, false));
        p.TranslationLanguage = "de";
        Assert.True(Ink(.6, false) > 0);
    }

    [Fact]
    public void RomanizationBelowHighlightsItsOwnSyllables()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read(Multilingual, new());
        var settings = new Settings { Centered = true, Progressive = true, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.RomanizationBelow = true;
        settings.Lyrics.Highlight = "#FF0000";
        settings.Lyrics.Zoom = 100;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(1366, 768);
        using var display = new LyricDisplay(canvas, settings, chart, chart.Parts, true);
        int Red(double time)
        {
            surface.Begin(SKColors.Black);
            display.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Skip(1366 * 413).Count(c => c.Red > 160 && c.Green < 70);
        }

        int first = Red(1.5);
        Assert.True(first > 0);
        Assert.True(Red(2.5) > first);
        Assert.Equal(first, Red(1.5));
    }

    [Theory]
    [InlineData((int)LineTransition.Slide)]
    [InlineData((int)LineTransition.Fade)]
    [InlineData((int)LineTransition.Instant)]
    public void RomanizationAppearsWithBothPreviewsAndStaysBelowThemDuringTransitions(int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.RomanizationBelow = true;
        options.Transition = (LineTransition)transition;
        options.Upcoming = 2;
        options.PreviewSeconds = 6;
        options.Zoom = 100;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        static Phrase Line(double t) => new([new(t, t + 2, "空")]) { Romanization = [new(t, t + 2, "reading")] };
        Part part = new("One", [Line(0), Line(2), Line(4)]);
        using var lyrics = new Lyrics(canvas, [part], settings);
        var panel = new LyricLayout(canvas.Text, [part], settings).Panels(surface.Bitmap.Height)[0];

        void CheckPreviews(double time, double progress)
        {
            surface.Begin(SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            var pixels = surface.Bitmap.Pixels;
            int width = surface.Bitmap.Width;
            double slide = options.Transition == LineTransition.Slide ? progress : 0;
            for (int i = 1; i <= 2; i++)
            {
                int y = (int)Math.Round(panel.Y + (i - slide + .5) * panel.Pitch);
                // Only the wider romanization reaches this far from the center.
                int start = (y - 10) * width + width / 2 + 40;
                Assert.Contains(Enumerable.Range(0, 20), dy =>
                    pixels.AsSpan(start + dy * width, 60).ContainsAnyExcept(SKColors.Black));
            }
        }

        CheckPreviews(1.9, 0);
        CheckPreviews(2, 0);
        CheckPreviews(2.25, .5);
        CheckPreviews(2.5, 1);
        CheckPreviews(1.9, 0);
    }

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
    public void TtmlAlwaysUsesKaraokousAndKeepsTimedHighlights()
    {
        using var profile = new TestProfile();
        var chart = Ttml.Read("""
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:tts="http://www.w3.org/ns/ttml#styling">
              <body><div><p begin="0:00:01.000" end="0:00:04.000" tts:color="blue"><span begin="0:00:01.000" end="0:00:02.500">Test</span> <span begin="0:00:02.500" end="0:00:04.000">Line</span></p></div></body>
            </tt>
            """, new());
        Assert.Null(chart.Subtitles);

        var settings = new Settings();
        settings.Lyrics.Rendering = RenderingMode.Subtitles;
        settings.Lyrics.Highlight = "#FF0000";
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var display = new LyricDisplay(canvas, settings, chart, chart.Parts, false);
        Assert.Equal(RenderingMode.Karaokous, display.Mode);
        Assert.Contains("Subtitles unavailable", display.Toggle());
        Assert.Equal(RenderingMode.Karaokous, display.Mode);
        Assert.Equal(RenderingMode.Subtitles, settings.Lyrics.Rendering);

        int HighlightedPixels(double time)
        {
            surface.Begin(SKColors.Black);
            display.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Count(c => c.Red > 150 && c.Green < 100);
        }

        int first = HighlightedPixels(1.5);
        Assert.True(first > 0);
        Assert.True(HighlightedPixels(3.5) > first);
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
