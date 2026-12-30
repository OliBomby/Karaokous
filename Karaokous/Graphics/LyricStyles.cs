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
            Stroke = options.HighContrast ? Color.Black : Parse(options.Stroke) ?? style.Stroke
        };
    }

    Color LyricColor(Style style, bool preview)
    {
        if (options.HighContrast)
            return preview ? Color.LightGray : Color.White;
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

    Color Highlight(Part part, bool shared, LyricHints? hints)
    {
        if (options.HighContrast)
            return Color.Yellow;

        var fallback = Parse(options.Highlight) ?? highlight.Fill;
        if (!options.ChartColors)
            return fallback;

        // During a group line prefer the individual voice color over the group style.
        var voice = Parse(part.Color);
        var cue = Parse(hints?.Color);
        return (shared ? voice ?? cue : cue ?? voice) ?? fallback;
    }

    public readonly record struct Ink(Style Normal, Style Active, bool Italic);

    public Ink Resolve(Part part, bool shared, Syllable note, Style style)
    {
        var special = note.Freestyle ? options.Freestyle : note.Rap ? options.Rap : NoteStyle.Off;
        bool italic = special == NoteStyle.Italic || options.ChartEmphasis && note.Hints?.Italic == true;
        bool bold = special == NoteStyle.Bold || options.ChartEmphasis && note.Hints?.Bold == true;
        if (bold && options.Weight == 0)
            style = style with { Weight = Math.Max(700, style.Weight) };
        if (options.ChartFonts && options.Font == "" && note.Hints?.Font is { Length: > 0 and <= 100 } font)
            style = style with { Family = font };

        var fill = Highlight(part, shared, note.Hints);
        if (special == NoteStyle.Color && !options.HighContrast)
            fill = Parse(options.Emphasis) ?? fill;

        var stroke = options.HighContrast ? Color.Black : Parse(options.Stroke) ?? highlight.Stroke;
        var active = style with { Fill = fill, Stroke = stroke };
        return new(style, active, italic);
    }
}
