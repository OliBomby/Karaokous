using SkiaSharp;

namespace Karaokous.Tests;

/// <summary>
/// Supply the same drawing code with an offscreen canvas and a fixed size.
/// </summary>
internal sealed class TestSurface(Canvas canvas) : IDisposable
{
    public SKBitmap Bitmap { get; private set; } = new(Canvas.Width, 768, SKColorType.Bgra8888, SKAlphaType.Opaque);

    SKCanvas? target;

    public void Resize(int width, int height)
    {
        Dispose();
        Bitmap = new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        target = null;
    }

    public void Begin(SKColor? background = null)
    {
        target ??= new SKCanvas(Bitmap);
        canvas.Begin(target, Bitmap.Width, Bitmap.Height);

        if (background is { } color)
            target.Clear(color);
    }

    public void Screenshot(string path)
    {
        using var file = File.Create(path);

        if (!Bitmap.Encode(file, SKEncodedImageFormat.Png, 100))
            throw new IOException(path);
    }

    public void Dispose()
    {
        target?.Dispose();
        Bitmap.Dispose();
    }
}
