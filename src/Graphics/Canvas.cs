using SkiaSharp;

namespace Karaokous;

// Screen coordinates are measured in units of 1/1366 of the window width.
// Vertical margins follow the actual window aspect just like the SVG themes.
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, StageImage?> images = [];
    readonly Queue<string> imageOrder = [];

    SKPaint? fadingShadow;
    readonly SKPaint paint = new();
    SKCanvas target = null!;
    StageScene? scene;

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

    public void Draw(StageImage? image, double x, double y, double w, double h, double opacity = 1)
    {
        int width = Pixel(w), height = Pixel(h);
        if (image == null || opacity <= 0 || width <= 0 || height <= 0) return;
        byte alpha = (byte)(255 * Math.Min(opacity, 1));
        var blend = alpha == 255 ? null : fadingShadow ??= ThemeBlend.FadingShadow();

        // A panoramic image may extend far beyond the viewport. In that
        // case let Skia clip the original instead of caching an enormous crop.
        if (width > 2 * PixelWidth || height > 2 * PixelHeight)
        {
            var original = image.AtSize(image.Width, image.Height, alpha);
            var bounds = SKRect.Create(Pixel(x), Pixel(y), width, height);
            target.DrawImage(original, bounds, new SKSamplingOptions(SKFilterMode.Linear), blend);
            return;
        }

        var sprite = image.AtSize(width, height, alpha);
        target.DrawImage(sprite, Pixel(x), Pixel(y), SKSamplingOptions.Default, blend);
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

    public void Background(StageImage? image, bool crop = true, double? displayAspect = null)
    {
        if (image == null) return;

        // A blurred thumbnail fills the window using the original video's aspect.
        double aspect = displayAspect ?? image.Aspect;
        double width = crop ? Math.Max(Width, Height * aspect) : Math.Min(Width, Height * aspect);
        double height = width / aspect;
        Draw(image, (Width - width) / 2, (Height - height) / 2, width, height);
    }

    public StageImage? Image(string? name)
    {
        if (name == null) return null;
        if (images.TryGetValue(name, out var cached)) return cached;
        string? path = Path.IsPathRooted(name) ? name : Assets.Find(Theme, name);
        StageImage? image = null;
        if (path != null)
            image = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Svg(path) : Bitmap(path);

        images[name] = image;
        imageOrder.Enqueue(name);
        return image;
    }

    StageImage? Svg(string path)
    {
        using var bitmap = MenuArt.Load(path, Text.Fonts);
        if (bitmap == null) return null;
        bool overlay = Path.GetFileName(path) is "sing_bg_top.svg" or "sing_bg_bottom.svg" or "songs_bg.svg" or "instrumentmenu_bg.svg";
        return new StageImage(bitmap, overlay);
    }

    StageImage? Bitmap(string path)
    {
        using var bitmap = CoverArt.Load(path);
        return bitmap == null ? null : new StageImage(bitmap);
    }

    public void Dispose()
    {
        ClearImages();
        Text.Dispose();
        fadingShadow?.Dispose();
        paint.Dispose();
    }
}
