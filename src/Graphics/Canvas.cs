using SkiaSharp;

namespace Karaokous;

// Screen coordinates are measured in units of 1/1366 of the window width.
// Vertical margins follow the actual window aspect just like the SVG themes.
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, Texture?> images = [];
    readonly Queue<string> imageOrder = [];
    readonly WebserverNotice notice = new();
    MenuBackground? menu;

    public FrameBuffer Frame { get; } = new();
    public nint Renderer => Frame.Renderer;
    public double Scale { get; private set; }
    public double Height { get; private set; }
    public const int Width = 1366;
    public string Theme { get; }
    public TextPainter Text { get; }

    public Canvas(Settings settings)
    {
        Theme = settings.Theme;
        Text = new(this);
    }

    public void Resize(int width, int height)
    {
        Frame.Resize(width, height);
        Scale = width / (double)Width;
        Height = height / Scale;
    }

    public void Begin()
    {
        if (Frame.Width == 0) Resize(Width, 768);
        SDL_SetRenderDrawColor(Renderer, 0, 0, 0, 255);
        SDL_RenderClear(Renderer);
    }

    public void End()
    {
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
        using var buffer = new SKBitmap(Frame.Width, Frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        Frame.CopyTo(buffer.GetPixels(), buffer.RowBytes);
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

    public void DrawGuestNotice(GuestAddress? address, bool showCode) => notice.Draw(this, address, showCode);

    public void DrawLogo()
    {
        const double height = 136.6;
        var logo = Image("logo.svg");
        if (logo != null) Draw(logo, 68.3, 13.66, logo.Aspect * height, height);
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
        notice.Dispose();
        Text.Dispose();
        ClearImages();
        Frame.Dispose();
    }
}
