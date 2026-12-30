using Avalonia.Threading;
using static Karaokous.AudioStream;

namespace Karaokous;

/// <summary>Chooses the volume, effects and track discovery rules for an audio session.</summary>
internal enum AudioMode { Performance, Preview, Menu }

/// <summary>
/// Coordinates one song, preview or menu track. The UI controls playback while a single
/// background reader decodes and mixes the samples that feed the output device.
/// </summary>
internal sealed class AudioPlayer : IDisposable
{
    readonly AudioDevice device;
    readonly AudioTracks tracks;
    readonly AudioMixer mixer;
    readonly Settings settings;
    readonly Song song;
    readonly AudioMode mode;

    Task? reader;
    CancellationTokenSource? cancel;

    /// <summary>Per-song lyric and guide offset in milliseconds, editable during playback.</summary>
    public volatile int GapMs;
    public volatile bool Guide;
    public volatile string? Error;

    /// <summary>Full recording length used for guest scheduling. Menu music skips the probe.</summary>
    public double RecordingDuration { get; }

    /// <summary>Playback limit used by seeks and the stage progress bar.</summary>
    public double Duration { get; }
    public bool Paused { get; private set; }

    /// <summary>Filename or path of the recording currently requested by the user.</summary>
    public string Mix => tracks.Selected;

    /// <summary>Current audible position in seconds, including any silent lead-in.</summary>
    public double Position => device.Position;

    /// <summary>Raised on the UI thread after the queue drains or the decoder fails.</summary>
    public event Action? Ended;

    /// <summary>Coarse UI updates every quarter second of decoded audio. Rendering uses Position.</summary>
    public event Action? Progressed;

    /// <summary>Starts the theme track without probing the file or looking for alternate mixes.</summary>
    public static AudioPlayer PlayMenuMusic(Settings settings, string path) =>
        new(settings, new Song(path, "", "", path), null, 0, AudioMode.Menu);

    /// <summary>Opens the selected output and starts feeding it from the requested position.</summary>
    /// <param name="settings">Live volume, normalization, guide and output preferences.</param>
    /// <param name="song">Recording and its optional vocal and instrumental stems.</param>
    /// <param name="part">Notes for the guide tone, if available.</param>
    /// <param name="start">Song time in seconds. A negative start inserts up to a second of silence.</param>
    /// <param name="mode">Identifies the caller so menu music and previews use menu volume.</param>
    public AudioPlayer(Settings settings, Song song, Part? part, double start, AudioMode mode = AudioMode.Performance)
    {
        this.settings = settings;
        this.song = song;
        this.mode = mode;

        if (mode != AudioMode.Menu)
        {
            RecordingDuration = MediaInfo.DurationOf(song);
            Duration = song.PlaybackLimit(RecordingDuration);
            GapMs = settings.Gaps.GetValueOrDefault(song.File);
        }

        mixer = new AudioMixer(settings, part, mode);
        tracks = new AudioTracks(song, mode);
        device = new AudioDevice(settings.Output);

        // A browser selection may change while the video is opening. Wait
        // for the dispatcher to accept this preview before playing any audio.
        Paused = mode == AudioMode.Preview;
        Seek(start);
    }

    /// <summary>Requests a synchronized track change and returns the message to display.</summary>
    public string CycleMix() => tracks.Cycle();

    /// <summary>Pauses or resumes the device without flushing its buffered samples.</summary>
    public void Pause(bool pause)
    {
        Paused = pause;
        device.Pause(pause);
    }

    /// <summary>Replaces the decoding task while preserving the pause state and selected mix.</summary>
    /// <param name="position">Target time in seconds, clamped to the lead-in and known song end.</param>
    public void Seek(double position)
    {
        StopReader();

        double origin = Math.Clamp(position, -1, Duration > 0 ? Duration : double.MaxValue);

        device.Reset(origin);
        Error = null;

        cancel = new CancellationTokenSource();

        var token = cancel.Token;
        reader = Task.Run(() => Pump(origin, token));
        device.Pause(Paused);
    }

