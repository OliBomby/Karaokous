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
        return preview ? Dim(color) : color;
    }

    static Color Dim(Color color)
    {
        // The bundled themes dim white (255) to approximately 211 for upcoming lines.
        static int Channel(byte channel) => (channel * 211 + 127) / 255;
        return Color.FromArgb(color.A, Channel(color.R), Channel(color.G), Channel(color.B));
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

    // Keep each voice recognizable before its cue in combined mode, and during
    // the highlight in separate panels. Reject chart colors that hide the change.
    public Color[] Palette(Part[] singers)
    {
        // Reserve both shared colors so a solo cannot be confused with a group line.
        var used = new List<Color> { Theme(false).Fill, Highlight };
        foreach (var singer in singers)
        {
            var accent = options.SingerColors == SingerColorMode.Chart ? Parse(singer.Color) : null;
            if (accent == null || accent.Value.GetBrightness() < .28f || used.Any(c => Distance(c, accent.Value) < 80))
            {
                accent = PaletteColors.MaxBy(c => used.Min(other => Distance(c, other)));
            }
            used.Add(accent.Value);
        }
        return used.Skip(2).ToArray();

        static double Distance(Color a, Color b) =>
            Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));
    }

    // A spread of bright colors for the largest supported ensembles.
    static readonly int[] Levels = [90, 120, 150, 180, 215, 250];
    static readonly Color[] PaletteColors = (
        from red in Levels
        from green in Levels
        from blue in Levels
        let brightest = Math.Max(red, Math.Max(green, blue))
        where brightest >= 210 && brightest - Math.Min(red, Math.Min(green, blue)) >= 65
            && .299 * red + .587 * green + .114 * blue >= 150
        select Color.FromArgb(red, green, blue)).ToArray();

    Color Highlight => Parse(options.Highlight) ?? highlight.Fill;

    public readonly record struct Ink(Style Normal, Style Active, bool Italic);

    public Ink Resolve(Color? singer, bool combined, Syllable note, Style style, bool preview)
    {
        if (options.TextEmphasis)
        {
            if (note.Bold)
                style = style with { Weight = Math.Min(900, Math.Max(700, style.Weight + 200)) };
            if (note.Underline)
                style = style with { Underline = true };
        }

        if (combined && singer is { } accent)
            style = style with { Fill = preview ? Dim(accent) : accent };
        var active = style with
        {
            Fill = combined ? Highlight : singer ?? Highlight,
            Stroke = Parse(options.Stroke) ?? highlight.Stroke
        };
        return new(style, active, options.TextEmphasis && note.Italic);
    }
}
