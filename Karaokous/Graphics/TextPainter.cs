using SkiaSharp;

namespace Karaokous;

/// <summary>Holds the rendered pixels of a text run for reuse by the stage.</summary>
internal union GlyphImage(StageImage, SKImage);

/// <summary>A drawable text run with layout metrics separate from its padded bitmap.</summary>
/// <param name="Image">Raster or stage image owned by this glyph.</param>
/// <param name="Advance">Horizontal layout advance.</param>
/// <param name="Height">Height before transparent padding.</param>
/// <param name="Padding">Transparent margin on each side.</param>
/// <param name="InkBounds">Bounds of visible letters relative to the center.</param>
/// <param name="Pixels">Number of raster pixels charged to the cache.</param>
internal sealed record Glyph(GlyphImage Image, double Advance, double Height, double Padding, SKRect InkBounds,
    int Pixels) : IDisposable
{
    public double Width => Advance + 2 * Padding;

    GRContext? owner;
    SKImage? texture;

    /// <summary>Uploads the syllable ahead of its first draw, retaining the raster for screenshots.</summary>
    public void Prepare(GRContext context)
    {
        if (owner != context && Image is SKImage image)
        {
            texture?.Dispose();
            texture = image.ToTextureImage(context, mipmapped: true, budgeted: true);
            owner = context;
        }
    }

    /// <summary>Only the context that uploaded a texture can draw it.</summary>
    public SKImage? Texture(GRContext? context) => context == owner ? texture : null;

    public void Dispose()
    {
        texture?.Dispose();

        if (Image is SKImage lyric)
            lyric.Dispose();
        if (Image is StageImage label)
            label.Dispose();
    }
}

/// <summary>Caches shaped runs and places them at fractional stage coordinates.</summary>
/// <param name="canvas">Stage canvas used to draw the performance.</param>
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

    /// <summary>Prepares at most one missing syllable. Returns true if it used this frame's budget.</summary>
    /// <param name="notes">Syllables to prepare in display order.</param>
    /// <param name="style">Default text style.</param>
    /// <param name="inks">Optional per-syllable styles in the same order as the notes.</param>
    /// <returns>True if a new glyph was prepared, false when all were cached.</returns>
    public bool PrepareLyric(Syllable[] notes, Style style, LyricStyles.Ink[]? inks = null)
    {
        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            var normal = inks?[i].Normal ?? style;
            bool italic = inks?[i].Italic ?? note.Italic;
            if (string.IsNullOrWhiteSpace(note.Text) || cache.ContainsKey((note.Text, normal, true, italic)))
                continue;

            var glyph = Raster(note.Text, normal, lyric: true, italic);

            if (canvas.Context is { } context)
                glyph.Prepare(context);

            return true;
        }

        return false;
    }

    /// <summary>
    /// Caches each combination of text, style, lyric mode and slant on first use.
    /// </summary>
    /// <param name="text">Text to shape and render.</param>
    /// <param name="style">Theme font, fill and outline.</param>
    /// <param name="lyric">Whether the run uses lyric rendering and fractional positioning.</param>
    /// <param name="italic">Whether to slant upright glyphs while preserving their advances.</param>
    /// <returns>Cached glyph owned by the painter.</returns>
    public Glyph Raster(string text, Style style, bool lyric, bool italic = false)
    {
        var key = (text, style, lyric, italic);

        if (cache.TryGetValue(key, out var glyph))
            return glyph;

        var pixels = type.Render(text, style, lyric, italic);
        using var bitmap = pixels.Bitmap;
        GlyphImage image = lyric ? SKImage.FromBitmap(bitmap) : new StageImage(bitmap);
        glyph = new Glyph(image, pixels.Advance, pixels.Height, pixels.Padding, pixels.InkBounds, bitmap.Width * bitmap.Height);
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
            canvas.Draw(glyph.Texture(canvas.Context) ?? lyric, bounds, alpha);
        }
    }

    public void Dispose()
    {
        foreach (var item in cache.Values)
            item.Dispose();

        type.Dispose();
    }
}
