using static Karaokous.AudioStream;
using System.Runtime.InteropServices;

namespace Karaokous;

// SDL owns the clock. A stalled decoder stalls the lyrics too. An effect or
// volume change takes at most one short queue of already mixed samples.
internal sealed class AudioPlayer : IDisposable
{
    const int BytesPerSecond = Rate * BytesPerFrame;
    const int QueueLimitBytes = BytesPerSecond / 8; // 125 ms of stereo PCM.

    readonly uint device;
    readonly Lock clock = new();
    readonly Settings settings;
    readonly Song song;
    readonly Syllable[] notes;
    readonly List<string> mixes = [];
    readonly bool preview;

    Task? reader;
    CancellationTokenSource? cancel;
    long queuedBytes;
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
            // The producer can run ahead. Subtract everything the device
            // still has buffered to find the frame the listener is hearing.
            lock (clock)
            {
                long playedBytes = queuedBytes - SDL_GetQueuedAudioSize(device);
                return origin + playedBytes / (double)BytesPerSecond;
            }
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

        device = OpenDevice(settings.Output);
        Seek(start);
    }

    static uint OpenDevice(string output)
    {
        uint device = 0;
        var wanted = new SDL_AudioSpec { freq = Rate, channels = 2, format = AUDIO_F32SYS, samples = 1024 };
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
        queuedBytes = 0;
        cancel = new();
        reader = Task.Run(() => Pump(cancel.Token));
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
        int noteIndex = 0;

        AudioStream Open(string path)
        {
            string[] stems = path == song.Audio ? Media.Stems(song) : [];
            return new AudioStream(path, stems, Math.Max(0, origin), frame, song.End, settings.Normalize, token);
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

                MixBlock(playing.Samples, vocals?.Samples ?? silence, playing.Gain, framesRead, vocalFrames, ref noteIndex);
                Queue(playing.Samples, framesRead);
                frame += framesRead;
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

    void MixBlock(float[] audio, float[] vocals, double level, int frames, int vocalFrames, ref int noteIndex)
    {
        // Mix against the next frame to be queued. A gap correction can
        // move the guide backwards into an earlier syllable.
        double start = origin + queuedBytes / (double)BytesPerSecond - GapMs * .001;
        while (noteIndex > 0 && notes[noteIndex - 1].End >= start) noteIndex--;

        double targetGain = level * settings.Volume * (preview ? .004 : .01);
        for (int i = 0; i < frames; i++)
        {
            int sample = i * 2;
            double left = audio[sample];
            double right = audio[sample + 1];

            if (settings.Suppress)
                (left, right) = ((left - right) * .5, (right - left) * .5);

            if (!settings.MutedVocals && i < vocalFrames)
            {
                left += vocals[sample];
                right += vocals[sample + 1];
            }

            double time = start + i / (double)Rate;
            while (noteIndex < notes.Length && notes[noteIndex].End < time) noteIndex++;
            if (Guide && noteIndex < notes.Length && notes[noteIndex].Start <= time)
            {
                double tone = GuideSample(notes[noteIndex], time);
                left += tone;
                right += tone;
            }

            // Ease volume changes to avoid clicks, then clip to SDL's float range.
            gain += .005 * (targetGain - gain);
            audio[sample] = (float)Math.Clamp(left * gain, -1, 1);
            audio[sample + 1] = (float)Math.Clamp(right * gain, -1, 1);
        }
    }

    static double GuideSample(Syllable note, double time)
    {
        // Pitch 33 is A440 in the chart. Fade for 10 ms at both ends.
        double frequency = 440 * Math.Pow(2, (note.Pitch - 33) / 12);
        double envelope = Math.Min(1, 100 * Math.Min(time - note.Start, note.End - time));
        return .18 * envelope * Math.Sin(Math.Tau * frequency * (time - note.Start));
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
