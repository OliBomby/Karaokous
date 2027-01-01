namespace Karaokous.Tests;

public sealed class LyricStyleTests
{
    [Fact]
    public void OutsideOutlinePreservesTheLetterFillAtEveryThickness()
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { Outline = -1, Weight = 400, Current = "#FFFFFF", Stroke = "#000000" };
        var styles = new LyricStyles(type.StyleFor, options);
        Assert.False(styles.Theme(false).OutsideOutline);
        options.Font = "DejaVu Sans";
        Assert.True(styles.Theme(false).OutsideOutline);
        Assert.True(styles.Theme(true).OutsideOutline);

        (int Fill, int Stroke) Draw(int thickness, bool outside)
        {
            options.Outline = thickness;
            options.OutsideOutline = outside;
            var style = styles.Theme(false);
            var note = new Syllable(0, 1, "Thin");
            var ink = styles.Resolve(null, false, note, style, false);
            Assert.Equal(outside, ink.Active.OutsideOutline);
            var run = type.Render(note.Text, ink.Normal, true);
            using var bitmap = run.Bitmap;
            Assert.Equal(run.Advance, type.Measure([note], style)[0].Width, 5);
            var pixels = bitmap.Pixels;
            return (pixels.Count(c => c.Alpha >= 245 && c.Red >= 245),
                pixels.Count(c => c.Alpha >= 245 && c.Red == 0));
        }

        var plain = Draw(0, false);
        Assert.True(Draw(3, false).Fill < plain.Fill);
        int previous = plain.Stroke;
        foreach (int thickness in new[] { 1, 3, 4, 6 })
        {
            var outside = Draw(thickness, true);
            Assert.Equal(plain.Fill, outside.Fill);
            Assert.True(outside.Stroke > previous);
            previous = outside.Stroke;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CustomFontsUseTheirOwnSpaceWidthWithinAndAcrossSyllables(bool preview)
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { Outline = 0 };
        var styles = new LyricStyles(type.StyleFor, options);

        double Width(string text, Style style, bool lyric)
        {
            var run = type.Render(text, style, lyric);
            using var bitmap = run.Bitmap;
            return run.Advance;
        }

        const string words = "One two";
        var theme = styles.Theme(preview);
        double extra = Width(words, theme, true) - Width(words, theme, false);
        Assert.InRange(extra, theme.Size / 5d - .34, theme.Size / 5d + .34);

        options.Font = "DejaVu Sans";
        var custom = styles.Theme(preview);
        double natural = Width(words, custom, false);
        Assert.Equal(natural, Width(words, custom, true));
        var split = type.Measure([new(0, 1, "One "), new(1, 2, "two")], custom);
        Assert.InRange(Math.Abs(split[1].X + split[1].Width - natural), 0, .34);
    }

    [Theory]
    [InlineData("DejaVu Sans", 0, false, 0)]
    [InlineData("DejaVu Sans", 4, false, 2)]
    [InlineData("DejaVu Sans", 3, true, 3)]
    [InlineData("DejaVu Sans", 6, true, 6)]
    [InlineData("", 4, true, 4)]
    [InlineData("", 6, true, 6)]
    public void LyricsLeaveRoomForOneOutlineEdgeBetweenLetters(string font, int width, bool outside, double gap)
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { Font = font, Outline = width, OutsideOutline = outside };
        var style = new LyricStyles(type.StyleFor, options).Theme(false);
        var plain = style with { Border = 0 };
        Syllable[] notes = [new(0, 1, "Ti"), new(1, 2, "ght")];
        var original = type.Measure(notes, plain);
        var spaced = type.Measure(notes, style);

