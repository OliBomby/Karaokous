namespace Karaokous.Tests;

public sealed class LyricStyleTests
{
    [Theory]
    [InlineData("&H00008AFF", "&H00FFFFFF")]
    [InlineData("&H00FFFFFF", "&H00008AFF")]
    public void HighlightOnlyUsesTheAccentWhileAllPreservesBothMugenColors(string primary, string secondary)
    {
        using var profile = new TestProfile();
        var chart = Ass.Read($$"""
            [V4+ Styles]
            Format: Name, PrimaryColour, SecondaryColour
            Style: Sample KM [Up],{{primary}},{{secondary}}
            [Events]
            Comment: 0,0:00:01.00,0:00:03.00,Sample KM [Up],,0,0,0,karaoke,{\k100}One {\k100}two
            """, new());
        var settings = new Settings();
        settings.Lyrics.ChartColors = ChartColorMode.HighlightOnly;
        settings.Lyrics.Highlight = "#508BFF";
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var row = Assert.Single(layout.Panels(768)[0].Rows);
        Assert.All(row.Current.Inks, ink =>
        {
            Assert.Equal(0xFFFFFF, ink.Normal.Fill.ToArgb() & 0xFFFFFF);
            Assert.Equal(0xFF8A00, ink.Active.Fill.ToArgb() & 0xFFFFFF);
        });

        settings.Lyrics.ChartColors = ChartColorMode.All;
        var authored = new LyricLayout(canvas.Text, chart.Parts, settings);
        var painted = Assert.Single(authored.Panels(768)[0].Rows);
        foreach (var shape in new[] { painted.Current, painted.Preview })
        {
            bool whiteHighlight = primary == "&H00FFFFFF";
            Assert.All(shape.Inks, ink =>
            {
                Assert.Equal(whiteHighlight ? 0xFF8A00 : 0xFFFFFF, ink.Normal.Fill.ToArgb() & 0xFFFFFF);
                Assert.Equal(whiteHighlight ? 0xFFFFFF : 0xFF8A00, ink.Active.Fill.ToArgb() & 0xFFFFFF);
            });
        }

        settings.Lyrics.ChartColors = ChartColorMode.Off;
        var uniform = new LyricLayout(canvas.Text, chart.Parts, settings);
        var ink = uniform.Panels(768)[0].Rows[0].Current.Inks[0];
        Assert.Equal(LyricStyles.Parse("#508BFF"), ink.Active.Fill);
    }

