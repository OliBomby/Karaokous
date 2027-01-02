using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Karaokous.Tests;

/// <summary>Checks seeking, video updates and on-screen feedback during playback.</summary>
public sealed class StageInteractionTests
{
    [AvaloniaFact]
    public async Task ProgressClicksAndArrowKeysSeekWithinTheCurrentPerformance()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        using var silence = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=40", "-c:a", "libopus", profile.Audio);
        silence.WaitForExit();
        Assert.Equal(0, silence.ExitCode);
        string file = Path.ChangeExtension(profile.Audio, ".ttml");
        File.WriteAllText(file, """
            <tt><body>
              <div song-part="verse"><p begin="0s" end="12s">Here</p></div>
              <div song-part="chorus"><p begin="28s" end="38s">There</p></div>
            </body></tt>
            """);
        using var host = DesktopHost.Create(new Settings { Normalize = false, Port = 0, VideoDelayMs = 300 });
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: false, play: file);
        var stage = host.Services.GetRequiredService<PlaybackSession>().Live;
        // Hold the device clock still without opening the pause menu.
        stage.Audio.Pause(true);
        var window = host.Services.GetRequiredService<MainWindow>();
        window.Width = 960;
        window.Height = 540;
        window.Show();
        Dispatcher.UIThread.RunJobs();

        void Click(double x, double y)
        {
            var point = new Point(x, y);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        double middle = window.ClientSize.Width * .2;
        Click(middle, 15);
        Assert.Equal(stage.Audio.Duration / 2, stage.Audio.Position, 3);
        desktop.KeyDown(Key.Right, KeyModifiers.None, 540);
        Assert.Equal(stage.Audio.Duration / 2 + 5, stage.Audio.Position, 3);
        desktop.KeyDown(Key.Left, KeyModifiers.None, 540);
        Assert.Equal(stage.Audio.Duration / 2, stage.Audio.Position, 3);
        desktop.KeyDown(Key.Right, KeyModifiers.Control, 540);
        Assert.Equal(28, stage.Audio.Position, 3);
        Click(middle, 80);
        Click(middle * 2 + 5, 15);
        Assert.Equal(28, stage.Audio.Position, 3);
        Click(1, 15);
        Assert.Equal(0, stage.Audio.Position);
        desktop.KeyDown(Key.Left, KeyModifiers.None, 540);
        Assert.Equal(0, stage.Audio.Position);

        desktop.KeyDown(Key.Pause, KeyModifiers.None, 540);
        Dispatcher.UIThread.RunJobs();
        Click(middle, 15);
        desktop.KeyDown(Key.Right, KeyModifiers.None, 540);
        Assert.Equal(0, stage.Audio.Position);
        Assert.Same(stage, host.Services.GetRequiredService<PlaybackSession>().Live);
        window.Close();
    }

    [Fact]
    public async Task VideoSeeksKeepTheLastPictureAndBarsUntilTheRequestedFrameArrives()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        var token = TestContext.Current.CancellationToken;
        string movie = Path.Combine(profile.Songs, "seek.mp4");
        using var encoder = MediaTools.Ffmpeg(
            "-f", "lavfi", "-i", "color=red:s=64x36:r=30:d=2",
            "-f", "lavfi", "-i", "color=blue:s=64x36:r=30:d=2",
            "-f", "lavfi", "-i", "anullsrc=d=6",
            "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0[v]", "-map", "[v]", "-map", "2:a",
            "-c:v", "mpeg4", "-c:a", "aac", movie);
        await encoder.WaitForExitAsync(token);
        Assert.Equal(0, encoder.ExitCode);

        string artwork = Path.Combine(profile.Songs, "still.png");
        using var still = new SKBitmap(64, 64);
        still.Erase(SKColors.Lime);
        File.WriteAllBytes(artwork, still.Encode(SKEncodedImageFormat.Png, 100).ToArray());

        var settings = new Settings { Normalize = false, Bars = (int)VideoBars.Blurred };
        using var canvas = new Canvas(settings);
        var song = new Song("seek.txt", "Test", "Seek", movie) { Video = movie, Background = artwork };
        using var stage = new Stage(canvas, settings, song, new Chart([], []), [], 1);
        stage.Audio.Pause(true);
        var scene = canvas.CreateScene(() => stage.Draw(showLyrics: false), stage);
        using var pixels = new SKBitmap(128, 128);
        using var target = new SKCanvas(pixels);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        async Task<SKColor> PaintUntilReady(bool keepVideo)
        {
            while (true)
            {
                target.Clear(SKColors.Black);
                bool pending = scene.Paint(target, 128, 128);
                var center = pixels.GetPixel(64, 64);
                if (keepVideo)
                {
                    Assert.True(center.Red > 240 || center.Blue > 240, $"Unexpected frame {center}");
                    var bar = pixels.GetPixel(64, 12);
                    Assert.True(bar.Red > 30 || bar.Blue > 30, $"Missing blurred bars {bar}");
                }
                if (!pending)
                    return center;
                await Task.Delay(2, timeout.Token);
            }
        }

        Assert.True((await PaintUntilReady(false)).Red > 240);
        stage.Seek(2.5);
        stage.Seek(3);
        Assert.True((await PaintUntilReady(true)).Blue > 240);
        stage.Seek(1);
        Assert.True((await PaintUntilReady(true)).Red > 240);
        stage.Seek(5);
        Assert.Equal(SKColors.Lime, await PaintUntilReady(false));
    }

    [AvaloniaFact]
    public async Task NotificationsShadeOnlyTheMessageAndFadeAtTheEdges()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong(withAudio: true);
        using (var still = new SKBitmap(1366, 768))
        {
            still.Erase(new SKColor(180, 196, 218));
            File.WriteAllBytes(Path.Combine(profile.Songs, "background.png"), still.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        }
        using var host = DesktopHost.Create(new Settings { Normalize = false, Port = 0, Centered = true });
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: false, play: profile.Main);
        var stage = host.Services.GetRequiredService<PlaybackSession>().Live;
        stage.Audio.Pause(true);
        stage.Seek(.5);
        var window = host.Services.GetRequiredService<MainWindow>();
        window.Show();
        var notices = host.Services.GetRequiredService<Notifications>();
        using var target = new RenderTargetBitmap(new PixelSize(1366, 768));

        SKBitmap Capture()
        {
            Dispatcher.UIThread.RunJobs();
            window.Capture(target);
            using var stream = new MemoryStream();
            target.Save(stream, PngBitmapEncoderOptions.Default);
            return SKBitmap.Decode(stream.ToArray());
        }

        using var before = Capture();
        notices.Flash("Shadow On");
        using var after = Capture();
        Assert.Equal(before.GetPixel(300, 112), after.GetPixel(300, 112));
        Assert.True(after.GetPixel(683, 129).Red < after.GetPixel(683, 138).Red);
        Assert.Equal(before.GetPixel(683, 160), after.GetPixel(683, 160));
        notices.Flash(new string('W', 140));
        using var longer = Capture();
        Assert.NotEqual(before.GetPixel(300, 112), longer.GetPixel(300, 112));
        notices.Clear();
        using var cleared = Capture();
        Assert.Equal(before.GetPixel(683, 129), cleared.GetPixel(683, 129));
        window.Close();
    }
}
