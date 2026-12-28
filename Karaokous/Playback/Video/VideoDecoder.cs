using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace Karaokous;

/// <summary>
/// Reads FFmpeg output on a worker thread. The three buffers move between the decoder,
/// the ready queue and Skia, bounding memory even when playback is paused.
/// </summary>
internal sealed class VideoDecoder : IDisposable
{
    public const int FramesPerSecond = 30;
    const int BufferCount = 3;

    readonly Channel<VideoFrame> free = Channel.CreateBounded<VideoFrame>(BufferCount);
    readonly Channel<VideoFrame> ready = Channel.CreateBounded<VideoFrame>(BufferCount);
    readonly CancellationTokenSource cancel = new();
    readonly Process process;
    readonly Task decoder;

    public int Width { get; }
    public int Height { get; }

    /// <summary>Whether a complete buffer is ready for the compositor right now.</summary>
    public bool HasFrame => ready.Reader.TryPeek(out _);

    /// <summary>Whether another frame is pending or the worker could still produce one.</summary>
    public bool HasMore => !decoder.IsCompleted || HasFrame;

    /// <summary>Starts decoding at the requested time, capping output at 3840 × 2160.</summary>
    /// <param name="path">Video file to decode.</param>
    /// <param name="start">Nonnegative offset in seconds within the recording.</param>
    public VideoDecoder(string path, double start)
    {
        var info = MediaInfo.Probe(path);

        if (info.Width < 1 || info.Height < 1)
            throw new InvalidDataException("No video stream");

        double scale = Math.Min(1, Math.Min(3840d / info.Width, 2160d / info.Height));
        Width = (int)(info.Width * scale);
        Height = (int)(info.Height * scale);

        process = MediaTools.Ffmpeg(
            "-ss", MediaTools.Seconds(start), "-i", path, "-an",
            "-vf", $"fps={FramesPerSecond},scale={Width}:{Height}",
            "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1");

        for (int i = 0; i < BufferCount; i++)
            free.Writer.TryWrite(new VideoFrame(Width, Height, free.Writer));

        decoder = Task.Run(Decode);
    }

    /// <summary>Takes a completed frame without ever blocking the render thread.</summary>
    public bool TryRead([NotNullWhen(true)] out VideoFrame? frame) => ready.Reader.TryRead(out frame);

    /// <summary>
    /// Fills pooled buffers in order, discarding an incomplete frame at the end of the stream.
    /// </summary>
    async Task Decode()
    {
        var stream = process.StandardOutput.BaseStream;

        try
        {
            await foreach (var frame in free.Reader.ReadAllAsync(cancel.Token))
            {
                var pixels = frame.Pixels;
                int count = await stream.ReadAtLeastAsync(pixels, pixels.Length, false, cancel.Token);

                if (count != pixels.Length)
                    break;

                ready.Writer.TryWrite(frame);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // A seek stops this decoder and opens another at the new position.
        }
        catch (IOException error)
        {
            Console.Error.WriteLine(error.Message);
        }
    }

    public void Dispose()
    {
        cancel.Cancel();
        MediaTools.Stop(process);
        decoder.GetAwaiter().GetResult();
        process.Dispose();
        cancel.Dispose();
    }
}
