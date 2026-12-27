using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;
using Topten.RichTextKit;
using FontStyle = Topten.RichTextKit.Style;

namespace Karaokous;

internal sealed record Glyph(Texture Image, double Advance, double Height, double Padding)
{
    public double Width => Advance + 2 * Padding;
}

// Shape the whole phrase with HarfBuzz for kerning and writing direction.
// The individual syllables are rasterized separately so zooming one doesn't
// move its neighbors. All native objects stay on the display thread.
internal sealed class TextPainter(Canvas canvas) : IDisposable
{
    // Supersample text so the outlines stay smooth while syllables zoom.
    // Divide by Quality when returning dimensions in canvas units.
    const int Quality = 3;
    const int CachePixelBudget = 12_000_000;
    const int MaxGlyphPixels = 16_000_000;
    const int MaxTextureWidth = 16_384;

    internal ThemeFonts Fonts { get; } = new(canvas.Theme);
    readonly Dictionary<string, Style> styles = [];
    readonly Dictionary<(string, Style, bool), Glyph> cache = [];
    readonly Queue<(string, Style, bool)> order = [];
    long cachedPixels;

    public Style StyleFor(string name)
    {
        if (styles.TryGetValue(name, out var style)) return style;

        string path = Assets.Find(canvas.Theme, name + ".svg")!;
        style = Style.Load(path);

        // Performous blends in linear light. SDL blends in display space,
        // which otherwise makes the translucent, unselected rows too faint.
        if (name is ("mainmenu_option" or "mainmenu_option_selected") && style.Fill.A is > 0 and < 255)
        {
            double alpha = style.Fill.A / 255d;
            int opacity = (int)Math.Round(255 * Math.Sqrt(alpha));
            style = style with { Fill = Color.FromArgb(opacity, style.Fill) };
        }

        styles[name] = style;
        return style;
    }

