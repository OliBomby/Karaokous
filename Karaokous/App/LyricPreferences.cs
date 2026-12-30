using System.Text.Json.Serialization;

namespace Karaokous;

internal enum HighlightTransition { Instant, Wipe, Fade }
internal enum LineTransition { Slide, Fade, Instant }
internal enum PrimaryText { Original, Romanization, Reading }
internal enum SecondaryText { Off, Translation, Romanization }
internal enum ReadingMode { Synchronized, FollowParent, Static }
internal enum BackingMode { Show, Hide, Separate }
internal enum ColorScheme { Theme, Custom, HighContrast }
internal enum SingerPalette { Off, Automatic, Custom, Chart }
internal enum ColorTarget { Highlight, Unhighlighted, Both }
internal enum NameDisplay { Off, Changes, Always }
internal enum GoldenEffect { Off, Glow, Sparkle }
internal enum NoteStyle { Off, Italic, Bold, Color }

/// <summary>Presentation only. Timing, singer identity and alternate text belong to the chart.</summary>
internal sealed class LyricPreferences
{
    public static readonly string[] Palette = ["#03FCF8", "#FF80B5", "#FFD966", "#72E89C", "#C49BFF", "#FFAA66"];
    public string Font { get; set; } = "";
    public int Weight { get; set; }
    public int Outline { get; set; } = -1;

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

    public ColorScheme Scheme { get; set; }
    public string Current { get; set; } = "#FFFFFF";
    public string Preview { get; set; } = "#D3D7CF";
    public string Highlight { get; set; } = "#03FCF8";
    public string Stroke { get; set; } = "#000000";
    public SingerPalette Singers { get; set; } = SingerPalette.Automatic;
    public string[] Colors
    {
        get;
        set => field = Palette.Select((fallback, i) => value?.ElementAtOrDefault(i) ?? fallback).ToArray();
    } = [.. Palette];
    public string Shared { get; set; } = "";
    public ColorTarget Target { get; set; }
    public NameDisplay Names { get; set; } = NameDisplay.Changes;

    public HighlightTransition Highlighting { get; set; }
    public LineTransition Transition { get; set; }
    public int Zoom { get; set => field = Math.Clamp(value, 100, 150); } = 110;
    public NoteStyle Freestyle { get; set; } = NoteStyle.Italic;
    public NoteStyle Rap { get; set; }
    public string Emphasis { get; set; } = "#FFD966";
    public GoldenEffect Golden { get; set; }
    public bool ReducedMotion { get; set; }

    public PrimaryText Primary { get; set; }
    public bool Furigana { get; set; } = true;
    public int ReadingSize { get; set => field = Math.Clamp(value, 30, 80); } = 50;
    public string ReadingColor { get; set; } = "";
    public ReadingMode ReadingHighlight { get; set; }
    public SecondaryText Secondary { get; set; }
    public string Language { get; set; } = "";
    public int SecondarySize { get; set => field = Math.Clamp(value, 40, 100); } = 65;
    public BackingMode Backing { get; set; }

    public bool ChartEmphasis { get; set; } = true;
    public bool ChartFonts { get; set; }
    public bool ChartHighlight { get; set; }
    public bool ChartAnimations { get; set; }

    public AlternateText? Alternative(Phrase line, bool romanized)
    {
        var tracks = line.Alternatives.Where(a => a.Romanized == romanized);
        return tracks.FirstOrDefault(a => a.Language.Equals(Language, StringComparison.OrdinalIgnoreCase))
            ?? tracks.FirstOrDefault();
    }

    public Syllable[] Main(Phrase line)
    {
        if (Primary == PrimaryText.Romanization && Alternative(line, true) is { } roman)
            return roman.Notes;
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
            yield return reading with { Text = value, Hints = note.Hints };
        }
    }
}
