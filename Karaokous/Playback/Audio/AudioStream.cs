using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Karaokous;

/// <summary>
/// Owns an FFmpeg stereo decoder. Its first read runs asynchronously so an old mix can keep
/// playing.
/// </summary>
internal sealed class AudioStream : IDisposable
{
    public const int Rate = 48000;
    public const int FramesPerBlock = 1024;
    public const int BytesPerFrame = 2 * sizeof(float);

    readonly Process process;
    readonly CancellationTokenRegistration stop;
    readonly Task<int> first;
    long frame;
    bool started;

    public string Path { get; }
    public double Gain { get; }
    public float[] Samples { get; } = new float[FramesPerBlock * 2];

    /// <summary>
    /// Whether the first read has completed and the audio reader can switch to this decoder.
    /// </summary>
    public bool Ready => first.IsCompleted;

    /// <summary>Starts the decoder at the first unread frame of this seek.</summary>
    /// <param name="path">Recording to decode.</param>
    /// <param name="stems">Additional synchronized backing files to mix into the recording.</param>
    /// <param name="origin">Nonnegative start time in seconds for the current seek.</param>
    /// <param name="offset">Stereo frames already produced since that seek.</param>
    /// <param name="end">Chart cutoff in seconds, or zero to read to the end of the file.</param>
    /// <param name="normalize">Whether to use the cached track gain.</param>
    /// <param name="loop">Repeat the menu track without draining the output queue between plays.</param>
    /// <param name="token">Cancellation for the current playback reader.</param>
    public AudioStream(string path, string[] stems, double origin, long offset, double end,
        bool normalize, bool loop, CancellationToken token)
    {
        Path = path;
        Gain = normalize ? Loudness.Gain(path) : 1;
        frame = offset;

        double start = origin + offset / (double)Rate;
        string[] limit = end > 0 ? ["-t", MediaTools.Seconds(Math.Max(.001, end - start))] : [];
        var inputs = new List<string>();

        if (loop)
            inputs.AddRange(["-stream_loop", "-1"]);

        foreach (var file in stems.Prepend(path))
            inputs.AddRange(["-ss", MediaTools.Seconds(start), "-i", file]);

        if (stems.Length > 0)
            inputs.AddRange(["-filter_complex", $"amix=inputs={stems.Length + 1}:normalize=0"]);

        process = MediaTools.Ffmpeg([
            .. inputs, "-vn", .. limit,
            "-ar", Rate.ToString(), "-ac", "2",
            "-f", "f32le", "pipe:1"
        ]);

        stop = token.Register(() => MediaTools.Stop(process));
        first = Task.Run(ReadBlock);
    }

    /// <summary>Fills the reusable sample buffer and checks for decoder failure at end of input.</summary>
    int ReadBlock()
    {
        var bytes = MemoryMarshal.AsBytes(Samples.AsSpan());
        int count = process.StandardOutput.BaseStream.ReadAtLeast(bytes, bytes.Length, false) / BytesPerFrame;

        if (count == 0)
        {
            process.WaitForExit();

            if (process.ExitCode != 0)
                throw new IOException($"Cannot decode {Path}");
        }

        return count;
    }

    /// <summary>Skips blocks already played while a replacement decoder was starting.</summary>
    /// <param name="target">Stereo frame index since the latest seek, excluding any silent lead-in.</param>
    /// <returns>Number of complete stereo frames available in Samples, or zero at end of input.</returns>
    /// <remarks>
    /// A replacement decoder starts at the frame where it was requested.
    /// Skip complete blocks if playback advanced while the process started.
    /// </remarks>
    public int ReadAt(long target)
    {
        int count;

        do
        {
            count = started ? ReadBlock() : first.GetAwaiter().GetResult();
            started = true;

            if (count == 0)
                return 0;

            frame += count;
        } while (frame <= target);

        return count;
    }

    public void Dispose()
    {
        stop.Dispose();
        MediaTools.Stop(process);

        if (!started)
        {
            try
            {
                first.GetAwaiter().GetResult();
            }
            catch (IOException) { /* Stopped before the first block arrived. */ }
        }

        process.Dispose();
    }
}
