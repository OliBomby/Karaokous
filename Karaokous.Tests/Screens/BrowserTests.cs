using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using static SDL2.SDL;

namespace Karaokous.Tests;

/// <summary>Checks browser behavior that a first-frame menu capture cannot show.</summary>
public sealed class BrowserTests
{
    [AvaloniaFact]
    public async Task BrowserWrapsArtistCreditsBeforeRasterizingAndReflowsOnResize()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        using var host = DesktopHost.Create(new Settings());
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        var catalog = host.Services.GetRequiredService<Catalog>();
        var window = host.Services.GetRequiredService<MainWindow>();
        var view = new BrowserView { DataContext = browser };
        ThemeText.SetPalette(view, theme);
        window.Content = view;
        window.Show();

        async Task Show(string artist)
        {
            File.WriteAllText(profile.Main, $"""
                #TITLE:Sunny Afternoon
                #ARTIST:{artist}
                #BPM:120
                #AUDIO:back.ogg
                : 0 4 3 Test
                E
                """);
            catalog.Scan([profile.Songs], force: true, token: TestContext.Current.CancellationToken);
            await browser.Picker.RefreshAsync();
            browser.RefreshView(theme, actions, 768, () => { });
            Dispatcher.UIThread.RunJobs();
            view.UpdateLayout();
        }

        string artists = string.Join(", ", Enumerable.Repeat("Mira and Leo", 10));
        await Show(artists);
        Assert.Equal(2, browser.WrappedTitle.Length);
        Assert.Equal(browser.Title, string.Join(" ", browser.WrappedTitle));
        browser.RefreshView(theme, actions, 384, () => { });
        Assert.Empty(browser.WrappedTitle);

