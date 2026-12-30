using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Maps a 1366-unit theme canvas onto the current Skia surface and owns the stage image
/// cache.
/// </summary>
internal sealed class Canvas : IDisposable
{
    readonly Dictionary<string, StageImage?> images = [];
    readonly Queue<string> imageOrder = [];

    SKPaint? fadingShadow;
    readonly SKPaint paint = new();
    SKCanvas target = null!;

    StageScene? currentScene;

    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }
    public double Scale { get; private set; }
    public double Height { get; private set; }

    public const int Width = 1366;

    public string Theme { get; }
    public TextPainter Text { get; }

    /// <summary>Creates the text and image caches for the selected theme.</summary>
    public Canvas(Settings settings)
    {
        Theme = settings.Theme;
        Text = new(this);
    }

    /// <summary>
    /// Keeps queued frames drawable when only the overlays on a live stage change.
    /// A different owner or a standalone draw retires the previous scene.
    /// </summary>
    public StageScene CreateScene(Action draw, object? owner = null)
    {
        if (owner != null && currentScene is { } active && ReferenceEquals(active.Owner, owner))
        {
            active.Update(draw);
            return active;
        }

        StopDrawing();
        return currentScene = new StageScene(this, draw, owner);
    }

    /// <summary>Waits for any paint in progress before allowing its resources to be replaced.</summary>
    public void StopDrawing()
    {
        currentScene?.Close();
        currentScene = null;
    }

    /// <summary>Whether the current draw asked Avalonia for a follow-up frame.</summary>
    public bool NeedsAnotherFrame { get; private set; }

    /// <summary>
    /// Requests a compositor callback after this paint, for instance while waiting for video.
    /// </summary>
    public void RequestAnimationFrame() => NeedsAnotherFrame = true;

    /// <summary>Borrowed GPU context for this paint, or null on a software canvas.</summary>
    public GRContext? Context { get; private set; }

    /// <summary>
    /// Borrows the target for a single frame and derives the logical height from the viewport
    /// aspect.
    /// </summary>
    /// <param name="surface">Borrowed canvas, valid until the matching End call.</param>
    /// <param name="width">Physical viewport width in pixels.</param>
    /// <param name="height">Physical viewport height in pixels.</param>
    public void Begin(SKCanvas surface, int width, int height)
    {
        target = surface;
        Context = surface.Context as GRContext;
        PixelWidth = width;
        PixelHeight = height;
        Scale = width / (double)Width;
        Height = height / Scale;
        NeedsAnotherFrame = false;
        Text.TrimCache();
        target.DrawColor(SKColors.Black);
    }

    /// <summary>
    /// Releases the target and evicts old images only after all draws for this frame have
    /// finished.
    /// </summary>
    public void End()
    {
        target = null!;
        Context = null;

        // Never retire a texture until every draw in this frame has finished.
        while (imageOrder.Count > 24)
            if (images.Remove(imageOrder.Dequeue(), out var old))
                old?.Dispose();
    }

    /// <summary>Releases cached pictures when changing themes or closing the canvas.</summary>
    public void ClearImages()
    {
        StopDrawing();

        foreach (var image in images.Values)
            image?.Dispose();

        images.Clear();
        imageOrder.Clear();
    }

    // Theme sprites use whole pixels. Lyric growth and the progress
    // indicator keep their subpixel positions all the way to Skia.
    int Pixel(double value) => (int)(float)(value * Scale);

    /// <summary>Paints the highlighted fraction over an already drawn glyph.</summary>
    public void Wipe(Glyph glyph, double x, double y, double scale, double opacity, double progress)
    {
        float right = (float)((x + (progress - .5) * glyph.Width * scale) * Scale);
        using var restore = new SKAutoCanvasRestore(target);
        target.ClipRect(new SKRect(0, 0, right, PixelHeight));
        Text.Draw(glyph, x, y, scale, opacity);
    }

    public void Golden(Glyph glyph, double x, double y, double scale, double opacity, double progress, bool sparkle)
    {
        using var gold = new SKPaint { Color = SKColors.Gold.WithAlpha((byte)(210 * opacity)), IsAntialias = true };
        float size = (float)(scale * Scale);
        float cx = (float)(x * Scale), cy = (float)(y * Scale);
        if (!sparkle)
        {
            using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(.1f, 6 * size));
            gold.MaskFilter = blur;
            target.DrawOval(cx, cy, (float)glyph.Advance / 2 * size, (float)glyph.Height / 2 * size, gold);
            return;
        }

        for (int i = 0; i < 5; i++)
        {
            float dx = (float)((i / 4d - .5) * glyph.Advance) * size;
            float dy = (float)((i % 2 == 0 ? -.45 : .45) * glyph.Height) * size;
            float radius = (float)(3 + 3 * Math.Cos((progress * 2 + i * .33) * Math.Tau)) * size;
            target.DrawOval(cx + dx, cy + dy, radius / 4, radius, gold);
            target.DrawOval(cx + dx, cy + dy, radius, radius / 4, gold);
        }
    }

    /// <summary>Draws a translucent black overlay over the entire viewport.</summary>
    public void Dim(byte alpha)
    {
        target.DrawColor(SKColors.Black.WithAlpha(alpha), SKBlendMode.SrcOver);
    }

    /// <summary>Moves the lyric shadow with its row and fades it at draw time on the GPU.</summary>
    /// <param name="mask">Reusable shadow image for this singer.</param>
    /// <param name="x">Left edge in theme coordinates.</param>
    /// <param name="y">Top edge in theme coordinates.</param>
    /// <param name="w">Width in theme units.</param>
    /// <param name="h">Height in theme units.</param>
    /// <param name="opacity">Shadow opacity from zero to one.</param>
    public void DrawShadow(StageImage mask, double x, double y, double w, double h, double opacity)
    {
        // Software canvases can reuse a pre-scaled sprite. On the GPU, keep
        // the small mask at its native size even while the preview fades.
        if (Context == null)
        {
            Draw(mask, x, y, w, h, opacity);
            return;
        }

        var image = mask.AtSize(mask.Width, mask.Height, 255);
        var bounds = SKRect.Create((float)(x * Scale), (float)(y * Scale), (float)(w * Scale), (float)(h * Scale));

        Draw(image, bounds, opacity);
    }

    /// <summary>
    /// Places a theme sprite at logical coordinates, cropping large panoramas to the viewport.
    /// </summary>
    /// <param name="image">Optional sprite. Missing artwork leaves the current frame unchanged.</param>
    /// <param name="x">Left edge in theme coordinates.</param>
    /// <param name="y">Top edge in theme coordinates.</param>
    /// <param name="w">Target width in theme units.</param>
    /// <param name="h">Target height in theme units.</param>
    /// <param name="opacity">Fraction of the image to blend, from zero to one.</param>
    public void Draw(StageImage? image, double x, double y, double w, double h, double opacity = 1)
    {
        int width = Pixel(w), height = Pixel(h);

        if (image == null || opacity <= 0 || width <= 0 || height <= 0)
            return;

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

    /// <summary>
    /// Blends a Skia image into fractional device-pixel bounds without rounding its position.
    /// </summary>
    /// <param name="image">Borrowed image for this draw.</param>
    /// <param name="bounds">Destination rectangle in device pixels, including fractional offsets.</param>
    /// <param name="alpha">Opacity from zero to one.</param>
    /// <param name="blend">How source pixels combine with the existing scene.</param>
    public void Draw(SKImage image, SKRect bounds, double alpha, SKBlendMode blend = SKBlendMode.SrcOver)
    {
        paint.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1)));
        paint.BlendMode = blend;

        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        target.DrawImage(image, bounds, sampling, paint);
    }

    /// <summary>Fades the movie and its bars together over the still until the scope ends.</summary>
    public SKAutoCanvasRestore? VideoLayer(double opacity)
    {
        if (opacity >= 1)
            return null;

        var restore = new SKAutoCanvasRestore(target, false);
        paint.Color = SKColors.White.WithAlpha((byte)(255 * opacity));
        paint.BlendMode = SKBlendMode.SrcOver;
        target.SaveLayer(paint);
        target.DrawColor(SKColors.Black);
        return restore;
    }

    /// <summary>Fits a live frame and fills any bars with its optional blurred thumbnail.</summary>
    /// <param name="frame">Current decoded picture at its original resolution.</param>
    /// <param name="blur">Optional thumbnail stretched to the frame's aspect ratio behind the video.</param>
    public void Video(StageImage frame, StageImage? blur)
    {
        // Keep both textures at source resolution. Resizing them on the CPU
        // would stall lyric animation every time the decoder advances.
        var image = frame.AtSize(frame.Width, frame.Height, 255);
        var viewport = SKRect.Create(PixelWidth, PixelHeight);
        var size = new SKSize(frame.Width, frame.Height);
        var bounds = viewport.AspectFit(size);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);

        if (blur != null)
        {
            using var restore = new SKAutoCanvasRestore(target, true);

            if (image.AlphaType == SKAlphaType.Opaque)
                target.ClipRect(bounds, SKClipOperation.Difference);

            var thumbnail = blur.AtSize(blur.Width, blur.Height, 255);

            target.DrawImage(thumbnail, viewport.AspectFill(size), sampling);
        }

        target.DrawImage(image, bounds, sampling);
    }

    /// <summary>
    /// Centers a backdrop, either cropping it to fill the window or fitting it inside the
    /// viewport.
    /// </summary>
    /// <param name="image">Still image to place behind the lyrics.</param>
    /// <param name="crop">Whether to fill the viewport by clipping excess pixels.</param>
    /// <param name="displayAspect">Original video aspect ratio when drawing a downsampled blur.</param>
    public void Background(StageImage? image, bool crop = true, double? displayAspect = null)
    {
        if (image == null)
            return;

        // A blurred thumbnail fills the window using the original video's aspect.
        double aspect = displayAspect ?? image.Aspect;
        double width = crop ? Math.Max(Width, Height * aspect) : Math.Min(Width, Height * aspect);
        double height = width / aspect;

        Draw(image, (Width - width) / 2, (Height - height) / 2, width, height);
    }

    /// <summary>
    /// Draws a still at two sizes without replacing its cached image twice per frame.
    /// </summary>
    /// <param name="still">Picture used for both the cropped backdrop and the fitted foreground.</param>
    /// <param name="darken">Whether to dim the backdrop before drawing the foreground.</param>
    public void LetterboxStill(StageImage still, bool darken)
    {
        var original = still.AtSize(still.Width, still.Height, 255);
        var viewport = SKRect.Create(PixelWidth, PixelHeight);
        var size = new SKSize(still.Width, still.Height);

        Draw(original, viewport.AspectFill(size), 1);

        if (darken)
            Dim(135);

        Draw(original, viewport.AspectFit(size), 1);
    }

    /// <summary>
    /// Locates and caches a picture by theme name or local path. Missing artwork yields null.
    /// </summary>
    public StageImage? Image(string? name)
    {
        if (name == null)
            return null;
        if (images.TryGetValue(name, out var cached))
            return cached;

        string? path = Path.IsPathRooted(name) ? name : Assets.Find(Theme, name);
        StageImage? image = null;

        if (path != null)
            image = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Svg(path) : Bitmap(path);

        images[name] = image;
        imageOrder.Enqueue(name);

        return image;
    }

    /// <summary>Renders a vector theme asset using the current font set.</summary>
    StageImage? Svg(string path)
    {
        using var bitmap = SvgArt.Render(path, Text.Fonts);

        if (bitmap == null)
            return null;

        bool overlay = Path.GetFileName(path) is "songs_bg.svg" or "instrumentmenu_bg.svg";

        return new StageImage(bitmap, overlay);
    }

    /// <summary>Loads a local bitmap for drawing on the stage.</summary>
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
