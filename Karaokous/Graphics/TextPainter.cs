using SkiaSharp;

namespace Karaokous;

/// <summary>Holds the rendered pixels of a text run for reuse by the stage.</summary>
internal union GlyphImage(StageImage, SKImage);

/// <summary>A drawable text run with layout metrics separate from its padded bitmap.</summary>
internal sealed record Glyph(GlyphImage Image, double Advance, double Height, double Padding, int Pixels) : IDisposable
{
    public double Width => Advance + 2 * Padding;

    public void Dispose()
    {
        if (Image is SKImage lyric)
            lyric.Dispose();
        if (Image is StageImage label)
            label.Dispose();
    }
}

/// <summary>Caches shaped runs and places them at fractional stage coordinates.</summary>
internal sealed class TextPainter(Canvas canvas) : IDisposable
{
    const int CachePixelBudget = 12_000_000;
    readonly Typography type = new(canvas.Theme);
    readonly Dictionary<(string Text, Style Style, bool Lyric, bool Italic), Glyph> cache = [];
    readonly Queue<(string Text, Style Style, bool Lyric, bool Italic)> order = [];
    long cachedPixels;

    public ThemeFonts Fonts => type.Fonts;

    public Style StyleFor(string name) => type.StyleFor(name);
    public (double X, double Width)[] Measure(Syllable[] notes, Style style) => type.Measure(notes, style);

    /// <summary>
    /// Returns the cached rendering for this text, style and lyric mode or draws it on first use.
    /// </summary>
    public Glyph Raster(string text, Style style, bool lyric, bool italic = false)
    {
        var key = (text, style, lyric, italic);

        if (cache.TryGetValue(key, out var glyph))
            return glyph;

        var pixels = type.Render(text, style, lyric, italic);
        using var bitmap = pixels.Bitmap;
        GlyphImage image = lyric ? SKImage.FromBitmap(bitmap) : new StageImage(bitmap);
        glyph = new Glyph(image, pixels.Advance, pixels.Height, pixels.Padding, bitmap.Width * bitmap.Height);
        cache.Add(key, glyph);
        order.Enqueue(key);
        cachedPixels += glyph.Pixels;

        return glyph;
    }

    /// <summary>Retires old text images at a frame boundary to bound memory while browsing.</summary>
    public void TrimCache()
    {
        while (cachedPixels > CachePixelBudget && cache.Count > 1)
        {
            var oldest = order.Dequeue();
            var glyph = cache[oldest];
            cachedPixels -= glyph.Pixels;
            cache.Remove(oldest);
            glyph.Dispose();
        }
    }

    /// <summary>
    /// Fits a styled label within its available width and draws it at the requested anchor.
    /// </summary>
    /// <param name="name">Theme text style to resolve.</param>
    /// <param name="text">Label contents.</param>
    /// <param name="x">Horizontal anchor in theme coordinates.</param>
    /// <param name="y">Vertical anchor in theme coordinates.</param>
    /// <param name="maxWidth">Maximum line width before the label is scaled down.</param>
    /// <param name="scale">Initial size multiplier.</param>
    /// <param name="opacity">Opacity from zero to one.</param>
    /// <param name="center">Whether to center the text around the horizontal anchor.</param>
    /// <returns>Scaled text advance in theme units, excluding transparent padding.</returns>
    public double Label(string name, string text, double x, double y, double maxWidth = 1280,
        double scale = 1, double opacity = 1, bool center = false)
    {
        if (text.Length == 0)
            return 0;

        var glyph = Raster(text, StyleFor(name), false);
        scale = Math.Min(scale, maxWidth / glyph.Advance);
        Draw(glyph, center ? x : x + glyph.Advance * scale / 2, y, scale, opacity);

        return glyph.Advance * scale;
    }

    /// <summary>
    /// Positions a rendered glyph using its advance and padding, retaining fractional coordinates
    /// during growth.
    /// </summary>
    public void Draw(Glyph glyph, double x, double y, double scale = 1, double alpha = 1)
    {
        double w = glyph.Width * scale, h = (glyph.Height + glyph.Padding * 2) * scale;

        if (glyph.Image is StageImage label)
            canvas.Draw(label, x - w / 2, y - h / 2, w, h, alpha);
        else if (glyph.Image is SKImage lyric)
        {
            double ratio = canvas.Scale;
            var bounds = SKRect.Create((float)((x - w / 2) * ratio), (float)((y - h / 2) * ratio),
                (float)(w * ratio), (float)(h * ratio));
            canvas.Draw(lyric, bounds, alpha);
        }
    }

    public void Dispose()
    {
        foreach (var item in cache.Values)
            item.Dispose();

        type.Dispose();
    }
}
