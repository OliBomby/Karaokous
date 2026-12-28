namespace Karaokous;

/// <summary>
/// Holds the chart, guest request and chosen parts while the singer decides how to perform.
/// </summary>
internal sealed class SongSelection
{
    public Song Song { get; private set; }
    public Chart Chart { get; private set; }
    public Request? Request { get; }
    public bool FromPlaylist { get; }

    public int? PartIndex { get; set; }

    /// <summary>Parts selected for simultaneous display in the performance.</summary>
    public Part[] Voices => PartIndex is int index ? [Chart.Parts[index]] : Chart.Parts;

    /// <summary>Reads the chosen chart and associates it with an optional waiting request.</summary>
    public SongSelection(string file, Request? request, bool autoplay = false)
    {
        (Song, Chart) = Charts.Read(file);
        Request = request;
        FromPlaylist = request != null || autoplay;
    }

    /// <summary>Rereads an edited chart and reconciles the previously selected voices.</summary>
    public void Reload()
    {
        (Song, Chart) = Charts.Read(Song.File);

        if (PartIndex >= Chart.Parts.Length)
            PartIndex = null;
    }
}
