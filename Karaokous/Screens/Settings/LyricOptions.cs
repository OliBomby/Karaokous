using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    LyricPreferences Preferences => settings.Lyrics;

    Section[] LyricSections() =>
    [
        new("Layout", "Choose where lyrics appear, how they wrap and how many lines to show.", Layout()),
        new("Appearance", "Adjust the font, size, outline and shadow.", Appearance()),
        new("Colors and singers", "Choose lyric colors and identify singers.", Colors()),
        new("Effects", "Adjust highlights, lyric jumps and motion.", Effects()),
        new("Languages and readings", "Choose translations, furigana and backing vocals.", Languages()),
        new("Chart styling", "Choose which styling suggestions to accept from charts.", ChartStyling())
    ];

    static Option Count(string title, Func<int> read, Action<int> write, int min, int max, int initial,
        int step = 5, string suffix = "%") => new(title, "Use left and right to adjust.",
            () => read() + suffix, d => write(Math.Clamp(read() + step * d, min, max)), () => write(initial));

    static Option Switch(string title, Func<bool> read, Action<bool> write, bool initial = false, string hint = "") =>
        new(title, hint == "" ? "Use left and right to change this setting." : hint,
            () => read() ? "On" : "Off", _ => write(!read()), () => write(initial));

    static Option Choice<T>(string title, Func<T> read, Action<T> write, T initial, T[] values,
        Func<T, string> label, string hint = "") =>
        new(title, hint == "" ? "Use left and right to change this setting." : hint, () => label(read()),
            d => write(values[(Array.IndexOf(values, read()) + d + values.Length) % values.Length]), () => write(initial));

    static Option Mode<T>(string title, Func<T> read, Action<T> write, T initial = default) where T : struct, Enum =>
        Choice(title, read, write, initial, Enum.GetValues<T>(),
            value => System.Text.RegularExpressions.Regex.Replace(value.ToString(), "(?<=[a-z])([A-Z])", " $1"));

    Option Field(string title, string hint, Func<string> read, Action<string> write, string initial = "") =>
        new(title, hint, () => read() == "" ? "Automatic" : read(),
            _ => edit(title, hint, read(), write), () => write(initial));

    Option Color(string title, Func<string> read, Action<string> write, string initial)
    {
        const string hint = "Use arrows for swatches or Enter to type a color such as #FFE080.";
        string[] swatches = [initial, "#FFFFFF", "#000000", .. LyricPreferences.Palette];
        return Choice(title, read, write, initial, swatches.Distinct().ToArray(),
            s => s.Length == 0 ? "Automatic" : s, hint) with
        {
            Activate = () => edit(title, hint, read(), value =>
            {
                if (LyricStyles.Parse(value) == null && (value != "" || initial != ""))
                    throw new ArgumentException("Enter a six-digit color such as #FFE080");
                write(value.ToUpperInvariant());
            })
        };
    }

    Option[] Layout()
    {
        var p = Preferences;
        return [
            Toggle("Karaoke mode", "Choose normal or centered lyrics.",
                s => s.Centered, value => settings.Centered = value, "On - centered text", "On - normal text"),
            Toggle("Dynamic word wrap", "Split long lyrics into shorter lines when possible. Otherwise, shrink the text to fit.",
                s => s.Wrap, value => settings.Wrap = value),
            Count("Line spacing", () => p.Spacing, v => p.Spacing = v, 75, 150, 100),
            Count("Upcoming lines", () => p.Upcoming, v => p.Upcoming = v, 0, 2, 1, 1, "")
        ];
    }

    Option[] Appearance()
    {
        var p = Preferences;
        return [
            new("Lyric font size", "Resize both lyric lines. While singing, use Ctrl + or Ctrl - to adjust and Ctrl 0 to reset.",
                () => $"{settings.LyricSize}%", settings.ChangeLyricSize,
                () => settings.LyricSize = Defaults.LyricSize),
            Choice("Lyric font", () => p.Font, v => p.Font = v, "", ["", .. display.Canvas.Text.Fonts.Families],
                v => v == "" ? "Theme" : v),
            Choice("Font weight", () => p.Weight, v => p.Weight = v, 0, [0, 400, 500, 700, 800],
                n => n switch { 400 => "Regular", 500 => "Medium", 700 => "Bold", 800 => "Extra bold", _ => "Theme" }),
            Choice("Outline thickness", () => p.Outline, v => p.Outline = v, -1, [-1, 0, 1, 4, 6],
                n => n switch { 0 => "Off", 1 => "Thin", 4 => "Thick", 6 => "Extra thick", _ => "Theme" }),
            Toggle("Lyric shadow", "Place a soft, translucent black background behind the current and upcoming lyrics.",
                s => s.Shadow, value => settings.Shadow = value),
            Count("Shadow opacity", () => p.ShadowOpacity, v => p.ShadowOpacity = v, 0, 100, LyricPreferences.DefaultShadowOpacity, 1)
                with { Hint = "88% preserves the original shadow. At 100% the center is fully opaque." }
        ];
    }

    Option[] Colors()
    {
        var p = Preferences;
        var defaults = Defaults.Lyrics;
        return [
            Mode("Color scheme", () => p.Scheme, v => p.Scheme = v),
            Color("Current lyrics", () => p.Current, v => { p.Current = v; p.Scheme = ColorScheme.Custom; }, defaults.Current),
            Color("Upcoming lyrics", () => p.Preview, v => { p.Preview = v; p.Scheme = ColorScheme.Custom; }, defaults.Preview),
            Color("Highlight", () => p.Highlight, v => { p.Highlight = v; p.Scheme = ColorScheme.Custom; }, defaults.Highlight),
            Color("Outline", () => p.Stroke, v => { p.Stroke = v; p.Scheme = ColorScheme.Custom; }, defaults.Stroke),
            Mode("Singer colors", () => p.Singers, v => p.Singers = v, SingerPalette.Automatic),
            Mode("Apply singer color to", () => p.Target, v => p.Target = v),
            Mode("Show singer names", () => p.Names, v => p.Names = v, NameDisplay.Changes),
            Color("Shared lyrics", () => p.Shared, v => p.Shared = v, ""),
            .. Enumerable.Range(0, LyricPreferences.Palette.Length).Select(i =>
                Color($"Singer {i + 1}", () => p.Colors[i], v => { p.Colors[i] = v; p.Singers = SingerPalette.Custom; },
                    LyricPreferences.Palette[i]))
        ];
    }

    Option[] Effects()
    {
        var p = Preferences;
        return [
            Toggle("Lyric highlight style", "Choose how lyrics are highlighted as you sing.",
                s => s.Progressive, value => settings.Progressive = value, "Asian mode", "Western mode"),
            new("Lyric jump", "Lift every syllable or just the first one after a pause of at least 1.5 seconds.",
                () => JumpLabels[(int)settings.LyricJump], CycleLyricJump, () => settings.LyricJump = Defaults.LyricJump),
            new("Lyric jump height", "Set how far syllables rise before their cue, from 1 to 100 pixels.",
                () => $"{settings.LyricJumpHeight} px", step => settings.LyricJumpHeight += step,
                () => settings.LyricJumpHeight = Defaults.LyricJumpHeight),
            Mode("Highlight transition", () => p.Highlighting, v => p.Highlighting = v),
            Count("Highlight zoom", () => p.Zoom, v => p.Zoom = v, 100, 150, 110),
            Mode("Line transition", () => p.Transition, v => p.Transition = v),
            Mode("Freestyle", () => p.Freestyle, v => p.Freestyle = v, NoteStyle.Italic),
            Mode("Golden notes", () => p.Golden, v => p.Golden = v),
            Mode("Rap", () => p.Rap, v => p.Rap = v),
            Color("Emphasis color", () => p.Emphasis, v => p.Emphasis = v, Defaults.Lyrics.Emphasis),
            Switch("Reduced motion", () => p.ReducedMotion, v => p.ReducedMotion = v, false,
                "Disable zoom, movement and animated effects. Highlights remain visible.")
        ];
    }

    Option[] Languages()
    {
        var p = Preferences;
        return [
            Mode("Primary lyrics", () => p.Primary, v => p.Primary = v),
            Switch("Furigana", () => p.Furigana, v => p.Furigana = v, true),
            Count("Furigana size", () => p.ReadingSize, v => p.ReadingSize = v, 30, 80, 50),
            Color("Furigana color", () => p.ReadingColor, v => p.ReadingColor = v, ""),
            Mode("Furigana highlight", () => p.ReadingHighlight, v => p.ReadingHighlight = v),
            Mode("Secondary lyrics", () => p.Secondary, v => p.Secondary = v),
            Field("Secondary language", "Use a language tag such as en or zh-Hans. Leave blank for automatic.",
                () => p.Language, v => p.Language = v),
            Count("Secondary size", () => p.SecondarySize, v => p.SecondarySize = v, 40, 100, 65),
            Mode("Backing vocals", () => p.Backing, v => p.Backing = v)
        ];
    }

    Option[] ChartStyling()
    {
        var p = Preferences;
        return [
            Switch("Chart singer colors", () => p.Singers == SingerPalette.Chart,
                v => p.Singers = v ? SingerPalette.Chart : SingerPalette.Automatic),
            Switch("Chart emphasis", () => p.ChartEmphasis, v => p.ChartEmphasis = v, true),
            Switch("Chart fonts", () => p.ChartFonts, v => p.ChartFonts = v),
            Switch("Chart highlights", () => p.ChartHighlight, v => p.ChartHighlight = v),
            Switch("Chart animations", () => p.ChartAnimations, v => p.ChartAnimations = v, false,
                "Allow supported jump cues. Scripts and absolute positions are always ignored.")
        ];
    }
}
