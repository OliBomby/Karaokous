using System.Drawing;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using SkiaSharp;
using Topten.RichTextKit;
using FontStyle = Topten.RichTextKit.Style;

namespace Karaoke;

internal record Style(string Family, int Size, int Weight, int Slant, double Border, Color Fill, Color Stroke, string Anchor)
{
    internal static Style Load(string path)
    {
        var node = XDocument.Load(path).Descendants().First(n => n.Name.LocalName == "text" && n.Attribute("style") != null);
        var css = new Dictionary<string, string>();
        foreach (var item in node.Attribute("style")!.Value.Split(';'))
        {
            var pair = item.Split(':', 2);
            if (pair.Length == 2) css[pair[0].Trim()] = pair[1].Trim();
        }

        double Number(string key, string fallback) => Charts.Number(css.GetValueOrDefault(key, fallback).TrimEnd('p', 'x'));
        Color Paint(string key)
        {
            var value = css.GetValueOrDefault(key, "none");
            if (value == "none") return Color.Transparent;
            var color = value.StartsWith('#') ? ColorTranslator.FromHtml(value) : Color.FromName(value);
            return Color.FromArgb((int)(255 * Math.Clamp(Number(key + "-opacity", "1"), 0, 1)), color);
        }

        return new Style(css.GetValueOrDefault("font-family", "FreeSans"),
            Math.Clamp((int)Number("font-size", "16"), 1, 200),
            css.GetValueOrDefault("font-weight") switch { "bold" => 700, "bolder" => 800, _ => 400 },
            css.GetValueOrDefault("font-style") switch { "italic" => 2, "oblique" => 1, _ => 0 },
            Number("stroke-width", "0"), Paint("fill"), Paint("stroke"), css.GetValueOrDefault("text-anchor", "start"));
    }
}

internal sealed record Glyph(Texture Image, double Advance, double Height, double Padding)
{
    public double Width => Advance + 2 * Padding;
}

// Shape the whole phrase with HarfBuzz for kerning and writing direction.
// The individual syllables are rasterized separately so zooming one doesn't
// move its neighbors. All native objects stay on the display thread.
internal sealed class TextPainter(Canvas canvas) : IDisposable
{
    const int Quality = 3;
    internal ThemeFonts Fonts { get; } = new(canvas.Theme);
    readonly Dictionary<string, Style> styles = [];
    readonly Dictionary<(string, Style, bool), Glyph> cache = [];
    readonly Queue<(string, Style, bool)> order = [];
    long pixels;

    public Style StyleFor(string name)
    {
        if (!styles.TryGetValue(name, out var style))
            styles[name] = style = Style.Load(Assets.Find(canvas.Theme, name + ".svg")!);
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

        var layout = Layout(text, style, lyric);
        using var outlinePath = Outline(layout, out int height);

        // Bold outlines can overlap. Simplify the finished path so its even-odd
        // fill rule survives and letters like P and e retain their counters.
        using var merged = style.Weight >= 700 ? outlinePath.Simplify() : null;
        var path = merged ?? outlinePath;
        double width = Math.Round(layout.MeasuredWidth);
        float stroke = (float)style.Border * Quality;
        var ink = path.Bounds;
        double overhang = Math.Max(0, Math.Max(-ink.Left, ink.Right - width));
        int pad = 2 + (int)Math.Ceiling(stroke * 1.5) + (int)Math.Ceiling(overhang);
        int w = (int)Math.Ceiling(width + stroke) + 2 * pad;
        int h = (int)Math.Ceiling(height + stroke) + 2 * pad;
        if (w <= 0 || h <= 0 || w > 16384 || (long)w * h > 16_000_000) throw new InvalidDataException("Text too large");

        using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var dc = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        dc.Clear(SKColors.Transparent);
        dc.Translate(pad + stroke / 2, pad + stroke / 2);

        void DrawPath(Color color, float line = 0)
        {
            paint.Color = new SKColor(color.R, color.G, color.B, color.A);
            paint.Style = line == 0 ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
            paint.StrokeWidth = line;
            dc.DrawPath(path, paint);
        }

        bool outline = stroke > 0 && style.Stroke.A != 0;
        if (outline) DrawPath(style.Stroke, stroke);
        DrawPath(style.Fill);
        if (outline)
        {
            paint.StrokeJoin = SKStrokeJoin.Round;
            // Skia synthesizes a slightly lighter bold than the theme expects.
            // Keep the fill visible, especially inside dense CJK characters.
            float inner = Math.Min(stroke, style.Size * Quality * Math.Clamp(.075f * style.Size / 40, .03125f, .075f));
            if (style.Weight >= 700 && layout.FontRuns.Any(r => r.Style.LetterSpacing == 0 && !r.Typeface.IsBold)) inner *= .89f;
            DrawPath(style.Stroke, inner);
        }

        var texture = Texture.FromBitmap(canvas.Renderer, bitmap);
        glyph = new(texture, (width + stroke) / Quality, (height + stroke) / Quality, (double)pad / Quality);
        cache.Add(key, glyph);
        order.Enqueue(key);
        pixels += w * h;
        while (pixels > 12_000_000 && cache.Count > 1)
        {
            var old = order.Dequeue();
            var item = cache[old].Image;
            pixels -= item.Width * item.Height;
            cache.Remove(old);
            item.Dispose();
        }
        return glyph;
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
