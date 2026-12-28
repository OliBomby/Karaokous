using System.Text.Json;
using static SDL2.SDL;

namespace Karaokous.Tests;

public sealed class AudioTests
{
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
        var (song, chart) = profile.CreateSong(withAudio: true);
        var audio = profile.Audio;

        Assert.True(Math.Abs(MediaInfo.DurationOf(song) - 3) < .02, "real duration");

        var level = Loudness.Measure(audio, TestContext.Current.CancellationToken);
        Assert.True(level.Peak > 0 && level.Peak * level.Factor <= 1.00001, "peak-limited gain");
    }

    [Fact]
    public async Task ReusesAnAlternateWithoutReplacingUserCharts()
    {
        using var profile = new TestProfile();
        var (song, chart) = profile.CreateSong(withAudio: true);
        var audio = profile.Audio;
        var root = profile.Songs;
        var main = profile.Main;

        var alternate = Path.Combine(root, "off-vocal.ogg");
        File.Copy(audio, alternate);
        var mix = await Separator.Generate(song, false, _ => { }, TestContext.Current.CancellationToken);
        var copy = Path.ChangeExtension(main, "off-vocal.txt");
        Assert.True(mix == alternate && Charts.Read(copy).Song.Audio == mix, "reuse alternate without a model");
        var offVocal = Charts.Read(copy).Song;
        Assert.True(AudioTracks.Mixes(offVocal).Contains(audio), "an off-vocal chart finds its original by chart name");
        File.WriteAllText(copy, "user-owned");
        await Separator.Generate(song, true, _ => { }, TestContext.Current.CancellationToken);
        Assert.True(File.ReadAllText(copy) == "user-owned", "preserve existing chart");
    }

    [Fact]
    public async Task StartsNativeWorker()
    {
        using (var worker = MediaTools.Start("karaokous-separate", [], errors: true))
        {
            var message = await worker.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await worker.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(worker.ExitCode != 0 && message.Contains("--separate"), "native worker starts and checks arguments");
        }
    }

    [Fact]
    public async Task PlaysMenuMusicAndSwitchesTracksWithoutLosingTime()
    {
        using var profile = new TestProfile();
        var (song, chart) = profile.CreateSong(withAudio: true);
        var audio = profile.Audio;
        var root = profile.Songs;
        var main = profile.Main;

        var alternate = Path.Combine(root, "off-vocal.ogg");
        File.Copy(audio, alternate);
        var mix = await Separator.Generate(song, false, _ => { }, TestContext.Current.CancellationToken);
        var copy = Path.ChangeExtension(main, "off-vocal.txt");
        var offVocal = Charts.Read(copy).Song;

        SDL_SetHint("SDL_AUDIODRIVER", "dummy");
        Assert.True(SDL_Init(SDL_INIT_AUDIO) == 0, "test audio device");
        try
        {
            string? themeTrack = Assets.Find("default", "menu.ogg");
            Assert.True(themeTrack != null && Assets.Find("dark-green", "menu.ogg") == themeTrack,
                "themes without menu music inherit the default track");
            using (var menu = AudioPlayer.PlayMenuMusic(new Settings(), themeTrack!))
            {
                await Task.Delay(500, TestContext.Current.CancellationToken);
                Assert.True(menu.Position > 0 && menu.Error == null, "bundled menu music reaches the audio device");
            }

            using (var reverse = new AudioPlayer(new(), offVocal, chart.Parts[0], 0))
            {
                Assert.True(reverse.CycleMix() == "back.ogg", "switch from off-vocal to original");
                await Task.Delay(500, TestContext.Current.CancellationToken);
                Assert.True(reverse.Position > 0 && reverse.Error == null && reverse.CycleMix() == "off-vocal.ogg",
                    "return to off-vocal without restarting");
            }

            using var player = new AudioPlayer(new(), song, chart.Parts[0], 0);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            player.Pause(true);
            var position = player.Position;
            await Task.Delay(120, TestContext.Current.CancellationToken);
            Assert.True(position > 0 && position == player.Position, "pause freezes clock");
            Assert.True(player.CycleMix() == "off-vocal.ogg" && position == player.Position, "switch without clearing clock");
            player.Seek(1.25);
            player.Pause(false);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.True(player.Position > 1.25 && player.Error == null, "seek and resume");
            player.CycleMix();
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.True(player.Position > 1.75 && player.Error == null, "switch while playing");
        }
        finally { SDL_Quit(); }
    }

    [Fact]
    public void FindsOriginalFromInstrumentalName()
    {
        using var profile = new TestProfile();
        var (song, chart) = profile.CreateSong(withAudio: true);
        var audio = profile.Audio;

        var generated = Path.ChangeExtension(audio, "off-vocal.ogg");
        File.Copy(audio, generated);
        Assert.True(AudioTracks.Mixes(song with { Audio = generated }).Contains(audio),
            "a named instrumental finds the original even without a companion chart");
    }

    [Fact]
    public void RoundTripsReplayGain()
    {
        using var profile = new TestProfile();
        var (song, chart) = profile.CreateSong(withAudio: true);
        var audio = profile.Audio;

        // Only the disposable fixture is tagged.
        Loudness.Analyze([song], new Settings { WriteTags = true }, TestContext.Current.CancellationToken);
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
