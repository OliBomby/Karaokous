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
            shadow.Draw(500, 300, 1, 200, 200, 1, 1);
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
    public void PersonalOverridesSurviveRestartAndHighContrastTakesPriority()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Weight = 400;
        options.Singers = SingerPalette.Chart;
        options.Font = "FreeSans";
        options.ChartFonts = true;
        var note = new Syllable(0, 1, "Cue") { Hints = new("Other", "#FAC123", Bold: true) };
        var part = new Part("Two", [new Phrase([note])]) { Index = 1 };
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, settings, 1, profile.Main);

        LyricStyles.Ink Resolve() => styles.Resolve(part, 0, false, note, styles.Theme(false));

        Assert.Equal("FreeSans", Resolve().Normal.Family);
        Assert.Equal(400, Resolve().Normal.Weight);
        Assert.Equal(LyricStyles.Parse("#FAC123"), Resolve().Active.Fill);
        settings.VoiceColors[profile.Main] = new() { [1] = "#1188BB" };
        Assert.Equal(LyricStyles.Parse("#1188BB"), Resolve().Active.Fill);
        options.Scheme = ColorScheme.HighContrast;
        Assert.Equal(System.Drawing.Color.Yellow, Resolve().Active.Fill);
        settings.SaveSongs();
        Assert.Equal("#1188BB", Settings.Load().VoiceColors[profile.Main][1]);
    }

    [Fact]
    public void ReducedMotionKeepsCueChangesAndSuppressesZoomJumpAndSparkles()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.EverySyllable };
        settings.Lyrics.ReducedMotion = true;
        settings.Lyrics.Highlighting = HighlightTransition.Wipe;
        settings.Lyrics.Zoom = 150;
        settings.Lyrics.Golden = GoldenEffect.Sparkle;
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
            Assert.InRange(panel.Y + (2 * layout.Spacing + layout.ExtraHeight) * panel.Scale, 0, 768);
        }
    }
}
