using System.Globalization;

namespace Karaokous;

/// <summary>
/// Maintains the library subset, search query and cursor independently of artwork and
/// playback.
/// </summary>
/// <param name="catalog">Published song library and scan readiness signals.</param>
/// <param name="settings">Active profile and playback preferences.</param>
internal sealed class SongBrowser(Catalog catalog, Settings settings)
{
    /// <summary>A focus target in the browser's vertical navigation order.</summary>
    internal enum Row { Playlist, Songs, Sort, Filter, Source, Details }

    /// <summary>Sort choices in the order shown by <see cref="Orders"/>.</summary>
    enum Sort { Artist, Title, Edition, Genre, Language, Year, MostSung, Random }

    /// <summary>Song categories in the order shown by <see cref="Filters"/>.</summary>
    enum Filter { All, Solo, Groups, Favorites }

    static readonly string[] Orders = ["Artist", "Title", "Edition", "Genre", "Language", "Year", "Most sung", "Random"];
    static readonly string[] Filters = ["All songs", "Solo", "Duets and groups", "Favorites"];
    static readonly SongSource[] Sources = [SongSource.Local, SongSource.LocalCached, SongSource.Remote, SongSource.Both];

    int revision;
    Song[] visible = [];
    Song[] playable = [];
    string search = "";
    int order;
    int filter;

    public Row Focus { get; private set; } = Row.Songs;
    public int Index => Wrap(Slot);
    public int Count => visible.Length;

    /// <summary>Continuous cover position so crossing either end still moves one slot.</summary>
    public int Slot { get; private set; }

    /// <summary>Highlighted song, or null when the current search has no matches.</summary>
    public Song? Selected => visible.ElementAtOrDefault(Index);

    /// <summary>
    /// Picks from eligible visible songs without changing manual selection or playing flagged
    /// charts.
    /// </summary>
    /// <returns>Random available song, or null when no playable candidate remains.</returns>
    public Song? PickForAutoplay()
    {
        if (playable.Length == 0)
            return null;

        var pick = playable[Random.Shared.Next(playable.Length)];
        if (!settings.Broken.Contains(pick.File) && pick.Available)
            return pick;

        // A flag or a cached file may have changed since the last refresh.
        return playable.Shuffle().FirstOrDefault(s => !settings.Broken.Contains(s.File) && s.Available);
    }

    /// <summary>
    /// Sorts a snapshot off the UI thread. Only the newest request can publish its
    /// result, and navigation during a sort still determines the final selection.
    /// </summary>
    /// <returns>True if the new list was applied, false if a later request superseded it.</returns>
    public async Task<bool> RefreshAsync()
    {
        int request = ++revision;
        // Keep the saved choice through startup, disabled repositories and offline use.
        if (!catalog.HasRemoteSongs && Focus == Row.Source)
            Focus = Row.Filter;
        var source = catalog.HasRemoteSongs ? settings.BrowserSource : SongSource.Local;
        var sort = (Sort)order;
        var category = (Filter)filter;
        var query = new SongQuery(search);
        var songs = source == SongSource.LocalCached
            ? await Task.Run(() => catalog.ForSource(source))
            : catalog.ForSource(source);
        if (request != revision)
            return false;

        // The catalog already has the default artist, title and file order.
        if (sort != Sort.Artist || category != Filter.All || !query.IsEmpty)
        {
            // The desktop can edit these collections while a worker is reading.
            var favorites = category == Filter.Favorites ? new HashSet<string>(settings.Favorites) : null;
            var plays = sort == Sort.MostSung ? new Dictionary<string, int>(settings.Plays) : null;

            songs = songs.Length <= 1 ? BuildList() : await Task.Run(BuildList);

            // Use only the captured snapshot while filtering and sorting on the worker.
            Song[] BuildList()
            {
                IEnumerable<Song> matches = category switch
                {
                    Filter.Solo => songs.Where(song => song.Voices == 1),
                    Filter.Groups => songs.Where(song => song.Voices > 1),
                    Filter.Favorites => songs.Where(song => favorites!.Contains(song.File)),
                    _ => songs
                };

                matches = query.Filter(matches);
                return sort switch
                {
                    Sort.Title => matches.OrderBy(song => song.Title).ToArray(),
                    Sort.Edition => matches.OrderBy(song => song.Edition).ToArray(),
                    Sort.Genre => matches.OrderBy(song => song.Genre).ToArray(),
                    Sort.Language => matches.OrderBy(song => song.Language).ToArray(),
                    Sort.Year => matches.OrderBy(song => song.Year).ToArray(),
                    Sort.MostSung => matches
                        .OrderByDescending(song => plays!.GetValueOrDefault(song.File))
                        .ToArray(),
                    Sort.Random => matches.Shuffle().ToArray(),
                    _ => matches.ToArray()
                };
            }
        }

        if (request != revision)
            return false;

        // Build the autoplay list off the dispatcher so finishing the last
        // queued song only needs to check the selected recording.
        var ready = source is SongSource.Remote or SongSource.Both
            ? await Task.Run(() => catalog.LocalAndCached(songs))
            : songs;
        if (request != revision)
            return false;
        playable = ready;

        // Keep any selection made while the worker was sorting.
        if (visible != songs)
        {
            string? path = Selected?.File;
            visible = songs;
            Slot = path == null ? 0 : Math.Max(0, Array.FindIndex(visible, song => song.File == path));
        }

        return true;
    }

