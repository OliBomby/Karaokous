using System.Runtime.InteropServices;
using static Karaokous.AudioStream;

namespace Karaokous;

/// <summary>
/// Owns one SDL output queue. The number of bytes consumed by SDL is the playback clock,
/// so a stalled decoder also stops the lyrics and video.
/// </summary>
internal sealed class AudioDevice : IDisposable
{
    const int DeviceFrames = 1024;
    const int BytesPerSecond = Rate * BytesPerFrame;
    const int QueueLimitBytes = BytesPerSecond / 8;

    /// <summary>Time in seconds between SDL buffer transfers, used to smooth the stage clock.</summary>
    internal const double BlockSeconds = DeviceFrames / (double)Rate;

    readonly Lock clock = new();
    readonly uint handle;
    long queuedBytes;
    double origin;

    /// <summary>Song time in seconds at the start of the next block to be mixed.</summary>
    public double WritePosition => origin + queuedBytes / (double)BytesPerSecond;

    /// <summary>Song time in seconds after subtracting the audio still waiting in SDL.</summary>
    public double Position
    {
        get
        {
            lock (clock)
            {
                long playedBytes = queuedBytes - SDL_GetQueuedAudioSize(handle);
                return origin + playedBytes / (double)BytesPerSecond;
            }
        }
    }

    /// <summary>Opens stereo output on the saved device, falling back to the system default.</summary>
    /// <param name="output">Saved device name, or an empty string for the system default.</param>
    public AudioDevice(string output)
    {
        var format = new SDL_AudioSpec
        {
            freq = Rate,
            channels = 2,
            format = AUDIO_F32SYS,
            samples = DeviceFrames
        };

        if (output.Length > 0)
        {
            var name = Marshal.StringToCoTaskMemUTF8(output);

            try
            {
                handle = SDL_OpenAudioDevice(name, 0, ref format, out _, 0);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
            }
        }

        // A saved output may have been unplugged since the previous run.
        if (handle == 0)
            handle = SDL_OpenAudioDevice(IntPtr.Zero, 0, ref format, out _, 0);

        if (handle == 0)
            throw new IOException(SDL_GetError());
    }

    public void Pause(bool pause) => SDL_PauseAudioDevice(handle, pause ? 1 : 0);

    /// <summary>Discards the previous queue after its producer has stopped.</summary>
    /// <param name="position">Song time in seconds of the first frame in the new queue.</param>
    public void Reset(double position)
    {
        lock (clock)
        {
            SDL_ClearQueuedAudio(handle);
            origin = position;
            queuedBytes = 0;
        }
    }

    /// <summary>Limits the reader's lead to a short queue so volume and effect changes take hold quickly.</summary>
    /// <returns>False when a seek or stop has cancelled this reader.</returns>
    public bool WaitForSpace(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (SDL_GetQueuedAudioSize(handle) < QueueLimitBytes)
                return true;

            Thread.Sleep(4);
        }

        return false;
    }

    /// <summary>Copies interleaved stereo PCM into SDL and advances the write position atomically.</summary>
    /// <param name="samples">Left and right samples alternating at 48 kHz.</param>
    /// <param name="frames">Number of stereo pairs to copy, including a possible short final block.</param>
    public unsafe void Queue(float[] samples, int frames)
    {
        uint bytes = (uint)(frames * BytesPerFrame);

        lock (clock)
        {
            // SDL copies the samples before returning. No pointer outlives this call.
            fixed (float* address = samples)
            {
                if (SDL_QueueAudio(handle, (nint)address, bytes) != 0)
                    throw new IOException(SDL_GetError());
            }

            queuedBytes += bytes;
        }
    }

    /// <summary>Waits for the last sample to play. A seek or stop interrupts even a paused queue.</summary>
    public void Drain(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            uint remaining = SDL_GetQueuedAudioSize(handle);

            if (remaining == 0)
                return;

            int milliseconds = (int)(remaining * 1000 / BytesPerSecond);
            token.WaitHandle.WaitOne(Math.Max(10, milliseconds));
        }
    }

    public void Dispose() => SDL_CloseAudioDevice(handle);
}
