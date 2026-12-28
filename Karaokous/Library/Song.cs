using System.Globalization;
using System.Text.Json.Serialization;

namespace Karaokous;

// Seconds are relative to the backing track. The user's adjustment is applied
// at display time, so moving a lyric never edits the chart.
internal sealed record Syllable(double Start, double End, string Text, double Pitch = 0);
internal sealed record Phrase(Syllable[] Notes)
{
    public double Start => Notes[0].Start;
    public double End => Notes[^1].End;
}

internal sealed record Part(string Name, Phrase[] Lines);
internal sealed record Chart(Part[] Parts, double[] Sections);

internal sealed record Song(string File, string Artist, string Title, string Audio)
{
    public string Edition { get; init; } = "";
    public string Language { get; init; } = "";
    public string Genre { get; init; } = "";
    public string Creator { get; init; } = "";
    public string ProvidedBy { get; init; } = "";
    public string Comment { get; init; } = "";
    public string Year { get; init; } = "";
    public string? Cover { get; init; }
    public string? Background { get; init; }
    public string? Video { get; init; }
    public string? Vocals { get; init; }
    public string? Instrumental { get; init; }
    public double Bpm { get; init; }
    public double VideoGap { get; init; }
    public double Start { get; init; }
    public double End { get; init; }
    public double Preview { get; init; }
    public int Voices { get; init; }
    public long Id { get; init; }

    [JsonIgnore] public string Caption => $"{Artist} - {Title}";

    public bool Matches(string query)
    {
        if (query.Length == 0) return true;

        var text = $"{Artist}\n{Title}\n{Genre}\n{Edition}\n{Language}\n{File}";
        return CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth) >= 0;
    }
}
