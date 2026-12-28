using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using static SDL2.SDL;

namespace Karaokous.Tests;

/// <summary>Checks browser behavior that a first-frame menu capture cannot show.</summary>
public sealed class BrowserTests
{
    [AvaloniaFact]
    public async Task CoverOnlyArtworkStaysSquareAndPansLeft()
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
        Assert.Null(BrowserArtwork.Background(theme, song, 768));
        await theme.Songs.LoadVisibleAsync()!;

        var brush = BrowserArtwork.Background(theme, song, 768);
        Assert.NotNull(brush);
        Assert.Equal(brush.DestinationRect.Rect.Width, brush.DestinationRect.Rect.Height);

        var background = new Border { Background = brush };
        background.Measure(new Size(Canvas.Width, 768));
        background.Arrange(new Rect(0, 0, Canvas.Width, 768));

        SKColor Sample(double seconds, int x)
        {
            BrowserAnimation.MoveBackground(brush, seconds, 768);
            using var target = new RenderTargetBitmap(new PixelSize(Canvas.Width, 768));
            target.Render(background);

            using var png = new MemoryStream();
            target.Save(png, PngBitmapEncoderOptions.Default);

            using var result = SKBitmap.Decode(png.ToArray());
            return result.GetPixel(x, 384);
        }

        // Test actual rendered pixels. Avalonia interprets brush offsets in
        // texture coordinates, the opposite sign from translating a control.
        Assert.Equal(SKColors.Red, Sample(0, 305));
        Assert.Equal(SKColors.Blue, Sample(4, 305));
        Assert.Equal(SKColors.Red, Sample(4, 250));
        Assert.Equal(SKColors.Red, Sample(20, 305));
    }

    [Fact]
    public void HighlightPeaksOnEachBeatAndFollowsThePreviewClock()
    {
        double peak = Math.Sqrt(2) - 1;

        Assert.Equal(peak, BrowserAnimation.BeatOpacity(0, 0, 120), 6);
        Assert.Equal(0, BrowserAnimation.BeatOpacity(.25, 0, 120), 6);
        Assert.Equal(peak, BrowserAnimation.BeatOpacity(.5, 5, 120), 6);
        Assert.Equal(peak, BrowserAnimation.BeatOpacity(1, .1, 60), 6);
        Assert.Equal(peak, BrowserAnimation.BeatOpacity(null, .5, 120), 6);
        Assert.Equal(peak, BrowserAnimation.BeatOpacity(null, 1, 0), 6);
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

    [AvaloniaFact]
    public async Task SortingKeepsThePlayingVideoAndClosingCancelsASwitch()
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
            var catalog = new Catalog();
            catalog.Scan([profile.Songs]);
            var settings = new Settings { Normalize = false };
            var browser = new SongBrowser(catalog, settings);
            await browser.RefreshAsync();

            using var display = new Display(settings);
            using var messages = new Notifications();
            using var preview = new BrowserPlayback(browser, settings, display, messages);
            var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int changes = 0;

            preview.PlayerChanged += () =>
            {
                changes++;
                if (preview.ShowVideo)
                    active.TrySetResult();
            };

            preview.OpenBrowser();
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

            preview.StartJukebox();
            preview.Select(0);
            preview.Stop();
            Dispatcher.UIThread.RunJobs();

            Assert.False(preview.ShowVideo);
            Assert.Null(preview.PreviewTime);
            Assert.Null(messages.Message);
        }
        finally
        {
            SDL_Quit();
        }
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
