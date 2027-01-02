using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>Read earlier profile fields while saving only the current lyric preferences.</summary>
internal sealed partial class LyricPreferences : IJsonOnDeserialized
{
    // Earlier profiles stored a percentage of the original 88% shadow strength.
    [JsonPropertyName("ShadowOpacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public int LegacyShadowStrength
    {
        init => ShadowOpacity = (int)Math.Round(Math.Clamp(value, 0, 100) * DefaultShadowOpacity / 100d);
    }

    [JsonPropertyName("SingerSymbols"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public bool LegacySingerSymbols
    {
        init => SingerSymbols = value ? SingerStyleMode.Chart : SingerStyleMode.Off;
    }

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
}
