namespace Karaokous;

/// <summary>Named lyric color choices. Empty uses the theme.</summary>
internal static class LyricColors
{
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = "Theme",
        ["#FF4040"] = "Red",
        ["#508BFF"] = "Blue",
        ["#44D050"] = "Green",
        ["#FFFF00"] = "Yellow",
        ["#FFAA66"] = "Orange",
        ["#FF80B5"] = "Pink",
        ["#C49BFF"] = "Lavender",
        ["#03FCF8"] = "Cyan",
        ["#72E89C"] = "Mint",
        ["#FFD966"] = "Gold",
        ["#FFFFFF"] = "White",
        ["#D3D7CF"] = "Light gray",
        ["#000000"] = "Black"
    };

    /// <summary>Color values in menu order, starting with the empty theme choice.</summary>
    public static readonly string[] Choices = [.. Names.Keys];

    /// <summary>Preserves non-preset values saved by earlier versions.</summary>
    /// <param name="value">Saved theme or RGB choice.</param>
    /// <returns>Preset name, or Custom for an unlisted color.</returns>
    public static string Label(string value) => Names.GetValueOrDefault(value, "Custom");
}
