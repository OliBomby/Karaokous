using SkiaSharp;

namespace Karaokous;

// Skia prepares one shade ahead. Only the SDL thread uploads the finished
// pixels and crossfades the two textures, leaving the foreground untouched.
internal sealed class MenuBackground(SKBitmap source) : IDisposable
{
    const int Period = 20_000;
    const int Step = 1_000;
    Texture? current, next;
    Task<SKBitmap>? pending;
    long start;

    public void Draw(Canvas canvas, long ticks)
    {
        if (current == null)
        {
            // Present the original art immediately while the first tint renders.
            using var initial = source.Copy();
            current = Texture.FromBitmap(canvas.Renderer, initial);
            start = ticks;
            Prepare(start + Step);
        }

        if (ticks >= start + 2 * Step)
        {
            // A long absence from the menu invalidates the queued shades.
            next?.Dispose();
            next = null;
            pending?.GetAwaiter().GetResult().Dispose();
            start = ticks;
            Prepare(start + Step);
        }
        else if (ticks >= start + Step && next != null)
        {
            current.Dispose();
            current = next;
            next = null;
            start += Step;
        }

        if (next == null && pending is { IsCompleted: true })
        {
            using var image = pending.GetAwaiter().GetResult();
            next = Texture.FromBitmap(canvas.Renderer, image);
            if (ticks >= start + Step) start = ticks;
            Prepare(start + 2 * Step);
        }

        canvas.Background(current);
        canvas.Background(next, opacity: (double)(ticks - start) / Step);
    }

    void Prepare(long time) => pending = Task.Run(() => Shade(source, time));

    // Rotate around the neutral RGB axis in linear light, just like the
    // original menu shader. The background always sits above a black clear.
    internal static SKBitmap Shade(SKBitmap source, long time)
    {
        var (sin, cos) = MathF.SinCos(MathF.Tau * (time % Period) / Period);
        float baseValue = (1 - cos) / 3;
        float offset = sin / MathF.Sqrt(3);
        float a = baseValue + cos, b = baseValue + offset, c = baseValue - offset;
        using var rotate = SKColorFilter.CreateColorMatrix(new float[] {
            a, b, c, 0, 0,
            c, a, b, 0, 0,
            b, c, a, 0, 0,
            0, 0, 0, 1, 0
        });
        using var linear = SKColorFilter.CreateSrgbToLinearGamma();
        using var srgb = SKColorFilter.CreateLinearToSrgbGamma();
        using var hue = SKColorFilter.CreateCompose(rotate, linear);
        using var filter = SKColorFilter.CreateCompose(srgb, hue);
        using var paint = new SKPaint { ColorFilter = filter };
        var image = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var dc = new SKCanvas(image);
        dc.Clear(SKColors.Black);
        dc.DrawBitmap(source, 0, 0, SKSamplingOptions.Default, paint);
        return image;
    }

    public void Dispose()
    {
        current?.Dispose();
        next?.Dispose();
        pending?.GetAwaiter().GetResult().Dispose();
        source.Dispose();
    }
}
