using SkiaSharp;

namespace Karaokous;

// A decoded frame, shadow or piece of theme artwork. Each image is immutable
// so Skia can hold it past the draw call, even on a GPU-backed surface.
internal sealed class Texture(int width, int height, double? aspect = null) : IDisposable
{
    public int Width => width;
    public int Height => height;
    public double Aspect => aspect ?? (double)width / height;
    public SKImage Image { get; private set; } = null!;

    public void Update(byte[] pixels)
    {
        if (pixels.Length != Width * Height * 4) throw new ArgumentException("Unexpected pixel count");
        var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        Image?.Dispose();
        Image = SKImage.FromPixelCopy(info, pixels);
    }

    public void Dispose() => Image?.Dispose();
}
