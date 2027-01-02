using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>How the highlight replaces the normal color during a syllable.</summary>
internal enum HighlightTransition { Instant, Wipe, Fade }

/// <summary>How the stage replaces a finished line with its preview.</summary>
internal enum LineTransition { Slide, Fade, Instant }

/// <summary>Edge of the stage reserved for translated captions.</summary>
internal enum TranslationPosition { Top, Bottom }

/// <summary>Script used for the main timed row when available.</summary>
internal enum PrimaryText { Original, Romanization, Reading }

/// <summary>Choice between the lyric renderer and the original subtitle script.</summary>
internal enum RenderingMode { Karaokous, Subtitles }

/// <summary>How multiple lead parts share the stage.</summary>
internal enum SingerLayout { Automatic, Separate, Combined }

/// <summary>Which clock, if any, drives the pronunciation guide highlight.</summary>
internal enum ReadingMode { Synchronized, FollowParent, Static }

/// <summary>Whether singer identifiers come from the chart alone or also use generated fallbacks.</summary>
/// <remarks>
/// Keep the values stored in existing profiles. Automatic colors used value 1.
/// </remarks>
internal enum SingerStyleMode { Off = 0, Chart = 2, ChartAndGenerated = 1 }

/// <summary>Presentation only. Timing, singer identity and alternate text belong to the chart.</summary>
internal sealed class LyricPreferences
{
    /// <summary>Font family override, empty to keep the theme font.</summary>
    public string Font { get; set; } = "";

    /// <summary>Numeric font weight, zero to keep the theme weight.</summary>
    public int Weight { get; set; }

    /// <summary>Border thickness in theme units, with -1 for the theme and zero for no outline.</summary>
    public int Outline { get; set; } = 4;

    /// <summary>Whether the visible border stays outside the letter fill.</summary>
    public bool OutsideOutline { get; set; } = true;

    /// <summary>Default peak shadow opacity as a percentage.</summary>
    public const int DefaultShadowOpacity = 88;

    /// <summary>Peak opacity of the lyric shadow as a percentage.</summary>
    [JsonPropertyName("ShadowOpacityPercent")]
    public int ShadowOpacity { get; set => field = Math.Clamp(value, 0, 100); } = DefaultShadowOpacity;

    /// <summary>Line spacing as a percentage of the theme's default distance.</summary>
    public int Spacing { get; set => field = Math.Clamp(value, 75, 150); } = 100;

    /// <summary>Number of ordinary preview rows, excluding temporary overlaps.</summary>
    public int Upcoming { get; set => field = Math.Clamp(value, 0, 2); } = 1;

    /// <summary>Maximum number of seconds before a line's first cue that it can appear.</summary>
    public double PreviewSeconds { get; set => field = Math.Clamp(value, 0, 10); } = 4;

    /// <summary>Preferred renderer for charts containing a native subtitle track.</summary>
    public RenderingMode Rendering { get; set; }

    /// <summary>Panel arrangement. Explicit combined mode enables colors to distinguish singers.</summary>
    public SingerLayout Layout
    {
        get;
        set
        {
            field = value;
            if (value == SingerLayout.Combined && SingerColors == SingerStyleMode.Off)
                SingerColors = SingerStyleMode.ChartAndGenerated;
        }
    }

    /// <summary>Source of singer accents. Disabling colors switches an explicit combined layout to separate.</summary>
    public SingerStyleMode SingerColors
    {
        get;
        set
        {
            field = value;
            if (value == SingerStyleMode.Off && Layout == SingerLayout.Combined)
                Layout = SingerLayout.Separate;
        }
    } = SingerStyleMode.ChartAndGenerated;

    /// <summary>Source of the marks shown before combined lines.</summary>
    [JsonPropertyName("SingerSymbolMode")]
    public SingerStyleMode SingerSymbols { get; set; } = SingerStyleMode.ChartAndGenerated;

