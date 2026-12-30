using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    LyricPreferences Preferences => settings.Lyrics;

    Section[] LyricSections() =>
    [
        new("Layout", "Choose where lyrics appear, how they wrap and how many lines to show.", Layout()),
        new("Appearance", "Adjust the font, size, outline and shadow.", Appearance()),
        new("Colors", "Choose a color for each element or keep the theme color.", Colors()),
        new("Effects", "Adjust highlights, lyric jumps and motion.", Effects()),
        new("Languages and readings", "Choose translations, romanization and furigana.", Languages()),
        new("Chart styling", "Choose which styling suggestions to accept from charts.", ChartStyling())
    ];

    static Option Count(string title, string hint, Func<int> read, Action<int> write, int min, int max, int initial,
        int step = 5, string suffix = "%") => new(title, hint,
            () => read() + suffix, d => write(Math.Clamp(read() + step * d, min, max)), () => write(initial));

    static Option Switch(string title, string hint, Func<bool> read, Action<bool> write, bool initial = false) =>
        new(title, hint, () => read() ? "On" : "Off", _ => write(!read()), () => write(initial));

    static Option Choice<T>(string title, string hint, Func<T> read, Action<T> write, T initial, T[] values,
        Func<T, string> label) =>
        new(title, hint, () => label(read()),
            d => write(values[(Array.IndexOf(values, read()) + d + values.Length) % values.Length]), () => write(initial));

    static Option Mode<T>(string title, string hint, Func<T> read, Action<T> write, T initial = default) where T : struct, Enum =>
        Choice(title, hint, read, write, initial, Enum.GetValues<T>(),
            value => System.Text.RegularExpressions.Regex.Replace(value.ToString(), "(?<=[a-z])([A-Z])", " $1"));

    Option Field(string title, string hint, Func<string> read, Action<string> write, string initial = "") =>
        new(title, hint, () => read() == "" ? "Automatic" : read(),
            _ => edit(title, hint, read(), write), () => write(initial));

    static Option Color(string title, string hint, Func<string> read, Action<string> write, string initial = "") =>
        Choice(title, hint, read, write, initial, LyricColors.Choices, LyricColors.Label);

    Option[] Layout()
    {
        var p = Preferences;
        return [
            Toggle("Lyric position", "Place solo lyrics at the bottom or in the center.",
                s => s.Centered, value => settings.Centered = value, "Center", "Bottom"),
            Toggle("Dynamic word wrap", "Split long lyrics into shorter lines when possible. Otherwise, shrink the text to fit.",
                s => s.Wrap, value => settings.Wrap = value),
            Count("Line spacing", "Adjust the vertical distance between lyric lines.",
                () => p.Spacing, v => p.Spacing = v, 75, 150, 100),
            Count("Upcoming lines", "Preview up to two lines below the current line. Choose 0 to hide previews.",
                () => p.Upcoming, v => p.Upcoming = v, 0, 2, 1, 1, "")
        ];
    }

    Option[] Appearance()
    {
        var p = Preferences;
        return [
            new("Lyric font size", "Resize lyrics for all singers. Use Ctrl + or Ctrl - while singing and Ctrl 0 to reset.",
                () => $"{settings.LyricSize}%", settings.ChangeLyricSize,
                () => settings.LyricSize = Defaults.LyricSize),
            Choice("Lyric font", "Choose a font for all songs. A specific font overrides chart fonts.",
                () => p.Font, v => p.Font = v, "", ["", .. display.Canvas.Text.Fonts.Families], v => v == "" ? "Theme" : v),
            Choice("Font weight", "Choose how bold the letters look. Theme allows the chart to set the weight.",
                () => p.Weight, v => p.Weight = v, 0, [0, 400, 500, 700, 800],
                n => n switch { 400 => "Regular", 500 => "Medium", 700 => "Bold", 800 => "Extra bold", _ => "Theme" }),
            Choice("Outline thickness", "Set the border width. Theme allows Chart fonts to use the chart’s outline.",
                () => p.Outline, v => p.Outline = v, -1, [-1, 0, 1, 4, 6],
                n => n switch { 0 => "Off", 1 => "Thin", 4 => "Thick", 6 => "Extra thick", _ => "Theme" }),
            Count("Shadow opacity", "0% turns the shadow off. At 100% the center is fully opaque.",
                () => settings.Shadow ? p.ShadowOpacity : 0, SetShadow, 0, 100, LyricPreferences.DefaultShadowOpacity, 1)
        ];

        void SetShadow(int percent)
        {
            settings.Shadow = percent > 0;
            if (settings.Shadow)
                p.ShadowOpacity = percent;
        }
    }

    Option[] Colors()
    {
        var p = Preferences;
        return [
            Color("Lyrics", "Set the text color before each cue. Upcoming lines use a darker shade.",
                () => p.Current, v => p.Current = v),
            Color("Highlight", "Set the color of sung syllables when chart colors are off or unavailable.",
                () => p.Highlight, v => p.Highlight = v),
            Color("Outline", "Choose the border color around both normal and highlighted lyrics.",
                () => p.Stroke, v => p.Stroke = v),
            Color("Furigana", "Set the color of the small readings above the lyrics. Theme follows the lyric color.",
                () => p.ReadingColor, v => p.ReadingColor = v),
            Color("Emphasis", "Choose the highlight for freestyle and rap notes set to Color under Effects.",
                () => p.Emphasis, v => p.Emphasis = v, Defaults.Lyrics.Emphasis)
        ];
    }

    Option[] Effects()
    {
        var p = Preferences;
        return [
            Toggle("Highlight duration", "Keep each syllable highlighted until it ends or until the line ends.",
                s => s.Progressive, value => settings.Progressive = value, "Whole line", "Current syllable"),
            new("Lyric jump", "Lift every syllable or just the first one after a pause of at least 1.5 seconds.",
                () => JumpLabels[(int)settings.LyricJump], CycleLyricJump, () => settings.LyricJump = Defaults.LyricJump),
            new("Lyric jump height", "Set how far syllables rise before their cue, from 1 to 100 pixels.",
                () => $"{settings.LyricJumpHeight} px", step => settings.LyricJumpHeight += step,
                () => settings.LyricJumpHeight = Defaults.LyricJumpHeight),
            Mode("Highlight transition", "Change color instantly, sweep across each syllable or fade the highlight in.",
                () => p.Highlighting, v => p.Highlighting = v),
            Count("Highlight zoom", "Enlarge syllables as you sing them. Choose 100% to keep the text size fixed.",
                () => p.Zoom, v => p.Zoom = v, 100, 150, 110),
            Mode("Line transition", "Slide the next line into place, fade it in or switch lines instantly.",
                () => p.Transition, v => p.Transition = v),
            Mode("Freestyle", "Mark freestyle passages with italics, bold text or the emphasis color.",
                () => p.Freestyle, v => p.Freestyle = v, NoteStyle.Italic),
            Mode("Golden notes", "Add a glow or sparkles while singing notes marked as golden in the chart.",
                () => p.Golden, v => p.Golden = v),
            Mode("Rap", "Mark rap passages with italics, bold text or the emphasis color.",
                () => p.Rap, v => p.Rap = v)
        ];
    }

    Option[] Languages()
    {
        var p = Preferences;
        return [
            Mode("Primary lyrics", "Sing from the original text, romanization or phonetic readings when available.",
                () => p.Primary, v => p.Primary = v),
            Switch("Furigana", "Show pronunciation guides above words that have readings in the chart.",
                () => p.Furigana, v => p.Furigana = v, true),
            Count("Furigana size", "Set the size of pronunciation guides relative to the main lyrics.",
                () => p.ReadingSize, v => p.ReadingSize = v, 30, 80, 50),
            Mode("Furigana highlight", "Use each reading's timing, follow the word below it or keep the reading unlit.",
                () => p.ReadingHighlight, v => p.ReadingHighlight = v),
            Mode("Secondary lyrics", "Show a translation or romanization below the current line when available.",
                () => p.Secondary, v => p.Secondary = v),
            Field("Secondary language", "Use a language tag such as en or zh-Hans. Leave blank for automatic.",
                () => p.Language, v => p.Language = v),
            Count("Secondary size", "Set the size of the translation or romanization relative to the main lyrics.",
                () => p.SecondarySize, v => p.SecondarySize = v, 40, 100, 65)
        ];
    }

    Option[] ChartStyling()
    {
        var p = Preferences;
        return [
            Choice("Use chart colors", "Highlight-only keeps your text color. All also uses chart colors for unsung and upcoming lyrics.",
                () => p.ChartColors, v => p.ChartColors = v, ChartColorMode.Off, Enum.GetValues<ChartColorMode>(),
                mode => mode == ChartColorMode.HighlightOnly ? "Highlight-only" : mode.ToString()),
            Switch("Chart positions", "Use the chart’s placement and display times in place of singer panels and automatic previews.",
                () => p.ChartPositions, v => p.ChartPositions = v),
            Switch("Chart emphasis", "Allow italic and bold text from the chart. A fixed font weight overrides bold cues.",
                () => p.ChartEmphasis, v => p.ChartEmphasis = v, true),
            Switch("Chart fonts", "Use the chart’s font, weight and outline. Set Lyric font to Theme. Your own overrides still apply.",
                () => p.ChartFonts, v => p.ChartFonts = v),
            Switch("Chart highlights", "Let the chart highlight each syllable all at once or from left to right. Colors stay the same.",
                () => p.ChartHighlight, v => p.ChartHighlight = v),
            Switch("Chart animations", "Allow the chart to lift individual syllables in addition to your Lyric jump setting.",
                () => p.ChartAnimations, v => p.ChartAnimations = v)
        ];
    }
}
