using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using HarfBuzzSharp;
using SkiaSharp;
using Topten.RichTextKit;
using FontStyle = Topten.RichTextKit.Style;

namespace Karaokous;

/// <summary>Shapes and outlines text for both the Avalonia menus and Skia stage.</summary>
/// <param name="theme">Theme name used to resolve fonts and other assets.</param>
internal sealed class Typography(string theme) : IDisposable
{
    /// <summary>Rendered text pixels and their layout metrics before positioning on a screen.</summary>
    /// <param name="Bitmap">Padded pixels owned by the caller.</param>
    /// <param name="Advance">Text advance including the stroke.</param>
    /// <param name="Height">Line height including the stroke.</param>
    /// <param name="Padding">Transparent margin on either side.</param>
    /// <param name="InkBounds">Visible ink relative to the center in theme units.</param>
    internal readonly record struct Raster(SKBitmap Bitmap, double Advance, double Height, double Padding, SKRect InkBounds);

    const int Quality = 3;
    const int MaxGlyphPixels = 16_000_000;
    const int MaxTextureWidth = 16_384;

    internal ThemeFonts Fonts { get; } = new(theme);

    readonly Dictionary<string, Style> styles = [];

    /// <summary>Caches the text style parsed from a named theme asset.</summary>
    /// <param name="name">SVG asset name without the extension.</param>
    /// <returns>Resolved style including menu opacity adjustments.</returns>
    public Style StyleFor(string name)
    {
        if (styles.TryGetValue(name, out var style))
            return style;

        string path = Assets.Find(theme, name + ".svg")!;
        style = Style.Load(path);

        // Performous blends in linear light. Blending in display space
        // otherwise makes the translucent, unselected rows too faint.
        if (name is ("mainmenu_option" or "mainmenu_option_selected") && style.Fill.A is > 0 and < 255)
        {
            double alpha = style.Fill.A / 255d;
            int opacity = (int)Math.Round(255 * Math.Sqrt(alpha));
            style = style with { Fill = Color.FromArgb(opacity, style.Fill) };
        }

        // The carousel and the jukebox use the same title face.
        if (name == "songs_song")
            style = style with { CacheGlyphs = true };

        styles[name] = style;

        return style;
    }

    /// <summary>Builds a shaped text layout using the active theme and fallback fonts.</summary>
    /// <param name="text">Text to shape.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="lyric">Whether to apply lyric-specific spacing.</param>
    /// <param name="maxWidth">Optional wrap width in raster units.</param>
    /// <returns>Shaped text and its font runs.</returns>
    TextBlock Layout(string text, Style style, bool lyric, float? maxWidth = null)
    {
        var font = new FontStyle
        {
            FontFamily = style.Family,
            FontSize = style.Size * Quality,
            FontWeight = style.Weight,
            FontItalic = style.Slant != 0
        };

        var layout = new TextBlock { FontMapper = Fonts, MaxWidth = maxWidth };

        // Leave room for one outline edge between letters. Keep the original
        // theme spacing when its centered outline is drawn over the fill.
        if (lyric && (style.CustomFont || style.OutsideOutline) && style.Stroke.A != 0)
            font.LetterSpacing = (float)style.StrokeWidth * Quality / 2;

        if (lyric && !style.CustomFont && text.Contains(' '))
        {
            // Only the theme font gets an extra fifth of an em per lyric space.
            var space = font.Modify(letterSpacing: font.FontSize / 5);
            int start = 0;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != ' ')
                    continue;
                if (i > start)
                    AddSpacedText(layout, text[start..i], font);

                layout.AddText(" ", space);
                start = i + 1;
            }

