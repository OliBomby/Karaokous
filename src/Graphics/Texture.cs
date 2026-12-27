using SkiaSharp;

namespace Karaokous;

internal sealed class Texture : IDisposable
{
    public nint Handle { get; }
    public int Width { get; }
    public int Height { get; }
    public double Aspect { get; }

    public Texture(nint renderer, int width, int height, double? aspect = null)
    {
        (Width, Height) = (width, height);
        Aspect = aspect ?? (double)width / height;
        Handle = SDL_CreateTexture(renderer, SDL_PIXELFORMAT_ARGB8888,
            (int)SDL_TextureAccess.SDL_TEXTUREACCESS_STREAMING, width, height);
        if (Handle == 0) throw new IOException(SDL_GetError());
        SDL_SetTextureBlendMode(Handle, SDL_BlendMode.SDL_BLENDMODE_BLEND);
    }

    public unsafe void Update(byte[] pixels)
    {
        if (pixels.Length != Width * Height * 4) throw new ArgumentException("Unexpected pixel count");
        fixed (byte* p = pixels) Upload((nint)p);
    }

    void Upload(nint pixels) => SDL_UpdateTexture(Handle, 0, pixels, Width * 4);

    // SDL blends straight alpha. Skia draws into a premultiplied surface.
    public static Texture FromBitmap(nint renderer, SKBitmap bitmap, bool overlay = false)
    {
        if (bitmap.AlphaType == SKAlphaType.Premul)
        {
            var data = bitmap.GetPixelSpan();
            for (int i = 0; i < data.Length; i += 4)
            {
                int alpha = data[i + 3];
                if (alpha is 0 or 255) continue;
                // The original black masks were authored for linear-light blending.
                if (overlay) data[i + 3] = (byte)(255 * (1 - Math.Sqrt(1 - alpha / 255d)));
                for (int j = i; j < i + 3; j++) data[j] = (byte)Math.Min(255, data[j] * 255 / alpha);
            }
        }

        var result = new Texture(renderer, bitmap.Width, bitmap.Height);
        result.Upload(bitmap.GetPixels());
        return result;
    }

    public void Dispose() => SDL_DestroyTexture(Handle);
}
