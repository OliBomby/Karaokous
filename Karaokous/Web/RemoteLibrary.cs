using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Karaokous;

internal static partial class Remote
{
    const int PageSize = 50;
    const int SuggestionLimit = 10;

    /// <summary>Validates the guest's source selection.</summary>
    /// <param name="value">Source name, defaulting to Both.</param>
    /// <param name="source">Receives the parsed filter.</param>
    /// <returns>True when the supplied source is recognized or omitted.</returns>
    static bool TrySource(string? value, out SongSource source) =>
        Enum.TryParse(value ?? nameof(SongSource.Both), ignoreCase: true, out source) && Enum.IsDefined(source);

    /// <summary>Use the catalog's stable artist order unless a guest requests another column.</summary>
    /// <param name="catalog">Published song library and scan readiness signals.</param>
    /// <param name="sort">Optional column to order by.</param>
    /// <param name="order">Requested ordering direction.</param>
    /// <param name="source">Optional source filter.</param>
    /// <param name="page">One-based page number, or null for the legacy full listing.</param>
    /// <param name="token">Cancels the wait when the guest disconnects.</param>
    /// <returns>Requested song listing or a bad request for an invalid source or page.</returns>
    static async Task<IResult> Library(Catalog catalog, string? sort, string? order, string? source,
        int? page, CancellationToken token)
    {
        if (!TrySource(source, out var selected) || page < 1)
            return Results.BadRequest();

        await catalog.ReadyFor(selected).WaitAsync(token);
        var songs = Browse(catalog, selected, fallbackToLocal: page.HasValue);
        var ordered = sort?.ToLowerInvariant() switch
        {
            "title" => songs.OrderBy(song => song.Title).ToArray(),
            "edition" => songs.OrderBy(song => song.Edition).ToArray(),
            "language" => songs.OrderBy(song => song.Language).ToArray(),
            "creator" => songs.OrderBy(song => song.Creator).ToArray(),
            _ => songs
        };
        return ListSongs(catalog, ordered, page, search: false, descending: order == "descending");
    }

    /// <summary>Waits for the selected catalog and applies the guest's search terms.</summary>
    /// <param name="catalog">Published song library and scan readiness signals.</param>
    /// <param name="body">JSON request containing query, source and optional page.</param>
    /// <param name="suggest">True to return only ranked suggestions.</param>
    /// <param name="token">Cancels the wait when the guest disconnects.</param>
    /// <returns>Matching songs, ranked suggestions or a bad request for invalid input.</returns>
    static async Task<IResult> Search(Catalog catalog, JsonElement body, bool suggest, CancellationToken token)
    {
        if (Text(body, "query") is not string query || !TrySource(Text(body, "source"), out var source))
            return Results.BadRequest();

        int? page = null;
        if (body.TryGetProperty("page", out _))
        {
            if (Number(body, "page") is not long value || value is < 1 or > int.MaxValue)
                return Results.BadRequest();
            page = (int)value;
        }

        await catalog.ReadyFor(source).WaitAsync(token);
        var songs = Browse(catalog, source, fallbackToLocal: suggest || page.HasValue);
        if (suggest)
            return Results.Json(Suggestions(songs, query).Select(song => Listing(song, search: false)), Json);

        var search = new SongQuery(query);
        var matches = search.IsEmpty ? songs : search.Filter(songs).ToArray();
        return ListSongs(catalog, matches, page, search: true);
    }

    /// <summary>Resolves the requested source after catalog startup.</summary>
    /// <param name="catalog">Published song library and scan readiness signals.</param>
    /// <param name="source">Guest's saved source.</param>
    /// <param name="fallbackToLocal">Whether to fall back to local songs when no remote view remains.</param>
    /// <returns>Songs in the effective view.</returns>
    static Song[] Browse(Catalog catalog, SongSource source, bool fallbackToLocal) =>
        catalog.ForSource(fallbackToLocal && !catalog.HasRemoteSongs ? SongSource.Local : source);