    /// <summary>Keeps the part picker and stage in agreement on singer identification.</summary>
    /// <param name="singers">Number of distinct lead singers, excluding backing parts.</param>
    /// <returns>
    /// True for combined mode with multiple leads, or automatic mode with at least three leads
    /// and singer colors enabled.
    /// </returns>
    public bool UsesCombinedLayout(int singers) => singers > 1 &&
        (Layout == SingerLayout.Combined ||
         Layout == SingerLayout.Automatic && singers > 2 && SingerColors != SingerStyleMode.Off);

    /// <summary>Base lyric color, empty to keep the theme fill.</summary>
    public string Current { get; set; } = "";

    /// <summary>Active color for syllables without a singer accent, empty for the theme.</summary>
    public string Highlight { get; set; } = "";

    /// <summary>Outline color override, empty to keep the theme stroke.</summary>
    public string Stroke { get; set; } = "";

    /// <summary>Transition from the normal to the active syllable color.</summary>
    public HighlightTransition Highlighting { get; set; }

    /// <summary>Movement or fade used when changing lines.</summary>
    public LineTransition Transition { get; set; }

    /// <summary>Maximum highlighted size as a percentage of resting size.</summary>
    public int Zoom { get; set => field = Math.Clamp(value, 100, 150); } = 110;

    /// <summary>Preferred script for the main timed text.</summary>
    public PrimaryText Primary { get; set; }

    /// <summary>Whether to draw pronunciation guides above base syllables.</summary>
    public bool Furigana { get; set; } = true;

    /// <summary>Reading size as a percentage of the main text.</summary>
    public int ReadingSize { get; set => field = Math.Clamp(value, 30, 80); } = 50;

    /// <summary>Optional reading fill, empty to follow the base syllable.</summary>
    public string ReadingColor { get; set; } = "";

    /// <summary>Timing source for the pronunciation guide highlight.</summary>
    public ReadingMode ReadingHighlight { get; set; }

    /// <summary>Whether to show a second script below original or phonetic lyrics.</summary>
    public bool RomanizationBelow { get; set; }

    /// <summary>Whether to reserve space for translations at the chosen edge of the stage.</summary>
    public bool TranslationAbove { get; set; }

    /// <summary>Stage edge used when translations are enabled.</summary>
    public TranslationPosition TranslationPosition { get; set; }

    /// <summary>Preferred language tag for captions, defaulting to English.</summary>
    public string TranslationLanguage { get; set => field = string.IsNullOrWhiteSpace(value) ? "en" : value.Trim(); } = "en";

    /// <summary>Caption size as a percentage of the main lyric size.</summary>
    public int TranslationSize { get; set => field = Math.Clamp(value, 30, 100); } = 70;

    /// <summary>Whether to honor chart bold, italic and underline cues.</summary>
    public bool TextEmphasis { get; set; } = true;

    /// <summary>Selects the primary script without changing the source chart.</summary>
    /// <param name="line">Phrase to display.</param>
    /// <returns>Requested script with original syllables where alternate text is unavailable.</returns>
    public Syllable[] Main(Phrase line)
    {
        if (Primary == PrimaryText.Romanization && line.Romanization.Length > 0)
            return line.Romanization;
        return Primary == PrimaryText.Reading ? line.Notes.SelectMany(Readings).ToArray() : line.Notes;
    }

    /// <summary>Keeps the base word's spacing and emphasis when substituting its reading.</summary>
    /// <param name="note">Base syllable in the source phrase.</param>
    /// <returns>Reading syllables, or the original note if no reading exists.</returns>
    static IEnumerable<Syllable> Readings(Syllable note)
    {
        if (note.Reading.Length == 0)
        {
            yield return note;
            yield break;
        }

        for (int i = 0; i < note.Reading.Length; i++)
        {
            var reading = note.Reading[i];
            string value = reading.Text;
            if (i == 0)
                value = note.Text[..(note.Text.Length - note.Text.TrimStart().Length)] + value;
            if (i == note.Reading.Length - 1)
                value += note.Text[note.Text.TrimEnd().Length..];
            yield return reading with { Text = value, Bold = note.Bold, Italic = note.Italic, Underline = note.Underline };
        }
    }
}
