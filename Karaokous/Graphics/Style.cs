using System.Drawing;
using System.Globalization;
using System.Xml.Linq;

namespace Karaokous;

/// <summary>Text appearance and placement extracted from a theme SVG.</summary>
internal record Style(string Family, int Size, int Weight, int Slant, double Border, Color Fill, Color Stroke, string Anchor)
{
    /// <summary>Text position relative to the center of the SVG, in units of its width.</summary>
    public (double X, double Y) Origin { get; init; }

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
            css.GetValueOrDefault("text-anchor", "start"))
        {
            Origin = ReadOrigin(svg, node)
        };
    }

    /// <summary>Resolves the text anchor in the SVG coordinate system.</summary>
    static (double, double) ReadOrigin(XElement svg, XElement node)
    {
        static double Pixels(XElement element, string name, double fallback)
        {
            string? value = element.Attribute(name)?.Value.TrimEnd('p', 'x');
            return double.TryParse(value, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)
                ? n : fallback;
        }

        double width = Pixels(svg, "width", 800);
        double height = Pixels(svg, "height", 600);
        double x = Pixels(node, "x", width / 2) - width / 2;
        double y = Pixels(node, "y", height / 2) - height / 2;

        return width > 0 ? (x / width, y / width) : default;
    }
}
