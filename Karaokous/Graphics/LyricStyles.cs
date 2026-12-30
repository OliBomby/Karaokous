using System.Drawing;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves each note once at layout time. User choices take precedence over chart hints.</summary>
internal sealed class LyricStyles(TextPainter text, Settings settings, int count, string file)
{
    readonly LyricPreferences options = settings.Lyrics;
    readonly Style highlight = text.StyleFor("sing_lyricshighlight");

    public Style Theme(bool preview)
    {
        var style = text.StyleFor(preview ? "sing_lyricsnext" : "sing_lyricscurrent");
        return style with
        {
            Weight = options.Weight is >= 100 and <= 900 ? options.Weight : style.Weight,
            Family = options.Font.Length == 0 ? style.Family : options.Font,
            Border = options.Outline is >= 0 and <= 8 ? options.Outline : style.Border,
            Fill = options.Scheme switch
            {
                ColorScheme.HighContrast => preview ? Color.LightGray : Color.White,
                ColorScheme.Custom => Parse(preview ? options.Preview : options.Current) ?? style.Fill,
                _ => style.Fill
            },
            Stroke = options.Scheme switch
            {
                ColorScheme.HighContrast => Color.Black,
                ColorScheme.Custom => Parse(options.Stroke) ?? style.Stroke,
                _ => style.Stroke
            }
        };
    }

    public static Color? Parse(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' &&
        int.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
        ? Color.FromArgb(unchecked((int)0xff000000) | rgb) : null;

    Color? Accent(Part part, int index, bool shared, LyricHints? hints)
    {
        if (options.Scheme == ColorScheme.HighContrast || options.Singers == SingerPalette.Off)
            return null;
        if (shared && Parse(options.Shared) is { } together)
            return together;
        int singer = part.Index < 0 ? index : part.Index;
        if (settings.VoiceColors.TryGetValue(file, out var saved) && saved.TryGetValue(singer, out string? choice))
            return Parse(choice);
        if (options.Singers == SingerPalette.Chart && Parse(hints?.Color ?? part.Color) is { } color)
            return color;
        if (count < 2 && part.Index < 0)
            return null;
        string[] palette = options.Singers == SingerPalette.Custom && options.Colors.Length > 0
            ? options.Colors : LyricPreferences.Palette;
        return Parse(palette[singer % palette.Length]);
    }

    public readonly record struct Ink(Style Normal, Style Active, bool Italic);

    public Ink Resolve(Part part, int index, bool shared, Syllable note, Style style)
    {
        var accent = Accent(part, index, shared, note.Hints);
        var special = note.Freestyle ? options.Freestyle : note.Rap ? options.Rap : NoteStyle.Off;
        bool italic = special == NoteStyle.Italic || options.ChartEmphasis && note.Hints?.Italic == true;
        bool bold = special == NoteStyle.Bold || options.ChartEmphasis && note.Hints?.Bold == true;
        if (bold && options.Weight == 0)
            style = style with { Weight = Math.Max(700, style.Weight) };
        if (options.ChartFonts && options.Font == "" && note.Hints?.Font is { Length: > 0 and <= 100 } font)
            style = style with { Family = font };

        var fill = options.Scheme switch
        {
            ColorScheme.Custom => Parse(options.Highlight) ?? highlight.Fill,
            ColorScheme.HighContrast => Color.Yellow,
            _ => highlight.Fill
        };
        if (accent is Color color)
        {
            if (options.Target != ColorTarget.Highlight)
                style = style with { Fill = color };
            if (options.Target == ColorTarget.Highlight)
                fill = color;
            if (options.Target == ColorTarget.Unhighlighted && color.ToArgb() == fill.ToArgb())
                fill = Color.White;
            if (options.Target == ColorTarget.Both)
            {
                style = style with { Fill = Color.FromArgb(color.R * 2 / 3, color.G * 2 / 3, color.B * 2 / 3) };
                fill = color;
            }
        }
        if (special == NoteStyle.Color && options.Scheme != ColorScheme.HighContrast)
            fill = Parse(options.Emphasis) ?? fill;

        var active = style with { Fill = fill, Stroke = options.Scheme == ColorScheme.Theme ? highlight.Stroke : style.Stroke };
        return new(style, active, italic);
    }
}
