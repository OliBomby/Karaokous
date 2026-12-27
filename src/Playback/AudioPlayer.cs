using Avalonia.Threading;
using static Karaokous.AudioStream;
using System.Runtime.InteropServices;

namespace Karaokous;

internal enum AudioMode { Performance, Preview, Menu }

// SDL owns the clock. A stalled decoder stalls the lyrics too. An effect or
// volume change takes at most one short queue of already mixed samples.
internal sealed class AudioPlayer : IDisposable
{
    const int DeviceFrames = 1024;
    internal const double DeviceBlockSeconds = DeviceFrames / (double)Rate;
    const int BytesPerSecond = Rate * BytesPerFrame;
    const int QueueLimitBytes = BytesPerSecond / 8; // 125 ms of stereo PCM.

    readonly uint device;
    readonly Lock clock = new();
    readonly Settings settings;
    readonly Song song;
    readonly AudioMixer mixer;
    readonly List<string> mixes = [];
    readonly AudioMode mode;

    Task? reader;
    CancellationTokenSource? cancel;
    long queuedBytes;
    double origin;
    volatile string requested;
    public volatile int GapMs;

    public double Duration { get; }
    public bool Paused { get; private set; }
    public volatile bool Guide;
    public volatile string? Error;
    public event Action? Ended;
    public event Action? Progressed;
    public string Mix => requested;

    public double Position
    {
        get
        {
            // The producer can run ahead. Subtract everything the device
            // still has buffered to find the frame the listener is hearing.
            lock (clock)
            {
                long playedBytes = queuedBytes - SDL_GetQueuedAudioSize(device);
                return origin + playedBytes / (double)BytesPerSecond;
            }
        }
    }

    public static AudioPlayer PlayMenuMusic(Settings settings, string path) =>
        new(settings, new Song(path, "", "", path), null, 0, AudioMode.Menu);

    public AudioPlayer(Settings settings, Song song, Part? part, double start, AudioMode mode = AudioMode.Performance)
    {
        this.settings = settings;
        this.song = song;
        this.mode = mode;
        // Menu audio has no progress bar or chart. Start decoding without
        // waiting for a separate media probe on the window thread.
        if (mode != AudioMode.Menu)
        {
            Duration = Media.Duration(song);
            GapMs = settings.Gaps.GetValueOrDefault(song.File);
        }
        requested = song.Audio;
        mixer = new AudioMixer(settings, part, mode);
        mixes.Add(song.Audio);
        if (mode == AudioMode.Performance) DiscoverMixes();

        device = OpenDevice(settings.Output);
        Seek(start);
    }

    static uint OpenDevice(string output)
    {
        uint device = 0;
        var wanted = new SDL_AudioSpec { freq = Rate, channels = 2, format = AUDIO_F32SYS, samples = DeviceFrames };
        if (output != "")
        {
            var name = Marshal.StringToCoTaskMemUTF8(output);
            try { device = SDL_OpenAudioDevice(name, 0, ref wanted, out _, 0); }
            finally { Marshal.FreeCoTaskMem(name); }
        }

        // A saved output may have been unplugged since the previous run.
        if (device == 0) device = SDL_OpenAudioDevice(IntPtr.Zero, 0, ref wanted, out _, 0);
        if (device == 0) throw new IOException(SDL_GetError());
        return device;
    }