        Assert.Equal(original[1].X + 2 * gap, spaced[1].X, 4);
        Assert.Equal(original[0].Width + gap + style.StrokeWidth, spaced[0].Width, 4);
        var word = type.Render("Tight", style, true);
        using var bitmap = word.Bitmap;
        Assert.InRange(Math.Abs(spaced[1].X + spaced[1].Width - word.Advance), 0, .34);
        Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha > 0);
    }

    [Fact]
    public void ThemeOutlineKeepsWordSpacingAcrossSyllableBoundaries()
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var style = new LyricStyles(type.StyleFor, new()).Theme(false);
        var whole = type.Render("One two", style, true);
        using var bitmap = whole.Bitmap;
        foreach (var (first, last) in new[] { ("One ", "two"), ("One", " two") })
        {
            var split = type.Measure([new(0, 1, first), new(1, 2, last)], style);
            Assert.InRange(Math.Abs(split[1].X + split[1].Width - whole.Advance), 0, .34);
        }
    }

    [Fact]
    public void OutlineSpacingKeepsAccentsAndJoinedLettersTogether()
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { Font = "DejaVu Sans", Outline = 4, OutsideOutline = true };
        var style = new LyricStyles(type.StyleFor, options).Theme(false);

        double AddedWidth(string text)
        {
            var spaced = type.Render(text, style, true);
            using var spacedBitmap = spaced.Bitmap;
            var natural = type.Render(text, style, false);
            using var naturalBitmap = natural.Bitmap;
            return spaced.Advance - natural.Advance;
        }

        Assert.Equal(0, AddedWidth("مَرْحَبًا"));
        Assert.Equal(4, AddedWidth("e\u0301a"), 4);
        Assert.Equal(4, AddedWidth("a\u0338b"), 4);
    }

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
    public void SingerStyleChoicesKeepTheOldColorNumbersAndMigrateBooleanSymbols()
    {
        using var profile = new TestProfile();
        var file = Path.Combine(Storage.Home, "settings.json");
        File.WriteAllText(file, """{"Lyrics":{"SingerColors":1,"SingerSymbols":true}}""");
        var settings = Settings.Load();
        Assert.Equal(SingerStyleMode.ChartAndGenerated, settings.Lyrics.SingerColors);
        Assert.Equal(SingerStyleMode.Chart, settings.Lyrics.SingerSymbols);
        settings.Save();
        Assert.Equal(SingerStyleMode.Chart, Settings.Load().Lyrics.SingerSymbols);
        File.WriteAllText(file, """{"Lyrics":{"SingerColors":2,"SingerSymbols":false}}""");
        var options = Settings.Load().Lyrics;
        Assert.Equal(SingerStyleMode.Chart, options.SingerColors);
        Assert.Equal(SingerStyleMode.Off, options.SingerSymbols);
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
        Assert.Equal(SingerStyleMode.Chart, settings.Lyrics.SingerColors);
        settings.Lyrics.Current = "#FF4040";
        settings.Lyrics.SingerColors = SingerStyleMode.Off;
        settings.Save();
        var saved = Settings.Load().Lyrics;
        Assert.Equal(SingerStyleMode.Off, saved.SingerColors);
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
        Assert.Equal(SingerStyleMode.Off, options.SingerColors);

        options.Current = "#FF4040";
        options.SingerColors = SingerStyleMode.Chart;
        settings.Save();
        Assert.DoesNotContain("HighContrast", File.ReadAllText(path));
        var saved = Settings.Load().Lyrics;
        Assert.Equal("Red", LyricColors.Label(saved.Current));
        Assert.Equal(SingerStyleMode.Chart, saved.SingerColors);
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
        Assert.Equal(SingerStyleMode.Chart, settings.Lyrics.SingerColors);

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

    [Theory]
    [InlineData((int)LineTransition.Instant, 0)]
    [InlineData((int)LineTransition.Instant, 1)]
    [InlineData((int)LineTransition.Instant, 2)]
    [InlineData((int)LineTransition.Fade, 0)]
    [InlineData((int)LineTransition.Fade, 1)]
    [InlineData((int)LineTransition.Fade, 2)]
    public void StationaryTransitionsRotateRowsAndKeepTheSamePositionsOnSeek(int mode, int upcoming)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.Transition = (LineTransition)mode;
        options.Upcoming = upcoming;
        options.Zoom = 100;
        options.Current = "#FFFFFF";
        options.Highlight = "#FF0000";
        options.Highlighting = HighlightTransition.Instant;

        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);
        var lines = Enumerable.Range(0, 6).Select(i => new Phrase([new(i + 2, i + 3, "Word")])).ToArray();
        using var lyrics = new Lyrics(canvas, [new Part("Voice", lines)], settings);

        // Only the active word is red. Look for its first solid pixel without
        // depending on a particular theme's font ascenders or antialiasing.
        int HighlightTop(int index)
        {
            surface.Begin();
            lyrics.Draw(index + 2.7);
            canvas.End();
            int pixel = Array.FindIndex(surface.Bitmap.Pixels, c => c.Red > 220 && c.Green < 30);
            Assert.True(pixel >= 0);
            return pixel / surface.Bitmap.Width;
        }

        int top = HighlightTop(0);
        foreach (int i in new[] { 1, 2, 3, 4, 5, 2, 0 })
        {
            double expected = top + i % (upcoming + 1) * LyricLayout.RowSpacing * canvas.Scale;
            Assert.InRange(HighlightTop(i), expected - 1, expected + 1);
        }
    }

    [Theory]
    [InlineData((int)LineTransition.Slide)]
    [InlineData((int)LineTransition.Fade)]
    [InlineData((int)LineTransition.Instant)]
    public void PreviewTimeControlsTheFirstLineAndResponsesWithoutDimmingTheFirstSyllable(int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.Transition = (LineTransition)transition;
        options.Zoom = 100;
        options.Highlight = "#FFFFFF";
        options.Current = "#FFFFFF";
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);
        Part part = new("Singer", [new([new(3, 9, "Lead")]), new([new(6, 8, "Answer")])]);
        using var lyrics = new Lyrics(canvas, [part], settings);

        (int Upper, int Lower) Brightness(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            var pixels = surface.Bitmap.Pixels;
            int boundary = (surface.Bitmap.Height / 2 + 14) * surface.Bitmap.Width;
            return (pixels.Take(boundary).Max(c => c.Red), pixels.Skip(boundary).Max(c => c.Red));
        }

        options.PreviewSeconds = .5;
        Assert.Equal((0, 0), Brightness(2.49));
        Assert.True(Brightness(2.75).Upper > 0);
        Assert.Equal((255, 0), Brightness(3));
        Assert.Equal((255, 0), Brightness(5.49));
        Assert.True(Brightness(5.75).Lower > 0);
        Assert.Equal((255, 255), Brightness(6));

        options.PreviewSeconds = 0;
        Assert.Equal((0, 0), Brightness(2.99));
        Assert.Equal((255, 0), Brightness(3));
        Assert.Equal((255, 0), Brightness(5.99));
        Assert.Equal((255, 255), Brightness(6));
    }

    [Fact]
    public void FadeReplacesOnlyTheFinishedRowWithoutFadingTheNextLineAgain()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Transition = LineTransition.Fade;
        settings.Lyrics.Current = "#FFFFFF";
        settings.Lyrics.Highlight = "#FFFFFF";
        settings.Lyrics.Zoom = 100;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        Part part = new("One", [new([new(0, 2, "First")]), new([new(2, 4, "Second")]), new([new(4, 6, "Third")])]);
        using var lyrics = new Lyrics(canvas, [part], settings);

        (int Upper, int Lower) Brightness(double time)
        {
            surface.Begin();
            lyrics.Draw(time);
            canvas.End();
            var pixels = surface.Bitmap.Pixels;
            int boundary = (surface.Bitmap.Height / 2 + 27) * surface.Bitmap.Width;
            return (pixels.Take(boundary).Max(c => c.Red), pixels.Skip(boundary).Max(c => c.Red));
        }

        var before = Brightness(1.95);
        var leaving = Brightness(2.15);
        var entering = Brightness(2.45);
        var after = Brightness(2.8);
        Assert.True(before.Upper > leaving.Upper && leaving.Upper > 0);
        Assert.True(after.Upper > entering.Upper && entering.Upper > 0);
        Assert.Equal(0, Brightness(2.3).Upper);
        Assert.True(before.Lower > 175);
        Assert.True(Brightness(2.01).Lower >= before.Lower);
        Assert.True(leaving.Lower >= before.Lower && entering.Lower >= before.Lower);
    }

    [Fact]
    public void FixedPreviewsKeepTheirGlyphPositionsAndLeaveRoomForReadingsAndRomanization()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Theme = "performous+ (Black)", Centered = true };
        settings.Lyrics.Transition = LineTransition.Fade;
        settings.Lyrics.Upcoming = 2;
        settings.Lyrics.RomanizationBelow = true;
        using var canvas = new Canvas(settings);
        var word = new Syllable(0, 1, "空") { Reading = [new(0, 1, "そら")] };
        Part part = new("One", [
            new Phrase([word]) { Romanization = [new(0, 1, "Sora")] },
            new([new(1, 2, "Two"), new(2, 3, " words")]),
            new([new(3, 4, "Last")])
        ]);
        var layout = new LyricLayout(canvas.Text, [part], settings);
        var panel = layout.Panels(768)[0];
        var row = panel.Rows[1];
        Assert.Equal(row.Current.Centers, row.Preview.Centers);
        Assert.Equal(row.Current.HalfWidth, row.Preview.HalfWidth);
        Assert.Equal(layout.Spacing + layout.ReadingHeight + layout.ExtraHeight, layout.FixedPitch(0));
        Assert.True(panel.Y + (2 * layout.FixedPitch(0) + layout.ExtraHeight) * panel.Scale < 768);
    }

    [Fact]
    public void RubyAndRomanizationReserveSpaceAndStayInsideTheSingerColumn()
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricSize = 175 };
        settings.Lyrics.RomanizationBelow = true;
        settings.Lyrics.Upcoming = 2;
        using var canvas = new Canvas(settings);
        static Phrase Line(double t)
        {
            var cue = new Syllable(t, t + 1, "空") { Reading = [new(t, t + .5, "そ"), new(t + .5, t + 1, "ら")] };
            return new Phrase([cue]) { Romanization = [new(t, t + 1, "Sora")] };
        }
        var part = new Part("Voice", [Line(2), Line(3), Line(4)]);
        var layout = new LyricLayout(canvas.Text, [part, part, part, part], settings);
        var panels = layout.Panels(768);
        Assert.True(layout.ReadingHeight > 0 && layout.ExtraHeight > 0);
        foreach (var panel in panels)
        {
            Assert.Equal(3, panel.Rows.Length);
            Assert.All(panel.Rows, row =>
            {
                Assert.Equal(2, row.Current.Readings[0].Length);
                Assert.Equal("Sora", Assert.Single(row.Romanization).Text);
            });
            Assert.InRange(panel.Y - layout.ReadingHeight * panel.Scale, 0, 768);
            double spacing = layout.Spacing + layout.ReadingHeight + layout.ExtraHeight;
            Assert.InRange(panel.Y + (2 * spacing + layout.ExtraHeight) * panel.Scale, 0, 768);
        }
    }
}
