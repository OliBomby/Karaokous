using SkiaSharp;
using Topten.RichTextKit;

namespace Karaokous;

/// <summary>
/// Owns the current theme's typefaces and resolves fallback fonts for missing characters.
/// </summary>
/// <param name="theme">Theme name used to resolve fonts and other assets.</param>
internal sealed class ThemeFonts(string theme) : FontMapper, ICharacterMatcher, IDisposable
{
    readonly SKTypeface[] faces = Load(Assets.Files(theme, "fonts"));
    readonly SKTypeface[] fallback = Load(Assets.Files(theme, "fallback"));

    int requestedWeight;

    /// <summary>Distinct theme, fallback and installed font families available in settings.</summary>
    public IEnumerable<string> Families => faces.Concat(fallback).Select(f => f.FamilyName)
        .Concat(SKFontManager.Default.FontFamilies).Distinct(StringComparer.OrdinalIgnoreCase).Order();

    static SKTypeface[] Load(IEnumerable<string> paths) =>
        paths.Select(path => SKTypeface.FromFile(path)).OfType<SKTypeface>().ToArray();

    /// <summary>Resolves a requested family and style against the theme and installed fallbacks.</summary>
    public SKTypeface? FromFamilyName(string family, SKFontStyleWeight weight,
        SKFontStyleWidth width, SKFontStyleSlant slant)
    {
        foreach (var name in family.Split(','))
        {
            var match = faces.Concat(fallback)
                .Where(f => f.FamilyName.Equals(name.Trim(' ', '\'', '"'), StringComparison.OrdinalIgnoreCase))
                .MinBy(f => (f.IsItalic != (slant != SKFontStyleSlant.Upright), Math.Abs(f.FontWeight - (int)weight)));

            if (match != null)
                return match;
        }

        return null;
    }

    /// <summary>Prefers a bundled face before looking up installed fonts and fallbacks.</summary>
    /// <param name="style">Requested family, weight, width and slant.</param>
    /// <param name="ignoreFontVariants">Variant handling passed to the default mapper as a last resort.</param>
    /// <returns>Typeface to use for shaping.</returns>
    public override SKTypeface TypefaceFromStyle(IStyle style, bool ignoreFontVariants)
    {
        var slant = style.FontItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        if (FromFamilyName(style.FontFamily, (SKFontStyleWeight)style.FontWeight, style.FontWidth, slant) is { } themeFace)
            return themeFace;

        using var fontStyle = new SKFontStyle(style.FontWeight, (int)style.FontWidth, slant);
        return SKFontManager.Default.MatchFamily(style.FontFamily, fontStyle)
            ?? FromFamilyName("DejaVu Sans", (SKFontStyleWeight)style.FontWeight, style.FontWidth, slant)
            ?? fallback.FirstOrDefault() ?? base.TypefaceFromStyle(style, ignoreFontVariants);
    }

    /// <summary>Checks whether a typeface contains the requested character.</summary>
    static bool Supports(SKTypeface face, int code)
    {
        using var font = new SKFont(face);
        return font.ContainsGlyph(code);
    }

    /// <summary>
    /// Selects a typeface capable of rendering a character absent from the primary font.
    /// </summary>
    public SKTypeface? MatchCharacter(string family, int weight, int width, SKFontStyleSlant slant, string[] languages, int code) =>
        fallback.Where(f => Supports(f, code)).MinBy(f => Math.Abs(f.FontWeight - requestedWeight))
        ?? SKFontManager.Default.MatchCharacter(family, requestedWeight, width, slant, languages, code)
        ?? faces.FirstOrDefault(f => Supports(f, code));

    /// <summary>Shapes a run with the chosen face and fallback rules.</summary>
    public void Shape(TextBlock text, int weight)
    {
        // RichTextKit's fallback hook is global. Scope it to the synchronous
        // layout call on the drawing thread, even if a custom font fails.
        requestedWeight = weight;

        var previous = FontFallback.CharacterMatcher;
        FontFallback.CharacterMatcher = this;

        try
        {
            text.Layout();
        }
        finally
        {
            FontFallback.CharacterMatcher = previous;
        }
    }

    public void Dispose()
    {
        foreach (var face in faces.Concat(fallback))
            face.Dispose();
    }
}
