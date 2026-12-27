using SkiaSharp;
using Svg.Skia;
using Svg.Skia.TypefaceProviders;

namespace Karaokous;

// Only the packager and uncached artwork need the SVG parser.
internal static class SvgArt
{
    sealed class Provider(ThemeFonts fonts) : ITypefaceProvider
    {
        public SKTypeface? FromFamilyName(string family, SKFontStyleWeight weight,
            SKFontStyleWidth width, SKFontStyleSlant slant) =>
            fonts.FromFamilyName(family, weight, width, slant);
    }

    public static SKBitmap? Render(string path, ThemeFonts fonts)
    {
        using var svg = new SKSvg();
        svg.Settings.EnableJavaScript = false;
        (svg.Settings.TypefaceProviders ??= []).Insert(0, new Provider(fonts));
        var picture = svg.Load(path);
        if (picture == null || picture.CullRect.IsEmpty) return null;

        var bounds = picture.CullRect;
        double scale = Math.Min(1.5, 2560 / Math.Max(bounds.Width, bounds.Height));
        int width = Math.Max(1, (int)Math.Round(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Round(bounds.Height * scale));
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var dc = new SKCanvas(bitmap))
        {
            dc.Clear(SKColors.Transparent);
            dc.Scale(width / bounds.Width, height / bounds.Height);
            dc.Translate(-bounds.Left, -bounds.Top);
            dc.DrawPicture(picture);
        }

        return bitmap;
    }
}
