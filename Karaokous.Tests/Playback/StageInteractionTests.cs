using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Karaokous.Tests;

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
        notices.Flash("Guide On");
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
