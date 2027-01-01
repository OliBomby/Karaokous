using System.Text.Json.Serialization;

namespace Karaokous;

internal enum HighlightTransition { Instant, Wipe, Fade }
internal enum LineTransition { Slide, Fade, Instant }
internal enum TranslationPosition { Top, Bottom }
internal enum PrimaryText { Original, Romanization, Reading }
internal enum RenderingMode { Karaokous, Subtitles }
internal enum SingerLayout { Automatic, Separate, Combined }
internal enum ReadingMode { Synchronized, FollowParent, Static }
// Keep the values stored in existing profiles. Automatic colors used value 1.
internal enum SingerStyleMode { Off = 0, Chart = 2, ChartAndGenerated = 1 }

/// <summary>Presentation only. Timing, singer identity and alternate text belong to the chart.</summary>
internal sealed class LyricPreferences : IJsonOnDeserialized
{
    public string Font { get; set; } = "";
    public int Weight { get; set; }
    public int Outline { get; set; } = 4;
    public bool OutsideOutline { get; set; } = true;

    public const int DefaultShadowOpacity = 88;

    [JsonPropertyName("ShadowOpacityPercent")]
    public int ShadowOpacity { get; set => field = Math.Clamp(value, 0, 100); } = DefaultShadowOpacity;

    // Earlier profiles stored a percentage of the original 88% shadow strength.
    [JsonPropertyName("ShadowOpacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public int LegacyShadowStrength
    {
        init => ShadowOpacity = (int)Math.Round(Math.Clamp(value, 0, 100) * DefaultShadowOpacity / 100d);
    }

    public int Spacing { get; set => field = Math.Clamp(value, 75, 150); } = 100;
    public int Upcoming { get; set => field = Math.Clamp(value, 0, 2); } = 1;

    public double PreviewSeconds { get; set => field = Math.Clamp(value, 0, 10); } = 4;

    public RenderingMode Rendering { get; set; }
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

    [JsonPropertyName("SingerSymbolMode")]
    public SingerStyleMode SingerSymbols { get; set; } = SingerStyleMode.ChartAndGenerated;

    [JsonPropertyName("SingerSymbols"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacySingerSymbols
    {
        init => SingerSymbols = value ? SingerStyleMode.Chart : SingerStyleMode.Off;
    }

    // The part picker and the stage need the same layout decision to agree
    // on whether every singer needs a distinct color.
    public bool UsesCombinedLayout(int singers) => singers > 1 &&
        (Layout == SingerLayout.Combined ||
         Layout == SingerLayout.Automatic && singers > 2 && SingerColors != SingerStyleMode.Off);

    [JsonPropertyName("ChartColorMode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public int LegacyChartColorMode
    {
        init => SingerColors = value is 1 or 2 ? SingerStyleMode.Chart : SingerStyleMode.Off;
    }

    [JsonPropertyName("ChartColors"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacyChartColors
    {
        init => SingerColors = value ? SingerStyleMode.Chart : SingerStyleMode.Off;
    }

    public string Current { get; set; } = "";
    public string Highlight { get; set; } = "";
    public string Stroke { get; set; } = "";

    public HighlightTransition Highlighting { get; set; }
    public LineTransition Transition { get; set; }
    public int Zoom { get; set => field = Math.Clamp(value, 100, 150); } = 110;
    public PrimaryText Primary { get; set; }
    public bool Furigana { get; set; } = true;
    public int ReadingSize { get; set => field = Math.Clamp(value, 30, 80); } = 50;
    public string ReadingColor { get; set; } = "";
    public ReadingMode ReadingHighlight { get; set; }
    public bool RomanizationBelow { get; set; }
    public bool TranslationAbove { get; set; }
    public TranslationPosition TranslationPosition { get; set; }
    public string TranslationLanguage { get; set => field = string.IsNullOrWhiteSpace(value) ? "en" : value.Trim(); } = "en";
    public int TranslationSize { get; set => field = Math.Clamp(value, 30, 100); } = 70;
    public bool TextEmphasis { get; set; } = true;

    [JsonPropertyName("Secondary"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public int LegacySecondary { init => RomanizationBelow = value == 2; }

    [JsonPropertyName("ChartEmphasis"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacyEmphasis { init => TextEmphasis = value; }

    // Older profiles used one switch to override all of the individual motion settings.
    [JsonPropertyName("ReducedMotion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacyReducedMotion { get; init; }

    // The old master selectors hid the individual color fields when using the theme.
    public enum LegacyScheme { Theme, Custom, HighContrast }
    public enum LegacyPalette { Off, Automatic, Custom, Chart }

    [JsonPropertyName("HighContrast"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacyHighContrast { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public LegacyScheme? Scheme { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public LegacyPalette? Singers { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        // Both versions of the preset overrode chart colors and inherited the main
        // lyric and highlight colors for readings.
        if (LegacyHighContrast || Scheme == LegacyScheme.HighContrast)
        {
            Current = "#FFFFFF";
            Highlight = "#FFFF00";
            Stroke = "#000000";
            ReadingColor = "";
            SingerColors = SingerStyleMode.Off;
            return;
        }

        if (Scheme == LegacyScheme.Theme)
            Current = Highlight = Stroke = "";
        if (Singers == LegacyPalette.Chart)
            SingerColors = SingerStyleMode.Chart;
    }

    public Syllable[] Main(Phrase line)
    {
        if (Primary == PrimaryText.Romanization && line.Romanization.Length > 0)
            return line.Romanization;
        return Primary == PrimaryText.Reading ? line.Notes.SelectMany(Readings).ToArray() : line.Notes;
    }

    // Spaces before and after the base word also separate words in its reading.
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
