using System.Drawing;
using System.Xml.Linq;

namespace Karaokous;

/// <summary>Text appearance extracted from a theme SVG.</summary>
/// <param name="Family">Preferred font family.</param>
/// <param name="Size">Font size in theme units.</param>
/// <param name="Weight">Numeric font weight.</param>
/// <param name="Slant">Zero for upright text, nonzero for a slanted face.</param>
/// <param name="Border">Requested outline thickness.</param>
/// <param name="Fill">Interior text color.</param>
/// <param name="Stroke">Outline color.</param>
/// <param name="Anchor">SVG text alignment.</param>
internal record Style(string Family, int Size, int Weight, int Slant, double Border, Color Fill, Color Stroke, string Anchor)
{
    /// <summary>Whether to draw a line below the shaped text.</summary>
    public bool Underline { get; init; }

    /// <summary>Whether the full border should remain outside the letter fill.</summary>
    public bool OutsideOutline { get; init; }

    /// <summary>Whether to use the chosen font's own word spacing.</summary>
    public bool CustomFont { get; init; }

    /// <summary>Whether menu titles can reuse individual glyphs across different labels.</summary>
    public bool CacheGlyphs { get; init; }

    /// <summary>Width of the centered stroke needed to achieve the requested visible border.</summary>
    /// <remarks>
    /// Skia centers strokes on the path. When the fill covers the inner
    /// half, use twice the requested width to keep the full border outside.
    /// </remarks>
    public double StrokeWidth => OutsideOutline ? 2 * Border : Border;

    /// <summary>Reads the selected text asset and converts SVG attributes to drawing metrics.</summary>
    /// <param name="path">Path to the theme's SVG text asset.</param>
    /// <returns>The font, colors and outline from the first styled text element.</returns>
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