            if (start < text.Length)
                AddSpacedText(layout, text[start..], font);
        }
        else
            AddSpacedText(layout, text, font);

        Fonts.Shape(layout, style.Weight);

        return layout;
    }

    /// <summary>Preserves joined scripts when adding letter spacing to mixed text.</summary>
    /// <param name="layout">Block receiving the text runs.</param>
    /// <param name="text">Text to split at changes in script direction.</param>
    /// <param name="font">Font and requested letter spacing.</param>
    static void AddSpacedText(TextBlock layout, string text, FontStyle font)
    {
        if (font.LetterSpacing == 0 || Ascii.IsValid(text))
        {
            layout.AddText(text, font);
            return;
        }

        var joined = font.Modify(letterSpacing: 0);
        int start = 0, offset = 0;
        IStyle current = font;
        foreach (var rune in text.EnumerateRunes())
        {
            int index = offset;
            offset += rune.Utf16SequenceLength;
            var script = rune.IsAscii ? Script.Common : UnicodeFunctions.Default.GetScript(rune.Value);
            if (script.Equals(Script.Inherited))
                continue;

            bool keepJoined = script.HorizontalDirection == Direction.RightToLeft || script.Equals(Script.Mongolian);
            var next = keepJoined ? joined : font;
            if (current == next)
                continue;
            if (index > start)
                layout.AddText(text[start..index], current);
            start = index;
            current = next;
        }
        layout.AddText(text[start..], current);
    }

    /// <summary>Removes trailing cluster spacing while retaining a real word gap.</summary>
    /// <param name="layout">Shaped text block.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <returns>Horizontal advance in raster units.</returns>
    static float Advance(TextBlock layout, Style style)
    {
        if (layout.FontRuns.Count == 0 || IsThemeSpace(layout.FontRuns[^1], style))
            return layout.MeasuredWidth;
        return Math.Max(0, layout.MeasuredWidth - layout.FontRuns[^1].Style.LetterSpacing);
    }

    /// <summary>Identifies widened spaces inserted for the theme font.</summary>
    /// <param name="run">Shaped font run.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <returns>True for a run consisting entirely of widened theme spaces.</returns>
    static bool IsThemeSpace(FontRun run, Style style) => !style.CustomFont &&
        run.Style.LetterSpacing > 0 && !run.CodePoints.AsSpan().ContainsAnyExcept((int)' ');

    /// <summary>Excludes synthetic space metrics from the vertical ink bounds.</summary>
    /// <param name="layout">Shaped text block.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <returns>Runs that determine ascent and descent.</returns>
    static IEnumerable<FontRun> InkRuns(TextBlock layout, Style style) =>
        style.CustomFont ? layout.FontRuns : layout.FontRuns.Where(run => !IsThemeSpace(run, style));

    /// <summary>Measure a menu label without rasterizing it or applying the texture size limit.</summary>
    /// <param name="text">Menu label to shape.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <returns>Width including the stroke in theme units.</returns>
    public double LabelWidth(string text, Style style) =>
        Math.Round(Advance(Layout(text, style, lyric: false), style)) / Quality + style.StrokeWidth;

    /// <summary>Break at shaped word boundaries before allocating any label bitmaps.</summary>
    /// <param name="text">Menu label to wrap.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="width">Available width in theme units.</param>
    /// <returns>Lines in reading order, retaining the original text if it fits.</returns>
    public string[] WrapLabel(string text, Style style, double width)
    {
        float available = (float)Math.Min(width * Quality, MaxTextureWidth * .9);
        var layout = Layout(text, style, lyric: false, available);
        if (layout.LineCount <= 1)
            return [text];

        // RichTextKit counts code points, whereas string ranges use UTF-16 offsets.
        return layout.Lines.Select(line =>
        {
            int start = layout.CodePointToCharacterIndex(line.Start);
            int end = layout.CodePointToCharacterIndex(line.End);
            return text[start..end].Trim();
        }).ToArray();
    }

    /// <summary>
    /// Measures syllable positions in the complete phrase to preserve shaping across note
    /// boundaries.
    /// </summary>
    /// <param name="notes">Ordered syllables from a single lyric row.</param>
    /// <param name="style">Current or preview text style for the entire row.</param>
    /// <returns>One horizontal offset and width per syllable, in input order.</returns>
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
            double width = Math.Round(Advance(piece, style)) / Quality;

            int index = joined.FindFontRunForCodePointIndex(offset);
            double x = 0;

            if (index >= 0)
            {
                var run = joined.FontRuns[index];
                x = run.GetXCoordOfCodePointIndex(offset) / Quality;

                // RTL runs return the start of the syllable at its right edge.
                if (run.Direction == TextDirection.RTL)
                    x -= width;
            }

            result[i] = (x, width + style.StrokeWidth);
            offset += word.EnumerateRunes().Count();
        }

        return result;
    }

    /// <summary>Applies synthetic bold and italic when the selected face needs them.</summary>
    /// <param name="run">Run supplying the typeface and size.</param>
    /// <param name="italic">Whether to slant otherwise upright glyphs.</param>
    /// <returns>Font owned by the caller.</returns>
    static SKFont RunFont(FontRun run, bool italic) => new(run.Typeface, run.Style.FontSize)
    {
        // A selective bold cue must still stand out in an already bold theme.
        Embolden = run.Style.FontWeight >= 900 || run.Style.FontWeight >= 700 && !run.Typeface.IsBold,
        SkewX = italic && !run.Typeface.IsItalic ? -.22f : 0
    };

    /// <summary>Builds a reusable positioned glyph sequence for browser titles.</summary>
    /// <remarks>
    /// Browser titles change with every arrow press. Let Skia cache individual
    /// glyphs instead of merging hundreds of bold outlines into one complex path.
    /// </remarks>
    /// <param name="runs">Shaped runs with visible ink.</param>
    /// <param name="above">Distance from the top to the baseline in raster units.</param>
    /// <param name="ink">Receives the union of visible glyph bounds.</param>
    /// <returns>Text blob owned by the caller, or null if empty.</returns>
    static SKTextBlob? TitleGlyphs(FontRun[] runs, int above, out SKRect ink)
    {
        ink = SKRect.Empty;
        using var builder = new SKTextBlobBuilder();
        foreach (var run in runs)
        {
            if (run.Glyphs.Length == 0)
                continue;

            using var font = RunFont(run, false);
            font.Subpixel = true;
            font.Hinting = SKFontHinting.None;
            var buffer = builder.AllocatePositionedRun(font, run.Glyphs.Length);
            buffer.SetGlyphs(run.Glyphs.AsSpan());
            var positions = buffer.Positions;
            float offset = font.Embolden ? run.Style.FontSize / 48 : 0;
            var shift = new SKPoint(offset, above - run.Line.BaseLine - offset);

            // The blob's default bounds cover the largest glyph in the font.
            // Use the actual ink so long credits don't fill the bitmap cache with padding.
            var bounds = new SKRect[positions.Length];
            font.GetGlyphWidths(buffer.Glyphs, Span<float>.Empty, bounds);
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = run.GlyphPositions[i] + shift;
                bounds[i].Offset(positions[i]);
                ink.Union(bounds[i]);
            }
        }
        return builder.Build();
    }

    /// <summary>Adds the outlines of shaped glyphs while preserving their advances.</summary>
    /// <param name="builder">Path receiving the outlines.</param>
    /// <param name="runs">Shaped runs with visible ink.</param>
    /// <param name="above">Distance from the top to the baseline in raster units.</param>
    /// <param name="italic">Whether to slant otherwise upright glyphs.</param>
    static void AddRuns(SKPathBuilder builder, IEnumerable<FontRun> runs, int above, bool italic)
    {
        foreach (var run in runs)
        {
            if (run.Glyphs.Length == 0)
                continue;

            using var font = RunFont(run, italic);
            var glyphs = MemoryMarshal.AsBytes(run.Glyphs.AsSpan());
            using var path = font.GetTextPath(glyphs, SKTextEncoding.GlyphId, run.GlyphPositions.AsSpan());

            float offset = font.Embolden ? run.Style.FontSize / 48 : 0;

            // Slant about the middle of the letters while keeping the original
            // advances, even for theme fonts without an italic face.
            float shift = font.SkewX * font.Size / 3;
            builder.AddPath(path, offset + shift, above - run.Line.BaseLine - offset);
        }
    }

    /// <summary>Combines the text, optional singer mark and underline into one path.</summary>
    /// <param name="runs">Shaped runs with visible ink.</param>
    /// <param name="above">Distance from the top to the baseline in raster units.</param>
    /// <param name="italic">Whether to slant otherwise upright glyphs.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="width">Advance to span with an underline.</param>
    /// <param name="symbol">Optional shaped mark before a singer name.</param>
    /// <returns>Path owned by the caller.</returns>
    static SKPath Outline(FontRun[] runs, int above, bool italic, Style style, float width, TextBlock? symbol)
    {
        using var builder = new SKPathBuilder();
        AddRuns(builder, runs, above, italic);

        // Center the singer's mark on the name before adding the selection underline.
        if (symbol != null)
        {
            using var name = builder.Detach();
            AddRuns(builder, symbol.FontRuns, above, italic);
            using var mark = builder.Detach();
            builder.AddPath(mark, 0, name.Bounds.MidY - mark.Bounds.MidY);
            builder.AddPath(name, symbol.MeasuredWidth, 0);
        }

        if (style.Underline)
        {
            float em = style.Size * Quality;
            builder.AddRect(SKRect.Create(0, above + em * .07f, width, em * .055f));
        }

        return builder.Detach();
    }

    /// <summary>Produces a padded bitmap while keeping the unpadded advance for layout.</summary>
    /// <param name="text">Text to shape as one run.</param>
    /// <param name="style">Font and outline settings parsed from the theme.</param>
    /// <param name="lyric">Whether to use the lyric rendering rules for this run.</param>
    /// <param name="italic">Whether to italicize upright glyphs without changing the layout.</param>
    /// <param name="symbol">Optional symbol to align with a name in the part picker.</param>
    /// <returns>Padded raster and unscaled layout metrics owned by the caller.</returns>
    public Raster Render(string text, Style style, bool lyric, bool italic = false, string? symbol = null)
    {
        var layout = Layout(text, style, lyric);
        // Single-line surfaces such as the queue and stage also show song metadata.
        // Keep both ends of exceptionally long labels and leave room for stroke and padding.
        if (!lyric && layout.MeasuredWidth > MaxTextureWidth * .9)
        {
            var lines = WrapLabel(text, style, MaxTextureWidth * .4 / Quality);
            layout = Layout($"{lines[0]} ... {lines[^1]}", style, lyric: false);
        }

        // Round ascenders and descenders separately, without the line gap.
        var runs = InkRuns(layout, style).ToArray();
        int above = (int)Math.Ceiling(runs.Max(r => (float?)-r.Ascent) ?? 0);
        int height = above + (int)Math.Ceiling(runs.Max(r => (float?)r.Descent) ?? 0);

        var prefix = symbol == null ? null : Layout(symbol + " ", style, lyric: false);
        float advance = Advance(layout, style) + (prefix?.MeasuredWidth ?? 0);
        var ink = SKRect.Empty;
        using var glyphs = style.CacheGlyphs && !lyric && prefix == null ? TitleGlyphs(runs, above, out ink) : null;
        using var outlinePath = glyphs == null ? Outline(runs, above, italic, style, advance, prefix) : null;

        // Bold outlines can overlap. Simplify the finished path so its even-odd
        // fill rule survives and letters like P and e retain their counters.
        using var merged = style.Weight >= 700 ? outlinePath?.Simplify() : null;
        var path = merged ?? outlinePath;
        double width = Math.Round(advance);
        float stroke = (float)style.StrokeWidth * Quality;

        // The text advance excludes overhanging ink (for example an italic
        // capital). Pad both sides equally to keep the visual center fixed.
        if (path != null)
            ink = path.Bounds;
        double overhang = Math.Max(0, Math.Max(-ink.Left, ink.Right - width));
        int padding = 2 + (int)Math.Ceiling(stroke * 1.5) + (int)Math.Ceiling(overhang);
        int bitmapWidth = (int)Math.Ceiling(width + stroke) + 2 * padding;
        int bitmapHeight = (int)Math.Ceiling(height + stroke) + 2 * padding;

        if (bitmapWidth <= 0 || bitmapHeight <= 0)
            throw new InvalidDataException("Text too large");

        // A line-timed cue can be one very wide run. Keep its shaping, timing and
        // layout metrics intact and lower the raster resolution before allocating.
        double resolution = 1;
        long pixels = (long)bitmapWidth * bitmapHeight;
        if (bitmapWidth > MaxTextureWidth || pixels > MaxGlyphPixels)
        {
            if (!lyric)
                throw new InvalidDataException("Text too large");
            resolution = Math.Min((double)MaxTextureWidth / bitmapWidth, Math.Sqrt((double)MaxGlyphPixels / pixels));
            bitmapWidth = Math.Max(1, (int)(bitmapWidth * resolution));
            bitmapHeight = Math.Max(1, (int)(bitmapHeight * resolution));
        }

        var bitmap = new SKBitmap(bitmapWidth, bitmapHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = new SKCanvas(bitmap);
        surface.Scale((float)resolution);
        Paint(surface, path, glyphs, layout, style, stroke, padding);

        // Draw positions a run by its center. Padding and stroke extend equally on both sides.
        ink.Offset(-(float)width / 2, -height / 2f);
        var bounds = new SKRect(ink.Left / Quality, ink.Top / Quality, ink.Right / Quality, ink.Bottom / Quality);
        return new Raster(bitmap, (width + stroke) / Quality, (height + stroke) / Quality, (double)padding / Quality, bounds);
    }

    /// <summary>Paints stroke and fill while preserving the transparent counters inside letters.</summary>
    /// <param name="surface">Destination for the rendered text.</param>
    /// <param name="path">Letter outlines when drawing a path.</param>
    /// <param name="glyphs">Cached glyph positions when drawing a text blob.</param>
    /// <param name="layout">Shaped text block.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="stroke">Requested stroke width in raster units.</param>
    /// <param name="padding">Transparent margin in raster pixels.</param>
    static void Paint(SKCanvas surface, SKPath? path, SKTextBlob? glyphs, TextBlock layout,
        Style style, float stroke, int padding)
    {
        using var paint = new SKPaint { IsAntialias = true };

        surface.Clear(SKColors.Transparent);
        surface.Translate(padding + stroke / 2, padding + stroke / 2);

        bool outline = stroke > 0 && style.Stroke.A != 0;

        if (outline)
        {
            if (style.OutsideOutline)
                paint.StrokeJoin = SKStrokeJoin.Round;
            DrawLayer(surface, path, glyphs, paint, style.Stroke, stroke);
        }

        DrawLayer(surface, path, glyphs, paint, style.Fill);

        // Only the original centered outline paints back over the letter.
        if (outline && !style.OutsideOutline)
        {
            paint.StrokeJoin = SKStrokeJoin.Round;
            DrawLayer(surface, path, glyphs, paint, style.Stroke, InnerStrokeWidth(layout, style, stroke));
        }
    }

    /// <summary>Paints one fill or stroke using the available glyph representation.</summary>
    /// <param name="surface">Destination for the rendered text.</param>
    /// <param name="path">Letter outlines when drawing a path.</param>
    /// <param name="glyphs">Cached glyph positions when drawing a text blob.</param>
    /// <param name="paint">Reusable paint for this raster.</param>
    /// <param name="color">Layer color including opacity.</param>
    /// <param name="line">Stroke width, or zero for a fill.</param>
    static void DrawLayer(SKCanvas surface, SKPath? path, SKTextBlob? glyphs, SKPaint paint, Color color, float line = 0)
    {
        paint.Color = new SKColor(color.R, color.G, color.B, color.A);
        paint.Style = line == 0 ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
        paint.StrokeWidth = line;
        if (glyphs != null)
            surface.DrawText(glyphs, 0, 0, paint);
        else
            surface.DrawPath(path!, paint);
    }

    /// <summary>Limits the inner stroke to keep small counters and thin glyphs readable.</summary>
    /// <param name="layout">Shaped text block.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="stroke">Requested stroke width in raster units.</param>
    /// <returns>Adjusted stroke width in raster units.</returns>
    static float InnerStrokeWidth(TextBlock layout, Style style, float stroke)
    {
        // Cap the inner stroke to leave the fill visible in dense CJK glyphs.
        // Skia's synthetic bold also needs a slightly thinner inner line.
        float fraction = Math.Clamp(.075f * style.Size / 40, .03125f, .075f);
        float width = Math.Min(stroke, style.Size * Quality * fraction);
        bool syntheticBold = style.Weight >= 700 && InkRuns(layout, style).Any(run => !run.Typeface.IsBold);

        return syntheticBold ? width * .89f : width;
    }

    public void Dispose() => Fonts.Dispose();
}
