using static Karaoke.Native;

namespace Karaoke;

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

    public void Upload(nint pixels) => SDL_UpdateTexture(Handle, 0, pixels, Width * 4);
    public void Dispose() => SDL_DestroyTexture(Handle);
}

internal sealed class Surface(int width, int height) : IDisposable
{
    public nint Image { get; } = cairo_image_surface_create(0, width, height);
    nint context;
    public nint Context => context != 0 ? context : context = cairo_create(Image);

    public unsafe Texture Upload(nint renderer, bool overlay = false)
    {
        cairo_surface_flush(Image);
        var data = (byte*)cairo_image_surface_get_data(Image);
        if (data == null) throw new IOException("Unable to allocate image");
        // Cairo stores premultiplied BGRA. SDL's standard blend expects straight alpha.
        for (int i = 0; i < width * height * 4; i += 4)
        {
            int alpha = data[i + 3];
            if (alpha is 0 or 255) continue;
            // Black overlays in the SVGs were authored for linear-light blending.
            if (overlay) data[i + 3] = (byte)(255 * (1 - Math.Sqrt(1 - alpha / 255d)));
            for (int j = i; j < i + 3; j++) data[j] = (byte)Math.Min(255, data[j] * 255 / alpha);
        }
        var texture = new Texture(renderer, width, height);
        texture.Upload((nint)data);
        return texture;
    }

    public void Dispose()
    {
        if (context != 0) cairo_destroy(context);
        cairo_surface_destroy(Image);
    }
}

// Screen coordinates are measured in units of 1/1366 of the window width.
// Vertical margins follow the actual window aspect just like the SVG themes.
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, Texture?> images = [];
    readonly Queue<string> imageOrder = [];
    readonly nint window;
    public nint Renderer { get; }
    public double Scale { get; private set; }
    public double Height { get; private set; }
    public const int Width = 1366;
    public string Theme { get; }
    public TextPainter Text { get; }

    public Canvas(Settings settings)
    {
        Theme = settings.Theme;
        foreach (var file in Assets.Files(Theme, "fonts")) FcConfigAppFontAddFile(0, file);
        int display = Math.Clamp(settings.Monitor, 0, Math.Max(0, SDL_GetNumVideoDisplays() - 1));
        var center = SDL_WINDOWPOS_CENTERED | display;
        window = SDL_CreateWindow("Karaoke", center, center, Width, 768,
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

    public void Begin()
    {
        SDL_GetRendererOutputSize(Renderer, out int w, out int h);
        Scale = Math.Max(1, w) / (double)Width;
        Height = h / Scale;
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
        foreach (var image in images.Values) image?.Dispose();
        images.Clear();
        imageOrder.Clear();
    }

    public void Screenshot(string path)
    {
        SDL_GetRendererOutputSize(Renderer, out int w, out int h);
        using var buffer = new Surface(w, h);
        cairo_surface_flush(buffer.Image);
        var rect = new SDL_Rect { w = w, h = h };
        if (SDL_RenderReadPixels(Renderer, ref rect, SDL_PIXELFORMAT_ARGB8888,
                cairo_image_surface_get_data(buffer.Image), w * 4) < 0) throw new IOException(SDL_GetError());
        cairo_surface_mark_dirty(buffer.Image);
        if (cairo_surface_write_to_png(buffer.Image, path) != 0) throw new IOException(path);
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
        var icon = new SDL_Rect { w = strip.Width / 8, h = strip.Height };
        for (int i = 0; i < Math.Min(voices, 2); i++)
        {
            var dest = Bounds(1175 - 37 * i, 27, 123, 123);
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
        var doc = rsvg_handle_new_from_file(path, 0);
        if (doc == 0) return null;
        try
        {
            if (rsvg_handle_get_intrinsic_size_in_pixels(doc, out var w, out var h) == 0 || w <= 0 || h <= 0) return null;
            var scale = Math.Min(1.5, 2560 / Math.Max(w, h));
            int width = Math.Max(1, (int)Math.Round(w * scale)), height = Math.Max(1, (int)Math.Round(h * scale));
            using var raster = new Surface(width, height);
            rsvg_handle_render_document(doc, raster.Context, new Viewport { Width = width, Height = height }, 0);
            var overlay = Path.GetFileName(path) is "sing_bg_top.svg" or "sing_bg_bottom.svg" or "songs_bg.svg";
            return raster.Upload(Renderer, overlay);
        }
        finally { g_object_unref(doc); }
    }

    unsafe Texture? Bitmap(string path)
    {
        if (gdk_pixbuf_get_file_info(path, out int width, out int height) == 0) return null;
        var image = gdk_pixbuf_new_from_file_at_scale(path, Math.Min(width, 1920), Math.Min(height, 1200), 1, 0);
        if (image == 0) return null;
        try
        {
            int w = gdk_pixbuf_get_width(image), h = gdk_pixbuf_get_height(image);
            int stride = gdk_pixbuf_get_rowstride(image), channels = gdk_pixbuf_get_n_channels(image);
            var src = (byte*)gdk_pixbuf_get_pixels(image);
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var p = src + y * stride + x * channels;
                    var i = (y * w + x) * 4;
                    pixels[i] = p[2];
                    pixels[i + 1] = p[1];
                    pixels[i + 2] = p[0];
                    pixels[i + 3] = channels == 4 ? p[3] : (byte)255;
                }
            var texture = new Texture(Renderer, w, h);
            texture.Update(pixels);
            return texture;
        }
        finally { g_object_unref(image); }
    }

    public void Dispose()
    {
        Text.Dispose();
        ClearImages();
        SDL_DestroyRenderer(Renderer);
        SDL_DestroyWindow(window);
    }
}
