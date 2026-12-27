using System.Globalization;

namespace Karaokous;

// The browser owns the filtered list and cursor. The desktop decides when a
// selection should play a preview, enter the queue, or start a performance.
internal sealed class SongBrowser(Catalog catalog, Settings settings)
{
    internal enum Row { Playlist, Songs, Sort, Filter, Details }

    record SortOrder(string Label, Func<IEnumerable<Song>, IEnumerable<Song>> Apply);
    record Filter(string Label, Func<Song, bool> Matches);

    readonly SortOrder[] orders =
    [
        new("Artist", songs => songs), // Catalog already sorts by artist, title and file.
        new("Title", songs => songs.OrderBy(song => song.Title)),
        new("Edition", songs => songs.OrderBy(song => song.Edition)),
        new("Genre", songs => songs.OrderBy(song => song.Genre)),
        new("Language", songs => songs.OrderBy(song => song.Language)),
        new("Year", songs => songs.OrderBy(song => song.Year)),
        new("Most sung", songs => songs.OrderByDescending(song => settings.Plays.GetValueOrDefault(song.File))),
        new("Random", songs => songs.OrderBy(_ => Random.Shared.Next()))
    ];

    readonly Filter[] filters =
    [
        new("All songs", _ => true),
        new("Solo", song => song.Voices == 1),
        new("Duets and groups", song => song.Voices > 1),
        new("Favorites", song => settings.Favorites.Contains(song.File))
    ];

    Song[] visible = [];
    string search = "";
    int order;
    int filter;

    public Row Focus { get; private set; } = Row.Songs;
    public int Index { get; private set; }
    public int Count => visible.Length;
    public Song? Selected => visible.ElementAtOrDefault(Index);

    // Apply the current flags when picking a song. A host may have marked a song
    // broken during playback, after the visible list was built.
    public Song? PickForAutoplay()
    {
        var candidates = settings.Broken.Count == 0
            ? visible
            : visible.Where(song => !settings.Broken.Contains(song.File)).ToArray();

        return candidates.Length == 0 ? null : candidates[Random.Shared.Next(candidates.Length)];
    }

    public void Refresh()
    {
        // Keep the same song selected across rescans and sort changes when possible.
        string? path = Selected?.File;
        var matches = catalog.Songs.Where(song => song.Matches(search) && filters[filter].Matches(song));
        visible = orders[order].Apply(matches).ToArray();
        Index = Math.Max(0, Array.FindIndex(visible, song => song.File == path));
    }

    public void Select(int index) => Index = Math.Clamp(index, 0, Math.Max(0, Count - 1));

    public void FocusSongs() => Focus = Row.Songs;

    public void MoveFocus(int direction)
    {
        int count = Enum.GetValues<Row>().Length;
        Focus = (Row)(((int)Focus + direction + count) % count);
    }

    public void ChangeSort(int direction) => order = (order + direction + orders.Length) % orders.Length;

    public void ChangeFilter(int direction) => filter = (filter + direction + filters.Length) % filters.Length;

    public void Type(string? text)
    {
        if (search.Length < 150) search += text;
        FocusSongs();
    }

    public bool Backspace()
    {
        if (search.Length == 0) return false;

        // Delete a whole user-visible character, including any combining accents.
        int lastCharacter = StringInfo.ParseCombiningCharacters(search)[^1];
        search = search[..lastCharacter];
        return true;
    }

    public bool ClearSearchOrFilter()
    {
        if (search.Length > 0) search = "";
        else if (filter != 0) filter = 0;
        else return false;

        return true;
    }

    public void Draw(Canvas canvas, Stage? preview, Playlist queue)
    {
        var song = Selected;
        if (preview != null && preview.Song == song)
            preview.Draw();
        else
            canvas.Background(canvas.Image(song?.Background ?? "songs_bg_default.svg"));

        canvas.Background(canvas.Image("songs_bg_ground.svg"));
        canvas.Background(canvas.Image("songs_bg.svg"));
        canvas.Text.Label("songs_song", Title(song), 44, canvas.Height / 2 + 71, 1250);

        if (song != null)
        {
            DrawCovers(canvas);
            canvas.VoiceIcons(song.Voices);
        }

        PlaylistView.DrawCovers(canvas, queue.Snapshot(PlaylistView.VisibleCovers), stacked: true);
        string caption = Caption(song, queue.Count);
        canvas.Text.Label("songs_order", caption, 718, canvas.Height - 42, 1180, center: true);
    }

    string Title(Song? song)
    {
        if (song == null)
            return catalog.Songs.Length == 0 ? "Drop your song folder here" : "No matching songs";

        string title = $"{song.Artist}: {song.Title}";
        if (settings.Favorites.Contains(song.File)) title += " ★";
        if (settings.Broken.Contains(song.File)) title += "  [Broken]";
        return title;
    }

    string Caption(Song? song, int queueCount)
    {
        string query = search == "" ? "<type to search>" : search;
        return Focus switch
        {
            Row.Playlist => $"Playlist ({queueCount})   ↵ open",
            Row.Sort => $"←  Sort by {orders[order].Label}  →",
            Row.Filter => $"←  {filters[filter].Label}  →",
            Row.Details => $"{song?.Genre}   {song?.Year}   {song?.Language}   {song?.Creator}",
            _ => $"{query}  ↔ songs   ↕ options"
        };
    }

    void DrawCovers(Canvas canvas)
    {
        const int center = 562;
        const int spacing = 204;
        double baseline = canvas.Height - 47;

        // Keep two covers to the left and four to the right of the selection.
        int first = Math.Max(0, Index - 2);
        int last = Math.Min(Count - 1, Index + 4);
        for (int i = first; i <= last; i++)
        {
            var song = visible[i];
            var cover = canvas.Image(song.Cover ?? song.Background ?? "no_cover.svg");
            if (cover == null) continue;

            bool selected = i == Index;
            double width = (selected ? 198 : 172) * Math.Min(1, cover.Aspect);
            double height = width / cover.Aspect;
            double left = center + (i - Index) * spacing - width / 2;

            canvas.Draw(cover, left, baseline - height, width, height, selected ? 1 : .72);
            canvas.Draw(cover, left, baseline, width, height, .32);
        }
    }
}
