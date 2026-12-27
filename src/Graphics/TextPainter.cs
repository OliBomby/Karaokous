using SkiaSharp;

namespace Karaokous;

internal union GlyphImage(Texture, SKImage);

internal sealed record Glyph(GlyphImage Image, double Advance, double Height, double Padding, int Pixels) : IDisposable
{
    public double Width => Advance + 2 * Padding;

    public void Dispose()
    {
        if (Image is SKImage lyric) lyric.Dispose();
        if (Image is Texture label) label.Dispose();
    }
}

// One pixel budget covers both animated lyrics and static stage labels.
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
        GlyphImage image = lyric ? SKImage.FromBitmap(bitmap) : Texture.FromBitmap(canvas.Renderer, bitmap);
        glyph = new Glyph(image, pixels.Advance, pixels.Height, pixels.Padding, bitmap.Width * bitmap.Height);
        cache.Add(key, glyph);
        order.Enqueue(key);
        cachedPixels += glyph.Pixels;
        return glyph;
    }

    // The previous frame may still reference its glyphs until the next Begin.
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
        if (glyph.Image is Texture label)
            canvas.Draw(label, x - w / 2, y - h / 2, w, h, alpha);
        else if (glyph.Image is SKImage lyric)
        {
            double ratio = canvas.Scale;
            var bounds = SKRect.Create((float)((x - w / 2) * ratio), (float)((y - h / 2) * ratio),
                (float)(w * ratio), (float)(h * ratio));
            canvas.Frame.AddOverlay(lyric, bounds, alpha);
        }
    }

    public void Dispose()
    {
        foreach (var item in cache.Values) item.Dispose();
        type.Dispose();
    }
}
