namespace Karaokous;

// Keep the chart, chosen voices and original guest request together. The
// request stays in the queue until audio opens successfully.
internal sealed class SongSelection
{
    public Song Song { get; private set; }
    public Chart Chart { get; private set; }
    public Request? Request { get; }

    public int? PartIndex { get; set; }
    public Part[] Voices => PartIndex is int index ? [Chart.Parts[index]] : Chart.Parts;

    public SongSelection(string file, Request? request)
    {
        (Song, Chart) = Charts.Read(file);
        Request = request;
    }

    public void Reload()
    {
        (Song, Chart) = Charts.Read(Song.File);
        if (PartIndex >= Chart.Parts.Length) PartIndex = null;
    }
}
