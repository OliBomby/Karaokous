using System.Xml.Linq;

namespace Karaokous;

internal static partial class Ttml
{
    /// <summary>Map the text and block alignment inside a TTML region to an anchor on the stage.</summary>
    sealed class Placement(XElement root, XElement[] metadata, Dictionary<string, XElement> styles)
    {
        readonly Dictionary<string, XElement> regions = metadata
            .Where(e => e.Name.LocalName == "region" && Attr(e, "id") != null).ToDictionary(e => Attr(e, "id")!);
        readonly string[] resolution = Fields(Attr(root, "extent"));

        static string[] Fields(string? text) => text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

        string? Property(XElement element, string key)
        {
            if (Attr(element, key) is { } direct)
                return direct;
            foreach (string id in Fields(Attr(element, "style")).Reverse())
                if (styles.TryGetValue(id, out var style) && Attr(style, key) is { } value)
                    return value;
            return null;
        }

        public ChartPosition? Resolve(XElement cue, double start, double end)
        {
            var ancestors = cue.AncestorsAndSelf().TakeWhile(e => e != root).ToArray();
            string? id = ancestors.Select(e => Attr(e, "region")).FirstOrDefault(name => name != null);
            var region = regions.GetValueOrDefault(id ?? "");
            var inline = region?.Elements().FirstOrDefault(e => e.Name.LocalName == "style");
            string? Read(string key) => ancestors.Select(e => Property(e, key)).FirstOrDefault(v => v != null)
                ?? (region == null ? null : Property(region, key)) ?? (inline == null ? null : Property(inline, key));

            var origin = Fields(Read("origin"));
            var extent = Fields(Read("extent"));
            string? text = Read("textAlign"), block = Read("displayAlign");
            if (origin.Length == 0 && extent.Length == 0 && text == null && block == null)
                return null;

            double left = Unit(origin, 0) ?? 0, top = Unit(origin, 1) ?? 0;
            double width = Unit(extent, 0) ?? 1 - left, height = Unit(extent, 1) ?? 1 - top;
            if (width <= 0 || height <= 0 || left + width > 1.00001 || top + height > 1.00001)
                return null;
            int column = text switch { "end" or "right" => 2, "center" => 1, _ => 0 };
            int row = block switch { "after" => 0, "center" => 1, _ => 2 };
            return new(start, end, left + column * width / 2, top + (2 - row) * height / 2,
                1 + row * 3 + column)
            { Width = width };
        }

        double? Unit(string[] values, int axis)
        {
            if (values.Length != 2)
                return null;
            var value = values[axis];
            if (value.EndsWith('%'))
                return TimedLyrics.Length(value[..^1]) / 100;
            if (value.EndsWith("px") && resolution.Length == 2 && resolution[axis].EndsWith("px") &&
                TimedLyrics.Length(resolution[axis][..^2]) is double size && size > 0)
                return TimedLyrics.Length(value[..^2]) / size;
            return null;
        }
    }
}
