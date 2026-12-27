using System.Diagnostics;
using System.Threading.Channels;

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
    public Texture? Frame { get; private set; }
    public Texture? Backdrop => blur?.Image;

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
        for (int i = 0; i < 3; i++) free.Writer.TryWrite(new byte[Width * Height * 4]);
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
            if (next > time || !ready.Reader.TryPeek(out _))
            {
                Frame ??= new Texture(canvas.Renderer, Width, Height);
                Frame.Update(pixels);

                // Only filter a frame that will be displayed. The decoder
                // can reuse its pixels as soon as both uploads are done.
                if (blurredBars && Width * canvas.Frame.Height != Height * canvas.Frame.Width)
                {
                    blur ??= new VideoBlur(canvas.Renderer, Frame.Aspect);
                    blur.Update(pixels, Width, Height);
                }
                else if (blur != null)
                {
                    blur.Dispose();
                    blur = null;
                }
            }
            free.Writer.TryWrite(pixels);
        }

        // Even a still preview needs its first decoded frame after a seek.
        if (next <= time && (!decoder.IsCompleted || ready.Reader.TryPeek(out _)))
            canvas.RequestAnimationFrame();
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