    /// <summary>Slices the requested page before checking recording availability.</summary>
    /// <param name="catalog">Published song library and scan readiness signals.</param>
    /// <param name="songs">Filtered songs in ascending order.</param>
    /// <param name="page">One-based page number, or null for the legacy full listing.</param>
    /// <param name="search">Whether to omit the display name for search results.</param>
    /// <param name="descending">Whether to present the list in reverse.</param>
    /// <returns>JSON array or paginated result with catalog status.</returns>
    static IResult ListSongs(Catalog catalog, Song[] songs, int? page, bool search, bool descending = false)
    {
        // Older themes expect the full array when they omit the page parameter.
        if (page == null)
        {
            var ordered = descending ? songs.Reverse() : songs;
            return Results.Json(ordered.Select(song => Listing(song, search)), Json);
        }

        // Clamp after a rescan removes songs. Slice before checking recording
        // availability so only the visible page needs to touch the filesystem.
        int pages = Math.Max(1, (int)Math.Ceiling(songs.Length / (double)PageSize));
        int current = Math.Min(page.Value, pages);
        int start = (current - 1) * PageSize;
        int count = Math.Min(PageSize, songs.Length - start);
        var rows = Enumerable.Range(start, count)
            .Select(i => Listing(songs[descending ? songs.Length - 1 - i : i], search));
        return Results.Json(new
        {
            songs = rows,
            page = current,
            pages,
            total = songs.Length,
            indexing = !catalog.ReadyFor(SongSource.Remote).IsCompleted,
            hasRemote = catalog.HasRemoteSongs
        }, Json);
    }

    /// <summary>Ranks display-name prefixes before substrings and scattered keywords.</summary>
    /// <param name="songs">Candidates in catalog order.</param>
    /// <param name="query">Guest search text.</param>
    /// <returns>Up to ten matching songs, or none for an empty query.</returns>
    internal static IEnumerable<Song> Suggestions(Song[] songs, string query)
    {
        query = query.Trim();
        var search = new SongQuery(query);
        if (search.IsEmpty)
            return [];

        var prefixes = new List<Song>();
        var exactCase = new List<Song>();
        var other = new List<Song>();
        var keywords = new List<Song>();
        // A common genre can match the entire catalog. Reuse space for the display
        // name while ranking, keeping unusually long artist credits intact.
        Span<char> buffer = stackalloc char[256];
        foreach (var song in search.Filter(songs))
        {
            // Prefer a contiguous match in the display name over scattered keywords.
            ReadOnlySpan<char> name = buffer.TryWrite($"{song.Artist} {song.Title}", out int length)
                ? buffer[..length] : $"{song.Artist} {song.Title}";
            int position = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (position == 0)
            {
                prefixes.Add(song);
                if (prefixes.Count == SuggestionLimit)
                    break;
            }
            else if (position > 0 && exactCase.Count < SuggestionLimit)
            {
                if (name.Contains(query, StringComparison.Ordinal))
                    exactCase.Add(song);
                else if (other.Count < SuggestionLimit)
                    other.Add(song);
            }
            else if (position < 0 && keywords.Count < SuggestionLimit)
                keywords.Add(song);
        }
        return prefixes.Concat(exactCase).Concat(other).Concat(keywords).Take(SuggestionLimit);
    }

    /// <summary>Formats a song for the phone API without exposing its local file paths.</summary>
    /// <param name="song">Selected song and its media paths.</param>
    /// <param name="search">Whether to omit the display name for search results.</param>
    /// <returns>Serializable metadata and availability for one guest-visible song.</returns>
    static object Listing(Song song, bool search) => new
    {
        song.Artist,
        song.Title,
        song.Edition,
        song.Language,
        song.Creator,
        song.ProvidedBy,
        song.IsRemote,
        song.Available,
        song.Comment,
        ChartId = song.Id,
        HasError = false,
        name = search ? null : $"{song.Artist} {song.Title}"
    };
}