    [Fact]
    public void AllChartColorsFollowInlineChangesAndResetsOnUpcomingSyllables()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.ChartColors = ChartColorMode.All;
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, PrimaryColour, SecondaryColour
            Style: Default,&H00008AFF,&H00FFFFFF
            [Events]
            Dialogue: 0,0:00:00.00,0:00:02.00,Default,,0,0,0,,{\k100\1c&HFFFFFF&\2c&H0000FF&}A{\k100\r}B
            """, new());
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var inks = layout.Panels(768)[0].Rows[0].Preview.Inks;
        Assert.Equal(LyricStyles.Parse("#FF0000"), inks[0].Normal.Fill);
        Assert.Equal(LyricStyles.Parse("#FFFFFF"), inks[0].Active.Fill);
        Assert.Equal(LyricStyles.Parse("#FFFFFF"), inks[1].Normal.Fill);
        Assert.Equal(LyricStyles.Parse("#FF8A00"), inks[1].Active.Fill);
    }

    [Fact]
    public void AllUsesTtmlTextColorAndKeepsTheUserHighlightWhenNoneIsAuthored()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.ChartColors = ChartColorMode.All;
        settings.Lyrics.Highlight = "#FFCC00";
        var chart = Ttml.Read("""
            <tt xmlns:tts="urn:tts"><body><p begin="1s" end="3s" tts:color="blue">Blue</p></body></tt>
            """, new());
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var ink = layout.Panels(768)[0].Rows[0].Current.Inks[0];
        Assert.Equal(System.Drawing.Color.Blue, ink.Normal.Fill);
        Assert.Equal(LyricStyles.Parse("#FFCC00"), ink.Active.Fill);
    }

    [Fact]
    public void ChartHighlightsOverrideOnlyTheTransitionOfSyllablesWithCues()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.ChartColors = ChartColorMode.HighlightOnly;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 360);

        byte[] Draw(HighlightTransition? cue)
        {
            var note = new Syllable(0, 2, "Sample") { Hints = new(Color: "#FF8A00", Transition: cue) };
            using var lyrics = new Lyrics(canvas, [new Part("Voice", [new Phrase([note])])], settings);
            surface.Begin();
            lyrics.Draw(1);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        var instant = Draw(null);
        Assert.Equal(instant, Draw(HighlightTransition.Wipe));
        settings.Lyrics.Highlighting = HighlightTransition.Wipe;
        var wipe = Draw(null);
        Assert.NotEqual(instant, wipe);

        settings.Lyrics.ChartHighlight = true;
        Assert.Equal(instant, Draw(HighlightTransition.Instant));
        Assert.Equal(wipe, Draw(null));
        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        Assert.Equal(wipe, Draw(HighlightTransition.Wipe));
        Assert.Equal(instant, Draw(null));
    }

    [Fact]
    public void GroupCuesStayInEachSingersPanelWithTheirOwnColorAndNoNameLabels()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.ChartColors = ChartColorMode.HighlightOnly;
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, SecondaryColour
            Style: [Voice 1],&H000000FF
            Style: [Voice 2],&H00FF0000
            Style: [Voice 1 & 2],&H0000FF00
            [Events]
            Dialogue: 0,0:00:00.00,0:00:01.00,[Voice 1 & 2],,0,0,0,,Both
            Dialogue: 0,0:00:02.00,0:00:03.00,[Voice 1],,0,0,0,,One
            Dialogue: 0,0:00:02.00,0:00:03.00,[Voice 2],,0,0,0,,Two
            """, new());
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var panels = layout.Panels(768);
        Assert.Equal(2, panels.Length);
        Assert.NotEqual(panels[0].Y, panels[1].Y);
        for (int i = 0; i < panels.Length; i++)
        {
            var rows = panels[i].Rows;
            Assert.Equal("Both", rows[0].Notes[0].Text);
            var expected = LyricStyles.Parse(i == 0 ? "#FF0000" : "#0000FF");
            Assert.Equal(expected, rows[0].Current.Inks[0].Active.Fill);
            Assert.Equal(expected, rows[1].Current.Inks[0].Active.Fill);
        }

        using var surface = new TestSurface(canvas);
        byte[] Draw(Part[] parts)
        {
            using var lyrics = new Lyrics(canvas, parts, settings);
            surface.Begin();
            lyrics.Draw(.5);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        Assert.Equal(Draw(chart.Parts), Draw(chart.Parts.Select(p => p with { Name = "Renamed" }).ToArray()));
    }

    [Fact]
    public void EverySingerUsesTheSameColorsUnlessTheChartSuppliesOneAndTheSwitchIsOn()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Current = "#FF4040";
        options.Highlight = "#508BFF";
        var line = new Phrase([new(0, 1, "Cue")]);
        Part[] parts = [new("One", [line]) { Color = "#123456" }, new("Two", [line]), new("Three", [line])];
        using var canvas = new Canvas(settings);
        LyricStyles.Ink[] Inks()
        {
            var layout = new LyricLayout(canvas.Text, parts, settings);
            return layout.Panels(768).ToArray().Select(p => p.Rows[0].Current.Inks[0]).ToArray();
        }

        Assert.Equal(ChartColorMode.Off, options.ChartColors);
        var uniform = Inks();
        Assert.All(uniform, ink => Assert.Equal(uniform[0], ink));
        Assert.Equal(LyricStyles.Parse(options.Highlight), uniform[0].Active.Fill);
        options.ChartColors = ChartColorMode.HighlightOnly;
        var chart = Inks();
        Assert.Equal(LyricStyles.Parse("#123456"), chart[0].Active.Fill);
        Assert.Equal(uniform[1], chart[1]);
        Assert.Equal(uniform[2], chart[2]);
        options.ChartColors = ChartColorMode.Off;
        Assert.Equal(uniform, Inks());
    }

    [Fact]
    public void ChartColorsFallBackToUserChoicesAndDoNotChangeThemeDefaults()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, settings.Lyrics);
        Assert.Equal(canvas.Text.StyleFor("sing_lyricsnext").Fill, styles.Theme(true).Fill);
        var outline = styles.Theme(false).Stroke;
        options.Current = "#FF4040";
        options.Highlight = "#508BFF";
        Assert.Equal(LyricStyles.Parse(options.Current), styles.Theme(false).Fill);
        Assert.Equal(System.Drawing.Color.FromArgb(211, 53, 53), styles.Theme(true).Fill);
        Assert.Equal(outline, styles.Theme(false).Stroke);
        var note = new Syllable(0, 1, "Cue");
        var part = new Part("Voice", []);
        System.Drawing.Color Active(Syllable cue) => styles.Resolve(part, false, cue, styles.Theme(false)).Active.Fill;
        var tinted = note with { Hints = new(Color: "#112233") };
        Assert.Equal(LyricStyles.Parse(options.Highlight), Active(tinted));
        options.ChartColors = ChartColorMode.HighlightOnly;
        Assert.Equal(LyricStyles.Parse("#112233"), Active(tinted));
        Assert.Equal(System.Drawing.Color.Red, Active(note with { Hints = new(Color: "red") }));
        Assert.Equal(LyricStyles.Parse(options.Highlight), Active(note with { Hints = new(Color: "unknown") }));
        Assert.Equal(LyricStyles.Parse(options.Highlight), Active(note with { Hints = new(Color: options.Current) }));
        Assert.Equal(LyricStyles.Parse(options.Highlight), Active(note));
        options.ChartColors = ChartColorMode.Off;
        Assert.Equal(LyricStyles.Parse(options.Highlight), Active(tinted));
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
    public void OlderThemeAndChartSelectorsMigrateToIndependentChoices()
    {
        using var profile = new TestProfile();
        File.WriteAllText(Path.Combine(Storage.Home, "settings.json"), """
            {"Lyrics":{"Scheme":0,"Current":"#FFFFFF","Highlight":"#03FCF8","Singers":3,"Shared":"#FF0000","Names":2}}
            """);
        var settings = Settings.Load();
        Assert.Equal("", settings.Lyrics.Current);
        Assert.Equal("", settings.Lyrics.Highlight);
        Assert.Equal(ChartColorMode.HighlightOnly, settings.Lyrics.ChartColors);
        settings.Lyrics.Current = "#FF4040";
        settings.Lyrics.ChartColors = ChartColorMode.Off;
        settings.Save();
        var saved = Settings.Load().Lyrics;
        Assert.Equal(ChartColorMode.Off, saved.ChartColors);
        Assert.Equal("Red", LyricColors.Label(saved.Current));
    }

    [Fact]
    public void ChartFontsCarryTheAuthoredWeightAndOutlineThroughHighlightingAndPreview()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, Fontname, Fontsize, Bold, Outline, OutlineColour
            Style: Lead,FreeSans,24,0,1.5,&H00332211
            [Events]
            Dialogue: 0,0:00:01.00,0:00:05.00,Lead,,0,0,0,,{\k100}A{\b800\bord0\k100}B{\k100\b1\bord2\3c&H445566&}C{\r\k100}D
            """, new());
        var settings = new Settings();
        var options = settings.Lyrics;
        options.ChartEmphasis = false;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, options);
        LyricLayout.Row Row() => new LyricLayout(canvas.Text, chart.Parts, settings).Panels(768)[0].Rows[0];
        var original = Row().Current.Inks[0];
        Assert.Equal(styles.Theme(false), original.Normal);

        options.ChartFonts = true;
        var row = Row();
        foreach (var shape in new[] { row.Current, row.Preview })
        {
            var first = shape.Inks[0];
            Assert.Equal("FreeSans", first.Normal.Family);
            Assert.Equal(400, first.Normal.Weight);
            Assert.Equal(first.Normal.Size * 1.5 / 24, first.Normal.Border, 6);
            Assert.Equal(LyricStyles.Parse("#112233"), first.Normal.Stroke);
            Assert.Equal(first.Normal.Stroke, first.Active.Stroke);
            Assert.Equal(first.Normal.Weight, first.Active.Weight);
            Assert.Equal(first.Normal.Border, first.Active.Border);
            Assert.Equal(800, shape.Inks[1].Normal.Weight);
            Assert.Equal(0, shape.Inks[1].Normal.Border);
            Assert.Equal(700, shape.Inks[2].Normal.Weight);
            Assert.Equal(LyricStyles.Parse("#665544"), shape.Inks[2].Active.Stroke);
            Assert.Equal(first, shape.Inks[3]);
        }
        Assert.Equal(original.Active.Fill, row.Current.Inks[0].Active.Fill);

        options.Weight = 500;
        options.Outline = 4;
        options.Stroke = "#0066BB";
        Assert.All(Row().Current.Inks, ink =>
        {
            Assert.Equal(500, ink.Normal.Weight);
            Assert.Equal(4, ink.Normal.Border);
            Assert.Equal(LyricStyles.Parse(options.Stroke), ink.Active.Stroke);
        });
        options.Font = "Goblin";
        options.Weight = 0;
        options.Outline = -1;
        options.Stroke = "";
        Assert.Equal(styles.Theme(false), Row().Current.Inks[0].Normal);
    }

    [Fact]
    public void ChartOutlinesLeaveTheLetterFillIntactAndUseNaturalWordSpacing()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, Fontname, Fontsize, Bold, Outline, OutlineColour
            Style: Lead,FreeSans,24,-1,1.5,&H00000000
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,Lead,,0,0,0,,One two
            """, new());
        var settings = new Settings();
        settings.Lyrics.ChartFonts = true;
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, chart.Parts, settings);
        var shape = layout.Panels(768)[0].Rows[0].Current;
        var style = Assert.Single(shape.Inks).Normal;
        using var type = new Typography(settings.Theme);

        var lyric = type.Render("One two", style, lyric: true);
        using var outlined = lyric.Bitmap;
        var plain = type.Render("One two", style with { Stroke = System.Drawing.Color.Transparent }, lyric: false);
        using var fill = plain.Bitmap;
        Assert.Equal(plain.Advance, lyric.Advance);
        Assert.Equal(fill.Width, outlined.Width);

        // A black outline should add pixels outside the letters without
        // covering any fully opaque white pixels inside them.
        var pixels = outlined.Pixels;
        Assert.Contains(SkiaSharp.SKColors.Black, pixels);
        var letters = fill.Pixels;
        Assert.Contains(SkiaSharp.SKColors.White, letters);
        for (int i = 0; i < letters.Length; i++)
            if (letters[i] == SkiaSharp.SKColors.White)
                Assert.Equal(letters[i], pixels[i]);
    }

    [Fact]
    public void TtmlChartFontsInheritOutlineAndAllowRegularWeightAndNoOutline()
    {
        using var profile = new TestProfile();
        var chart = Ttml.Read("""
            <tt xmlns:s="urn:styling">
              <head><styling><style xml:id="base" s:fontFamily="FreeSans" s:fontWeight="bold"
                s:textOutline="#112233 0.05em"/></styling></head>
              <body style="base"><div><p begin="1s" end="4s">
                <span begin="1s" end="2s">One</span>
                <span begin="2s" end="3s" s:fontWeight="normal" s:textOutline="none">Two</span>
                <span begin="3s" end="4s" s:textOutline="red 300px">Three</span>
              </p></div></body>
            </tt>
            """, new());
        var settings = new Settings();
        settings.Lyrics.ChartFonts = true;
        using var canvas = new Canvas(settings);
        var inks = new LyricLayout(canvas.Text, chart.Parts, settings).Panels(768)[0].Rows[0].Current.Inks;
        Assert.Equal(700, inks[0].Normal.Weight);
        Assert.Equal(inks[0].Normal.Size * .05, inks[0].Normal.Border, 6);
        Assert.Equal(LyricStyles.Parse("#112233"), inks[0].Normal.Stroke);
        Assert.Equal(400, inks[1].Normal.Weight);
        Assert.Equal(0, inks[1].Normal.Border);
        Assert.Equal(8, inks[2].Normal.Border);
        Assert.Equal(System.Drawing.Color.Red, inks[2].Normal.Stroke);
    }

    [Fact]
    public void ExplicitFontsTakePriorityOverChartHints()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Weight = 400;
        options.ChartColors = ChartColorMode.HighlightOnly;
        options.Font = "FreeSans";
        options.ChartFonts = true;
        var note = new Syllable(0, 1, "Cue") { Hints = new("Other", "#FAC123", Weight: 700) };
        var part = new Part("Two", [new Phrase([note])]);
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, settings.Lyrics);

        LyricStyles.Ink Resolve() => styles.Resolve(part, false, note, styles.Theme(false));

        Assert.Equal("FreeSans", Resolve().Normal.Family);
        Assert.Equal(400, Resolve().Normal.Weight);
        Assert.Equal(LyricStyles.Parse("#FAC123"), Resolve().Active.Fill);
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
        Assert.Equal("", options.Emphasis);
        Assert.Equal(ChartColorMode.Off, options.ChartColors);

        options.Current = "#FF4040";
        options.ChartColors = ChartColorMode.HighlightOnly;
        settings.Save();
        Assert.DoesNotContain("HighContrast", File.ReadAllText(path));
        var saved = Settings.Load().Lyrics;
        Assert.Equal("Red", LyricColors.Label(saved.Current));
        Assert.Equal(ChartColorMode.HighlightOnly, saved.ChartColors);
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
        Assert.False(settings.Lyrics.ChartHighlight);
        Assert.False(settings.Lyrics.ChartAnimations);
        Assert.Equal(ChartColorMode.HighlightOnly, settings.Lyrics.ChartColors);

        settings.Lyrics.Zoom = 115;
        settings.Save();
        Assert.DoesNotContain("ReducedMotion", File.ReadAllText(path));
        var saved = Settings.Load();
        Assert.False(saved.Lyrics.ChartHighlight);
        Assert.True(LyricSample.HasMotion(saved));
        Assert.Equal(115, saved.Lyrics.Zoom);
        Assert.Equal(LyricJumpMode.Off, saved.LyricJump);
        Assert.Equal(LineTransition.Instant, saved.Lyrics.Transition);
        Assert.Equal(HighlightTransition.Instant, saved.Lyrics.Highlighting);
        Assert.Equal(GoldenEffect.Off, saved.Lyrics.Golden);
    }

    [Fact]
    public void DisablingIndividualEffectsKeepsTimedHighlightChanges()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        settings.Lyrics.Transition = LineTransition.Instant;
        settings.Lyrics.Zoom = 100;
        settings.Lyrics.Golden = GoldenEffect.Off;
        Assert.False(LyricSample.HasMotion(settings));
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 360);
        var part = new Part("Voice", [new Phrase([new Syllable(2, 4, "Cue") { Golden = true }])]);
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
    public void RubyAndTranslationReserveSpaceAndStayInsideTheSingerColumn()
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricSize = 175 };
        settings.Lyrics.Secondary = SecondaryText.Translation;
        settings.Lyrics.Upcoming = 2;
        using var canvas = new Canvas(settings);
        var cue = new Syllable(2, 3, "空") { Reading = [new(2, 2.5, "そ"), new(2.5, 3, "ら")] };
        var phrase = new Phrase([cue]) { Alternatives = [new("en", false, [new(2, 3, "Sky")])] };
        var part = new Part("Voice", [phrase]);
        var layout = new LyricLayout(canvas.Text, [part, part, part, part], settings);
        var panels = layout.Panels(768);
        Assert.True(layout.ReadingHeight > 0 && layout.ExtraHeight > 0);
        foreach (var panel in panels)
        {
            var row = Assert.Single(panel.Rows);
            Assert.Equal(2, row.Current.Readings[0].Length);
            Assert.Equal("Sky", row.Subtitle);
            Assert.InRange(panel.Y - layout.ReadingHeight * panel.Scale, 0, 768);
            double spacing = layout.Spacing + row.ReadingHeight;
            Assert.InRange(panel.Y + (2 * spacing + layout.ExtraHeight) * panel.Scale, 0, 768);
        }
    }
}
