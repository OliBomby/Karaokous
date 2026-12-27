using static Karaoke.AudioStream;
using System.Runtime.InteropServices;

namespace Karaoke;

// SDL owns the clock. A stalled decoder stalls the lyrics too. An effect or
// volume change takes at most one short queue of already mixed samples.
internal sealed class AudioPlayer : IDisposable
{
    readonly uint device;
    readonly Lock clock = new();
    readonly Settings settings;
    readonly Song song;
    readonly Syllable[] notes;
    readonly List<string> mixes = [];
    readonly bool preview;
    Task? reader;
    CancellationTokenSource? cancel;
    long queued;
    double origin;
    volatile string requested;
    public volatile int GapMs;
    double gain;

    public double Duration { get; }
    public bool Paused { get; private set; }
    public volatile bool Guide;
    public volatile string? Error;
    public bool Finished => reader?.IsCompleted == true && SDL_GetQueuedAudioSize(device) == 0;
    public string Mix => requested;

    public double Position
    {
        get
        {
            lock (clock)
                return origin + (queued - SDL_GetQueuedAudioSize(device)) / (double)(Rate * BytesPerFrame);
        }
    }

    public AudioPlayer(Settings settings, Song song, Part? part, double start, bool preview = false)
    {
        this.settings = settings;
        this.song = song;
        this.preview = preview;
        Duration = Media.Duration(song);
        GapMs = settings.Gaps.GetValueOrDefault(song.File);
        requested = song.Audio;
        notes = part?.Lines.SelectMany(l => l.Notes).ToArray() ?? [];
        mixes.Add(song.Audio);
        if (!preview) DiscoverMixes();

        var wanted = new SDL_AudioSpec { freq = Rate, channels = 2, format = AUDIO_F32SYS, samples = 1024 };
        if (settings.Output != "")
        {
            var name = Marshal.StringToCoTaskMemUTF8(settings.Output);
            try { device = SDL_OpenAudioDevice(name, 0, ref wanted, out _, 0); }
            finally { Marshal.FreeCoTaskMem(name); }
        }
        if (device == 0) device = SDL_OpenAudioDevice(IntPtr.Zero, 0, ref wanted, out _, 0);
        if (device == 0) throw new IOException(SDL_GetError());
        Seek(start);
    }

    void DiscoverMixes()
    {
        foreach (var file in Media.Mixes(song).Except(mixes))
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
        queued = 0;
        cancel = new();
        reader = Task.Run(() => Pump(cancel.Token));
        Pause(Paused);
    }

    string Backing => requested == song.Audio && song.Instrumental != null &&
        (song.Vocals != null || settings.MutedVocals) ? song.Instrumental : requested;

    void Pump(CancellationToken token)
    {
        AudioStream? playing = null, pending = null;
        long frame = 0;
        int note = 0;

        AudioStream Open(string path) => new(path, path == song.Audio ? Media.Stems(song) : [],
            Math.Max(0, origin), frame, song.End, settings.Normalize, token);
        try
        {
            playing = Open(Backing);
            using var vocals = song.Vocals != null && song.Vocals != song.Audio ? Open(song.Vocals) : null;
            var silence = new float[FramesPerBlock * 2];
            int lead = (int)Math.Max(0, -origin * Rate);
            while (!token.IsCancellationRequested)
            {
                if (SDL_GetQueuedAudioSize(device) >= Rate * BytesPerFrame / 8)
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

                if (pending == null && Backing != playing.Path) pending = Open(Backing);
                if (pending?.Ready == true)
                {
                    playing.Dispose();
                    playing = pending;
                    pending = null;
                }

                int count = playing.ReadAt(frame);
                if (count == 0) break;
                int extra = vocals?.ReadAt(frame) ?? 0;
                if (requested != song.Audio) extra = 0;

                MixBlock(playing.Samples, vocals?.Samples ?? silence, playing.Gain, count, extra, ref note);
                Queue(playing.Samples, count);
                frame += count;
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
    }

    void MixBlock(float[] audio, float[] voice, double level, int count, int extra, ref int index)
    {
        double start = origin + queued / (double)(Rate * BytesPerFrame) - GapMs * .001;
        while (index > 0 && notes[index - 1].End >= start) index--;
        double target = level * settings.Volume * (preview ? .004 : .01);
        for (int i = 0; i < count; i++)
        {
            double left = audio[2 * i], right = audio[2 * i + 1];
            if (settings.Suppress) (left, right) = ((left - right) * .5, (right - left) * .5);
            if (!settings.MutedVocals && i < extra)
            {
                left += voice[2 * i];
                right += voice[2 * i + 1];
            }
            double t = start + i / (double)Rate;
            while (index < notes.Length && notes[index].End < t) index++;
            if (Guide && index < notes.Length && notes[index].Start <= t)
            {
                var n = notes[index];
                var hz = 440 * Math.Pow(2, (n.Pitch - 33) / 12);
                double envelope = Math.Min(1, 100 * Math.Min(t - n.Start, n.End - t));
                var tone = .18 * envelope * Math.Sin(Math.Tau * hz * (t - n.Start));
                left += tone;
                right += tone;
            }
            gain += .005 * (target - gain);
            audio[2 * i] = (float)Math.Clamp(left * gain, -1, 1);
            audio[2 * i + 1] = (float)Math.Clamp(right * gain, -1, 1);
        }
    }

    unsafe void Queue(float[] data, int frames)
    {
        uint bytes = (uint)(frames * BytesPerFrame);
        lock (clock)
        {
            fixed (float* p = data)
                if (SDL_QueueAudio(device, (nint)p, bytes) != 0) throw new IOException(SDL_GetError());
            queued += bytes;
        }
    }

    public void Dispose()
    {
        Stop();
        SDL_CloseAudioDevice(device);
    }
}
