namespace Karaokous;

// Keep the chart, chosen voices and original guest request together. The
// request stays in the queue until audio opens successfully.
internal sealed class SongSelection
{
    public Song Song { get; private set; }
    public Chart Chart { get; private set; }
    public Request? Request { get; }

    // The menu reserves row zero for all voices together.
    int row;
    public Part[] Voices => row == 0 ? Chart.Parts : [Chart.Parts[row - 1]];

    public SongSelection(string file, Request? request)
    {
        (Song, Chart) = Charts.Read(file);
        Request = request;
    }

    public void Reload()
    {
        (Song, Chart) = Charts.Read(Song.File);
        if (row > Chart.Parts.Length) row = 0;
    }

    public void Move(int direction)
    {
        int count = Chart.Parts.Length + 1;
        row = (row + direction + count) % count;
    }

    public void Draw(Canvas canvas)
    {
        string[] labels = ["All voices", .. Chart.Parts.Select(part => part.Name)];
        MenuList.Draw(canvas, Song.Caption, labels, row, "Select a vocal part, then press Enter");
    }
}
