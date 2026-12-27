using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using SkiaSharp;

namespace Karaokous;

// Keep decoding off the UI thread. Three reusable frame buffers bound memory
// even when a song is paused for a long time.
internal sealed class Video : IDisposable
{
    const int Fps = 30;
    readonly Channel<byte[]> free = Channel.CreateUnbounded<byte[]>();
    readonly Channel<byte[]> ready = Channel.CreateUnbounded<byte[]>();
    readonly CancellationTokenSource cancel = new();
    readonly Process process;
    readonly Task decoder;
    double next;
    VideoBlur? blur;

    public int Width { get; }
    public int Height { get; }
    public double Aspect => (double)Width / Height;
    public SKImage? Frame { get; private set; }
    public SKImage? Backdrop => blur?.Image;

    public Video(string path, double position)
    {
        next = Math.Max(0, position);
        var info = Media.Probe(path);
        if (info.Width < 1 || info.Height < 1) throw new InvalidDataException("No video stream");
        double scale = Math.Min(1, Math.Min(3840d / info.Width, 2160d / info.Height));
        Width = (int)(info.Width * scale);
        Height = (int)(info.Height * scale);

        process = Media.Ffmpeg("-ss", Media.Seconds(next), "-i", path, "-an",
            "-vf", $"fps={Fps},scale={Width}:{Height}", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1");
        for (int i = 0; i < 3; i++)
            free.Writer.TryWrite(GC.AllocateArray<byte>(Width * Height * 4, pinned: true));
        decoder = Task.Run(Decode);
    }

    async Task Decode()
    {
        try
        {
            await foreach (var bytes in free.Reader.ReadAllAsync(cancel.Token))
            {
                var stream = process.StandardOutput.BaseStream;
                if (await stream.ReadAtLeastAsync(bytes, bytes.Length, false, cancel.Token) != bytes.Length) break;
                ready.Writer.TryWrite(bytes);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException e) { Console.Error.WriteLine(e.Message); }
    }

    public void Update(Canvas canvas, double time, bool blurredBars)
    {
        while (next <= time && ready.Reader.TryRead(out var pixels))
        {
            next += 1d / Fps;
            if (next <= time && ready.Reader.TryPeek(out _))
            {
                free.Writer.TryWrite(pixels);
                continue;
            }

            Frame?.Dispose();
            Frame = BorrowFrame(pixels, free.Writer);

            if (blurredBars && Width * canvas.PixelHeight != Height * canvas.PixelWidth)
            {
                blur ??= new VideoBlur();
                blur.Update(pixels, Width, Height);
            }
            else
            {
                blur?.Dispose();
                blur = null;
            }
        }

        // Even a still preview needs its first decoded frame after a seek.
        if (next <= time && (!decoder.IsCompleted || ready.Reader.TryPeek(out _)))
            canvas.RequestAnimationFrame();
    }

    // The three arrays are pinned for their whole lifetime. Skia may keep a
    // reference after DrawImage returns, so only its release callback can
    // hand a displayed buffer back to FFmpeg.
    unsafe SKImage BorrowFrame(byte[] pixels, ChannelWriter<byte[]> pool)
    {
        // FFmpeg emits BGRA. Most videos have no transparency, so Skia can
        // skip alpha conversion and blending for the entire frame.
        var bgra = MemoryMarshal.Cast<byte, uint>(pixels);
        bool transparent = bgra.ContainsAnyInRange(0u, 0xfeffffffu);
        var alpha = transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque;
        var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, alpha);
        fixed (byte* address = pixels)
        {
            using var map = new SKPixmap(info, (nint)address, info.RowBytes);
            return SKImage.FromPixels(map, (_, _) => pool.TryWrite(pixels));
        }
    }

    public void Dispose()
    {
        cancel.Cancel();
        Media.Stop(process);
        decoder.GetAwaiter().GetResult();
        process.Dispose();
        cancel.Dispose();
        Frame?.Dispose();
        blur?.Dispose();
    }
}