    /// <summary>
    /// Cancels the current decoder and joins it before any replacement can use the device.
    /// </summary>
    void StopReader()
    {
        cancel?.Cancel();
        reader?.GetAwaiter().GetResult();
        cancel?.Dispose();
    }

    /// <summary>Runs on the reader thread. Only the current seek can post an end notification.</summary>
    void Pump(double origin, CancellationToken token)
    {
        try
        {
            Decode(origin, token);
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
                Error = error.Message;
        }

        if (Error == null)
            device.Drain(token);

        Notify(() => Ended?.Invoke(), token);
    }

    /// <summary>Feeds one uninterrupted run of audio, including any live changes of backing track.</summary>
    /// <param name="origin">Song time in seconds when this reader took over the device.</param>
    /// <param name="token">Cancelled when the player seeks or closes.</param>
    void Decode(double origin, CancellationToken token)
    {
        long frame = 0;
        long nextProgress = Rate / 4;

        AudioStream Open(string path)
        {
            string[] stems = path == song.Audio ? AudioTracks.Stems(song) : [];
            bool normalize = mode != AudioMode.Menu && settings.Normalize;

            return new AudioStream(path, stems, Math.Max(0, origin), frame, song.End,
                normalize, loop: mode == AudioMode.Menu, token);
        }

        AudioStream playing = Open(tracks.Backing(settings.MutedVocals));
        AudioStream? pending = null;

        try
        {
            using var vocals = song.Vocals != null && song.Vocals != song.Audio ? Open(song.Vocals) : null;
            QueueLeadIn(origin, token);

            while (device.WaitForSpace(token))
            {
                // Keep playing the old mix until the new decoder can catch up to this frame.
                string backing = tracks.Backing(settings.MutedVocals);

                if (pending == null && backing != playing.Path)
                    pending = Open(backing);

                if (pending?.Ready == true)
                {
                    playing.Dispose();
                    playing = pending;
                    pending = null;
                }

                int count = MixBlock(playing, vocals, frame);

                if (count == 0)
                    break;

                frame += count;

                if (frame >= nextProgress && Progressed != null)
                {
                    nextProgress = frame + Rate / 4;
                    Notify(() => Progressed?.Invoke(), token);
                }
            }
        }
        finally
        {
            playing.Dispose();
            pending?.Dispose();
        }
    }

    /// <summary>Fills negative song time with silence without consuming any decoded frames.</summary>
    void QueueLeadIn(double origin, CancellationToken token)
    {
        if (origin >= 0)
            return;

        var silence = new float[FramesPerBlock * 2];
        int remaining = (int)(-origin * Rate);

        while (remaining > 0 && device.WaitForSpace(token))
        {
            int count = Math.Min(FramesPerBlock, remaining);
            device.Queue(silence, count);
            remaining -= count;
        }
    }

    /// <summary>Reads both streams at the same stereo frame and queues one block of mixed samples.</summary>
    /// <returns>Number of stereo frames written, or zero at the end of the backing track.</returns>
    int MixBlock(AudioStream playing, AudioStream? vocals, long frame)
    {
        int count = playing.ReadAt(frame);

        if (count == 0)
            return 0;

        // Advance the vocal decoder even when an alternate mix masks its samples.
        int vocalFrames = vocals?.ReadAt(frame) ?? 0;

        if (tracks.Selected != song.Audio)
            vocalFrames = 0;

        double start = device.WritePosition - GapMs * .001;
        var backing = playing.Samples.AsSpan(0, count * 2);
        var voice = (vocals?.Samples).AsSpan(0, vocalFrames * 2);

        mixer.Mix(backing, voice, playing.Gain, start, Guide);
        device.Queue(playing.Samples, count);

        return count;
    }

    /// <summary>Posts without blocking the UI thread that may be joining this reader.</summary>
    static void Notify(Action action, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!token.IsCancellationRequested)
                action();
        });
    }

    public void Dispose()
    {
        StopReader();
        device.Dispose();
    }
}
