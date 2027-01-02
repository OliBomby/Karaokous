using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed partial class SettingsOptions
{
    LyricPreferences Preferences => settings.Lyrics;

    /// <summary>Groups lyric controls by what they change on stage.</summary>
    /// <returns>Submenus shown under Lyrics.</returns>
    Section[] LyricSections() =>
    [
        new("Layout", "Choose lyric placement, line transitions and how many lines to preview.", Layout()),
        new("Appearance", "Adjust the font, size, outline and shadow.", Appearance()),
        new("Colors", "Choose a color for each element or keep the theme color.", Colors()),
        new("Effects", "Adjust highlights, lyric jumps and text emphasis.", Effects()),
        new("Pronunciation", "Choose readings, romanization and translations for Karaokous lyrics.", Pronunciation())
    ];

    /// <summary>Offers chart-only and generated singer identifiers in a stable order.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <returns>Option for choosing how to identify singers.</returns>
    static Option SingerStyle(string title, string hint, Func<SingerStyleMode> read, Action<SingerStyleMode> write,
        SingerStyleMode initial) => Choice(title, hint, read, write, initial,
            [SingerStyleMode.Off, SingerStyleMode.Chart, SingerStyleMode.ChartAndGenerated],
            value => value == SingerStyleMode.ChartAndGenerated ? "Chart + generated" : value.ToString());

    /// <summary>Connects a color preference to the named palette.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <returns>Color picker including the theme choice.</returns>
    static Option Color(string title, string hint, Func<string> read, Action<string> write, string initial = "") =>
        Choice(title, hint, read, write, initial, LyricColors.Choices, LyricColors.Label);

    /// <summary>Binds panel placement, preview timing and wrapping preferences.</summary>
    /// <returns>Controls shown on the Layout page.</returns>
    Option[] Layout()
    {
        var p = Preferences;
        return [
            Mode("Rendering mode", "Karaokous uses this preview. Press F8 while singing to switch to the original ASS or SSA subtitles.",
                () => p.Rendering, v => p.Rendering = v),
            Mode("Singer layout", "Combined splits overlapping voices into cells. Automatic combines 3+ singers when colors are on.",
                () => p.Layout, v => p.Layout = v),
            Toggle("Lyric position", "Place lyrics at the bottom or in the center, including when Combined uses one cell.",
                s => s.Centered, value => settings.Centered = value, "Center", "Bottom"),
            Mode("Line transition", "Slide moves lines up. Fade and Instant keep each line in place and reuse rows in turn.",
                () => p.Transition, v => p.Transition = v),
            Count("Upcoming lines", "Choose how many lines to preview. Overlapping lyrics can add temporary rows.",
                () => p.Upcoming, v => p.Upcoming = v, 0, 2, 1, 1, ""),
            new("Preview time", "How early lyrics can appear in Karaokous mode. Set to 0 to show lines only when singing starts.",
                () => $"{p.PreviewSeconds:0.#} s", step => p.PreviewSeconds += .5 * step,
                () => p.PreviewSeconds = Defaults.Lyrics.PreviewSeconds),
            Toggle("Dynamic word wrap", "Split long lyrics into shorter lines when possible. Otherwise, shrink the text to fit.",
                s => s.Wrap, value => settings.Wrap = value),
            Count("Line spacing", "Adjust the vertical distance between lyric lines.",
                () => p.Spacing, v => p.Spacing = v, 75, 150, 100)
        ];
    }

    /// <summary>Binds the stage font, outline and shadow preferences.</summary>
    /// <returns>Controls shown on the Appearance page.</returns>
    Option[] Appearance()
    {
        var p = Preferences;
        return [
            new("Lyric font size", "Resize lyrics for all singers. Use Ctrl + or Ctrl - while singing and Ctrl 0 to reset.",
                () => $"{settings.LyricSize}%", settings.ChangeLyricSize,
                () => settings.LyricSize = Defaults.LyricSize),
            Choice("Lyric font", "Choose a font for Karaokous mode. Custom fonts use their own word spacing.",
                () => p.Font, v => p.Font = v, "", ["", .. display.Canvas.Text.Fonts.Families], v => v == "" ? "Theme" : v),
            Choice("Font weight", "Choose how bold the letters look. Theme uses the default weight.",
                () => p.Weight, v => p.Weight = v, 0, [0, 400, 500, 700, 800],
                n => n switch { 400 => "Regular", 500 => "Medium", 700 => "Bold", 800 => "Extra bold", _ => "Theme" }),
            Choice<(int Width, bool Outside)>("Outline thickness",
                "Outside keeps the full letter. Centered covers its edge. Theme uses Outside for custom fonts.",
                () => (p.Outline, p.OutsideOutline), v => (p.Outline, p.OutsideOutline) = v,
                (Defaults.Lyrics.Outline, Defaults.Lyrics.OutsideOutline),
                [(-1, false), (0, false), (1, true), (3, true), (4, true), (6, true),
                    (1, false), (3, false), (4, false), (6, false)], OutlineLabel),
            Count("Shadow opacity", "0% turns the shadow off. At 100% the center is fully opaque.",
                () => settings.Shadow ? p.ShadowOpacity : 0, SetShadow, 0, 100, LyricPreferences.DefaultShadowOpacity, 1)
        ];
    }

    /// <summary>Formats the special theme and disabled options as well as explicit outlines.</summary>
    /// <param name="choice">Outline width and whether the stroke sits outside the letters.</param>
    /// <returns>Menu label describing the weight and placement.</returns>
    static string OutlineLabel((int Width, bool Outside) choice)
    {
        if (choice.Width < 0)
            return "Theme";
        if (choice.Width == 0)
            return "Off";

        string weight = choice.Width switch { 1 => "Thin", 3 => "Medium", 4 => "Thick", _ => "Extra thick" };
        return weight + (choice.Outside ? " (outside)" : " (centered)");
    }

    /// <summary>Keeps the last nonzero opacity when turning the shadow off.</summary>
    /// <param name="percent">Requested opacity from zero to 100.</param>
    void SetShadow(int percent)
    {
        settings.Shadow = percent > 0;
        if (settings.Shadow)
            Preferences.ShadowOpacity = percent;
    }

    /// <summary>Binds base colors, highlight colors and singer identifiers.</summary>
    /// <returns>Controls shown on the Colors page.</returns>
    Option[] Colors()
    {
        var p = Preferences;
        return [
            Color("Lyrics", "Set the text color before each cue. Upcoming lines use a darker shade.",
                () => p.Current, v => p.Current = v),
            Color("Highlight", "Set the color of sung syllables and shared lines.",
                () => p.Highlight, v => p.Highlight = v),
            Color("Outline", "Choose the border color around both normal and highlighted lyrics.",
                () => p.Stroke, v => p.Stroke = v),
            Color("Furigana", "Set the color of the small readings above the lyrics. Theme follows the lyric color.",
                () => p.ReadingColor, v => p.ReadingColor = v),
            SingerStyle("Singer colors", "Use chart colors or fill gaps with signature and generated colors. Combined always fills gaps.",
                () => p.SingerColors, v => p.SingerColors = v, Defaults.Lyrics.SingerColors),
            SingerStyle("Singer symbols", "Combined layout only. Use chart symbols or generate missing ones for each singer.",
                () => p.SingerSymbols, v => p.SingerSymbols = v, Defaults.Lyrics.SingerSymbols)
        ];
    }

    /// <summary>Binds syllable animation, highlighting and text emphasis.</summary>
    /// <returns>Controls shown on the Effects page.</returns>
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
            Switch("Text emphasis", "Use bold, italic and underlined lyrics. UltraStar rap and freestyle are italic.",
                () => p.TextEmphasis, v => p.TextEmphasis = v, true)
        ];
    }

    // Put common choices first, then offer the other language codes supported by the runtime.
    static readonly string[] TranslationLanguages = new[] { "en", "ja", "es", "fr", "de", "nl", "pt", "it", "zh", "ko" }
        .Concat(System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.NeutralCultures)
            .Select(c => c.TwoLetterISOLanguageName).Where(code => code != "iv").Order())
        .Distinct().ToArray();

    /// <summary>Binds alternate scripts, pronunciation guides and translation preferences.</summary>
    /// <returns>Controls shown on the Pronunciation page.</returns>
    Option[] Pronunciation()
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
            Switch("Romanization below", "Show romanization below current and upcoming lines. Syllables highlight as you sing.",
                () => p.RomanizationBelow, v => p.RomanizationBelow = v),
            Switch("Translation above", "Show line translations in Karaokous mode when the chart includes your language.",
                () => p.TranslationAbove, v => p.TranslationAbove = v),
            Mode("Translation position", "Place translations near the top or bottom of the screen.",
                () => p.TranslationPosition, v => p.TranslationPosition = v),
            Choice("Translation language", "Choose a language code. No translation appears if the chart has no match.",
                () => p.TranslationLanguage, v => p.TranslationLanguage = v, "en", TranslationLanguages, code => code),
            Count("Translation size", "Set the translation size relative to the main lyrics.",
                () => p.TranslationSize, v => p.TranslationSize = v, 30, 100, 70)
        ];
    }
}
