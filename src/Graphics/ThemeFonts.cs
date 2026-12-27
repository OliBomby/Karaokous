using SkiaSharp;
using Topten.RichTextKit;

namespace Karaokous;

// Theme fonts stay private to this canvas. Resolve text and SVG font names
// identically, including quoted names and families with several faces.
internal sealed class ThemeFonts(string theme) : FontMapper, ICharacterMatcher, IDisposable
{
    readonly SKTypeface[] faces = Load(Assets.Files(theme, "fonts"));
    readonly SKTypeface[] fallback = Load(Assets.Files(theme, "fallback"));
    internal bool HasCustomFonts { get; } = Directory.Exists(Path.Combine(Storage.Home, "themes", theme, "fonts"));
    int requestedWeight;

    static SKTypeface[] Load(IEnumerable<string> paths) =>
        paths.Select(path => SKTypeface.FromFile(path)).OfType<SKTypeface>().ToArray();

    public SKTypeface? FromFamilyName(string family, SKFontStyleWeight weight,
        SKFontStyleWidth width, SKFontStyleSlant slant)
    {
        foreach (var name in family.Split(','))
        {
            var match = faces.Concat(fallback)
                .Where(f => f.FamilyName.Equals(name.Trim(' ', '\'', '"'), StringComparison.OrdinalIgnoreCase))
                .MinBy(f => (f.IsItalic != (slant != SKFontStyleSlant.Upright), Math.Abs(f.FontWeight - (int)weight)));
            if (match != null) return match;
        }
        return null;
    }

    public override SKTypeface TypefaceFromStyle(IStyle style, bool ignoreFontVariants)
    {
        var slant = style.FontItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        return FromFamilyName(style.FontFamily, (SKFontStyleWeight)style.FontWeight, style.FontWidth, slant)
            ?? SKFontManager.Default.MatchFamily(style.FontFamily)
            ?? FromFamilyName("DejaVu Sans", (SKFontStyleWeight)style.FontWeight, style.FontWidth, slant)
            ?? fallback.FirstOrDefault() ?? base.TypefaceFromStyle(style, ignoreFontVariants);
    }

    static bool Supports(SKTypeface face, int code)
    {
        using var font = new SKFont(face);
        return font.ContainsGlyph(code);
    }

    public SKTypeface? MatchCharacter(string family, int weight, int width, SKFontStyleSlant slant, string[] languages, int code) =>
        fallback.Where(f => Supports(f, code)).MinBy(f => Math.Abs(f.FontWeight - requestedWeight))
        ?? SKFontManager.Default.MatchCharacter(family, requestedWeight, width, slant, languages, code)
        ?? faces.FirstOrDefault(f => Supports(f, code));

    public void Shape(TextBlock text, int weight)
    {
        // RichTextKit's fallback hook is global. Scope it to the synchronous
        // layout call on the SDL thread, even if a custom font fails.
        requestedWeight = weight;
        var previous = FontFallback.CharacterMatcher;
        FontFallback.CharacterMatcher = this;
        try { text.Layout(); }
        finally { FontFallback.CharacterMatcher = previous; }
    }

    public void Dispose()
    {
        foreach (var face in faces.Concat(fallback)) face.Dispose();
    }
}
