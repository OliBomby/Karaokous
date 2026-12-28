using System.Xml.Linq;
using SkiaSharp;
using Svg.Skia;

/// <summary>Regenerates the bundled SVG and PNG wordmarks from locally supplied typefaces.</summary>
internal static class Wordmarks
{
    const string Name = "Karaokous";

    public static void Generate(string data, string georgia, string arciform)
    {
        string themes = Path.Combine(data, "themes");

        // Keep the original baselines, horizontal compression and shadow offsets
        // in each theme's 360 × 85 coordinate system. Let the new name set its width.
        string classic = Outline(georgia, "Georgia", 2048, SKFontStyle.BoldItalic);
        string rounded = Outline(arciform, "Arciform Sans", 1000, SKFontStyle.Normal);

        string blue = Svg(classic, "translate(8.169 61.457) scale(.027318 .034218)", """
            <filter id="shadow" x="-10%" y="-30%" width="120%" height="160%">
              <feGaussianBlur stdDeviation="2.778 3.479"/>
            </filter>
            """, """
            <use xlink:href="#name" fill="black" filter="url(#shadow)"/>
            <use xlink:href="#name" fill="#c7e5ff"/>
            """);

        File.WriteAllText(Path.Combine(themes, "default", "logo.svg"), blue);

        string white = Svg(rounded, "translate(3.719 61.279) scale(.072278)", "", """
            <use xlink:href="#name" x=".558" y="1.079" fill="black" opacity=".235294"/>
            <use xlink:href="#name" fill="white"/>
            """);

        foreach (string theme in new[] { "performous+ (Black)", "performous+ (Colors)" })
        {
            string folder = Path.Combine(themes, theme);
            string svg = Path.Combine(folder, "logo.svg");
            File.WriteAllText(svg, white);
            RenderPhoneLogo(svg, Path.Combine(folder, "www", "images", "logo.png"));
        }
    }

    static string Outline(string file, string family, int units, SKFontStyle style)
    {
        using var face = SKTypeface.FromFile(file);

        if (face == null || face.FamilyName != family || face.FontStyle.Weight != style.Weight ||
            face.FontStyle.Slant != style.Slant)
            throw new ArgumentException($"Unexpected typeface in {file}. Check the {family} font file.");

        // Work in font units so screen resolution and pixel hinting don't change the curves.
        using var font = new SKFont(face, units) { Hinting = SKFontHinting.None, LinearMetrics = true };
        using var path = font.GetTextPath(Name, SKPoint.Empty);

        return path.ToSvgPathData();
    }

    static string Svg(string path, string transform, string filter, string layers) =>
        XElement.Parse($"""
        <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
             width="360" height="85" viewBox="0 0 360 85" role="img" aria-label="{Name}">
          <title>{Name}</title>
          <defs>
            {filter}
            <path id="name" transform="{transform}" d="{path}"/>
          </defs>
          {layers}
        </svg>
        """) + Environment.NewLine;

    static void RenderPhoneLogo(string source, string destination)
    {
        using var svg = new SKSvg();
        using var bitmap = new SKBitmap(180, 43);
        using var canvas = new SKCanvas(bitmap);

        canvas.Clear(SKColors.Transparent);
        canvas.Scale(.5f);
        canvas.DrawPicture(svg.Load(source) ?? throw new InvalidDataException(source));

        using var output = File.Create(destination);

        if (!bitmap.Encode(output, SKEncodedImageFormat.Png, 100))
            throw new IOException(destination);
    }
}
