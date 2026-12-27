using System.Diagnostics;
using System.Threading.Channels;

namespace Karaoke;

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
    readonly bool camera;
    double next;

    public int Width { get; }
    public int Height { get; }
    public Texture? Frame { get; private set; }

    public Video(string path, double position, bool camera = false)
    {
        this.camera = camera;
        next = Math.Max(0, position);
        var info = camera ? new Media.Info(0, 1280, 720) : Media.Probe(path);
        if (info.Width < 1 || info.Height < 1) throw new InvalidDataException("No video stream");
        double scale = Math.Min(1, Math.Min(3840d / info.Width, 2160d / info.Height));
        Width = (int)(info.Width * scale);
        Height = (int)(info.Height * scale);

        string[] input = camera ? CameraInput(path) : ["-ss", Media.Seconds(next), "-i", path];
        process = Media.Ffmpeg([.. input, "-an", "-vf", $"fps={Fps},scale={Width}:{Height}",
            "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        for (int i = 0; i < 3; i++) free.Writer.TryWrite(new byte[Width * Height * 4]);
        decoder = Task.Run(Decode);
    }

    static string[] CameraInput(string path) =>
        OperatingSystem.IsWindows() ? ["-f", "dshow", "-i", $"video={path}"] :
        OperatingSystem.IsMacOS() ? ["-f", "avfoundation", "-i", $"{path}:none"] :
        ["-f", "v4l2", "-i", path];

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

    public void Update(Canvas canvas, double time)
    {
        while ((camera || next <= time) && ready.Reader.TryRead(out var pixels))
        {
            next += 1d / Fps;
            if (camera || next > time || !ready.Reader.TryPeek(out _))
            {
                Frame ??= new Texture(canvas.Renderer, Width, Height);
                Frame.Update(pixels);
            }
            free.Writer.TryWrite(pixels);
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
    }
}
