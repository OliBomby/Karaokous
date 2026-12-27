using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using static Karaoke.Native;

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

        return new Style(css.GetValueOrDefault("font-family", "FreeSans").Trim('\'', '"'),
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

// Pango shapes the joined phrase to preserve kerning and writing direction.
// The individual syllables are rasterized separately so zooming one doesn't
// move its neighbors. All native objects stay on the display thread.
internal sealed class TextPainter(Canvas canvas) : IDisposable
{
    const int Quality = 3;
    readonly Surface measuring = new(1, 1);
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

    nint Layout(string text, Style style, bool lyric)
    {
        var layout = pango_cairo_create_layout(measuring.Context);
        var font = pango_font_description_new();
        int size = style.Size * Quality * 1024;
        pango_font_description_set_family(font, style.Family);
        pango_font_description_set_absolute_size(font, size);
        pango_font_description_set_weight(font, style.Weight);
        pango_font_description_set_style(font, style.Slant);
        pango_layout_set_font_description(layout, font);
        pango_font_description_free(font);

        if (lyric && text.Contains(' '))
        {
            pango_layout_set_text(layout, " ", -1);
            pango_layout_get_pixel_extents(layout, out _, out var space);
            space.Width = space.Width * 1024 + size / 5;
            space.Height = 0;
            var attrs = pango_attr_list_new();
            var bytes = Encoding.UTF8.GetBytes(text);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != ' ') continue;
                var shape = pango_attr_shape_new(new Rect(), space);
                // PangoAttribute starts with a class pointer, then two UTF-8 byte offsets.
                Marshal.WriteInt32(shape, IntPtr.Size, i);
                Marshal.WriteInt32(shape, IntPtr.Size + 4, i + 1);
                pango_attr_list_insert(attrs, shape);
            }
            pango_layout_set_attributes(layout, attrs);
            pango_attr_list_unref(attrs);
        }
        pango_layout_set_text(layout, text, -1);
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
            pango_layout_get_pixel_extents(piece, out _, out var logical);
            g_object_unref(piece);
            pango_layout_index_to_pos(joined, offset, out var pos);
            var x = pos.X / (1024d * Quality);
            double width = logical.Width / (double)Quality;
            if (pos.Width < 0) x -= width;
            result[i] = (x, width + style.Border);
            offset += Encoding.UTF8.GetByteCount(word);
        }
        g_object_unref(joined);
        return result;
    }

    public Glyph Raster(string text, Style style, bool lyric)
    {
        var key = (text, style, lyric);
        if (cache.TryGetValue(key, out var glyph)) return glyph;

        var layout = Layout(text, style, lyric);
        try
        {
            pango_layout_get_pixel_extents(layout, out var ink, out var logical);
            double stroke = style.Border * Quality;
            int pad = 2 + (int)Math.Ceiling(stroke * 1.5) + Math.Max(0, Math.Max(-ink.X, ink.X + ink.Width - logical.Width));
            int w = logical.Width + (int)Math.Ceiling(stroke) + 2 * pad;
            int h = logical.Height + (int)Math.Ceiling(stroke) + 2 * pad;
            if (w <= 0 || h <= 0 || w > 16384 || (long)w * h > 16_000_000) throw new InvalidDataException("Text too large");

            using var surface = new Surface(w, h);
            var dc = surface.Context;
            void Paint(Color c) => cairo_set_source_rgba(dc, c.R / 255d, c.G / 255d, c.B / 255d, c.A / 255d);
            cairo_move_to(dc, pad + stroke / 2, pad + stroke / 2);
            pango_cairo_layout_path(dc, layout);
            if (stroke > 0 && style.Stroke.A != 0)
            {
                Paint(style.Stroke);
                cairo_set_line_width(dc, stroke);
                cairo_stroke_preserve(dc);
            }
            Paint(style.Fill);
            cairo_fill_preserve(dc);
            if (stroke > 0 && style.Stroke.A != 0)
            {
                Paint(style.Stroke);
                cairo_set_line_join(dc, 1);
                cairo_set_line_width(dc, Math.Min(stroke, style.Size * Quality * Math.Clamp(.075 * style.Size / 40, .03125, .075)));
                cairo_stroke_preserve(dc);
            }

            var texture = surface.Upload(canvas.Renderer);
            glyph = new(texture, (logical.Width + stroke) / Quality, (logical.Height + stroke) / Quality, (double)pad / Quality);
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
        finally { g_object_unref(layout); }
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
        measuring.Dispose();
    }
}