        // A single bitmap of these credits would exceed the 16,384 pixel texture limit.
        await Show(string.Join(", ", Enumerable.Repeat(artists, 12)));
        Assert.StartsWith("Mira", browser.WrappedTitle[0]);
        Assert.EndsWith("Sunny Afternoon", browser.WrappedTitle[^1]);
        var lines = view.GetVisualDescendants().OfType<ThemeText>()
            .Where(t => t.Face == "songs_song" && t.IsVisible).ToArray();
        Assert.Equal(browser.WrappedTitle, lines.Select(t => t.Text));
        Assert.All(lines, line =>
            Assert.InRange(line.TranslatePoint(new Point(0, line.Bounds.Height), view)!.Value.Y, 0, 500));
        Assert.True(theme.Label("mainmenu_option", browser.Title).Image.PixelSize.Width <= 16384);
        Assert.True(theme.Label("sing-songinfo", browser.Title).Image.PixelSize.Width <= 16384);
        string unspaced = string.Concat(Enumerable.Repeat("星空🎤", 300));
        var wrapped = theme.WrapLabel("songs_song", unspaced, 1250);
        Assert.True(wrapped.Length > 1);
        Assert.Equal(unspaced, string.Concat(wrapped));
        Assert.All(wrapped, line => Assert.True(theme.Label("songs_song", line).Image.PixelSize.Width <= 16384));
        window.Close();
    }

    [AvaloniaFact]
    public void ScrollingLongCreditsKeepsTheBrowserControlsCached()
    {
        using var profile = new TestProfile();
        using var theme = new MenuTheme("default");
        const string hint = "Search and sort";
        var controls = theme.Label("songs_order", hint);
        string credits = string.Concat(Enumerable.Repeat("Mira, 星の空, Leo, ", 8));
        var first = theme.Label("songs_song", credits);

        // Render enough unique titles to exceed the cache budget. Each title
        // changes, while the same controls are drawn on every frame.
        long pixels = 0;
        for (int i = 1; pixels < 14_000_000; i++)
        {
            var title = theme.Label("songs_song", $"{credits}Song {i}");
            Assert.InRange(title.Padding, 0, title.Height);
            var size = title.Image.PixelSize;
            pixels += size.Width * size.Height;
            Assert.Same(controls, theme.Label("songs_order", hint));
        }
        Assert.NotSame(first, theme.Label("songs_song", credits));
    }

    [AvaloniaFact]
    public async Task WiderBrowserFitsMoreCoversBelowTheTitle()
    {
        using var profile = new TestProfile();
        profile.CreateSong();

        for (int i = 0; i < 30; i++)
            File.Copy(profile.Main, Path.Combine(profile.Songs, $"song{i}.txt"));

        using var host = DesktopHost.Create(new Settings());
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        await browser.Picker.RefreshAsync();
        browser.Picker.Select(15);

        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var window = host.Services.GetRequiredService<MainWindow>();
        var view = new BrowserView { DataContext = browser };
        ThemeText.SetPalette(view, theme);
        window.Content = view;
        window.Show();

        int previous = 0;
        foreach (int height in new[] { 768, 585, 384 })
        {
            window.Height = height;
            browser.RefreshView(theme, actions, height, () => { });
            Dispatcher.UIThread.RunJobs();

            int visible = CheckCovers();
            Assert.True(visible > previous);
            previous = visible;

            // Check the tilted edges midway through a one-song scroll too.
            var motion = new BrowserAnimation();
            motion.Tick(browser, 0);
            browser.Picker.Select(browser.Picker.Index + 1);
            motion.Tick(browser, 1);
            motion.Tick(browser, 1.11);
            CheckCovers();
        }

        window.Close();

        int CheckCovers()
        {
            view.UpdateLayout();
            var title = view.GetVisualDescendants().OfType<ThemeText>().Single(t => t.Face == "songs_song");
            double bottom = (title.Bounds.Height + theme.Label(title.Face, browser.Title).Height) / 2;
            double titleBottom = title.TranslatePoint(new Point(0, bottom), view)!.Value.Y;
            int visible = 0;

            foreach (var button in view.GetVisualDescendants().OfType<Avalonia.Controls.Button>())
            {
                if (button.DataContext is not Cover)
                    continue;

                var left = button.TranslatePoint(default, view)!.Value;
                var right = button.TranslatePoint(new Point(button.Bounds.Width, 0), view)!.Value;
                Assert.True(Math.Min(left.Y, right.Y) > titleBottom);

                if (left.X >= 0 && right.X <= view.Bounds.Width)
                    visible++;
            }

            return visible;
        }
    }

    [AvaloniaFact]
    public async Task WideCarouselAndQueueKeepAllVisibleArtwork()
    {
        using var profile = new TestProfile();
        using var pictures = new SongPictures("default");
        using var bitmap = new SKBitmap(8, 8);
        pictures.BeginFrame(Canvas.Width);

        for (int i = 0; i < 26; i++)
        {
            string path = Path.Combine(profile.Songs, $"{i}.png");
            using var file = File.Create(path);
            bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
            pictures.Get(path);
        }

        await pictures.LoadVisibleAsync()!;
        Assert.Null(pictures.LoadVisibleAsync());
        Assert.All(Directory.EnumerateFiles(profile.Songs), path => Assert.NotNull(pictures.Get(path)));
    }

    [AvaloniaFact]
    public async Task CachedAudioUsesItsAttachedPictureWithoutTreatingItAsVideo()
    {
        using var profile = new TestProfile();
        string path = Path.Combine(profile.Songs, "cached.mp3");
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=1", "-f", "lavfi", "-i",
            "color=red:s=64x64:d=0.1", "-map", "0:a", "-map", "1:v", "-c:a", "libmp3lame",
            "-c:v", "mjpeg", "-frames:v", "1", "-disposition:v", "attached_pic", path);
        await encoder.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, encoder.ExitCode);
        Assert.Equal(0, MediaInfo.Probe(path).Width);
        var song = new Song("test.kara.json", "Artist", "Title", path) { Repository = "test" };
        using var theme = new MenuTheme("default");
        theme.Songs.BeginFrame(Canvas.Width);
        var placeholder = Cover.Artwork(theme, song);
        await theme.Songs.LoadVisibleAsync()!;
        var cover = Cover.Artwork(theme, song);
        Assert.NotNull(cover);
        Assert.NotSame(placeholder?.Image, cover.Value.Image);
        Assert.Equal(1, cover.Value.Aspect);
        File.Delete(path);
        Assert.Same(placeholder?.Image, Cover.Artwork(theme, song)?.Image);
    }

    [AvaloniaFact]
    public async Task EmbeddedPngFillsTheBrowserAndStageForLocalAndCachedAudio()
    {
        using var profile = new TestProfile();
        string path = Path.Combine(profile.Songs, "audio.mp3");
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=1", "-c:a", "libmp3lame", path);
        await encoder.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, encoder.ExitCode);

        using var bitmap = new SKBitmap(960, 540);
        bitmap.Erase(SKColors.Coral);
        using (var file = TagLib.File.Create(path))
        {
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(png.ToArray()))];
            file.Save();
        }

        var local = new Song("local.ass", "Artist", "Title", path);
        var cached = local with { Repository = "test" };
        using var theme = new MenuTheme("default");
        theme.Songs.BeginFrame(Canvas.Width);
        Assert.False(BrowserArtwork.TryBackground(theme, local, out _));
        await theme.Songs.LoadVisibleAsync()!;
        Assert.True(BrowserArtwork.TryBackground(theme, cached, out var picture));
        Assert.NotNull(picture?.Background);
        Assert.Same(picture, theme.Songs.GetCover(local));
        Assert.Equal(16d / 9, picture.Aspect, 3);

        var settings = new Settings();
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(320, 180);
        void Check(Song song, bool preview, SKColor expected)
        {
            using var view = new StageView(canvas, settings, song, preview);
            surface.Begin();
            view.DrawBackground(0);
            canvas.End();
            Assert.Equal(expected, surface.Bitmap.GetPixel(160, 90));
            Assert.False(view.HasVideo);
        }

        Check(local, false, SKColors.Coral);
        Check(cached, true, SKColors.Coral);
        string backdrop = Path.Combine(profile.Songs, "background.png");
        bitmap.Erase(SKColors.Blue);
        using (var stream = File.Create(backdrop))
            bitmap.Encode(stream, SKEncodedImageFormat.Png, 100);
        Check(cached with { Background = backdrop }, false, SKColors.Blue);
    }

    [AvaloniaFact]
    public void VocalIconShowsOneSingerPerPart()
    {
        using var theme = new MenuTheme("default");
        Assert.Null(BrowserArtwork.VocalIcon(theme, null));
        Assert.Null(BrowserArtwork.VocalIcon(theme, new Song("", "", "", "")));

        foreach (int voices in new[] { 1, 2, 8, 32 })
        {
            var song = new Song("", "", "", "") { Voices = voices };
            var icon = BrowserArtwork.VocalIcon(theme, song);
            var row = Assert.IsType<DrawingGroup>(icon?.Drawing);
            var positions = row.Children.OfType<ImageDrawing>().Select(image => image.Rect.X);

            Assert.Equal(voices, positions.Distinct().Count());
        }
    }

    [AvaloniaFact]
    public async Task CoverOnlyArtworkStaysSquareAndPansLeftInSubpixelSteps()
    {
        using var profile = new TestProfile();
        using var theme = new MenuTheme("default");
        string path = Path.Combine(profile.Songs, "cover.png");
        var song = new Song("", "", "", "") { Cover = path };

        // A red stripe down the first quarter identifies the start of each tile.
        using (var picture = new SKBitmap(1200, 1200))
        {
            using var canvas = new SKCanvas(picture);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.Clear(SKColors.Blue);
            canvas.DrawRect(0, 0, 300, 1200, red);

            using var file = File.Create(path);
            picture.Encode(file, SKEncodedImageFormat.Png, 100);
        }

        theme.Songs.BeginFrame(Canvas.Width);
        Assert.False(BrowserArtwork.TryBackground(theme, song, out _));
        await theme.Songs.LoadVisibleAsync()!;

        Assert.True(BrowserArtwork.TryBackground(theme, song, out var pictureData));
        var tile = pictureData?.Tile;
        Assert.NotNull(tile);
        Assert.Equal(tile.Width, tile.Height);

        // A single scanline captures the movement of the vertical stripe.
        var background = new AlbumTiles { Source = tile };
        background.Measure(new Size(Canvas.Width, 1));
        background.Arrange(new Rect(0, 0, Canvas.Width, 1));
        using var target = new RenderTargetBitmap(new PixelSize(Canvas.Width, 1));

        SKColor[] RenderRow(double seconds)
        {
            background.Elapsed = seconds;
            target.Render(background);

            using var png = new MemoryStream();
            target.Save(png, PngBitmapEncoderOptions.Default);

            using var result = SKBitmap.Decode(png.ToArray());

            return result.Pixels;
        }

        var start = RenderRow(0);
        var moved = RenderRow(4);
        Assert.Equal(SKColors.Red, start[305]);
        Assert.Equal(SKColors.Blue, moved[305]);
        Assert.Equal(SKColors.Red, moved[250]);
        Assert.Equal(start, RenderRow(20));

        // Measure the stripe's right edge by adding up fractional red coverage.
        // At 60 Hz each frame should move about 0.23 px, even across the wrap.
        double Edge(double seconds) =>
            RenderRow(seconds).Skip(300).Take(60).Sum(pixel => (int)pixel.Red) / 255d;

        double previous = Edge(19.5);

        for (int frame = 1; frame <= 60; frame++)
        {
            double current = Edge(19.5 + frame / 60d);
            Assert.InRange(previous - current, .05, .45);
            previous = current;
        }
    }

    [Fact]
    public void HighlightPulsesThreeTimesEveryTwoSeconds()
    {
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(0, BrowserAnimation.PulseOpacity(2d * i / 3), 6);
            Assert.Equal(Math.Sqrt(2) - 1, BrowserAnimation.PulseOpacity((2d * i + 1) / 3), 6);
        }
    }

    [Fact]
    public async Task SearchFindsAllKeywordsAcrossTheTitleAndArtistInAnyOrder()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        File.WriteAllText(Path.Combine(profile.Songs, "night.txt"), """
            #TITLE:Bad ∞ End ∞ Night
            #ARTIST:Hatsune Miku
            #BPM:120
            #AUDIO:back.ogg
            : 0 4 3 Test
            E
            """);
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var browser = new SongBrowser(catalog, new Settings());
        browser.Type("bad end night");
        await browser.RefreshAsync();
        var hit = Assert.Single(browser.Visible);
        Assert.Equal("Bad ∞ End ∞ Night", hit.Title);

        browser.ClearSearchOrFilter();
        browser.Type("  NIGHT  miku\tEn  ");
        await browser.RefreshAsync();
        Assert.Same(hit, Assert.Single(browser.Visible));
        browser.Type("missing");
        await browser.RefreshAsync();
        Assert.Empty(browser.Visible);
        browser.ClearSearchOrFilter();
        browser.Type("   ");
        await browser.RefreshAsync();
        Assert.Equal(2, browser.Count);
    }

    [AvaloniaFact]
    public async Task LatestSortWinsAndTheSongRowKeepsItsHelp()
    {
        using var profile = new TestProfile();
        profile.CreateSong();

        var browser = new SongBrowser(profile.ScanLibrary(), new Settings());
        await browser.RefreshAsync();
        string help = browser.Caption(browser.Selected, 0);

        browser.ChangeSort(1);
        var byTitle = browser.RefreshAsync();
        browser.Select(1);
        var selected = browser.Selected;
        browser.ChangeSort(-1);
        await browser.RefreshAsync();
        await byTitle;

        Assert.Equal(selected, browser.Selected);
        Assert.Equal(browser.Visible.OrderBy(song => song.Artist), browser.Visible);

        browser.ChangeSort(4);
        await browser.RefreshAsync();
        Assert.Equal(help, browser.Caption(browser.Selected, 0));
        browser.MoveFocus(1);
        Assert.Contains("Language", browser.Caption(browser.Selected, 0));
    }

    [Fact]
    public void VerticalArrowsSkipSourceWithoutAUsableRepositoryAndStopAtBothEnds()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        var browser = host.Services.GetRequiredService<BrowserViewModel>();

        void Press(Key key, SongBrowser.Row expected)
        {
            browser.HandleKey(key, ctrl: false, shift: false);
            Assert.Equal(expected, browser.Picker.Focus);
        }

        Press(Key.Down, SongBrowser.Row.Playlist);
        Press(Key.Down, SongBrowser.Row.Playlist);
        Press(Key.Up, SongBrowser.Row.Songs);
        Press(Key.Up, SongBrowser.Row.Sort);
        Press(Key.Up, SongBrowser.Row.Filter);
        Press(Key.Up, SongBrowser.Row.Details);
        Press(Key.Up, SongBrowser.Row.Details);
        Press(Key.Down, SongBrowser.Row.Filter);
    }

    [Fact]
    public void HeldArrowsAccelerateOnTheGameClockWithoutBurstingAfterAStall()
    {
        var repeat = new SongRepeat(Key.Right);
        Assert.False(repeat.Due(.199));
        Assert.True(repeat.Due(.201));
        Assert.False(repeat.Due(.38));
        Assert.True(repeat.Due(.382));
        Assert.True(repeat.Due(.549));
        Assert.True(repeat.Due(2));
        Assert.False(repeat.Due(2.001));
    }

    [AvaloniaFact]
    public async Task HeldArrowsScrollContinuouslyAcrossWrapsAndSettleOnRelease()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        for (int i = 0; i < 20; i++)
            File.Copy(profile.Main, Path.Combine(profile.Songs, $"song{i}.txt"));

        using var host = DesktopHost.Create(new Settings());
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        await browser.Picker.RefreshAsync();
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());

        foreach (int hz in new[] { 30, 60, 144 })
            foreach (var key in new[] { Key.Left, Key.Right })
            {
                int direction = key == Key.Left ? -1 : 1;
                var repeat = new SongRepeat(key);
                var motion = new BrowserAnimation();
                browser.RefreshView(theme, actions, 768, () => { });
                motion.Tick(browser, 0);
                var center = browser.Songs.Single(c => c.Index == browser.Picker.Index).Offset;

                for (int frame = 0; frame <= 10 * hz; frame++)
                {
                    double now = (double)frame / hz;
                    double previous = motion.Cursor;
                    if (frame == 0 || repeat.Due(now))
                    {
                        var old = browser.Songs.Single(c => c.Index == browser.Picker.Index);
                        browser.HandleKey(key, ctrl: false, shift: false);
                        browser.RefreshView(theme, actions, 768, () => { });
                        motion.RefreshCovers(browser);
                        Assert.Equal(old.Offset, browser.Songs.Single(c => c.Index == old.Index).Offset);
                    }

                    motion.Tick(browser, now);
                    double travel = direction * (motion.Cursor - previous);
                    Assert.InRange(travel, 0, 1.2);
                    Assert.InRange(direction * (browser.Picker.Slot - motion.Cursor), 0, 3.5);
                    if (now > 8)
                        Assert.Equal(1, travel, 4);
                }

                // A delayed frame should not turn fast repeats back into slow single taps.
                for (int frame = 0; frame < hz; frame++)
                {
                    double now = 10.3 + (double)frame / hz;
                    Assert.True(repeat.Due(now));
                    browser.HandleKey(key, ctrl: false, shift: false);
                    motion.Tick(browser, now);
                    Assert.InRange(direction * (browser.Picker.Slot - motion.Cursor), 0, 3.5);
                }

                browser.RefreshView(theme, actions, 768, () => { });
                motion.RefreshCovers(browser);
                motion.Tick(browser, 11.3 + 4d / hz);
                Assert.Equal(browser.Picker.Slot, motion.Cursor);
                var selected = Assert.Single(browser.Songs, c => c.Index == browser.Picker.Index);
                Assert.Equal(center, selected.Offset);
            }
    }

    [AvaloniaFact]
    public async Task TwoSongsKeepTheirPositionsWhileTheSelectionMoves()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        string second = Path.Combine(profile.Songs, "second.txt");
        File.WriteAllText(second, File.ReadAllText(profile.Main).Replace("Été", "Winter"));
        using var host = DesktopHost.Create(new Settings { Preview = false, Normalize = false, Port = 0 });
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: true, play: null);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(desktop);
        var motion = new BrowserAnimation();
        Song? chosen = null;
        void Refresh() => browser.RefreshView(theme, actions, 768, () => chosen = browser.Selected);
        Refresh();
        motion.Tick(browser, 0);
        var positions = browser.Songs.Select(c => c.Offset).ToArray();
        Assert.True(positions[0].Left < positions[1].Left);

        void Check(int selected, double time)
        {
            Refresh();
            foreach (double frame in new[] { time, time + .11, time + .25 })
            {
                motion.Tick(browser, frame);
                Assert.Equal(positions, browser.Songs.Select(c => c.Offset));
                Assert.All(browser.Songs, cover => Assert.Equal(1, cover.Opacity));
                Assert.Equal(selected, Assert.Single(browser.Songs, c => c.Shade == 0).Index);
            }
            Assert.Equal(selected, browser.Picker.Index);
        }

        browser.HandleKey(Key.Right, false, false);
        Check(1, 1);
        browser.Scroll(-1);
        Check(0, 2);
        browser.Songs[1].Command.Execute(null);
        Check(1, 3);
        Assert.Null(chosen);
        browser.Songs[1].Command.Execute(null);
        Assert.Equal(browser.Picker.Visible[1], chosen);
        browser.HandleKey(Key.Right, false, false);
        Check(0, 4);
    }

    [AvaloniaFact]
    public async Task ShortListsWrapOneCoverAtATimeWithoutDuplicates()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        File.Copy(profile.Main, Path.Combine(profile.Songs, "second.txt"));
        File.Copy(profile.Main, Path.Combine(profile.Songs, "third.txt"));

        using var host = DesktopHost.Create(new Settings());
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        await browser.Picker.RefreshAsync();
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var motion = new BrowserAnimation();
        browser.RefreshView(theme, actions, 768, () => { });
        motion.Tick(browser, 0);
        Assert.Equal([2, 0, 1], browser.Songs.Select(c => c.Index));

        browser.HandleKey(Key.Left, ctrl: false, shift: false);
        browser.RefreshView(theme, actions, 768, () => { });
        motion.Tick(browser, 0);
        motion.Tick(browser, .11);
        Assert.Equal(-.5, motion.Cursor, 6);
        Assert.Equal(0, browser.Songs.Single(c => c.Index == 1).Opacity, 6);

        motion.Tick(browser, .22);
        Assert.Equal([1, 2, 0], browser.Songs.Select(c => c.Index));
        Assert.All(browser.Songs, cover => Assert.Equal(1, cover.Opacity));
    }

    [AvaloniaFact]
    public async Task BrowserWrapsAndDefersPhotosEvenWithoutAudioPreviews()
    {
        using var profile = new TestProfile();
        using var image = new SKBitmap(800, 450);
        File.WriteAllBytes(profile.Audio, []);
        for (int i = 0; i < 3; i++)
        {
            using var file = File.Create(Path.Combine(profile.Songs, $"{i}.png"));
            image.Erase(new SKColor((byte)(80 * i), 0, 0));
            image.Encode(file, SKEncodedImageFormat.Png, 100);
            File.WriteAllText(Path.Combine(profile.Songs, $"{i}.txt"), $"""
                #TITLE:Title {i}
                #ARTIST:Artist
                #AUDIO:back.ogg
                #BACKGROUND:{i}.png
                #BPM:120
                : 0 4 3 Test
                E
                """);
        }

        using var host = DesktopHost.Create(new Settings { Preview = false, Normalize = false, Port = 0 });
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var desktop = host.Services.GetRequiredService<Desktop>();
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        var playback = host.Services.GetRequiredService<BrowserPlayback>();
        var menus = host.Services.GetRequiredService<MenuPresenter>();
        await desktop.OpenAsync(openBrowser: true, play: null);
        var window = host.Services.GetRequiredService<MainWindow>();
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            await menus.ArtworkReady;
            Dispatcher.UIThread.RunJobs();
            var original = Assert.IsType<ImageBrush>(browser.Artwork);
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int changes = 0;
            playback.PlayerChanged += () =>
            {
                changes++;
                settled.TrySetResult();
            };

            // A second native key-down for the same press must not add another step.
            Assert.Equal(3, browser.Picker.Count);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left });
            Assert.Equal(2, browser.Picker.Index);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left });
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Left });
            Assert.Equal(2, browser.Picker.Index);
            desktop.KeyDown(Key.Right, KeyModifiers.None, 768);
            Assert.Equal(0, browser.Picker.Index);
            desktop.KeyDown(Key.PageUp, KeyModifiers.None, 768);
            Assert.Equal(2, browser.Picker.Index);
            desktop.KeyDown(Key.Left, KeyModifiers.None, 768);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, browser.Picker.Index);
            Assert.Contains("Title 1", browser.Title);
            Assert.Same(original, browser.Artwork);
            Assert.Equal(0, changes);

            await settled.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, changes);
            Assert.Equal(browser.Selected, playback.Backdrop);
            Assert.NotNull(browser.Artwork);
            Assert.NotSame(original, browser.Artwork);
            Assert.Null(playback.Playing);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task BrowserNavigationKeepsThePlayingVideoAndClosingCancelsASwitch()
    {
        using var profile = new TestProfile();
        string movie = Path.Combine(profile.Songs, "movie.mp4");

        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=red:s=320x180",
            "-f", "lavfi", "-i", "anullsrc=cl=stereo", "-t", "8", "-c:v", "mpeg4", "-c:a", "aac", movie);
        await encoder.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, encoder.ExitCode);

        for (int i = 0; i < 2; i++)
            File.WriteAllText(Path.Combine(profile.Songs, $"song{i}.txt"), $"""
                #ARTIST:Artist {i}
                #TITLE:Title {1 - i}
                #AUDIO:movie.mp4
                #VIDEO:movie.mp4
                #BPM:120
                : 0 4 3 Test
                E
                """);

        SDL_SetMainReady();
        SDL_SetHint("SDL_AUDIODRIVER", "dummy");
        Assert.Equal(0, SDL_Init(SDL_INIT_AUDIO));

        try
        {
            using var host = DesktopHost.Create(new Settings { Normalize = false, Port = 0 });
            host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
            var desktop = host.Services.GetRequiredService<Desktop>();
            var browser = host.Services.GetRequiredService<SongBrowser>();
            var messages = host.Services.GetRequiredService<Notifications>();
            var preview = host.Services.GetRequiredService<BrowserPlayback>();
            var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int changes = 0;

            preview.PlayerChanged += () =>
            {
                changes++;

                if (preview.Playing != null)
                    active.TrySetResult();
            };

            await desktop.OpenAsync(openBrowser: true, play: null);
            await active.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            var song = browser.Selected;
            int before = changes;
            browser.ChangeSort(1);
            await browser.RefreshAsync();
            preview.SchedulePreview(0);
            await Task.Delay(60, TestContext.Current.CancellationToken);

            Assert.Equal(song, browser.Selected);
            Assert.Equal(before, changes);
            Assert.True(preview.ShowVideo);

            preview.TogglePause();
            var scene = preview.CreateScene();
            Assert.NotNull(scene);
            await CheckPausedVideoResize(scene);
            preview.Select(0);
            Assert.NotEqual(song, browser.Selected);
            Assert.Same(song, preview.Playing);
            Assert.Same(song, preview.Backdrop);
            Assert.True(preview.ShowVideo);
            Assert.Same(scene, preview.CreateScene());
            preview.Select(1);
            Assert.Equal(song, browser.Selected);
            Assert.Equal(before, changes);
            preview.TogglePause();
            CheckQueuedBrowserFrames(desktop);

            active = new(TaskCreationOptions.RunContinuationsAsynchronously);
            preview.Select(0);
            preview.Select(1);
            preview.Select(0);
            Assert.Same(song, preview.Playing);
            await active.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Same(browser.Selected, preview.Playing);
            Assert.Same(browser.Selected, preview.Backdrop);
            Assert.Equal(before + 2, changes); // One stop and one start.

            active = new(TaskCreationOptions.RunContinuationsAsynchronously);
            preview.StartJukebox();
            await active.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var jukebox = Assert.IsType<StageScene>(desktop.CreateScene());
            Assert.NotSame(scene, jukebox);
            preview.ShowTitle();
            Assert.Same(jukebox, desktop.CreateScene());
            desktop.KeyDown(Key.Pause, KeyModifiers.None, 768);
            Assert.Same(jukebox, desktop.CreateScene());

            preview.Select(1);
            preview.Stop();
            Dispatcher.UIThread.RunJobs();

            Assert.False(preview.ShowVideo);
            Assert.Null(preview.Playing);
            Assert.Null(messages.Message);
        }
        finally
        {
            SDL_Quit();
        }
    }

    static void CheckQueuedBrowserFrames(Desktop desktop)
    {
        var browser = Assert.IsType<BrowserViewModel>(desktop.Current.Value);
        using var bitmap = new SKBitmap(320, 180);
        using var target = new SKCanvas(bitmap);
        var queued = Assert.IsType<StageScene>(desktop.CreateScene());

        void Press(Key key)
        {
            desktop.KeyDown(key, KeyModifiers.None, 768);
            var next = Assert.IsType<StageScene>(desktop.CreateScene());

            // The compositor may paint the queued scene before receiving the new one.
            target.Clear(SKColors.Black);
            queued.Paint(target, 320, 180);
            Assert.True(bitmap.GetPixel(160, 90).Red > 240, $"Missing preview after {key}");
            queued = next;
        }

        Press(Key.Up);
        Press(Key.Down);
        Press(Key.Insert);
        Press(Key.Down);
        Press(Key.Enter);
        Assert.NotNull(browser.Popup);
        Press(Key.Down);
        Press(Key.Up);
        Press(Key.Escape);
        Assert.Null(browser.Popup);
    }

    /// <summary>A resize must create the blurred bars even when no new frame arrives.</summary>
    static async Task CheckPausedVideoResize(StageScene scene)
    {
        using var bitmap = new SKBitmap(320, 480);
        using var target = new SKCanvas(bitmap);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        // Wait for the decoder to deliver the red frame at the original 16:9 size.
        while (true)
        {
            scene.Paint(target, 320, 180);
            var pixel = bitmap.GetPixel(160, 90);

            if (pixel.Red > 240 && pixel.Blue < 20)
                break;

            await Task.Delay(15, timeout.Token);
        }

        scene.Paint(target, 320, 480);
        Assert.True(bitmap.GetPixel(160, 240).Red > 240);

        foreach (int y in new[] { 10, 470 })
        {
            var bar = bitmap.GetPixel(160, y);
            Assert.InRange((int)bar.Red, 125, 145);
            Assert.True(bar.Blue < 10 && bar.Green < 10);
        }
    }
}
