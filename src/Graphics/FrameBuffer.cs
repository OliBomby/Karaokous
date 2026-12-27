using SkiaSharp;

namespace Karaokous;

// A windowless SDL renderer keeps the theme's blending and sampling rules.
// Resize only its target. The glyphs, covers and current video texture stay
// valid even if the user moves the window between screens during a song.
internal sealed class FrameBuffer : IDisposable
{
    readonly List<(SKImage Image, SKRect Bounds, byte Alpha)> lyrics = [];
    readonly nint surface;
    nint target;

    public nint Renderer { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    public FrameBuffer()
    {
        // SDL requires a surface to create the renderer. All drawing goes
        // to the resizable target below, including in the screenshot tests.
        surface = SDL_CreateRGBSurfaceWithFormat(0, 1, 1, 32, SDL_PIXELFORMAT_RGB888);
        if (surface == 0) throw new IOException(SDL_GetError());

        Renderer = SDL_CreateSoftwareRenderer(surface);
        if (Renderer == 0)
        {
            SDL_FreeSurface(surface);
            throw new IOException(SDL_GetError());
        }
        SDL_SetHint("SDL_RENDER_SCALE_QUALITY", "linear");
        SDL_SetRenderDrawBlendMode(Renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
    }

    public void Resize(int width, int height)
    {
        if (width == Width && height == Height) return;

        var next = SDL_CreateTexture(Renderer, SDL_PIXELFORMAT_RGB888,
            (int)SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, width, height);
        if (next == 0) throw new IOException(SDL_GetError());
        if (SDL_SetRenderTarget(Renderer, next) != 0)
        {
            SDL_DestroyTexture(next);
            throw new IOException(SDL_GetError());
        }

        if (target != 0) SDL_DestroyTexture(target);
        target = next;
        Width = width;
        Height = height;
    }

    public void ClearLyrics() => lyrics.Clear();

    public void AddLyric(SKImage image, SKRect bounds, double alpha) =>
        lyrics.Add((image, bounds, (byte)(255 * Math.Clamp(alpha, 0, 1))));

    public void CopyTo(nint pixels, int stride)
    {
        var rect = new SDL_Rect { w = Width, h = Height };
        if (SDL_RenderReadPixels(Renderer, ref rect, SDL_PIXELFORMAT_ARGB8888, pixels, stride) != 0)
            throw new IOException(SDL_GetError());

        // SDL's software renderer rounds destination rectangles to whole
        // pixels. Composite syllables at fractional positions directly into
        // the display buffer, without another full-frame copy.
        if (lyrics.Count == 0) return;
        var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var output = SKSurface.Create(info, pixels, stride);
        using var paint = new SKPaint();
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        foreach (var (image, bounds, alpha) in lyrics)
        {
            paint.Color = SKColors.White.WithAlpha(alpha);
            output.Canvas.DrawImage(image, bounds, sampling, paint);
        }
    }

    public void Dispose()
    {
        SDL_DestroyRenderer(Renderer);
        SDL_FreeSurface(surface);
    }
}
