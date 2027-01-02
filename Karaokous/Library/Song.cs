using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>
/// One timed fragment of a word. Times are in seconds relative to the backing track.
/// </summary>
/// <param name="Start">Time in seconds when the note begins.</param>
/// <param name="End">Time in seconds when the note ends.</param>
/// <param name="Text">Lyric fragment, including spaces used to identify word boundaries.</param>
/// <param name="Pitch">Chart pitch used for the optional guide tone.</param>
/// <param name="Italic">Slanted emphasis, including rap and freestyle passages.</param>
/// <param name="Bold">Local emphasis in the source lyrics.</param>
/// <param name="Underline">Underline this fragment when emphasis is enabled.</param>
internal sealed record Syllable(double Start, double End, string Text, double? Pitch = null,
    bool Italic = false, bool Bold = false, bool Underline = false)
{
    /// <summary>Independently timed pronunciation guides attached to this syllable.</summary>
    public Syllable[] Reading { get; init; } = [];
}

/// <summary>A chart line whose first and last syllables determine its visible time span.</summary>
/// <param name="Notes">Syllables in singing order with word spacing preserved.</param>
internal sealed record Phrase(Syllable[] Notes)
{
    /// <summary>Optional alternate script with its own syllable timings.</summary>
    public Syllable[] Romanization { get; init; } = [];

    /// <summary>Whether the chart assigns this line to multiple singers.</summary>
    public bool Shared { get; init; }

    /// <summary>Marks drawn outside the timed syllables to identify the singers.</summary>
    public string SingerSymbols { get; init; } = "";

    /// <summary>Optional accent for this particular group of singers.</summary>
    public string? GroupColor { get; init; }
    public double Start => Notes[0].Start;
    public double End => Notes[^1].End;
}

/// <summary>One singer’s phrases in start order, including shared and simultaneous lines.</summary>
/// <param name="Name">Singer or role shown in the picker.</param>
/// <param name="Lines">Phrases in ascending onset order.</param>
internal sealed record Part(string Name, Phrase[] Lines)
{
    /// <summary>Whether this part supports the leads without contributing to the lead count.</summary>
    public bool Backing { get; init; }

    /// <summary>Optional chart accent for this singer.</summary>
    public string? Color { get; init; }
}

/// <summary>A line on the recording clock, independent of how the singer phrases are divided.</summary>
/// <param name="Start">Start time in seconds.</param>
/// <param name="End">End time in seconds.</param>
/// <param name="Language">Language tag used to select captions.</param>
/// <param name="Text">Caption text including any line breaks.</param>
internal sealed record Translation(double Start, double End, string Language, string Text);

/// <summary>Original ASS or SSA script and the folder used to find its fonts.</summary>
/// <param name="Text">Unmodified subtitle script.</param>
/// <param name="Folder">Optional chart directory containing the fonts subdirectory.</param>
internal sealed record SubtitleSource(string Text, string? Folder);

/// <summary>Timed vocal parts and section markers used for lyric layout and seeking.</summary>
/// <param name="Parts">Vocal parts in singer order.</param>
/// <param name="Sections">Section start times in seconds, used by the skip shortcuts.</param>
internal sealed record Chart(Part[] Parts, double[] Sections)
{
    /// <summary>Captions in all available languages on the recording clock.</summary>
    public Translation[] Translations { get; init; } = [];

    /// <summary>Source for native subtitle rendering, or null for lyrics-only charts.</summary>
    public SubtitleSource? Subtitles { get; init; }
}

/// <summary>Persisted selection of local, connected or locally playable songs.</summary>
/// <remarks>
/// Values are persisted in the host profile. The browser has its own display order.
/// </remarks>
internal enum SongSource { Both, Local, Remote, LocalCached }

/// <summary>Catalog metadata and resolved media paths for one playable chart.</summary>
/// <param name="File">Chart path or distinct key for a generated mix.</param>
/// <param name="Artist">Display artist.</param>
/// <param name="Title">Display title.</param>
/// <param name="Audio">Path of the selected recording, which may still need downloading.</param>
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

    /// <summary>Duration supplied by the catalog in seconds, or zero when unknown.</summary>
    public double Duration { get; init; }

    /// <summary>Comma-separated Mugen collections used by the browser filter.</summary>
    public string Collection { get; init; } = "";

    /// <summary>Karaoke Mugen's chart UUID, shared by copies of the same manifest.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MugenId { get; init; }

    /// <summary>Connected catalog identity. A cached recording still belongs to its remote catalog.</summary>
    public string? Repository { get; init; }

    /// <summary>Whether this chart came from a connected catalog, even after download.</summary>
    [JsonIgnore] public bool IsRemote => Repository != null;

    /// <summary>Source recording retained for a generated repository mix.</summary>
    [JsonIgnore] public string? OriginalAudio { get; init; }

    /// <summary>Recording supplying video or embedded cover art.</summary>
    [JsonIgnore] public string SourceMedia => OriginalAudio ?? Audio;

    /// <summary>Whether a local song or all required files for a remote song are available.</summary>
    [JsonIgnore]
    public bool Available => !IsRemote || System.IO.File.Exists(Audio) &&
        (OriginalAudio == null || System.IO.File.Exists(OriginalAudio));

    /// <summary>Starting tempo in beats per minute from the chart's BPM tag.</summary>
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

    /// <summary>Test one song. Reuse a SongQuery when filtering a whole catalog.</summary>
    /// <param name="query">Unordered search terms.</param>
    /// <returns>True if all search terms occur in the song metadata.</returns>
    public bool Matches(string query) => new SongQuery(query).Matches(this);
}