    TextBlock Layout(string text, Style style, bool lyric)
    {
        var font = new FontStyle
        {
            FontFamily = style.Family,
            FontSize = style.Size * Quality,
            FontWeight = style.Weight,
            FontItalic = style.Slant != 0
        };
        var layout = new TextBlock { FontMapper = Fonts };
        if (lyric && text.Contains(' '))
        {
            // The theme adds a fifth of an em to each lyric space.
            var space = font.Modify(letterSpacing: font.FontSize / 5);
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != ' ') continue;
                if (i > start) layout.AddText(text[start..i], font);
                layout.AddText(" ", space);
                start = i + 1;
            }
            if (start < text.Length) layout.AddText(text[start..], font);
        }
        else layout.AddText(text, font);
        Fonts.Shape(layout, style.Weight);
        return layout;
    }

    public (double X, double Width)[] Measure(Syllable[] notes, Style style)
    {
        var joined = Layout(string.Concat(notes.Select(n => n.Text)), style, true);
        var result = new (double, double)[notes.Length];
        // RichTextKit indexes Unicode code points. A UTF-16 string index
        // would shift every syllable after a character with a surrogate pair.
        int offset = 0;
        for (int i = 0; i < notes.Length; i++)
        {
            var word = notes[i].Text;
            var piece = Layout(word, style, true);
            double width = Math.Round(piece.MeasuredWidth) / Quality;

            int index = joined.FindFontRunForCodePointIndex(offset);
            double x = 0;
            if (index >= 0)
            {
                var run = joined.FontRuns[index];
                x = run.GetXCoordOfCodePointIndex(offset) / Quality;
                // RTL runs return the start of the syllable at its right edge.
                if (run.Direction == TextDirection.RTL) x -= width;
            }
            result[i] = (x, width + style.Border);
            offset += word.EnumerateRunes().Count();
        }
        return result;
    }

    // Work with shaped glyph outlines so that the outer stroke, fill and
    // fine inner stroke match the order used by the original lyric themes.
    static SKPath Outline(TextBlock layout, out int height)
    {
        // The text box uses rounded ascenders and descenders without line gap.
        var runs = layout.FontRuns.Where(r => r.Style.LetterSpacing == 0).ToArray();
        int above = (int)Math.Ceiling(runs.Max(r => (float?)-r.Ascent) ?? 0);
        height = above + (int)Math.Ceiling(runs.Max(r => (float?)r.Descent) ?? 0);
        using var builder = new SKPathBuilder();
        foreach (var run in runs)
        {
            if (run.Glyphs.Length == 0) continue;
            using var font = new SKFont(run.Typeface, run.Style.FontSize)
            {
                Embolden = run.Style.FontWeight >= 700 && !run.Typeface.IsBold
            };
            var glyphs = MemoryMarshal.AsBytes(run.Glyphs.AsSpan());
            using var path = font.GetTextPath(glyphs, SKTextEncoding.GlyphId, run.GlyphPositions.AsSpan());

            float offset = font.Embolden ? run.Style.FontSize / 48 : 0;
            builder.AddPath(path, offset, above - run.Line.BaseLine - offset);
        }
        return builder.Detach();
    }

    public Glyph Raster(string text, Style style, bool lyric)
    {
        var key = (text, style, lyric);
        if (cache.TryGetValue(key, out var glyph)) return glyph;

        glyph = RenderGlyph(Layout(text, style, lyric), style);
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

    Glyph RenderGlyph(TextBlock layout, Style style)
    {
        using var outlinePath = Outline(layout, out int height);

        // Bold outlines can overlap. Simplify the finished path so its even-odd
        // fill rule survives and letters like P and e retain their counters.
        using var merged = style.Weight >= 700 ? outlinePath.Simplify() : null;
        var path = merged ?? outlinePath;
        double width = Math.Round(layout.MeasuredWidth);
        float stroke = (float)style.Border * Quality;

        // The text advance excludes overhanging ink (for example an italic
        // capital). Pad both sides equally to keep the visual center fixed.
        var ink = path.Bounds;
        double overhang = Math.Max(0, Math.Max(-ink.Left, ink.Right - width));
        int padding = 2 + (int)Math.Ceiling(stroke * 1.5) + (int)Math.Ceiling(overhang);
        int bitmapWidth = (int)Math.Ceiling(width + stroke) + 2 * padding;
        int bitmapHeight = (int)Math.Ceiling(height + stroke) + 2 * padding;

        if (bitmapWidth <= 0 || bitmapHeight <= 0 || bitmapWidth > MaxTextureWidth ||
            (long)bitmapWidth * bitmapHeight > MaxGlyphPixels)
            throw new InvalidDataException("Text too large");

        using var bitmap = new SKBitmap(bitmapWidth, bitmapHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = new SKCanvas(bitmap);
        PaintOutline(surface, path, layout, style, stroke, padding);

        var texture = Texture.FromBitmap(canvas.Renderer, bitmap);
        return new Glyph(texture, (width + stroke) / Quality, (height + stroke) / Quality, (double)padding / Quality);
    }

    static void PaintOutline(SKCanvas surface, SKPath path, TextBlock layout, Style style, float stroke, int padding)
    {
        using var paint = new SKPaint { IsAntialias = true };
        surface.Clear(SKColors.Transparent);
        surface.Translate(padding + stroke / 2, padding + stroke / 2);

        void DrawPath(Color color, float line = 0)
        {
            paint.Color = new SKColor(color.R, color.G, color.B, color.A);
            paint.Style = line == 0 ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
            paint.StrokeWidth = line;
            surface.DrawPath(path, paint);
        }

        bool outline = stroke > 0 && style.Stroke.A != 0;
        if (outline) DrawPath(style.Stroke, stroke);
        DrawPath(style.Fill);
        if (outline)
        {
            paint.StrokeJoin = SKStrokeJoin.Round;
            DrawPath(style.Stroke, InnerStrokeWidth(layout, style, stroke));
        }
    }

    static float InnerStrokeWidth(TextBlock layout, Style style, float stroke)
    {
        // Cap the inner stroke to leave the fill visible in dense CJK glyphs.
        // Skia's synthetic bold also needs a slightly thinner inner line.
        float fraction = Math.Clamp(.075f * style.Size / 40, .03125f, .075f);
        float width = Math.Min(stroke, style.Size * Quality * fraction);
        bool syntheticBold = style.Weight >= 700 &&
            layout.FontRuns.Any(run => run.Style.LetterSpacing == 0 && !run.Typeface.IsBold);

        return syntheticBold ? width * .89f : width;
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
        Fonts.Dispose();
    }
}
