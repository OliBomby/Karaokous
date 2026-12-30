using System.Globalization;
using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>
/// One timed fragment of a word. Times are in seconds relative to the backing track.
/// </summary>
/// <param name="Start">Time in seconds when the note begins.</param>
/// <param name="End">Time in seconds when the note ends.</param>
/// <param name="Text">Lyric fragment, including spaces used to identify word boundaries.</param>
/// <param name="Pitch">Chart pitch used for the optional guide tone.</param>
/// <param name="Freestyle">Whether the chart marks this syllable as freestyle.</param>
internal sealed record Syllable(double Start, double End, string Text, double? Pitch = null, bool Freestyle = false)
{
    public bool Golden { get; init; }
    public bool Rap { get; init; }
    public Syllable[] Reading { get; init; } = [];
    public LyricHints? Hints { get; init; }
}

/// <summary>Optional suggestions. No embedded scripts or drawing commands reach the renderer.</summary>
internal sealed record LyricHints(string? Font = null, string? Color = null, int? Weight = null,
    bool Italic = false, HighlightTransition? Transition = null, bool Jump = false, ChartOutline Outline = default,
    string? TextColor = null, string? HighlightColor = null)
{
    public bool Bold => Weight >= 700;
}

/// <summary>Font size is a reference for scaling the outline. The player still controls lyric size.</summary>
internal readonly record struct ChartOutline(double? Width, string? Color, double? FontSize = null);

internal sealed record AlternateText(string Language, bool Romanized, Syllable[] Notes);

/// <summary>A chart line whose first and last syllables determine its visible time span.</summary>
internal sealed record Phrase(Syllable[] Notes)
{
    public AlternateText[] Alternatives { get; init; } = [];
    public ChartPosition? Position { get; init; }
    public bool Shared { get; init; }
    public double Start => Notes[0].Start;
    public double End => Notes[^1].End;
}

/// <summary>Named vocal line assigned to one singer, including any shared duet phrases.</summary>
internal sealed record Part(string Name, Phrase[] Lines)
{
    /// <summary>When one voice needs multiple rows, zero is the main row and higher numbers are overlaps.</summary>
    public int? OverlapIndex { get; init; }
    public bool Backing { get; init; }
    public string? Color { get; init; }
}

/// <summary>Timed vocal parts and section markers used for lyric layout and seeking.</summary>
/// <param name="Parts">Vocal parts in singer order.</param>
/// <param name="Sections">Section start times in seconds, used by the skip shortcuts.</param>
internal sealed record Chart(Part[] Parts, double[] Sections);

// Values are persisted in the host profile. The browser has its own display order.
internal enum SongSource { Both, Local, Remote, LocalCached }

/// <summary>Catalog metadata and resolved media paths for one playable chart.</summary>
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
    public double Duration { get; init; }
    public string Collection { get; init; } = "";

    /// <summary>Connected catalog identity. A cached recording still belongs to its remote catalog.</summary>
    public string? Repository { get; init; }
    [JsonIgnore] public bool IsRemote => Repository != null;
    [JsonIgnore] public bool Available => !IsRemote || System.IO.File.Exists(Audio);

    public double Bpm { get; init; }

    /// <summary>Offset in seconds between the backing track and the video.</summary>
    public double VideoGap { get; init; }

    /// <summary>Chart-defined starting position in seconds.</summary>
    public double Start { get; init; }

    /// <summary>Optional cutoff in seconds. Zero lets the recording play to its natural end.</summary>
    public double End { get; init; }

    /// <summary>A chart may stop playback early, but cannot extend the recording.</summary>
    public double PlaybackLimit(double duration) => End > 0 && (duration <= 0 || End < duration) ? End : duration;

    /// <summary>Preferred recording position in seconds for browser previews.</summary>
    public double Preview { get; init; }
    public int Voices { get; init; }

    /// <summary>
    /// Chart identifier shared with the phone client, independent of the playlist entry ID.
    /// </summary>
    public long Id { get; init; }

    [JsonIgnore] public string Caption => $"{Artist} - {Title}";

    /// <summary>
    /// Tests the searchable song metadata against a query without requiring exact accent marks.
    /// </summary>
    public bool Matches(string query)
    {
        if (query.Length == 0)
            return true;

        var text = $"{Artist}\n{Title}\n{Genre}\n{Edition}\n{Language}\n{Collection}\n{File}";

        return CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth) >= 0;
    }
}
