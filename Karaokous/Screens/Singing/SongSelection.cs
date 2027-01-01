namespace Karaokous;

/// <summary>
/// Holds the chart, guest request and chosen parts while the singer decides how to perform.
/// </summary>
internal sealed class SongSelection
{
    public Song Song { get; private set; }
    public Chart Chart { get; private set; }
    public Request? Request { get; }

    /// <summary>True for both a queued request and a song picked by playlist autoplay.</summary>
    public bool FromPlaylist { get; }

    public int? PartIndex { get; set; }

    /// <summary>Parts selected for simultaneous display in the performance.</summary>
    public Part[] Voices => PartIndex is int index ? [Chart.Parts[index]] : Chart.Parts;

    /// <summary>Reads the chosen chart and associates it with an optional waiting request.</summary>
    /// <param name="file">Path to the selected chart.</param>
    /// <param name="request">Queued request to claim once playback starts, if any.</param>
    /// <param name="autoplay">True when the playlist picked the song after the queue emptied.</param>
    /// <param name="repository">Catalog identity for a song selected directly in the browser.</param>
    public SongSelection(string file, Request? request, bool autoplay = false, string? repository = null)
    {
        (Song, Chart) = Read(file, request?.Song.Repository ?? repository);
        Request = request;
        FromPlaylist = request != null || autoplay;
    }

    // Keep the catalog's repository identity when rereading the manifest.
    static (Song, Chart) Read(string file, string? repository)
    {
        var (song, chart) = Charts.Read(file);
        return (repository == null ? song : song with { Repository = repository }, chart);
    }

    /// <summary>Rereads an edited chart and reconciles the previously selected voices.</summary>
    public void Reload()
    {
        (Song, Chart) = Read(Song.File, Song.Repository);

        if (PartIndex >= Chart.Parts.Length)
            PartIndex = null;
    }
}