    void DiscoverMixes()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (var file in Media.Mixes(song).Except(mixes, comparer))
        {
            try
            {
                if (Math.Abs(Media.Probe(file).Duration - Media.Probe(song.Audio).Duration) <= 2)
                    mixes.Add(file);
            }
            catch (InvalidDataException) { }
        }
    }

    public string CycleMix()
    {
        DiscoverMixes();
        if (mixes.Count == 1) return "No alternate audio found";
        requested = mixes[(mixes.IndexOf(requested) + 1) % mixes.Count];
        return Path.GetFileName(Mix);
    }

    public void Pause(bool pause)
    {
        Paused = pause;
        SDL_PauseAudioDevice(device, pause ? 1 : 0);
    }

    void Stop()
    {
        cancel?.Cancel();
        reader?.GetAwaiter().GetResult();
        cancel?.Dispose();
        SDL_ClearQueuedAudio(device);
    }

    public void Seek(double position)
    {
        Stop();
        origin = Math.Clamp(position, -1, Duration > 0 ? Duration : double.MaxValue);
        queuedBytes = 0;
        cancel = new();
        Error = null;
        var token = cancel.Token;
        reader = Task.Run(() => Pump(token));
        Pause(Paused);
    }

    string Backing
    {
        get
        {
            if (requested != song.Audio || song.Instrumental == null) return requested;
            // A separate vocal stem lets us mix from the instrumental even
            // with vocals on. Otherwise use it only while vocals are muted.
            return song.Vocals != null || settings.MutedVocals ? song.Instrumental : requested;
        }
    }

    void Pump(CancellationToken token)
    {
        AudioStream? playing = null;
        AudioStream? pending = null;
        long frame = 0;
        long nextProgress = Rate / 4;

        AudioStream Open(string path)
        {
            string[] stems = path == song.Audio ? Media.Stems(song) : [];
            bool normalize = mode != AudioMode.Menu && settings.Normalize;
            return new AudioStream(path, stems, Math.Max(0, origin), frame, song.End, normalize, token);
        }

        try
        {
            playing = Open(Backing);
            using var vocals = song.Vocals != null && song.Vocals != song.Audio ? Open(song.Vocals) : null;
            var silence = new float[FramesPerBlock * 2];

            // Negative chart starts insert silence without advancing the decoder.
            int lead = (int)Math.Max(0, -origin * Rate);
            while (!token.IsCancellationRequested)
            {
                if (SDL_GetQueuedAudioSize(device) >= QueueLimitBytes)
                {
                    Thread.Sleep(4);
                    continue;
                }

                if (lead > 0)
                {
                    int frames = Math.Min(FramesPerBlock, lead);
                    Queue(silence, frames);
                    lead -= frames;
                    continue;
                }

                // Let the old mix play while FFmpeg prepares the first block
                // of its replacement. ReadAt below catches it up to this frame.
                if (pending == null && Backing != playing.Path) pending = Open(Backing);
                if (pending?.Ready == true)
                {
                    playing.Dispose();
                    playing = pending;
                    pending = null;
                }

                int framesRead = playing.ReadAt(frame);
                if (framesRead == 0) break;

                // Keep the vocal stream in sync even when an alternate mix
                // is playing and its samples will be discarded.
                int vocalFrames = vocals?.ReadAt(frame) ?? 0;
                if (requested != song.Audio) vocalFrames = 0;

                // Effects use the timestamp of the next queued block. The
                // audible position can still be several blocks behind.
                double start = origin + queuedBytes / (double)BytesPerSecond - GapMs * .001;
                var backing = playing.Samples.AsSpan(0, framesRead * 2);
                var voice = (vocals?.Samples).AsSpan(0, vocalFrames * 2);
                mixer.Mix(backing, voice, playing.Gain, start, Guide);
                Queue(playing.Samples, framesRead);
                frame += framesRead;

                if (frame >= nextProgress && Progressed != null)
                {
                    nextProgress = frame + Rate / 4;
                    Notify(() => Progressed?.Invoke(), token);
                }
            }
        }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested) Error = e.Message;
        }
        finally
        {
            playing?.Dispose();
            pending?.Dispose();
        }

        // End of input can precede the last audible sample by a full queue.
        // A seek or a stop cancels this wait, including while paused.
        while (Error == null && !token.IsCancellationRequested)
        {
            uint remaining = SDL_GetQueuedAudioSize(device);
            if (remaining == 0) break;
            token.WaitHandle.WaitOne(Math.Max(10, (int)(remaining * 1000 / BytesPerSecond)));
        }

        Notify(() => Ended?.Invoke(), token);
    }

    // The device thread must never wait for the UI thread, which can be
    // joining this reader. Discard notifications from a superseded seek.
    static void Notify(Action action, CancellationToken token)
    {
        if (token.IsCancellationRequested) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!token.IsCancellationRequested) action();
        });
    }

    unsafe void Queue(float[] data, int frames)
    {
        uint bytes = (uint)(frames * BytesPerFrame);
        lock (clock)
        {
            fixed (float* p = data)
                if (SDL_QueueAudio(device, (nint)p, bytes) != 0) throw new IOException(SDL_GetError());
            queuedBytes += bytes;
        }
    }

    public void Dispose()
    {
        Stop();
        SDL_CloseAudioDevice(device);
    }
}
