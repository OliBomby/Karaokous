namespace Karaokous;

internal sealed record Glyph(Texture Image, double Advance, double Height, double Padding)
{
    public double Width => Advance + 2 * Padding;
}

// The playback renderer holds a bounded cache of SDL textures.
internal sealed class TextPainter(Canvas canvas) : IDisposable
{
    const int CachePixelBudget = 12_000_000;
    readonly Typography type = new(canvas.Theme);
    readonly Dictionary<(string, Style, bool), Glyph> cache = [];
    readonly Queue<(string, Style, bool)> order = [];
    long cachedPixels;

    public ThemeFonts Fonts => type.Fonts;
    public Style StyleFor(string name) => type.StyleFor(name);
    public (double X, double Width)[] Measure(Syllable[] notes, Style style) => type.Measure(notes, style);

    public Glyph Raster(string text, Style style, bool lyric)
    {
        var key = (text, style, lyric);
        if (cache.TryGetValue(key, out var glyph)) return glyph;

        var pixels = type.Render(text, style, lyric);
        using var bitmap = pixels.Bitmap;
        var texture = Texture.FromBitmap(canvas.Renderer, bitmap);
        glyph = new Glyph(texture, pixels.Advance, pixels.Height, pixels.Padding);
        cache.Add(key, glyph);
        order.Enqueue(key);
        cachedPixels += glyph.Image.Width * glyph.Image.Height;
        TrimCache();
        return glyph;
    }

    void TrimCache()
    {
        // Keep the newest texture alive even if it alone exceeds the budget.
        while (cachedPixels > CachePixelBudget && cache.Count > 1)
        {
            var oldest = order.Dequeue();
            var texture = cache[oldest].Image;
            cachedPixels -= texture.Width * texture.Height;
            cache.Remove(oldest);
            texture.Dispose();
        }
    }

    public double Label(string name, string text, double x, double y, double maxWidth = 1280,
        double scale = 1, double opacity = 1, bool center = false)
    {
        if (text.Length == 0) return 0;
        var glyph = Raster(text, StyleFor(name), false);
        scale = Math.Min(scale, maxWidth / glyph.Advance);
        Draw(glyph, center ? x : x + glyph.Advance * scale / 2, y, scale, opacity);
        return glyph.Advance * scale;
    }

    public void Draw(Glyph glyph, double x, double y, double scale = 1, double alpha = 1)
    {
        double w = glyph.Width * scale, h = (glyph.Height + glyph.Padding * 2) * scale;
        canvas.Draw(glyph.Image, x - w / 2, y - h / 2, w, h, alpha);
    }

    public void Dispose()
    {
        foreach (var item in cache.Values) item.Image.Dispose();
        type.Dispose();
    }
}
