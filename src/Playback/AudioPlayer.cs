using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Karaoke;

// SDL owns the clock. A stalled decoder stalls the lyrics too. An effect or
// volume change takes at most one short queue of already mixed samples.
internal sealed class AudioPlayer : IDisposable
{
    const int Rate = 48000;
    const int BytesPerFrame = 2 * sizeof(float);
    const int FramesPerBlock = 1024;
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
    int mix;
    double gain = 1;

    public double Duration { get; }
    public bool Paused { get; private set; }
    public volatile bool Guide;
    public volatile string? Error;
    public bool Finished => reader?.IsCompleted == true && SDL_GetQueuedAudioSize(device) == 0;
    public string Mix => mixes[mix];

    public double Position
    {
        get
        {
            lock (clock)
                return origin + (queued - SDL_GetQueuedAudioSize(device)) / (double)(Rate * BytesPerFrame);
        }
    }

    public AudioPlayer(Settings settings, Song song, Chart? chart, double start, bool preview = false)
    {
        this.settings = settings;
        this.song = song;
        this.preview = preview;
        Duration = Media.Duration(song);
        notes = chart?.Parts[0].Lines.SelectMany(l => l.Notes).ToArray() ?? [];
        mixes.Add(song.Audio);
        DiscoverMixes();

        var wanted = new SDL_AudioSpec { freq = Rate, channels = 2, format = AUDIO_F32SYS, samples = 1024 };
        device = SDL_OpenAudioDevice(IntPtr.Zero, 0, ref wanted, out _, 0);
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
        mix = (mix + 1) % mixes.Count;
        Seek(Position);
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

    Process Decode(string path)
    {
        var input = new List<string> { "-ss", Media.Seconds(Math.Max(0, origin)), "-i", path, "-vn" };
        if (song.End > 0) input.AddRange(["-t", Media.Seconds(Math.Max(.001, song.End - Math.Max(0, origin)))]);
        if (settings.Normalize) input.AddRange(["-af", "dynaudnorm=f=150:g=7:p=0.93:m=6"]);
        return Media.Ffmpeg([.. input, "-ar", Rate.ToString(), "-ac", "2", "-f", "f32le", "pipe:1"]);
    }

    void Pump(CancellationToken token)
    {
        try
        {
            using var track = Decode(Mix);
            using var voice = mix == 0 && song.Vocals != null && song.Vocals != Mix ? Decode(song.Vocals) : null;
            using var stop = token.Register(() =>
            {
                Media.Stop(track);
                if (voice != null) Media.Stop(voice);
            });

            var block = new float[FramesPerBlock * 2];
            var vocals = new float[block.Length];
            int silence = (int)Math.Max(0, -origin * Rate);
            int note = 0;
            while (!token.IsCancellationRequested)
            {
                if (SDL_GetQueuedAudioSize(device) >= Rate * BytesPerFrame / 8)
                {
                    Thread.Sleep(4);
                    continue;
                }

                int count;
                if (silence > 0)
                {
                    count = Math.Min(FramesPerBlock, silence);
                    silence -= count;
                }
                else
                {
                    count = Read(track, block);
                    if (count == 0) break;
                    int extra = voice == null ? 0 : Read(voice, vocals);
                    MixBlock(block, vocals, count, extra, ref note);
                }
                Queue(block, count);
            }
            if (!token.IsCancellationRequested)
            {
                track.WaitForExit();
                if (track.ExitCode != 0) Error = $"Cannot decode {Path.GetFileName(Mix)}";
                if (voice != null) Media.Stop(voice);
            }
        }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested) Error = e.Message;
        }
    }

    static int Read(Process process, float[] samples)
    {
        var bytes = MemoryMarshal.AsBytes(samples.AsSpan());
        return process.StandardOutput.BaseStream.ReadAtLeast(bytes, bytes.Length, false) / BytesPerFrame;
    }

    void MixBlock(float[] audio, float[] voice, int count, int extra, ref int index)
    {
        double start = origin + queued / (double)(Rate * BytesPerFrame);
        double target = settings.Volume * (preview ? .004 : .01);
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
