using System.Globalization;

namespace Karaokous;

/// <summary>
/// Maintains the library subset, search query and cursor independently of artwork and
/// playback.
/// </summary>
internal sealed class SongBrowser(Catalog catalog, Settings settings)
{
    /// <summary>A focus target in the browser's vertical navigation order.</summary>
    internal enum Row { Playlist, Songs, Sort, Filter, Details }

    /// <summary>A user-facing sort label paired with the corresponding ordering operation.</summary>
    record SortOrder(string Label, Func<IEnumerable<Song>, IEnumerable<Song>> Apply);

    /// <summary>A browser category and the rule for including a song in it.</summary>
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

    /// <summary>Highlighted song, or null when the current search has no matches.</summary>
    public Song? Selected => visible.ElementAtOrDefault(Index);

    /// <summary>
    /// Picks from eligible visible songs without changing manual selection or playing flagged
    /// charts.
    /// </summary>
    public Song? PickForAutoplay()
    {
        var candidates = settings.Broken.Count == 0
            ? visible
            : visible.Where(song => !settings.Broken.Contains(song.File)).ToArray();

        return candidates.Length == 0 ? null : candidates[Random.Shared.Next(candidates.Length)];
    }

    /// <summary>Rebuilds the visible order after a query, filter, sort or catalog change.</summary>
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

    /// <summary>Moves vertically through the available browser rows.</summary>
    public void MoveFocus(int direction)
    {
        int count = Enum.GetValues<Row>().Length;
        Focus = (Row)(((int)Focus + direction + count) % count);
    }

    public void ChangeSort(int direction) => order = (order + direction + orders.Length) % orders.Length;

    public void ChangeFilter(int direction) => filter = (filter + direction + filters.Length) % filters.Length;

    /// <summary>Adds search text and transfers focus to the song row.</summary>
    public void Type(string? text)
    {
        if (search.Length < 150)
            search += text;

        FocusSongs();
    }

    /// <summary>Removes the final text element without leaving a partial Unicode character.</summary>
    public bool Backspace()
    {
        if (search.Length == 0)
            return false;

        // Delete a whole user-visible character, including any combining accents.
        int lastCharacter = StringInfo.ParseCombiningCharacters(search)[^1];
        search = search[..lastCharacter];

        return true;
    }

    /// <summary>Clears the active search or category before leaving the browser.</summary>
    public bool ClearSearchOrFilter()
    {
        if (search.Length > 0)
            search = "";
        else if (filter != 0)
            filter = 0;
        else
            return false;

        return true;
    }

    public Song[] Visible => visible;

    public void FocusPlaylist() => Focus = Row.Playlist;

    /// <summary>Formats the primary label for the selected song or an empty result.</summary>
    public string Title(Song? song)
    {
        if (song == null)
            return catalog.Songs.Length == 0 ? "Drop your song folder here" : "No matching songs";

        string title = $"{song.Artist}: {song.Title}";

        if (settings.Favorites.Contains(song.File))
            title += " ★";
        if (settings.Broken.Contains(song.File))
            title += "  [Broken]";

        return title;
    }

    /// <summary>
    /// Describes the focused browser row, including its current sort, filter or queue state.
    /// </summary>
    public string Caption(Song? song, int queueCount)
    {
        return Focus switch
        {
            Row.Playlist when queueCount == 0 => "↵ start a playlist with this song!",
            Row.Playlist => "↵ open the playlist menu",
            Row.Sort => $"↔ sort order:  {orders[order].Label}",
            Row.Filter => $"↔ type filter:  {filters[filter].Label}",
            Row.Details => $"{song?.Genre}   {song?.Year}   {song?.Language}   {song?.Creator}",
            _ when search != "" => search,
            _ when filter != 0 => filters[filter].Label,
            _ when order != 0 => orders[order].Label,
            _ => "<type in to search>   ↔ songs    ↕ options"
        };
    }
}
