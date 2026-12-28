using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Karaokous;

// Each decoder has a single reader. Starting the first read asynchronously
// lets the old mix continue until the replacement has caught up.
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
    public bool Ready => first.IsCompleted;

    public AudioStream(string path, string[] stems, double origin, long offset, double end,
        bool normalize, CancellationToken token)
    {
        Path = path;
        Gain = normalize ? Loudness.Gain(path) : 1;
        frame = offset;
        double start = origin + offset / (double)Rate;
        string[] limit = end > 0 ? ["-t", MediaTools.Seconds(Math.Max(.001, end - start))] : [];
        var inputs = new List<string>();
        foreach (var file in stems.Prepend(path))
            inputs.AddRange(["-ss", MediaTools.Seconds(start), "-i", file]);

        if (stems.Length > 0)
            inputs.AddRange(["-filter_complex", $"amix=inputs={stems.Length + 1}:normalize=0"]);

        process = MediaTools.Ffmpeg([.. inputs, "-vn", .. limit, "-ar", Rate.ToString(), "-ac", "2", "-f", "f32le", "pipe:1"]);
        stop = token.Register(() => MediaTools.Stop(process));
        first = Task.Run(ReadBlock);
    }

    int ReadBlock()
    {
        var bytes = MemoryMarshal.AsBytes(Samples.AsSpan());
        int count = process.StandardOutput.BaseStream.ReadAtLeast(bytes, bytes.Length, false) / BytesPerFrame;
        if (count == 0)
        {
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException($"Cannot decode {Path}");
        }
        return count;
    }

    // A replacement decoder starts at the frame where it was requested.
    // Skip complete blocks if playback advanced while the process started.
    public int ReadAt(long target)
    {
        int count;
        do
        {
            count = started ? ReadBlock() : first.GetAwaiter().GetResult();
            started = true;
            if (count == 0) return 0;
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
            try { first.GetAwaiter().GetResult(); }
            catch (IOException) { /* Stopped before the first block arrived. */ }
        }
        process.Dispose();
    }
}
