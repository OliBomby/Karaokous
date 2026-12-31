using System.Drawing;
using System.Xml.Linq;

namespace Karaokous;

/// <summary>Text appearance extracted from a theme SVG.</summary>
internal record Style(string Family, int Size, int Weight, int Slant, double Border, Color Fill, Color Stroke, string Anchor)
{
    public bool Underline { get; init; }
    public bool OutsideOutline { get; init; }
    public bool CustomFont { get; init; }
    public bool CacheGlyphs { get; init; }

    // Skia centers strokes on the path. When the fill covers the inner
    // half, use twice the requested width to keep the full border outside.
    public double StrokeWidth => OutsideOutline ? 2 * Border : Border;

    /// <summary>Reads the selected text asset and converts SVG attributes to drawing metrics.</summary>
    internal static Style Load(string path)
    {
        // Performous themes put the text style on the first styled SVG text node.
        var svg = XElement.Load(path);
        var node = svg.Descendants()
            .First(n => n.Name.LocalName == "text" && n.Attribute("style") != null);

        var css = new Dictionary<string, string>();

        foreach (var item in node.Attribute("style")!.Value.Split(';'))
        {
            var pair = item.Split(':', 2);

            if (pair.Length == 2)
                css[pair[0].Trim()] = pair[1].Trim();
        }

        double Number(string key, string fallback) =>
            Charts.Number(css.GetValueOrDefault(key, fallback).TrimEnd('p', 'x'));

        Color Paint(string key)
        {
            var value = css.GetValueOrDefault(key, "none");

            if (value == "none")
                return Color.Transparent;

            var color = value.StartsWith('#') ? ColorTranslator.FromHtml(value) : Color.FromName(value);

            return Color.FromArgb((int)(255 * Math.Clamp(Number(key + "-opacity", "1"), 0, 1)), color);
        }

        return new Style(
            css.GetValueOrDefault("font-family", "FreeSans"),
            Math.Clamp((int)Number("font-size", "16"), 1, 200),
            css.GetValueOrDefault("font-weight") switch { "bold" => 700, "bolder" => 800, _ => 400 },
            css.GetValueOrDefault("font-style") switch { "italic" => 2, "oblique" => 1, _ => 0 },
            Number("stroke-width", "0"),
            Paint("fill"),
            Paint("stroke"),
            css.GetValueOrDefault("text-anchor", "start"));
    }
}
