using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;
using Topten.RichTextKit;
using FontStyle = Topten.RichTextKit.Style;

namespace Karaokous;

// The stage and AXAML controls share the same font lookup, shaping and
// outline work. Each consumer owns the returned pixels and its own cache.
internal sealed class Typography(string theme) : IDisposable
{
    internal readonly record struct Raster(SKBitmap Bitmap, double Advance, double Height, double Padding);

    const int Quality = 3;
    const int MaxGlyphPixels = 16_000_000;
    const int MaxTextureWidth = 16_384;

    internal ThemeFonts Fonts { get; } = new(theme);
    readonly Dictionary<string, Style> styles = [];

    public Style StyleFor(string name)
    {
        if (styles.TryGetValue(name, out var style)) return style;

        string path = Assets.Find(theme, name + ".svg")!;
        style = Style.Load(path);

        // Performous blends in linear light. Blending in display space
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

    public Raster Render(string text, Style style, bool lyric)
    {
        var layout = Layout(text, style, lyric);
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

        var bitmap = new SKBitmap(bitmapWidth, bitmapHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = new SKCanvas(bitmap);
        PaintOutline(surface, path, layout, style, stroke, padding);

        return new Raster(bitmap, (width + stroke) / Quality, (height + stroke) / Quality, (double)padding / Quality);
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

    public void Dispose() => Fonts.Dispose();
}
