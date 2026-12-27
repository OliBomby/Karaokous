using SkiaSharp;

namespace Karaokous;

// Sample each picture once at the display resolution. A video frame
// can be reused across several lyric updates, just like a static mask.
internal sealed class StageImage : IDisposable
{
    readonly SKBitmap source;
    SKImage? cached;
    byte opacity;

    public int Width => source.Width;
    public int Height => source.Height;
    public double Aspect => (double)Width / Height;

    public StageImage(int width, int height, bool opaque = false)
    {
        var alpha = opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        source = new SKBitmap(width, height, SKColorType.Bgra8888, alpha);
    }

    // Adopt a pinned decoder buffer. Its release callback returns it to
    // the pool after the sprite and any queued Skia draws have finished.
    public StageImage(SKImageInfo info, nint address, SKBitmapReleaseDelegate release)
    {
        source = new SKBitmap();
        if (!source.InstallPixels(info, address, info.RowBytes, release))
            throw new InvalidDataException("Invalid video frame");
        source.SetImmutable();
    }

    public StageImage(SKBitmap bitmap, bool mask = false)
    {
        source = bitmap.Copy();
        if (bitmap.AlphaType != SKAlphaType.Premul) return;

        var pixels = source.GetPixelSpan();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha is 0 or 255) continue;
            // Black masks were authored for linear-light blending.
            if (mask) pixels[i + 3] = (byte)(255 * (1 - Math.Sqrt(1 - alpha / 255d)));
            for (int j = i; j < i + 3; j++) pixels[j] = (byte)Math.Min(255, pixels[j] * 255 / alpha);
        }
    }

    public void Update(byte[] pixels)
    {
        pixels.CopyTo(source.GetPixelSpan());
        cached?.Dispose();
        cached = null;
    }

    public SKImage AtSize(int width, int height, byte alpha)
    {
        if (cached != null && cached.Width == width && cached.Height == height && opacity == alpha)
            return cached;

        cached?.Dispose();
        cached = null;
        opacity = alpha;
        bool opaque = source.AlphaType == SKAlphaType.Opaque && alpha == 255;
        if (opaque && source.IsImmutable && width == Width && height == Height)
            return cached = SKImage.FromBitmap(source);

        var type = opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, type);
        Resize(source, bitmap);
        if (!opaque) Premultiply(bitmap.GetPixelSpan(), alpha);
        bitmap.SetImmutable();
        return cached = SKImage.FromBitmap(bitmap);
    }

    static void Resize(SKBitmap source, SKBitmap target)
    {
        if (source.Width == target.Width && source.Height == target.Height)
        {
            source.GetPixelSpan().CopyTo(target.GetPixelSpan());
            return;
        }

        // Use the same fixed-point filter as the original theme sampler.
        static nint Wrap(SKBitmap image) => SDL_CreateRGBSurfaceWithFormatFrom(image.GetPixels(),
            image.Width, image.Height, 32, image.RowBytes, SDL_PIXELFORMAT_ARGB8888);
        var src = Wrap(source);
        var dst = Wrap(target);
        var from = new SDL_Rect { w = source.Width, h = source.Height };
        var to = new SDL_Rect { w = target.Width, h = target.Height };
        try
        {
            if (src == 0 || dst == 0 || SDL_SoftStretchLinear(src, ref from, dst, ref to) != 0)
                throw new IOException(SDL_GetError());
        }
        finally
        {
            SDL_FreeSurface(src);
            SDL_FreeSurface(dst);
        }
    }

    // The original blend uses floor(source * a / 256) plus floor(destination
    // * (255 - a) / 256). Skia uses 256 - a for that second term. Adding one
    // to partial alpha preserves both terms without a shader on every frame.
    static void Premultiply(Span<byte> pixels, byte opacity)
    {
        int divisor = opacity == 255 ? 256 : 255;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3] * opacity / 255;
            if (alpha == 255) continue;
            pixels[i + 3] = (byte)(opacity == 255 && alpha > 0 ? alpha + 1 : alpha);
            for (int j = i; j < i + 3; j++) pixels[j] = (byte)(pixels[j] * alpha / divisor);
        }
    }

    public void Dispose()
    {
        source.Dispose();
        cached?.Dispose();
    }
}
