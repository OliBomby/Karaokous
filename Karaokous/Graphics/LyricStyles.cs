using System.Drawing;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves each note once at layout time. User choices take precedence over chart hints.</summary>
/// <param name="styleFor">Looks up a text style by theme asset name.</param>
/// <param name="options">Lyric display preferences for the performance.</param>
internal sealed class LyricStyles(Func<string, Style> styleFor, LyricPreferences options)
{
    /// <summary>Uses the stage text painter for theme lookup.</summary>
    /// <param name="text">Painter for the active theme.</param>
    /// <param name="options">Lyric display preferences for the performance.</param>
    public LyricStyles(TextPainter text, LyricPreferences options) : this(text.StyleFor, options) { }

    readonly Style highlight = styleFor("sing_lyricshighlight");

    /// <summary>Applies user overrides to the active or upcoming theme style.</summary>
    /// <param name="preview">True for upcoming text, false for the active row.</param>
    /// <returns>Base style before per-syllable emphasis and singer colors.</returns>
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

    /// <summary>Dims a custom color for previews while preserving the theme's own preview shade.</summary>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="preview">True for upcoming text, false for the active row.</param>
    /// <returns>Text color before highlighting.</returns>
    Color LyricColor(Style style, bool preview)
    {
        if (Parse(options.Current) is not { } color)
            return style.Fill;
        return preview ? Dim(color) : color;
    }

    /// <summary>Applies the bundled themes' preview brightness to a custom color.</summary>
    /// <param name="color">Full-strength text color.</param>
    /// <returns>Dimmed color with unchanged opacity.</returns>
    static Color Dim(Color color)
    {
        return Color.FromArgb(color.A, DimChannel(color.R), DimChannel(color.G), DimChannel(color.B));
    }

    /// <summary>Maps full white to channel value 211 with integer rounding.</summary>
    /// <param name="channel">Original red, green or blue intensity.</param>
    /// <returns>Channel value for preview text.</returns>
    static int DimChannel(byte channel) => (channel * 211 + 127) / 255;

    /// <summary>Accepts six-digit hex colors and opaque named colors.</summary>
    /// <param name="value">Chart hint or saved color choice.</param>
    /// <returns>Resolved color, or null for a missing or unsupported value.</returns>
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

    /// <summary>Reserves chart colors first, then signature colors, then generated shades.</summary>
    /// <param name="parts">Selected parts in picker order.</param>
    /// <returns>Accents keyed by lead singer, empty for a solo or disabled colors.</returns>
    public Dictionary<Part, Color> Palette(Part[] parts)
    {
        var palette = new Dictionary<Part, Color>();
        if (options.SingerColors == SingerStyleMode.Off)
            return palette;

        var singers = parts.Where(p => !p.Backing).Distinct().ToArray();
        if (singers.Length < 2)
            return palette;

        var normal = Theme(false).Fill;

        // Reserve all usable chart colors before generating any. Nearby
        // shades may be intentional, especially in ASS.
        var assigned = new HashSet<int> { Color.White.ToArgb(), normal.ToArgb() };
        foreach (var singer in singers)
            if (Parse(singer.Color) is { } accent && assigned.Add(accent.ToArgb()))
                palette.Add(singer, accent);

        if (options.SingerColors == SingerStyleMode.Chart && !options.UsesCombinedLayout(singers.Length))
            return palette;

        // Give every named singer first pick of their signature shade before
        // the general palette fills gaps, regardless of chart order.
        foreach (var singer in singers)
            if (!palette.ContainsKey(singer) && SingerSignatureColors.Find(singer.Name) is { } signature &&
                assigned.Add(signature.ToArgb()))
                palette.Add(singer, signature);

        var used = new List<Color> { normal, Highlight, Color.White };
        used.AddRange(palette.Values);

        foreach (var singer in singers)
        {
            if (palette.ContainsKey(singer))
                continue;

            var color = DistinctColor(used);
            palette.Add(singer, color);
            used.Add(color);
        }

        return palette;
    }

    /// <summary>Maximizes separation from the nearest occupied shade.</summary>
    /// <param name="used">Text, highlight and already assigned singer colors.</param>
    /// <returns>The most distinct available palette entry.</returns>
    static Color DistinctColor(List<Color> used) =>
        PaletteColors.MaxBy(candidate => used.Min(other => Distance(candidate, other)));

    /// <summary>Compares two palette candidates in RGB space.</summary>
    /// <param name="a">Candidate color.</param>
    /// <param name="b">Existing color.</param>
    /// <returns>Euclidean distance ignoring alpha.</returns>
    static double Distance(Color a, Color b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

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

    /// <summary>Resolved styles for both sides of a highlight transition.</summary>
    /// <param name="Normal">Style before the cue.</param>
    /// <param name="Active">Style during the highlight.</param>
    /// <param name="Italic">Whether to slant upright glyphs.</param>
    public readonly record struct Ink(Style Normal, Style Active, bool Italic);

    /// <summary>Applies chart emphasis and decides where the singer accent appears.</summary>
    /// <param name="singer">Singer or group accent, or null for the theme highlight.</param>
    /// <param name="combined">True to identify the singer before the cue.</param>
    /// <param name="note">Chart syllable with emphasis flags.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="preview">True for upcoming text, false for the active row.</param>
    /// <returns>Ready-to-render styles for one syllable.</returns>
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
