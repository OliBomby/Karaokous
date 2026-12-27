using SkiaSharp;

namespace Karaokous;

// Screen coordinates are measured in units of 1/1366 of the window width.
// Vertical margins follow the actual window aspect just like the SVG themes.
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, ThemeSprite?> images = [];
    readonly Queue<string> imageOrder = [];

    readonly SKPaint fadingShadow = ThemeBlend.FadingShadow();
    readonly SKPaint paint = new();
    SKCanvas target = null!;

    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }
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

    StageScene? scene;

    public StageScene CreateScene(Action draw)
    {
        StopDrawing();
        return scene = new StageScene(this, draw);
    }

    public void StopDrawing()
    {
        scene?.Close();
        scene = null;
    }

    public bool NeedsAnotherFrame { get; private set; }
    public void RequestAnimationFrame() => NeedsAnotherFrame = true;

    // Avalonia owns the target. It is valid only for this paint pass.
    public void Begin(SKCanvas surface, int width, int height)
    {
        target = surface;
        PixelWidth = width;
        PixelHeight = height;
        Scale = width / (double)Width;
        Height = height / Scale;
        NeedsAnotherFrame = false;
        Text.TrimCache();
        target.DrawColor(SKColors.Black);
    }

    public void End()
    {
        target = null!;
        // Never retire a texture until every draw in this frame has finished.
        while (imageOrder.Count > 24)
            if (images.Remove(imageOrder.Dequeue(), out var old)) old?.Dispose();
    }

    public void ClearImages()
    {
        StopDrawing();
        foreach (var image in images.Values) image?.Dispose();
        images.Clear();
        imageOrder.Clear();
    }

    // Theme sprites use whole pixels. Lyric growth and the progress
    // indicator keep their subpixel positions all the way to Skia.
    int Pixel(double value) => (int)(float)(value * Scale);

    public void Dim(byte alpha)
    {
        target.DrawColor(SKColors.Black.WithAlpha(alpha));
    }

    public void Draw(ThemeSprite? image, double x, double y, double w, double h, double opacity = 1)
    {
        int width = Pixel(w), height = Pixel(h);
        if (image == null || opacity <= 0 || width <= 0 || height <= 0) return;
        byte alpha = (byte)(255 * Math.Min(opacity, 1));
        target.DrawImage(image.AtSize(width, height, alpha), Pixel(x), Pixel(y), SKSamplingOptions.Default, alpha == 255 ? null : fadingShadow);
    }

    public void Draw(SKImage image, SKRect bounds, double alpha, SKBlendMode blend = SKBlendMode.SrcOver)
    {
        paint.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1)));
        paint.BlendMode = blend;
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        target.DrawImage(image, bounds, sampling, paint);
    }

    public void DrawProgress(SKImage image, SKRect bounds, double alpha, SKBlendMode blend, float clipLeft)
    {
        target.Save();
        target.ClipRect(new SKRect(clipLeft, 0, PixelWidth, PixelHeight));
        Draw(image, bounds, alpha, blend);
        target.Restore();
    }

    public void Background(ThemeSprite? image, bool crop = true, double opacity = 1)
    {
        if (image == null) return;
        double width = crop ? Math.Max(Width, Height * image.Aspect) : Math.Min(Width, Height * image.Aspect);
        double height = width / image.Aspect;
        Draw(image, (Width - width) / 2, (Height - height) / 2, width, height, opacity);
    }

    public void Background(Texture image, bool crop = true)
    {
        double width = crop ? Math.Max(Width, Height * image.Aspect) : Math.Min(Width, Height * image.Aspect);
        double height = width / image.Aspect;
        var bounds = SKRect.Create(Pixel((Width - width) / 2), Pixel((Height - height) / 2), Pixel(width), Pixel(height));
        target.DrawImage(image.Image, bounds, new SKSamplingOptions(SKFilterMode.Linear));
    }

    public ThemeSprite? Image(string? name)
    {
        if (name == null) return null;
        if (images.TryGetValue(name, out var cached)) return cached;
        string? path = Path.IsPathRooted(name) ? name : Assets.Find(Theme, name);
        ThemeSprite? image = null;
        if (path != null)
            image = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Svg(path) : Bitmap(path);

        images[name] = image;
        imageOrder.Enqueue(name);
        return image;
    }

    ThemeSprite? Svg(string path)
    {
        using var bitmap = MenuArt.Load(path, Text.Fonts);
        if (bitmap == null) return null;
        bool overlay = Path.GetFileName(path) is "sing_bg_top.svg" or "sing_bg_bottom.svg" or "songs_bg.svg" or "instrumentmenu_bg.svg";
        return new ThemeSprite(bitmap, overlay);
    }

    ThemeSprite? Bitmap(string path)
    {
        using var bitmap = CoverArt.Load(path);
        return bitmap == null ? null : new ThemeSprite(bitmap);
    }

    public void Dispose()
    {
        ClearImages();
        Text.Dispose();
        fadingShadow.Dispose();
        paint.Dispose();
    }
}
