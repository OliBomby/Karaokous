namespace Karaokous.Tests;

public sealed class LyricStyleTests
{
    [Fact]
    public void ShadowOpacityUsesTheOriginalDefaultAndCanReachSolidBlack()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        Assert.Equal(88, options.ShadowOpacity);
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var shadow = new Shadow(canvas, options);

        byte Draw(int percent)
        {
            options.ShadowOpacity = percent;
            surface.Begin(SkiaSharp.SKColors.White);
            shadow.Draw(500, 300, 1, 1, new(200, 0, 0), new(200, LyricLayout.RowSpacing, LyricLayout.RowSpacing));
            canvas.End();
            return surface.Bitmap.GetPixel(500, 300).Red;
        }

        Assert.InRange(Draw(88), 88, 90);
        Assert.True(Draw(89) < Draw(88));
        Assert.Equal(255, Draw(0));
        Assert.Equal(0, Draw(100));
        Assert.Equal(255, surface.Bitmap.GetPixel(0, 0).Red);
    }

    [Fact]
    public void ReadingsOnTheFirstSingerLeaveTheSecondSingersLyricsAndShadowUnchanged()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        var word = new Syllable(0, 3, "空") { Reading = [new(0, 3, "そら")] };
        Part[] duet = [
            new("First", [new([word])]),
            new("Second", [new([new(0, 3, "One two three")]), new([new(4.1, 5, "Together")])])
        ];

        byte[] LowerPanel(bool furigana)
        {
            settings.Lyrics.Furigana = furigana;
            using var lyrics = new Lyrics(canvas, duet, settings);
            surface.Begin(SkiaSharp.SKColors.White);
            lyrics.Draw(.55);
            canvas.End();
            int start = surface.Bitmap.Height * 2 / 3 * surface.Bitmap.RowBytes;
            return surface.Bitmap.GetPixelSpan()[start..].ToArray();
        }

        Assert.Equal(LowerPanel(false), LowerPanel(true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FuriganaShadowFitsEachLineAndFadesWithItsPreview(int upcoming)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Upcoming = upcoming;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        var word = new Syllable(0, 3, "空") { Reading = [new(0, 3, "そら")] };
        var lines = new List<Phrase> { new([word]) };
        if (upcoming == 2)
            lines.Add(new([new(3, 4, "A")]));
        lines.Add(new([new(4, 5, "A much wider upcoming line")]));
        using var lyrics = new Lyrics(canvas, [new Part("Singer", lines.ToArray())], settings);

        int x = surface.Bitmap.Width / 2, y = surface.Bitmap.Height / 2;
        byte Shade(double time)
        {
            surface.Begin(SkiaSharp.SKColors.White);
            lyrics.Draw(time);
            canvas.End();
            // Sample outside the short current line and below the preview's letters.
            int bottom = y + (int)(upcoming * LyricLayout.RowSpacing) + 30;
            return surface.Bitmap.GetPixel(x + 160, bottom).Red;
        }

        byte early = Shade(.1);
        byte fading = Shade(.8);
        byte full = Shade(2);
        Assert.True(early > fading && fading > full);
        Assert.True(surface.Bitmap.GetPixel(x, y - 60).Red < 230);
        Assert.Equal(255, surface.Bitmap.GetPixel(x + 160, y - 40).Red);
    }

    [Fact]
    public void WrappedRowsOnlyReserveFuriganaSpaceWhereReadingsAreVisible()
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricSize = 200 };
        using var canvas = new Canvas(settings);
        var word = new Syllable(0, 1, "空") { Reading = [new(0, 1, "そら")] };
        var line = new Phrase([word, new(1, 2, " Long enough"), new(2, 3, " to wrap the lyrics")]);
        Part[] parts = [new("Singer", [line])];
        var layout = new LyricLayout(canvas.Text, parts, settings);
        var rows = layout.Panels(768)[0].Rows;
        Assert.True(rows.Length > 1);
        Assert.True(rows[0].ReadingHeight > 0);
        Assert.All(rows.Skip(1), row => Assert.Equal(0, row.ReadingHeight));

        settings.Lyrics.Furigana = false;
        var plain = new LyricLayout(canvas.Text, parts, settings);
        Assert.All(plain.Panels(768)[0].Rows, row => Assert.Equal(0, row.ReadingHeight));
    }

    [Fact]
    public void ShadowStrengthFromOlderProfilesIsConvertedOnlyOnce()
    {
        using var profile = new TestProfile();
        File.WriteAllText(Path.Combine(Storage.Home, "settings.json"), """{"Lyrics":{"ShadowOpacity":100}}""");
        var settings = Settings.Load();
        Assert.Equal(88, settings.Lyrics.ShadowOpacity);
        settings.Lyrics.ShadowOpacity = 100;
        settings.Save();
        Assert.Equal(100, Settings.Load().Lyrics.ShadowOpacity);
    }

    [Fact]
    public void OlderThemeAndChartSelectorsMigrateToIndependentChoices()
    {
        using var profile = new TestProfile();
        File.WriteAllText(Path.Combine(Storage.Home, "settings.json"), """
            {"Lyrics":{"Scheme":0,"Current":"#FFFFFF","Highlight":"#03FCF8","Singers":3,"Shared":"#FF0000","Names":2}}
            """);
        var settings = Settings.Load();
        Assert.Equal("", settings.Lyrics.Current);
        Assert.Equal("", settings.Lyrics.Highlight);
        Assert.Equal(SingerColorMode.Chart, settings.Lyrics.SingerColors);
        settings.Lyrics.Current = "#FF4040";
        settings.Lyrics.SingerColors = SingerColorMode.Off;
        settings.Save();
        var saved = Settings.Load().Lyrics;
        Assert.Equal(SingerColorMode.Off, saved.SingerColors);
        Assert.Equal("Red", LyricColors.Label(saved.Current));
    }

    [Theory]
    [InlineData("""{"HighContrast":true,"ChartColors":true,"ReadingColor":"#123456"}""")]
    [InlineData("""{"Scheme":2,"Singers":3}""")]
    public void OlderContrastPresetsBecomeEditableColors(string lyrics)
    {
        using var profile = new TestProfile();
        var path = Path.Combine(Storage.Home, "settings.json");
        File.WriteAllText(path, $$"""{"Lyrics":{{lyrics}}}""");
        var settings = Settings.Load();
        var options = settings.Lyrics;
        Assert.Equal("White", LyricColors.Label(options.Current));
        Assert.Equal("Yellow", LyricColors.Label(options.Highlight));
        Assert.Equal("Black", LyricColors.Label(options.Stroke));
        Assert.Equal("", options.ReadingColor);
        Assert.Equal(SingerColorMode.Off, options.SingerColors);

        options.Current = "#FF4040";
        options.SingerColors = SingerColorMode.Chart;
        settings.Save();
        Assert.DoesNotContain("HighContrast", File.ReadAllText(path));
        var saved = Settings.Load().Lyrics;
        Assert.Equal("Red", LyricColors.Label(saved.Current));
        Assert.Equal(SingerColorMode.Chart, saved.SingerColors);
    }

    [Fact]
    public void OlderReducedMotionProfilesMigrateOnceAndAllowIndividualEffectsToBeEnabled()
    {
        using var profile = new TestProfile();
        var path = Path.Combine(Storage.Home, "settings.json");
        File.WriteAllText(path, """
            {
                "Lyrics": {
                    "ReducedMotion": true, "Zoom": 150, "Highlighting": 1, "Transition": 1,
                    "Golden": 2, "ChartHighlight": true, "ChartAnimations": true, "ChartColors": true
                },
                "LyricJump": 2
            }
            """);

        var settings = Settings.Load();
        Assert.False(LyricSample.HasMotion(settings));
        Assert.Equal(SingerColorMode.Chart, settings.Lyrics.SingerColors);

        settings.Lyrics.Zoom = 115;
        settings.Save();
        Assert.DoesNotContain("ReducedMotion", File.ReadAllText(path));
        var saved = Settings.Load();
        Assert.True(LyricSample.HasMotion(saved));
        Assert.Equal(115, saved.Lyrics.Zoom);
        Assert.Equal(LyricJumpMode.Off, saved.LyricJump);
        Assert.Equal(LineTransition.Instant, saved.Lyrics.Transition);
        Assert.Equal(HighlightTransition.Instant, saved.Lyrics.Highlighting);
    }

    [Fact]
    public void DisablingIndividualEffectsKeepsTimedHighlightChanges()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        settings.Lyrics.Transition = LineTransition.Instant;
        settings.Lyrics.Zoom = 100;
        Assert.False(LyricSample.HasMotion(settings));
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 360);
        var part = new Part("Voice", [new Phrase([new Syllable(2, 4, "Cue")])]);
        using var lyrics = new Lyrics(canvas, [part], settings);

        byte[] Draw(double time)
        {
            surface.Begin();
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        Assert.Equal(Draw(.5), Draw(1.7));
        Assert.NotEqual(Draw(1.7), Draw(2));
        Assert.Equal(Draw(2), Draw(3.9));
    }

    [Fact]
    public void RubyAndRomanizationReserveSpaceAndStayInsideTheSingerColumn()
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricSize = 175 };
        settings.Lyrics.RomanizationBelow = true;
        settings.Lyrics.Upcoming = 2;
        using var canvas = new Canvas(settings);
        var cue = new Syllable(2, 3, "空") { Reading = [new(2, 2.5, "そ"), new(2.5, 3, "ら")] };
        var phrase = new Phrase([cue]) { Romanization = [new(2, 3, "Sora")] };
        var part = new Part("Voice", [phrase]);
        var layout = new LyricLayout(canvas.Text, [part, part, part, part], settings);
        var panels = layout.Panels(768);
        Assert.True(layout.ReadingHeight > 0 && layout.ExtraHeight > 0);
        foreach (var panel in panels)
        {
            var row = Assert.Single(panel.Rows);
            Assert.Equal(2, row.Current.Readings[0].Length);
            Assert.Equal("Sora", row.Subtitle);
            Assert.InRange(panel.Y - layout.ReadingHeight * panel.Scale, 0, 768);
            double spacing = layout.Spacing + row.ReadingHeight;
            Assert.InRange(panel.Y + (2 * spacing + layout.ExtraHeight) * panel.Scale, 0, 768);
        }
    }
}
