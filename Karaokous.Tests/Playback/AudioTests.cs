using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous.Tests;

/// <summary>Exercises the mixer, SDL clock, FFmpeg processes and off-vocal export with disposable audio.</summary>
public sealed class AudioTests
{
    [Fact]
    public async Task InstrumentalMatchesTheRecordingWhenSeveralSongsHaveTheSameDuration()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        string file = Path.Combine(profile.Songs, "Second.ass");
        string audio = Path.ChangeExtension(file, "ogg");
        string unrelated = AudioTracks.OffVocalPath(profile.Audio);
        File.Copy(profile.Audio, audio);
        File.Copy(profile.Audio, unrelated);
        File.WriteAllText(file, """
            [Events]
            Dialogue: 0,0:00:00.50,0:00:01.80,Default,,0,0,0,,Cue
            """);

        var song = Charts.Read(file).Song;
        Assert.DoesNotContain(unrelated, AudioTracks.Mixes(song));
        string correct = AudioTracks.OffVocalPath(audio);
        File.Copy(profile.Audio, correct);
        Assert.Equal(correct, await Separator.Generate(song, false, _ => { }, TestContext.Current.CancellationToken));
        var mix = Charts.Read(Path.ChangeExtension(file, "off-vocal.ass")).Song;
        Assert.Equal(correct, mix.Audio);
        Assert.DoesNotContain(unrelated, AudioTracks.Mixes(mix));
    }

    [Fact]
    public void MixesWithGainAndFades()
    {
        // Mix short stereo buffers without a decoder, an SDL device or a clock.
        var settings = JsonSerializer.Deserialize<Settings>("""{"Volume":100,"Suppress":true}""")!;
        var mixer = new AudioMixer(settings, null);
        float[] samples = [1, 1, 1, 0];

        mixer.Mix(samples, [.5f, .5f], level: 1, start: 0, guide: false);
        Assert.True(samples[0] == .0025f && samples[1] == samples[0], "suppress the center before adding vocals");
        Assert.True(samples[2] > 0 && samples[3] == -samples[2], "short vocal stems leave the backing intact");

        settings.MutedVocals = true;
        samples = [1, 1];
        mixer.Mix(samples, [.5f, .5f], level: 1, start: 0, guide: false);
        Assert.True(samples[0] == 0 && samples[1] == 0, "mute the stem independently of suppression");

        var part = new Part("Test", [new Phrase([new Syllable(0, 1, "Test", 33)])]);
        var guide = new AudioMixer(settings, part);

        guide.Mix(samples, [], level: 1, start: 2, guide: true);
        guide.Mix(samples, [], level: 1, start: .1255, guide: true);
        Assert.True(samples[0] > 0 && samples[0] == samples[1], "the guide follows a backward seek");

        settings.Suppress = true;
        Assert.True(settings.MenuVolume == 40, "legacy settings preserve the preview level");
        settings.ChangeVolume(music: true, -2);
        Assert.True(settings.Volume == 90 && settings.MenuVolume == 40, "music volume leaves the menu level alone");

        var muted = JsonSerializer.Deserialize<Settings>("""{"Volume":0}""")!;

        Assert.True(muted.MenuVolume == 0 && muted.ChangeVolume(music: false, -1) == 0, "legacy mute and lower limit");
        Assert.True(muted.ChangeVolume(music: true, 21) == 100 && muted.MenuVolume == 0, "upper limit and separate levels");

        var menu = new AudioMixer(settings, null, AudioMode.Menu);
        samples = Enumerable.Repeat(1f, AudioStream.Rate + 2).ToArray();
        menu.Mix(samples, [], 1, 0, false);
        Assert.True(samples[0] == 0 && Math.Abs(samples[AudioStream.Rate / 2] - .2) < .001 &&
            Math.Abs(samples[^1] - .4) < .001, "menu fades in at preview volume without vocal suppression");
    }

    [Fact]
    public async Task HandlesDuplicateDateTags()
    {
        using var profile = new TestProfile();
        var temp = profile.Temp;

        var duplicate = Path.Combine(temp.FullName, "dates.flac");

        using (var encode = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=1",
            "-metadata", "DATE=2001", "-metadata", "DATX=2002", duplicate))
        {
            await encode.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(encode.ExitCode == 0, "metadata fixture");
        }

        // FFmpeg merges repeated tags at write time. Give the second comment
        // the same name after encoding so the file contains both DATE fields.
        var bytes = File.ReadAllBytes(duplicate);
        int tag = bytes.AsSpan().IndexOf("DATX="u8);

        "DATE="u8.CopyTo(bytes.AsSpan(tag));
        File.WriteAllBytes(duplicate, bytes);
        Assert.True(MediaInfo.Probe(duplicate).Duration == 1 && Loudness.Gain(duplicate) == 1,
            "repeated DATE tags allow preview and loudness lookup");
    }

    [Fact]
    public void ReadsDurationAndLimitsGain()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong(withAudio: true).Song;
        var audio = profile.Audio;

        Assert.True(Math.Abs(MediaInfo.DurationOf(song) - 3) < .02, "real duration");

        var level = Loudness.Measure(audio, TestContext.Current.CancellationToken);

        Assert.True(level.Peak > 0 && level.Peak * level.Factor <= 1.00001, "peak-limited gain");
    }

    [Fact]
    public void SchedulingUsesAudioWhenTheVideoRunsLonger()
    {
        using var profile = new TestProfile();
        string file = Path.Combine(profile.Songs, "clip.mp4");
        using var encode = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=size=64x48:d=5",
            "-f", "lavfi", "-i", "anullsrc=d=2", "-c:v", "mpeg4", "-c:a", "aac", file);
        encode.WaitForExit();
        Assert.Equal(0, encode.ExitCode);

        var info = MediaInfo.Probe(file);
        Assert.Equal((64, 48), (info.Width, info.Height));
        Assert.InRange(info.Duration, 1.95, 2.05);
    }

    [Fact]
    public void MugenStageUsesTheEmbeddedAudioClockAndSkipsTheGuide()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        string movie = Path.Combine(profile.Songs, "media.mp4");
        string manifest = Path.Combine(profile.Songs, "chart.kara.json");
        using var encode = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=size=64x48:d=3",
            "-f", "lavfi", "-i", "anullsrc=d=2", "-c:v", "mpeg4", "-c:a", "aac", movie);
        encode.WaitForExit();
        Assert.Equal(0, encode.ExitCode);

        File.WriteAllText(manifest, """
            {"medias":[{"filename":"media.mp4","lyrics":[{"filename":"words.ass"}]}],
             "data":{"titles":{"eng":"Test"}}}
            """);
        File.WriteAllText(Path.Combine(profile.Songs, "words.ass"), """
            [Events]
            Dialogue: 0,0:00:00.00,0:00:01.00,Default,,0,0,0,,{\k100}Cue
            """);

        var (song, chart) = Charts.Read(manifest);
        var settings = new Settings { Normalize = false };
        using var canvas = new Canvas(settings);
        using var stage = new Stage(canvas, settings, song, chart, chart.Parts, 0);
        Assert.Equal(movie, song.Audio);
        Assert.Equal(movie, song.Video);
        Assert.True(stage.HasVideo);
        Assert.False(stage.HasPitch);
        Assert.InRange(stage.Audio.RecordingDuration, 1.95, 2.05);
    }

    [AvaloniaFact]
    public async Task DirectLaunchKeepsSavedFoldersAndPendingRequests()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        var original = profile.CreateSong(withAudio: true).Song;
        var settings = new Settings { Folders = [profile.Songs], Normalize = false, Port = 0, Timeout = 0 };
        settings.Save();
        new Playlist(settings).Add(original, "Guest");

        var extra = profile.Temp.CreateSubdirectory("extra").FullName;
        var file = Path.Combine(extra, "single.txt");
        File.WriteAllText(file, "#END:1500\n" + File.ReadAllText(profile.Main));
        File.Copy(profile.Audio, Path.Combine(extra, "back.ogg"));

        var program = new Karaokous.Program(["--play", file]);
        Assert.True(program.ReadArguments());
        using (var host = DesktopHost.Create(program.ConfigureLibrary()))
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
            var desktop = host.Services.GetRequiredService<Desktop>();
            await desktop.OpenAsync(openBrowser: false, play: file);
            var player = host.Services.GetRequiredService<PlaybackSession>().Live.Audio;
            var queue = host.Services.GetRequiredService<Playlist>();
            Assert.Equal(2, host.Services.GetRequiredService<Catalog>().Songs.Length);
            Assert.Equal(1.5, player.Duration);
            Assert.InRange(Assert.Single(queue.Snapshot()).StartsIn, 2.95, 3.05);
            await host.StopAsync(TestContext.Current.CancellationToken);
        }

        var saved = Storage.Load<Settings>("settings.json");
        Assert.Equal([profile.Songs], saved.ScanFolders);
        var restored = new Playlist(saved);
        restored.Restore([original]);
        Assert.Equal("Guest", Assert.Single(restored.Snapshot()).Entry.Name);
    }

    [AvaloniaFact]
    public async Task FailedReloadFinishesTheTurnAndReturnsToBrowsing()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        var song = profile.CreateSong(withAudio: true).Song;
        var settings = new Settings { Normalize = false, Preview = false, Port = 0 };
        using var host = DesktopHost.Create(settings);
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: true, play: null);
        var queue = host.Services.GetRequiredService<Playlist>();
        queue.Add(song, "First");
        queue.Add(song, "Next");
        host.Services.GetRequiredService<Navigation>().Choose(profile.Main, queue.Snapshot()[0].Entry);
        Assert.NotNull(desktop.CreateScene());

        File.WriteAllBytes(Path.Combine(profile.Songs, "broken.ogg"), []);
        File.WriteAllText(profile.Main, File.ReadAllText(profile.Main).Replace("BACK.ogg", "broken.ogg"));
        desktop.KeyDown(Key.R, KeyModifiers.Control, 768);

        Assert.True(desktop.Current is BrowserViewModel);
        Assert.NotNull(host.Services.GetRequiredService<Notifications>().Message);
        var waiting = Assert.Single(queue.Snapshot());
        Assert.Equal("Next", waiting.Entry.Name);
        Assert.Equal(0, waiting.StartsIn);
        Assert.Equal(1, settings.Plays[profile.Main]);
        desktop.Back();
        Assert.True(desktop.Current is HomeViewModel);
    }

    [Fact]
    public async Task ReusesAnAlternateWithoutReplacingUserCharts()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong(withAudio: true).Song;
        var audio = profile.Audio;
        var root = profile.Songs;
        var main = profile.Main;

        var alternate = Path.Combine(root, "off-vocal.ogg");

        File.Copy(audio, alternate);

        var mix = await Separator.Generate(song, false, _ => { }, TestContext.Current.CancellationToken);
        var copy = Path.ChangeExtension(main, "off-vocal.txt");

        Assert.True(mix == alternate && Charts.Read(copy).Song.Audio == mix, "reuse alternate without a model");

        var offVocal = Charts.Read(copy).Song;

        Assert.Contains(audio, AudioTracks.Mixes(offVocal));

        File.WriteAllText(copy, "user-owned");
        await Separator.Generate(song, true, _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal("user-owned", File.ReadAllText(copy));
    }

    [Fact]
    public async Task StandaloneAssMixKeepsTheMovieAndBothChartsAfterRescanning()
    {
        using var profile = new TestProfile();
        var token = TestContext.Current.CancellationToken;
        string file = Path.Combine(profile.Songs, "Studio - Sample.ass");
        string movie = Path.Combine(profile.Songs, "recording.mp4");
        const string events = """
            [Events]
            Dialogue: 0,0:00:00.50,0:00:01.80,Default,Lead,0,0,0,,{\kf50}Test{\kf80}ing
            """;
        File.WriteAllText(file, events);
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=red:s=64x36:d=2",
            "-f", "lavfi", "-i", "anullsrc=d=2", "-c:v", "mpeg4", "-c:a", "aac", movie);
        await encoder.WaitForExitAsync(token);
        Assert.Equal(0, encoder.ExitCode);

        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: token);
        var original = Assert.Single(catalog.Songs);
        string mix = AudioTracks.OffVocalPath(movie);
        // Simulate a previous export that only produced the audio.
        using var instrumental = MediaTools.Ffmpeg("-i", movie, "-vn", "-c:a", "libopus", mix);
        await instrumental.WaitForExitAsync(token);
        Assert.Equal(0, instrumental.ExitCode);
        Assert.Equal(mix, await Separator.Generate(original, false, _ => { }, token));

        string companion = Path.ChangeExtension(file, "off-vocal.ass");
        Assert.True(File.Exists(companion));
        Assert.Equal(events, File.ReadAllText(file));
        Assert.Contains(events, File.ReadAllText(companion));
        catalog.Scan([profile.Songs], token: token);
        catalog.Scan([profile.Songs], token: token); // exercise the saved catalog too
        Assert.Equal(2, catalog.Songs.Length);
        Assert.Contains(original, catalog.Songs);
        var offVocal = Assert.Single(catalog.Songs, s => s.File == companion);
        Assert.Equal("Studio", offVocal.Artist);
        Assert.Equal("Sample (Off-vocal)", offVocal.Title);
        Assert.NotEqual(original.Id, offVocal.Id);
        Assert.Equal(mix, offVocal.Audio);
        Assert.Equal(movie, offVocal.Video);
        var selection = new SongSelection(companion, null);
        Assert.Equal(offVocal, selection.Song);
        Assert.Equal(2, Assert.Single(Assert.Single(selection.Chart.Parts).Lines).Notes.Length);
        var tracks = new AudioTracks(offVocal, AudioMode.Performance);
        Assert.Equal(mix, tracks.Selected);
        Assert.Equal("recording.mp4", tracks.Cycle());

        File.Delete(mix);
        catalog.Scan([profile.Songs], force: true, token: token);
        Assert.Equal(original, Assert.Single(catalog.Songs));
    }

    [Fact]
    public async Task SubtitleCompanionsUpdateEditorMediaAndPreserveUserEdits()
    {
        using var profile = new TestProfile();
        var token = TestContext.Current.CancellationToken;
        string file = Path.Combine(profile.Songs, "Studio - Sample.ssa");
        string audio = Path.ChangeExtension(file, "ogg");
        string alternate = Path.Combine(profile.Songs, "Instrumental.ogg");
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=2", "-c:a", "libopus", audio);
        await encoder.WaitForExitAsync(token);
        Assert.Equal(0, encoder.ExitCode);
        File.Copy(audio, alternate);
        File.WriteAllText(file, """
            [Script Info]
            Title: Été
            Artist: Test
            [Aegisub Project Garbage]
            Audio File: old.mp4
            Video File: old.mp4
            Video Zoom Percent: 0.750000
            [Events]
            Dialogue: 0,0:00:00.50,0:00:01.80,Default,,0,0,0,,Cue
            """);

        var original = Charts.Read(file).Song;
        Assert.Equal(audio, original.Audio);
        Assert.Equal(alternate, await Separator.Generate(original, false, _ => { }, token));
        string companion = Path.ChangeExtension(file, "off-vocal.ssa");
        string text = File.ReadAllText(companion);
        Assert.Contains("Audio File: Instrumental.ogg", text);
        Assert.Contains("Video Zoom Percent: 0.750000", text);
        Assert.DoesNotContain("old.mp4", text);
        var mix = Charts.Read(companion).Song;
        Assert.Equal("Été (Off-vocal)", mix.Title);
        Assert.Equal(alternate, mix.Audio);
        Assert.Null(mix.Video);
        Assert.Contains(audio, AudioTracks.Mixes(mix));
        Assert.Equal(alternate, await Separator.Generate(mix, false, _ => { }, token));
        Assert.False(File.Exists(Path.ChangeExtension(companion, "off-vocal.ssa")));

        File.WriteAllText(companion, "user-owned");
        await Separator.Generate(original, false, _ => { }, token);
        Assert.Equal("user-owned", File.ReadAllText(companion));
    }

    [Fact]
    public async Task StartsIsolatedSeparationWorker()
    {
        using (var worker = MediaTools.Start("Karaokous", [Separation.SeparationWorker.Command], errors: true))
        {
            var message = await worker.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await worker.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(worker.ExitCode != 0 && message.Contains("--separate"), "separation worker starts and checks arguments");
        }
    }

    [Fact]
    public async Task ThemeWithoutMusicInheritsTheDefaultTrack()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        string? track = Assets.Find("default", "menu.ogg");

        Assert.NotNull(track);
        Assert.Equal(track, Assets.Find("dark-green", "menu.ogg"));

        using var menu = AudioPlayer.PlayMenuMusic(new Settings(), track);
        await WaitForPlayback(menu);
    }

    [AvaloniaFact]
    public async Task MenuMusicLoopsAcrossPausesButPreviewsStillEnd()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        var token = TestContext.Current.CancellationToken;
        using var encode = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=0.25",
            "-c:a", "libopus", profile.Audio);
        await encode.WaitForExitAsync(token);
        Assert.Equal(0, encode.ExitCode);

        var settings = new Settings { Normalize = false };
        using (var menu = AudioPlayer.PlayMenuMusic(settings, profile.Audio))
        {
            await WaitForPlayback(menu, .6);
            menu.Pause(true);
            double paused = menu.Position;
            await Task.Delay(120, token);
            Assert.Equal(paused, menu.Position);
            menu.Pause(false);
            await WaitForPlayback(menu, paused + .3);
        }

        var song = new Song(profile.Main, "", "", profile.Audio);
        using var preview = new AudioPlayer(settings, song, null, 0, AudioMode.Preview);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        preview.Ended += () => ended.TrySetResult();
        preview.Pause(false);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Null(preview.Error);
        Assert.InRange(preview.Position, .2, .3);
    }

    [Fact]
    public async Task CanStartWithTheInstrumentalAndReturnToIt()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();

        var (song, chart) = profile.CreateSong(withAudio: true);
        File.Copy(profile.Audio, Path.Combine(profile.Songs, "off-vocal.ogg"));
        await Separator.Generate(song, false, _ => { }, TestContext.Current.CancellationToken);

        var offVocal = Charts.Read(Path.ChangeExtension(profile.Main, "off-vocal.txt")).Song;
        using var player = new AudioPlayer(new(), offVocal, chart.Parts[0], 0);

        Assert.Equal("back.ogg", player.CycleMix());
        await WaitForPlayback(player);
        Assert.Equal("off-vocal.ogg", player.CycleMix());
    }

    [Fact]
    public async Task PauseAndMixChangesPreserveThePlaybackClock()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();

        var (song, chart) = profile.CreateSong(withAudio: true);
        File.Copy(profile.Audio, Path.Combine(profile.Songs, "off-vocal.ogg"));

        using var player = new AudioPlayer(new(), song, chart.Parts[0], 0);
        await WaitForPlayback(player);

        player.Pause(true);
        var position = player.Position;

        await Task.Delay(120, TestContext.Current.CancellationToken);
        Assert.Equal(position, player.Position);
        Assert.Equal("off-vocal.ogg", player.CycleMix());
        Assert.Equal(position, player.Position);

        player.Seek(1.25);
        player.Pause(false);
        await WaitForPlayback(player, 1.25);

        player.CycleMix();
        await WaitForPlayback(player, 1.75);
    }

    [AvaloniaFact]
    public async Task VocalSelectionAndPauseKeepTheirStageUntilPlaybackChanges()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong(withAudio: true);
        File.WriteAllText(profile.Main, """
            #ARTIST:Demo
            #TITLE:Parts
            #AUDIO:back.ogg
            #BPM:120
            P 1
            : 0 16 3 One
            P 2
            : 0 16 4 Two
            E
            """);

        using var host = DesktopHost.Create(new Settings { Normalize = false, Port = 0 });
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: false, play: profile.Main);

        Assert.True(desktop.Current is VocalSelectionViewModel);
        var ready = Assert.IsType<StageScene>(desktop.CreateScene());
        desktop.KeyDown(Key.Down, KeyModifiers.None, 768);
        Assert.Same(ready, desktop.CreateScene());
        desktop.Scroll(-1, 768);
        Assert.Same(ready, desktop.CreateScene());

        desktop.KeyDown(Key.Enter, KeyModifiers.None, 768);
        Assert.True(desktop.Current is SingingViewModel);
        var live = Assert.IsType<StageScene>(desktop.CreateScene());
        Assert.NotSame(ready, live);
        foreach (var key in new[] { Key.Pause, Key.Down, Key.Up, Key.Enter })
        {
            desktop.KeyDown(key, KeyModifiers.None, 768);
            Assert.Same(live, desktop.CreateScene());
        }
    }

    [AvaloniaFact]
    public async Task SubtitleShortcutKeepsTheSamePerformanceAndSongGap()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong(withAudio: true);
        string file = Path.ChangeExtension(profile.Audio, ".ass");
        File.WriteAllText(file, """
            [Script Info]
            ScriptType: v4.00+
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.00,0:00:06.00,Default,Lead,0,0,0,,Test
            """);

        var settings = new Settings { Normalize = false, Port = 0 };
        using var host = DesktopHost.Create(settings);
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: false, play: file);
        var session = host.Services.GetRequiredService<PlaybackSession>();
        var stage = session.Live;
        desktop.KeyDown(Key.F6, KeyModifiers.None, 768);
        foreach (var expected in new[] { "Subtitles", "Karaokous" })
        {
            desktop.KeyDown(Key.F8, KeyModifiers.None, 768);
            Assert.Equal(expected, host.Services.GetRequiredService<Notifications>().Message);
            Assert.Same(stage, session.Live);
            Assert.Equal(10, stage.Gap);
            Assert.Equal(RenderingMode.Karaokous, settings.Lyrics.Rendering);
        }
    }

    [AvaloniaFact]
    public async Task LiveShortcutsKeepQueuedFramesPainting()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong(withAudio: true);
        var settings = new Settings { Shadow = true, Normalize = false, Port = 0 };
        using var host = DesktopHost.Create(settings);
        var desktop = host.Services.GetRequiredService<Desktop>();
        await desktop.OpenAsync(openBrowser: false, play: profile.Main);
        var stage = host.Services.GetRequiredService<PlaybackSession>().Live;

        using var pixels = new SkiaSharp.SKBitmap(320, 180);
        using var target = new SkiaSharp.SKCanvas(pixels);
        var queued = Assert.IsType<StageScene>(desktop.CreateScene());

        void Press(Key key, KeyModifiers modifiers = KeyModifiers.Control)
        {
            desktop.KeyDown(key, modifiers, 768);

            // The compositor can still paint the previous frame after the UI
            // has prepared a scene but before the new message reaches it.
            var next = Assert.IsType<StageScene>(desktop.CreateScene());
            Assert.True(queued.Paint(target, 320, 180), $"Queued paint after {modifiers} {key}");
            queued = next;
        }

        Press(Key.C);
        Press(Key.V);
        Assert.False(settings.Suppress);
        Assert.False(settings.MutedVocals);

        Press(Key.L);
        Assert.False(settings.Shadow);
        Press(Key.L);
        Assert.True(settings.Shadow);
        Press(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal(110, settings.LyricSize);
        Press(Key.OemMinus);
        Assert.Equal(100, settings.LyricSize);
        Press(Key.Subtract);
        Assert.Equal(90, settings.LyricSize);
        Press(Key.D0);
        Assert.Equal(100, settings.LyricSize);
        Press(Key.F5, KeyModifiers.None);
        Assert.Equal(-10, stage.Gap);
        Press(Key.F6, KeyModifiers.None);
        Assert.Equal(0, stage.Gap);
        Press(Key.F6, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal(100, stage.Gap);
        Press(Key.F7);
        Assert.Equal(0, stage.Gap);
        Press(Key.F8, KeyModifiers.None);
        Assert.Contains("Subtitles unavailable", host.Services.GetRequiredService<Notifications>().Message);
        Assert.Same(stage, host.Services.GetRequiredService<PlaybackSession>().Live);

        foreach (var key in new[] { Key.H, Key.K, Key.OemComma, Key.OemPeriod, Key.S, Key.B, Key.Up, Key.Down })
            Press(key);

        Press(Key.Home);
        Assert.Same(queued, desktop.CreateScene());

        desktop.KeyDown(Key.Pause, KeyModifiers.None, 768);
        Assert.False(desktop.CreateScene()!.Paint(target, 320, 180));
    }

    [AvaloniaFact]
    public async Task AutoplayContinuesOnlyPlaylistPlayback()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        var song = profile.CreateSong(withAudio: true).Song;
        var settings = new Settings { Autoplay = true, Timeout = 1, Preview = false, Normalize = false };
        using var host = DesktopHost.Create(settings);
        var screens = host.Services.GetRequiredService<Navigation>();
        var playback = host.Services.GetRequiredService<PlaybackSession>();
        var queue = host.Services.GetRequiredService<Playlist>();
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<SongBrowser>().RefreshAsync();

        async Task WaitForScreenChange()
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            screens.ScreenChanged += changed.SetResult;

            try
            {
                await changed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
            finally
            {
                screens.ScreenChanged -= changed.SetResult;
            }
        }

        async Task FinishSong()
        {
            playback.Live.Seek(playback.Live.Audio.Duration - .2);
            await WaitForScreenChange();
            Assert.Null(host.Services.GetRequiredService<Notifications>().Message);
        }

        screens.Browse();
        screens.ChooseSong();
        await FinishSong();
        Assert.True(screens.Current is BrowserViewModel);

        screens.ChooseSong();
        queue.Add(song, 3, "Guest");
        await FinishSong();
        Assert.True(screens.InQueue);

        screens.HandleKey(Key.Enter, false, false, 768);
        Assert.Equal(0, queue.Count);
        await FinishSong();
        Assert.True(screens.InQueue);

        // Let the playlist timeout start a random song without a queued request.
        await WaitForScreenChange();
        Assert.True(playback.FromPlaylist);
        await FinishSong();
        Assert.True(screens.InQueue);
    }

    static async Task WaitForPlayback(AudioPlayer player, double after = 0)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();

        while (player.Position <= after && player.Error == null && elapsed.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20, TestContext.Current.CancellationToken);

        Assert.Null(player.Error);
        Assert.True(player.Position > after, $"Playback did not advance beyond {after} seconds");
    }

    [Fact]
    public void FindsOriginalFromInstrumentalName()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong(withAudio: true).Song;
        var audio = profile.Audio;

        var generated = Path.ChangeExtension(audio, "off-vocal.ogg");

        File.Copy(audio, generated);
        Assert.True(AudioTracks.Mixes(song with { Audio = generated }).Contains(audio),
            "a named instrumental finds the original even without a companion chart");
    }

    [Fact]
    public async Task RoundTripsReplayGain()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        var audio = profile.Audio;
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);

        // Only the disposable fixture is tagged.
        await Loudness.AnalyzeAsync(catalog, new Settings { WriteTags = true }, TestContext.Current.CancellationToken);
        Assert.True(Loudness.Measure(audio, TestContext.Current.CancellationToken).Tagged, "ReplayGain read-back");
    }

    [Fact]
    public void ExportsVorbisWithoutDrift()
    {
        using var profile = new TestProfile();
        var temp = profile.Temp;

        // One impulse per channel catches lost leading samples, drift and channel swaps.
        var raw = Path.Combine(temp.FullName, "impulses.f32");
        var encoded = Path.Combine(temp.FullName, "export.ogg");
        var samples = new float[44100 * 2];
        samples[2 * 100] = 0.8f;
        samples[2 * 43000 + 1] = 0.8f;
        File.WriteAllBytes(raw, System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));

        Vorbis.Encode(raw, encoded, new(0, -2, .8, true), TestContext.Current.CancellationToken);
        Assert.True(Math.Abs(MediaInfo.Probe(encoded).Duration - 1) < .00001, "Vorbis duration");
        Assert.True(Loudness.Measure(encoded, TestContext.Current.CancellationToken) is { Tagged: true, Db: -2, Peak: .8 }, "Vorbis export tags");

        using var decoder = MediaTools.Ffmpeg("-i", encoded, "-f", "f32le", "pipe:1");
        using var data = new MemoryStream();

        decoder.StandardOutput.BaseStream.CopyTo(data);
        decoder.WaitForExit();

        var decoded = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(data.ToArray()).ToArray();

        int Peak(int channel) => Enumerable.Range(0, decoded.Length / 2)
            .MaxBy(frame => Math.Abs(decoded[frame * 2 + channel]));

        Assert.True(decoder.ExitCode == 0 && Peak(0) == 100 && Peak(1) == 43000, "Vorbis sample alignment");
    }
}
