using SkiaSharp;

namespace Karaokous;

internal sealed class Texture : IDisposable
{
    public nint Handle { get; }
    public int Width { get; }
    public int Height { get; }
    public double Aspect => (double)Width / Height;

    public Texture(nint renderer, int width, int height)
    {
        (Width, Height) = (width, height);
        Handle = SDL_CreateTexture(renderer, SDL_PIXELFORMAT_ARGB8888, 1, width, height);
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

// Screen coordinates are measured in units of 1/1366 of the window width.
// Vertical margins follow the actual window aspect just like the SVG themes.
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, Texture?> images = [];
    readonly Queue<string> imageOrder = [];
    readonly nint window;
    MenuBackground? menu;
    public nint Renderer { get; }
    public double Scale { get; private set; }
    public double Height { get; private set; }
    public const int Width = 1366;
    public string Theme { get; }
    public TextPainter Text { get; }

    public Canvas(Settings settings)
    {
        Theme = settings.Theme;
        int display = Math.Clamp(settings.Monitor, 0, Math.Max(0, SDL_GetNumVideoDisplays() - 1));
        var center = SDL_WINDOWPOS_CENTERED | display;
        window = SDL_CreateWindow("Karaokous", center, center, Width, 768,
            SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_ALLOW_HIGHDPI);
        if (window == 0) throw new IOException(SDL_GetError());
        SDL_SetHint("SDL_RENDER_SCALE_QUALITY", "linear");
        Renderer = SDL_CreateRenderer(window, -1, 0);
        if (Renderer == 0) throw new IOException(SDL_GetError());
        SDL_SetRenderDrawBlendMode(Renderer, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        Fullscreen(settings.Fullscreen);
        Text = new(this);
    }

    public void Fullscreen(bool enabled) =>
        SDL_SetWindowFullscreen(window, enabled ? (uint)SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP : 0);

    // Input can arrive before the first frame or immediately after a resize.
    // Always use the current output dimensions for both input and rendering.
    public (double Scale, double Height) Measure()
    {
        SDL_GetRendererOutputSize(Renderer, out int w, out int h);
        double scale = Math.Max(1, w) / (double)Width;
        return (scale, h / scale);
    }

    public void Begin()
    {
        (Scale, Height) = Measure();
        SDL_SetRenderDrawColor(Renderer, 0, 0, 0, 255);
        SDL_RenderClear(Renderer);
    }

    public void Present()
    {
        SDL_RenderPresent(Renderer);
        // Never retire a texture until every draw in this frame has finished.
        while (imageOrder.Count > 24)
            if (images.Remove(imageOrder.Dequeue(), out var old)) old?.Dispose();
    }

    public void ClearImages()
    {
        menu?.Dispose();
        menu = null;
        foreach (var image in images.Values) image?.Dispose();
        images.Clear();
        imageOrder.Clear();
    }

    public void Screenshot(string path)
    {
        SDL_GetRendererOutputSize(Renderer, out int w, out int h);
        using var buffer = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var rect = new SDL_Rect { w = w, h = h };
        if (SDL_RenderReadPixels(Renderer, ref rect, SDL_PIXELFORMAT_ARGB8888,
                buffer.GetPixels(), buffer.RowBytes) < 0) throw new IOException(SDL_GetError());
        using var file = File.Create(path);
        if (!buffer.Encode(file, SKEncodedImageFormat.Png, 100)) throw new IOException(path);
    }

    SDL_FRect Bounds(double x, double y, double w, double h) => new()
    {
        x = (float)(x * Scale),
        y = (float)(y * Scale),
        w = (float)(w * Scale),
        h = (float)(h * Scale)
    };

    public void Box(double x, double y, double w, double h, byte alpha = 160, byte gray = 0)
    {
        SDL_SetRenderDrawColor(Renderer, gray, gray, gray, alpha);
        var rect = Bounds(x, y, w, h);
        SDL_RenderFillRectF(Renderer, ref rect);
    }

    public void Draw(Texture? image, double x, double y, double w, double h, double opacity = 1)
    {
        if (image == null || opacity <= 0 || w <= 0 || h <= 0) return;
        SDL_SetTextureAlphaMod(image.Handle, (byte)(255 * Math.Min(opacity, 1)));
        var dest = Bounds(x, y, w, h);
        SDL_RenderCopyF(Renderer, image.Handle, IntPtr.Zero, ref dest);
    }

    public void VoiceIcons(int voices)
    {
        if (Image("instruments.svg") is not Texture strip) return;
        // The first of the theme's eight instrument sprites is the vocalist.
        // Overlap two copies for any song with multiple parts.
        const int size = 123;
        const int stagger = 37;
        var icon = new SDL_Rect { w = strip.Width / 8, h = strip.Height };
        for (int i = 0; i < Math.Min(voices, 2); i++)
        {
            var dest = Bounds(1175 - stagger * i, 27, size, size);
            SDL_RenderCopyF(Renderer, strip.Handle, ref icon, ref dest);
        }
    }

    public void Background(Texture? image, bool crop = true, double opacity = 1)
    {
        if (image == null) return;
        double width = crop ? Math.Max(Width, Height * image.Aspect) : Math.Min(Width, Height * image.Aspect);
        double height = width / image.Aspect;
        Draw(image, (Width - width) / 2, (Height - height) / 2, width, height, opacity);
    }

    public void DrawMenuBackground(long ticks)
    {
        if (menu == null && Assets.Find(Theme, "intro_bg.svg") is string path &&
            MenuArt.Load(path, Text.Fonts) is { } bitmap)
            menu = new MenuBackground(bitmap);
        menu?.Draw(this, ticks);
    }

    public void DrawMenuFooter(string message)
    {
        Draw(Image("mainmenu_comment_bg.svg"), 0, Height - 62, Width, 48);
        Text.Label("mainmenu_comment", message, 27, Height - 38);
    }

    public Texture? Image(string? name)
    {
        if (name == null) return null;
        if (images.TryGetValue(name, out var cached)) return cached;
        string? path = Path.IsPathRooted(name) ? name : Assets.Find(Theme, name);
        Texture? image = null;
        if (path != null)
            image = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Svg(path) : Bitmap(path);

        images[name] = image;
        imageOrder.Enqueue(name);
        return image;
    }

    Texture? Svg(string path)
    {
        using var bitmap = MenuArt.Load(path, Text.Fonts);
        if (bitmap == null) return null;
        bool overlay = Path.GetFileName(path) is "sing_bg_top.svg" or "sing_bg_bottom.svg" or "songs_bg.svg" or "instrumentmenu_bg.svg";
        return Texture.FromBitmap(Renderer, bitmap, overlay);
    }

    Texture? Bitmap(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec == null) return null;

        // Ask the decoder to subsample large covers before allocating the raster.
        var info = codec.Info;
        float scale = Math.Min(1, Math.Min(1920f / info.Width, 1200f / info.Height));
        var size = codec.GetScaledDimensions(scale);
        using var image = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height,
            SKColorType.Bgra8888, SKAlphaType.Unpremul));
        if (image == null) return null;
        if (size.Width <= 1920 && size.Height <= 1200) return Texture.FromBitmap(Renderer, image);

        var target = new SKSizeI(Math.Max(1, (int)(info.Width * scale)), Math.Max(1, (int)(info.Height * scale)));
        using var resized = image.Resize(target, new SKSamplingOptions(SKFilterMode.Linear));
        return resized == null ? null : Texture.FromBitmap(Renderer, resized);
    }

    public void Dispose()
    {
        Text.Dispose();
        ClearImages();
        SDL_DestroyRenderer(Renderer);
        SDL_DestroyWindow(window);
    }
}
