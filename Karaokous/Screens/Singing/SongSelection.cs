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
    /// <param name="selected">Catalog recording already checked for playback.</param>
    public SongSelection(string file, Request? request, bool autoplay = false, Song? selected = null)
    {
        (Song, Chart) = Charts.Read(file, selected ?? request?.Song);
        Request = request;
        FromPlaylist = request != null || autoplay;
    }

    /// <summary>Rereads an edited chart and reconciles the previously selected voices.</summary>
    public void Reload()
    {
        var (song, chart) = Charts.Read(Song.File);
        Song = song with { Repository = Song.Repository };
        Chart = chart;

        if (PartIndex >= Chart.Parts.Length)
            PartIndex = null;
    }
}
