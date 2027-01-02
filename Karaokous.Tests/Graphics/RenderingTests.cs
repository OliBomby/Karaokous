namespace Karaokous.Tests;

/// <summary>Checks pixel-level behavior of the stage renderer on a windowless Skia canvas.</summary>
public sealed class RenderingTests
{
    [Theory]
    [InlineData(683)]
    [InlineData(1366)]
    public void LyricJumpsUseTheSelectedCuesAndPhysicalPixelHeight(int width)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, Centered = true };
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(width, 360);

        // Measure the visible syllable at the peak of its jump, 0.3 seconds before the cue.
        int Top(params Phrase[] lines)
        {
            using var lyrics = new Lyrics(canvas, [new Part("Voice", lines)], settings);
            surface.Begin();
            lyrics.Draw(2.2);
            canvas.End();

            int first = Array.FindIndex(surface.Bitmap.Pixels, pixel => pixel.Red > 0);
            Assert.True(first >= 0);
            return first / width;
        }

        var cue = new Phrase([new(2.5, 3, "Sing")]);
        var later = new Phrase([new(1.5, 2.5, " "), new(2.5, 3, "Sing")]);
        var preview = new Phrase([new(1.5, 2.5, " ")]);
        int resting = Top(new Phrase([new(0, 1.01, "First")]), cue);
        Assert.Equal(resting - 5, Top(new Phrase([new(0, 1, "First")]), cue));
        Assert.Equal(resting, Top(later));

        settings.LyricJump = LyricJumpMode.Off;
        Assert.Equal(resting, Top(cue));
        int previewResting = Top(preview, cue);

        settings.LyricJump = LyricJumpMode.EverySyllable;
        settings.LyricJumpHeight = 101;
        Assert.Equal(resting - 100, Top(later));
        Assert.Equal(previewResting - 100, Top(preview, cue));
        settings.LyricJumpHeight = 0;
        Assert.Equal(resting - 1, Top(later));
    }

    [Fact]
    public void QuickBottomSlideMakesRoomForTheNextPreviewBeforeItsCue()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = false, Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Current = "#00FF00";
        settings.Lyrics.Highlight = "#FF0000";
        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        Part part = new("One", [new([new(0, 2, "First")]), new([new(2, 2.3, "Quick")]), new([new(2.3, 5, "Next")])]);
        using var lyrics = new Lyrics(canvas, [part], settings);

        int PreviewBottom(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            int last = Array.FindLastIndex(surface.Bitmap.Pixels, pixel => pixel.Green > 150 && pixel.Red < 30);
            Assert.True(last >= 0);
            return last / surface.Bitmap.Width;
        }

        int preview = PreviewBottom(2.17);
        Assert.InRange(preview, 700, 738);
        Assert.Equal(preview, PreviewBottom(2.29));
        Assert.InRange(PreviewBottom(1.95), 700, 738);
        Assert.Equal(preview, PreviewBottom(2.17));
    }

    [Fact]
    public void ChangingLyricSizeRewrapsThePlayingSong()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var notes = Enumerable.Range(0, 6).Select(i => new Syllable(i, i + 1, " word")).ToArray();
        var part = new Part("Voice", [new Phrase(notes)]);
        var layout = new LyricLayout(canvas.Text, [part], settings);

        var original = layout.Panels(768)[0];
        Assert.Equal(1, original.Scale);
        Assert.Single(original.Rows);

        settings.LyricSize = 250;
        var large = layout.Panels(768)[0];
        Assert.Equal(2, large.Scale);
        Assert.True(large.Rows.Length > 1);
        Assert.Equal(notes, large.Rows.SelectMany(row => row.Notes));
        Assert.Same(large.Rows, layout.Panels(768)[0].Rows);

        settings.LyricSize = 0;
        var small = layout.Panels(768)[0];
        Assert.Equal(.5, small.Scale);
        Assert.Single(small.Rows);
    }

    [Theory]
    [InlineData((int)LineTransition.Slide)]
    [InlineData((int)LineTransition.Instant)]
    [InlineData((int)LineTransition.Fade)]
    public void BottomLyricsLeaveOnlyCaptionSpaceEvenWhenAnotherVerseOverlaps(int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = false, Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Transition = (LineTransition)transition;
        settings.Lyrics.RomanizationBelow = true;
        settings.Lyrics.PreviewSeconds = 6;
        static Phrase Line(double t)
        {
            var note = new Syllable(t, t + 2, "空") { Reading = [new(t, t + 2, "そら")] };
            return new Phrase([note]) { Romanization = [new(t, t + 2, "sora")] };
        }
        Part part = new("One", [Line(0), Line(2), Line(4), Line(10), Line(11), Line(12), Line(18), Line(20), Line(22)]);
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        foreach (int upcoming in new[] { 0, 1, 2 })
        {
            settings.Lyrics.Upcoming = upcoming;
            using var lyrics = new Lyrics(canvas, [part], settings);
            int Gap(double time)
            {
                surface.Begin(SkiaSharp.SKColors.Black);
                lyrics.Draw(time);
                canvas.End();
                int last = Array.FindLastIndex(surface.Bitmap.Pixels, pixel => pixel.Red > 80 || pixel.Green > 80);
                Assert.True(last >= 0);
                return surface.Bitmap.Height - last / surface.Bitmap.Width;
            }

            int gap = Gap(1);
            Assert.InRange(gap, 35, 65);
            Assert.True(Gap(11.5) >= 30);
            Assert.InRange(Gap(19), 35, 65);
            Assert.Equal(gap, Gap(1));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuetKeepsTheFirstSingerCenteredAndTheSecondBelow(bool centered)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = centered };
        using var canvas = new Canvas(settings);
        Part[] duet = [new("One", []), new("Two", [])];
        var layout = new LyricLayout(canvas.Text, duet, settings);

        var panels = layout.Panels(768);
        Assert.Equal(384, panels[0].Y);
        Assert.Equal(768 - .094 * Canvas.Width, panels[1].Y);

        // Resizing to a short window keeps room for P1's preview and slide.
        panels = layout.Panels(360);
        Assert.Equal(180, panels[0].Y);
        Assert.True(panels[0].Y + 2 * LyricLayout.RowSpacing * panels[0].Scale < panels[1].Y);
        Assert.True(panels[1].Y + LyricLayout.RowSpacing * panels[1].Scale < 360);

        settings.LyricSize = 200;
        panels = layout.Panels(768);
        Assert.Equal(2, panels[0].Scale);
        Assert.True(panels[0].Y + 2 * LyricLayout.RowSpacing * panels[0].Scale < panels[1].Y);
    }

    [Theory]
    [InlineData((int)VideoBars.Black, 0)]
    [InlineData((int)VideoBars.Background, 255)]
    [InlineData((int)VideoBars.Darkened, 120)]
    [InlineData((int)VideoBars.Blurred, 137)]
    public void TallWindowShowsOnlyTheSelectedFillAroundTheStill(int mode, int red)
    {
        using var profile = new TestProfile();
        string path = Path.Combine(profile.Songs, "wide.png");

        using (var source = new SkiaSharp.SKBitmap(320, 180))
        {
            source.Erase(SkiaSharp.SKColors.Red);
            using var file = File.Create(path);
            source.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        }

        var settings = new Settings { Bars = mode };
        var song = new Song("", "", "", "") { Background = path };
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var stage = new StageView(canvas, settings, song);

        surface.Resize(320, 480);
        surface.Begin();
        stage.DrawBackground(0);
        canvas.End();

        var expected = new SkiaSharp.SKColor((byte)red, 0, 0);

        for (int y = 0; y < 480; y++)
        {
            var color = y is >= 150 and < 330 ? SkiaSharp.SKColors.Red : expected;

            for (int x = 0; x < 320; x++)
                Assert.Equal(color, surface.Bitmap.GetPixel(x, y));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShortVideoFadesOverTheSongBackground(bool preview)
    {
        using var profile = new TestProfile();
        string background = Path.Combine(profile.Songs, "background.png");
        string movie = Path.Combine(profile.Songs, "clip.mp4");

        using (var source = new SkiaSharp.SKBitmap(64, 64))
        {
            source.Erase(SkiaSharp.SKColors.Blue);
            using var file = File.Create(background);
            source.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        }

        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=red:s=64x36:r=30:d=1", "-c:v", "mpeg4", movie);
        await encoder.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, encoder.ExitCode);

        var settings = new Settings();
        var song = new Song("", "", "", "") { Background = background, Video = movie, VideoGap = -90 };
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var stage = new StageView(canvas, settings, song, preview);
        surface.Resize(64, 64);
        stage.OpenVideo(30);
        Assert.True(stage.HasVideo);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        async Task<SkiaSharp.SKColor> Render(double time)
        {
            // Hold the song clock still until the decoder catches up.
            while (true)
            {
                surface.Begin();
                stage.DrawBackground(time);
                canvas.End();

                if (!canvas.NeedsAnotherFrame)
                    return surface.Bitmap.GetPixel(32, 32);

                await Task.Delay(5, timeout.Token);
            }
        }

        Assert.Equal(SkiaSharp.SKColors.Blue, await Render(30));
        Assert.True(await Render(90.33) is { Red: > 100 and < 150, Blue: > 100 and < 150 });
        Assert.True(await Render(90.95) is { Red: > 240, Blue: < 10 });
        Assert.True(await Render(91.8) is { Red: > 50 and < 200, Blue: > 50 and < 200 });
        Assert.True(surface.Bitmap.GetPixel(32, 2).Blue > 50, "the blurred bars fade with the video");
        Assert.Equal(SkiaSharp.SKColors.Blue, await Render(93));

        surface.Begin();
        stage.DrawBackground(94, playing: true);
        canvas.End();
        Assert.Equal(!preview, canvas.NeedsAnotherFrame);

        stage.OpenVideo(120);
        Assert.Equal(SkiaSharp.SKColors.Blue, await Render(120));

        stage.OpenVideo(90.8);
        Assert.True(await Render(90.8) is { Red: > 240, Blue: < 10 });
    }

    [Fact]
    public void FitsBlurredVideoToTheWindow()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);

        // Independent horizontal and vertical steps reveal both filter passes.
        byte[] frame = new byte[128 * 72 * 4];

        for (int i = 0; i < 128 * 72; i++)
        {
            frame[4 * i] = (byte)(i % 128 < 64 ? 255 : 0);
            frame[4 * i + 2] = (byte)(i / 128 < 36 ? 255 : 0);
        }

        byte[] thumbnail = new byte[32 * 18 * 4];

        VideoBlur.Thumbnail(frame, 128, 72, thumbnail);

        int center = (9 * 32 + 16) * 4;

        Assert.True(thumbnail[..4] is [137, 0, 137, 255] && thumbnail[^4..] is [0, 0, 0, 255],
            "video bars clamp the edges and retain a quarter of the light");
        Assert.True(thumbnail[center..(center + 4)] is [39, 0, 39, 255], "both blur axes preserve separate color channels");

        VideoBlur.Thumbnail([3, 91, 187, 255], 1, 1, thumbnail);
        Assert.True(thumbnail.Chunk(4).All(pixel => pixel is [1, 45, 99, 255]), "tiny video frames replace the entire blur");

        // A red horizontal ramp and blue vertical ramp let us read the crop
        // from the top left pixel. Stretching would leave both near zero.
        for (int i = 0; i < 128 * 72; i++)
        {
            frame[4 * i] = (byte)(i / 128 * 255 / 71);
            frame[4 * i + 2] = (byte)(i % 128 * 255 / 127);
        }

        SkiaSharp.SKColor Corner(double aspect)
        {
            using var blur = new VideoBlur();

            blur.Update(frame, 128, 72);
            surface.Resize(320, 180);
            surface.Begin();
            canvas.Background(blur.Image, displayAspect: aspect);
            canvas.End();

            return surface.Bitmap.GetPixel(0, 0);
        }

        Assert.True(Corner(1) is { Red: < 8, Blue: > 20 }, "pillarbox blur crops vertically");
        Assert.True(Corner(3.2) is { Red: > 20, Blue: < 8 }, "letterbox blur crops horizontally");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VideoReusesSourceImagesWhenTheWindowChangesShape(bool transparent)
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);
        var pool = System.Threading.Channels.Channel.CreateBounded<VideoFrame>(1);
        var frame = new VideoFrame(64, 36, pool.Writer);
        Array.Fill(frame.Pixels, (byte)255);

        if (transparent)
            Array.Clear(frame.Pixels);

        using var image = frame.BorrowImage();
        using var blur = new VideoBlur();
        blur.Update([0, 0, 255, 255], 1, 1);
        var original = image.AtSize(64, 36, 255);
        var thumbnail = blur.Image.AtSize(32, 18, 255);
        var bar = new SkiaSharp.SKColor(137, 0, 0);
        var movie = transparent ? bar : SkiaSharp.SKColors.White;

        void Draw(int width, int height)
        {
            surface.Resize(width, height);
            surface.Begin();
            canvas.Video(image, blur.Image);
            canvas.End();

            // A viewport-sized CPU resize would evict the source from either cache.
            Assert.Same(original, image.AtSize(64, 36, 255));
            Assert.Same(thumbnail, blur.Image.AtSize(32, 18, 255));
        }

        Draw(344, 144);

        for (int x = 0; x < 344; x++)
            Assert.Equal(x is >= 44 and < 300 ? movie : bar, surface.Bitmap.GetPixel(x, 72));

        Draw(320, 240);

        for (int y = 0; y < 240; y++)
            Assert.Equal(y is >= 30 and < 210 ? movie : bar, surface.Bitmap.GetPixel(160, y));
    }

    [Fact]
    public void QueuedFramesUseTheLatestOverlayOnlyForTheSameStage()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var pixels = new SkiaSharp.SKBitmap(320, 180);
        using var target = new SkiaSharp.SKCanvas(pixels);
        var stage = new object();
        string? painted = null;
        var queued = canvas.CreateScene(() => painted = "lyrics", stage);

        canvas.CreateScene(() => painted = "paused", stage);
        queued.Paint(target, 320, 180);
        Assert.Equal("paused", painted);

        painted = null;
        canvas.CreateScene(() => painted = "next song", new object());
        queued.Paint(target, 320, 180);
        Assert.Null(painted);
    }

    [Fact]
    public void ProducesAStageScene()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());

        using var pixels = new SkiaSharp.SKBitmap(320, 180);
        using var target = new SkiaSharp.SKCanvas(pixels);
        int paints = 0;
        var active = canvas.CreateScene(() =>
        {
            paints++;
            canvas.RequestAnimationFrame();
        });

        Assert.True(active.Paint(target, 320, 180), "a playing scene schedules another frame");

        var paused = canvas.CreateScene(() => paints++);

        Assert.True(!active.Paint(target, 320, 180) && paints == 1, "ignore a queued paint of the old scene");
        Assert.True(!paused.Paint(target, 320, 180) && paints == 2, "draw a still scene once");
        canvas.ClearImages();
        Assert.True(!paused.Paint(target, 320, 180) && paints == 2, "close the scene before clearing its resources");
    }

    [Fact]
    public void RendersTheBundledMenuSvgs()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());

        string[] names = [
            "intro_bg.svg", "intro_sing.svg", "intro_configure.svg", "intro_quit.svg",
            "mainmenu_back_highlight.svg", "mainmenu_comment_bg.svg", "mainmenu_scomment_bg.svg", "logo.svg",
            "audiodevices_bg.svg", "audiodevices_dev_bg.svg", "device_selector.svg", "icon_pdev.svg"
        ];

        foreach (string name in names)
            Assert.NotNull(canvas.Image(name));
    }

    [Fact]
    public void RendersAndReloadsTheTheme()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);

        surface.Begin();

        var overlay = canvas.Image("sing_bg_top.svg");

        Assert.True(overlay is { Width: > 0 }, "theme SVG");
        canvas.Background(overlay);
        Assert.True(canvas.Text.Label("songs_song", "Karaokous", 50, 50) > 0, "theme font and text layout");

        var png = Path.Combine(profile.Temp.FullName, "stage.png");

        surface.Screenshot(png);
        canvas.End();
        Assert.True(canvas.Image(png) is { Width: Canvas.Width, Height: 768 }, "PNG render and reload");
    }

    [Fact]
    public void RendersMixedScriptAsOneWord()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);
        var png = Path.Combine(profile.Temp.FullName, "stage.png");

        // A word split over three notes must measure and draw identically
        // when the middle note contains a Cyrillic lookalike.
        byte[] RenderWord(string middle)
        {
            Syllable[] notes = [new(1, 2, "M"), new(2, 3, middle), new(3, 5, "on")];
            var part = new Part("Voice", [new Phrase(notes)]);
            using var lyrics = new Lyrics(canvas, [part], new Settings());

            surface.Begin();
            lyrics.Draw(1.3);
            surface.Screenshot(png);
            canvas.End();

            return File.ReadAllBytes(png);
        }

        Assert.True(RenderWord("o").SequenceEqual(RenderWord("\u043e")), "mixed-script lyric pixels");
    }

    [Theory]
    [InlineData(.5)] // Preview
    [InlineData(1.75)] // Current line, before the cue
    [InlineData(2.5)] // Highlighted
    public void ItalicSyllablesHaveDistinctInk(double time)
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);
        surface.Resize(Canvas.Width, 240);

        byte[] Render(bool italic)
        {
            var part = new Part("Voice", [
                new Phrase([new(0, 1, "Sing")]),
                new Phrase([new(1, 2, "Sing"), new(2, 3, " freely", Italic: italic)])
            ]);
            using var lyrics = new Lyrics(canvas, [part], new Settings());
            surface.Begin();
            lyrics.Draw(time);
            canvas.End();

            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        // Reuse the same glyph cache for both versions of the same word.
        Assert.False(Render(false).SequenceEqual(Render(true)));
    }

    [Fact]
    public void SlideUsesPreparedRowsAndMatchesSeekingStraightToTheTransition()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true };
        Syllable[] next = [new(2, 2.5, "Next"), new(2.5, 3, " line", Italic: true)];
        Syllable[] following = [new(3, 4, "Preview")];
        var part = new Part("Voice", [new Phrase([new(1, 2, "First")]), new Phrase(next), new Phrase(following)]);

        byte[] Render(bool play)
        {
            using var canvas = new Canvas(settings);
            using var surface = new TestSurface(canvas);
            using var lyrics = new Lyrics(canvas, [part], settings);
            surface.Resize(688, 288);

            void Draw(double time)
            {
                surface.Begin();
                lyrics.Draw(time);
                canvas.End();
            }

            if (play)
            {
                for (int i = 0; i < 4; i++)
                    Draw(1.9 + i / 60d);

                // Both styles must be ready before the first frame of the slide.
                var styles = new LyricStyles(canvas.Text, settings.Lyrics);
                Assert.False(canvas.Text.PrepareLyric(next, styles.Theme(false)));
                Assert.False(canvas.Text.PrepareLyric(following, styles.Theme(true)));
            }

            Draw(2.125);

            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        Assert.True(Render(true).SequenceEqual(Render(false)));
    }

    [Fact]
    public void PreparingLyricsRasterizesOnlyOneMissingSyllablePerFrame()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        var style = canvas.Text.StyleFor("sing_lyricscurrent");
        Syllable[] notes = [new(1, 2, "One"), new(2, 3, "One"), new(3, 4, "Two")];

        Assert.True(canvas.Text.PrepareLyric(notes, style));
        Assert.True(canvas.Text.PrepareLyric(notes, style));
        Assert.False(canvas.Text.PrepareLyric(notes, style));
    }

    [Fact]
    public void ShortSyllablesGrowAtSubpixelPrecision()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);

        // A short syllable should keep moving when a frame changes its
        // width by much less than one physical pixel.
        var glyph = canvas.Text.Raster("a", canvas.Text.StyleFor("sing_lyricscurrent"), true);

        surface.Resize(200, 120);

        var frames = new HashSet<string>();

        for (int i = 0; i < 12; i++)
        {
            surface.Begin();
            canvas.Text.Draw(glyph, 683, 410, 4 + .01 * i);

            var pixels = surface.Bitmap.GetPixelSpan();

            frames.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
            canvas.End();
        }

        Assert.True(frames.Count == 12, "fractional lyric growth produces distinct frames");
    }

    [Theory]
    [InlineData(0, false, "01:00")]
    [InlineData(4, false, "01:00")]
    [InlineData(5, true, "01:00   ENTER to skip instrumental break")]
    [InlineData(double.PositiveInfinity, false, "01:00   ENTER to skip outro")]
    [InlineData(double.PositiveInfinity, true, "01:00   ENTER to skip outro   Autoplay enabled")]
    public void ClockShowsTheAvailableSkipAction(double wait, bool autoplay, string expected)
    {
        Assert.Equal(expected, StageView.ClockLabel(60, 90, wait, autoplay));
    }

    [Fact]
    public void ClockHidesTheOutroHintInTheLastFourSeconds()
    {
        Assert.Equal("01:26", StageView.ClockLabel(86, 90, double.PositiveInfinity, false));
        Assert.Equal("01:26   Autoplay enabled", StageView.ClockLabel(86, 90, double.PositiveInfinity, true));
    }

    [Fact]
    public void ProgressMovesOnEveryFrame()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);

        // At 60 Hz a four-minute song moves just over two pixels per
        // second on this bar. The clock text stays fixed during the test.
        using (var stage = new StageView(canvas, new Settings(), new Song("", "Test", "Progress", "")))
        {
            var buffer = surface.Bitmap;

            string Progress(double time)
            {
                surface.Begin();
                stage.DrawClock(time, 240);
                canvas.End();

                var bar = buffer.GetPixelSpan()[..(buffer.RowBytes * 44)];

                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bar));
            }

            var steps = Enumerable.Range(0, 30).Select(i => Progress(80.25 + i / 60d)).ToArray();
            int distinct = steps.Distinct().Count();

            Assert.True(distinct == steps.Length, $"fractional song progress ({distinct}/30 distinct frames)");
            Assert.True(Progress(80.25) == steps[0] && Progress(80.25) == steps[0], "seeking back and pausing keep the bar still");
        }
    }

    [Fact]
    public void LetterCountersStayTransparent()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);
        var png = Path.Combine(profile.Temp.FullName, "stage.png");

        // A counter (the hole in a letter) must reveal the background.
        surface.Begin(new SkiaSharp.SKColor(21, 64, 106));
        canvas.Text.Label("mainmenu_option_selected", "Perform", 205, 246, scale: 3);
        surface.Screenshot(png);
        canvas.End();

        using var frame = SkiaSharp.SKBitmap.Decode(png);
        var background = frame.GetPixel(0, 0);

        Assert.True(frame.GetPixel(240, 240).Red > 200, "menu letters keep their white fill");
        Assert.True(frame.GetPixel(256, 228) == background, "P counter is transparent");
        Assert.True(frame.GetPixel(337, 235) == background, "e counter is transparent");
        Assert.True(frame.GetPixel(542, 246) == background, "o counter is transparent");
    }

    [Fact]
    public void CustomSvgOverridesBundledArtwork()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new());

        string theme = Path.Combine(Storage.Home, "themes", "default");

        Directory.CreateDirectory(theme);
        File.WriteAllText(Path.Combine(theme, "logo.svg"), """
            <svg xmlns="http://www.w3.org/2000/svg" width="72" height="36">
              <rect width="72" height="36" fill="red"/>
            </svg>
            """);

        canvas.ClearImages();
        Assert.True(canvas.Image("logo.svg") is { Width: 108, Height: 54 }, "user SVG overrides bundled menu art");
    }

    [Fact]
    public void TintRepeatsEveryTwentySeconds()
    {
        // One third of a revolution moves red towards blue. Neutral gray stays put.
        using var colors = new SkiaSharp.SKBitmap(2, 1);

        colors.SetPixel(0, 0, SkiaSharp.SKColors.Red);
        colors.SetPixel(1, 0, SkiaSharp.SKColors.Gray);

        using var rotated = MenuBackground.Shade(colors, 6667);
        using var repeated = MenuBackground.Shade(colors, 26667);

        Assert.True(rotated.GetPixel(0, 0).Blue > 250 && rotated.GetPixel(0, 0).Red < 5, "RGB rotation direction");
        Assert.True(rotated.GetPixel(1, 0) == SkiaSharp.SKColors.Gray, "tint preserves gray");
        Assert.True(rotated.GetPixel(0, 0) == repeated.GetPixel(0, 0), "20-second tint loop");
    }
}