    /// <summary>Wrap relative moves in either direction, including ten-song page steps.</summary>
    public void Select(int index) => Slot = Count <= 1 ? 0 : Slot + (index - Index);

    /// <summary>Maps a carousel slot to its song, including slots before the first song.</summary>
    public int Wrap(int slot)
    {
        int index = Count == 0 ? 0 : slot % Count;
        return index < 0 ? index + Count : index;
    }

    public void FocusSongs() => Focus = Row.Songs;

    /// <summary>Stop vertical navigation at the playlist and details rows.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    public void MoveFocus(int direction)
    {
        Focus = (Row)Math.Clamp((int)Focus + direction, (int)Row.Playlist, (int)Row.Details);
        if (Focus == Row.Source && !catalog.HasRemoteSongs)
            Focus = direction > 0 ? Row.Details : Row.Filter;
    }

    public void ChangeSort(int direction) => order = (order + direction + Orders.Length) % Orders.Length;

    public void ChangeFilter(int direction) => filter = (filter + direction + Filters.Length) % Filters.Length;

    /// <summary>Cycles the browser's library source and refreshes the available songs.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    public void ChangeSource(int direction)
    {
        if (!catalog.HasRemoteSongs)
            return;

        int index = Array.IndexOf(Sources, settings.BrowserSource);
        settings.BrowserSource = Sources[(index + direction + Sources.Length) % Sources.Length];
        settings.Save();
    }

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
    /// <param name="song">Current song, or null for an empty selection.</param>
    /// <returns>Artist and title with status markers, or guidance for an empty result.</returns>
    public string Title(Song? song)
    {
        if (song == null)
            return catalog.Songs.Length == 0 ? "Drop your song folder here" : "No matching songs";

        string title = $"{song.Artist}: {song.Title}";

        if (settings.Favorites.Contains(song.File))
            title += " ★";
        if (song.IsRemote)
            title += song.Available ? "  [Remote, cached]" : "  [Remote]";
        if (settings.Broken.Contains(song.File))
            title += "  [Broken]";

        return title;
    }

    /// <summary>
    /// Describes the focused browser row, including its current sort, filter or queue state.
    /// </summary>
    /// <param name="song">Current selection, if any.</param>
    /// <param name="queueCount">Number of queued requests.</param>
    /// <returns>Contextual prompt or current filter label.</returns>
    public string Caption(Song? song, int queueCount)
    {
        return Focus switch
        {
            Row.Playlist when queueCount == 0 => "↵ start a playlist with this song!",
            Row.Playlist => "↵ open the playlist menu",
            Row.Sort => $"↔ sort order:  {Orders[order]}",
            Row.Filter => $"↔ type filter:  {Filters[filter]}",
            Row.Source when settings.BrowserSource == SongSource.LocalCached => "↔ source:  Local + cached",
            Row.Source when settings.BrowserSource == SongSource.Both => "↔ source:  All",
            Row.Source => $"↔ source:  {settings.BrowserSource}",
            Row.Details => $"{song?.Genre}   {song?.Year}   {song?.Language}   {song?.Creator}",
            _ when search != "" => search,
            _ when filter != 0 => Filters[filter],
            _ => "<type in to search>   ↔ songs    ↕ options"
        };
    }
}
