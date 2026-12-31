using System.Drawing;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves each note once at layout time. User choices take precedence over chart hints.</summary>
internal sealed class LyricStyles(Func<string, Style> styleFor, LyricPreferences options)
{
    public LyricStyles(TextPainter text, LyricPreferences options) : this(text.StyleFor, options) { }

    readonly Style highlight = styleFor("sing_lyricshighlight");

    public Style Theme(bool preview)
    {
        var style = styleFor(preview ? "sing_lyricsnext" : "sing_lyricscurrent");
        bool customFont = options.Font.Length > 0 &&
            !string.Equals(options.Font, style.Family, StringComparison.OrdinalIgnoreCase);
        return style with
        {
            Weight = options.Weight is >= 100 and <= 900 ? options.Weight : style.Weight,
            Family = options.Font.Length == 0 ? style.Family : options.Font,
            CustomFont = customFont,
            Border = options.Outline is >= 0 and <= 8 ? options.Outline : style.Border,
            OutsideOutline = options.Outline == -1 ? customFont : options.OutsideOutline,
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
    public Dictionary<Part, Color> Palette(Part[] parts)
    {
        var palette = new Dictionary<Part, Color>();
        if (options.SingerColors == SingerColorMode.Off)
            return palette;

        // Overlap tracks and backing lines do not make a solo a duet.
        var singers = VocalArrangement.Leads(parts).GroupBy(l => l.Singer, l => l.Part).ToArray();
        if (singers.Length < 2)
            return palette;

        var normal = Theme(false).Fill;
        var used = new List<Color> { normal, Highlight, Color.White };

        void Assign(IEnumerable<Part> voice, Color color)
        {
            foreach (var part in voice)
                palette[part] = color;
            used.Add(color);
        }

        // Reserve all usable chart colors before generating any. Nearby
        // shades may be intentional, especially in ASS.
        var assigned = new HashSet<int> { Color.White.ToArgb(), normal.ToArgb() };
        foreach (var singer in singers)
            if (Parse(singer.Key.Color) is { } accent && assigned.Add(accent.ToArgb()))
                Assign(singer, accent);

        if (options.SingerColors == SingerColorMode.Chart && !options.UsesCombinedLayout(singers.Length))
            return palette;

        // Give every named singer first pick of their signature shade before
        // the general palette fills gaps, regardless of chart order.
        foreach (var singer in singers)
            if (!palette.ContainsKey(singer.Key) && SingerSignatureColors.Find(singer.Key.Name) is { } signature &&
                assigned.Add(signature.ToArgb()))
                Assign(singer, signature);

        foreach (var singer in singers)
            if (!palette.ContainsKey(singer.Key))
                Assign(singer, PaletteColors.MaxBy(c => used.Min(other => Distance(c, other))));
        return palette;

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
            Fill = combined && singer.HasValue ? Color.White : singer ?? Highlight,
            Stroke = Parse(options.Stroke) ?? highlight.Stroke
        };
        return new(style, active, options.TextEmphasis && note.Italic);
    }
}
