using System.Drawing;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves each note once at layout time. User choices take precedence over chart hints.</summary>
internal sealed class LyricStyles(TextPainter text, LyricPreferences options)
{
    readonly Style highlight = text.StyleFor("sing_lyricshighlight");

    public Style Theme(bool preview)
    {
        var style = text.StyleFor(preview ? "sing_lyricsnext" : "sing_lyricscurrent");
        return style with
        {
            Weight = options.Weight is >= 100 and <= 900 ? options.Weight : style.Weight,
            Family = options.Font.Length == 0 ? style.Family : options.Font,
            Border = options.Outline is >= 0 and <= 8 ? options.Outline : style.Border,
            Fill = LyricColor(style, preview),
            Stroke = Parse(options.Stroke) ?? style.Stroke
        };
    }

    Color LyricColor(Style style, bool preview)
    {
        if (Parse(options.Current) is not { } color)
            return style.Fill;
        if (!preview)
            return color;

        // The bundled themes dim white (255) to approximately 211 for upcoming lines.
        static int Dim(byte channel) => (channel * 211 + 127) / 255;
        return Color.FromArgb(color.A, Dim(color.R), Dim(color.G), Dim(color.B));
    }

    public static Color? Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;

        if (value.Length == 7 && value[0] == '#' &&
            int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            return Color.FromArgb(unchecked((int)0xff000000) | rgb);

        // TTML may use names such as "red" instead of an RGB triplet.
        var color = Color.FromName(value);
        return color.IsKnownColor && !color.IsSystemColor && color.A == 255 ? color : null;
    }

    Color Highlight(Part part, bool shared, LyricHints? hints, Color normal)
    {
        var fallback = Parse(options.Highlight) ?? highlight.Fill;
        if (options.ChartColors == ChartColorMode.Off)
            return fallback;

        // The ASS primary color is the sung color, even on charts that turn white.
        if (options.ChartColors == ChartColorMode.All && Parse(hints?.HighlightColor) is { } primary)
            return primary.ToArgb() == normal.ToArgb() ? fallback : primary;

        // During a group line prefer the individual voice color over the group style.
        var voice = Parse(part.Color);
        var cue = Parse(hints?.Color);
        var chart = shared ? voice ?? cue : cue ?? voice;
        return chart is { } color && color.ToArgb() != normal.ToArgb() ? color : fallback;
    }

    public readonly record struct Ink(Style Normal, Style Active, bool Italic);

    double OutlineWidth(ChartOutline outline, Style style)
    {
        if (options.Outline >= 0 || outline.Width is not double width)
            return style.Border;

        if (outline.FontSize is > 0)
            width = width / outline.FontSize.Value * style.Size;
        return Math.Clamp(width, 0, 8);
    }

    public Ink Resolve(Part part, bool shared, Syllable note, Style style)
    {
        var stroke = Parse(options.Stroke) ?? highlight.Stroke;
        if (options.ChartFonts && options.Font == "" &&
            note.Hints is { Font: { Length: > 0 and <= 100 } font } hints)
        {
            var outline = hints.Outline;
            var color = options.Stroke == "" ? Parse(outline.Color) : null;
            style = style with
            {
                ChartFont = true,
                Family = font,
                Weight = options.Weight == 0 ? hints.Weight ?? style.Weight : style.Weight,
                Border = OutlineWidth(outline, style),
                Stroke = color ?? style.Stroke
            };
            stroke = color ?? stroke;
        }

        var special = note.Freestyle ? options.Freestyle : note.Rap ? options.Rap : NoteStyle.Off;
        bool italic = special == NoteStyle.Italic || options.ChartEmphasis && note.Hints?.Italic == true;
        bool bold = special == NoteStyle.Bold || options.ChartEmphasis && note.Hints?.Bold == true;
        if (bold && options.Weight == 0)
            style = style with { Weight = Math.Max(700, style.Weight) };

        if (options.ChartColors == ChartColorMode.All && Parse(note.Hints?.TextColor) is { } textColor)
            style = style with { Fill = textColor };
        var fill = Highlight(part, shared, note.Hints, style.Fill);
        if (special == NoteStyle.Color)
            fill = Parse(options.Emphasis) ?? fill;

        var active = style with { Fill = fill, Stroke = stroke };
        return new(style, active, italic);
    }
}
