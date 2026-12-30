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

    public static readonly string[] Choices = [.. Names.Keys];

    // Preserve colors saved by older versions even when they aren't one of the presets.
    public static string Label(string value) => Names.GetValueOrDefault(value, "Custom");
}
