using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Unordered keywords shared by the song browser, phone search and suggestions.</summary>
internal sealed partial class SongQuery
{
    // Key by instance so a rescan or a modified copy gets fresh metadata. Old songs
    // can be collected, and browsing without searching pays no indexing cost.
    static readonly ConditionalWeakTable<Song, string> metadata = new();
    static readonly ConditionalWeakTable<Song[], string?[]> indexes = new();
    readonly string[] terms;

    /// <summary>Normalizes and deduplicates search terms once per query.</summary>
    /// <param name="query">User-entered search text.</param>
    public SongQuery(string query)
    {
        terms = Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // Longer terms usually rule out more songs than short ones.
        if (terms.Length > 1)
            terms = terms.Distinct().OrderByDescending(term => term.Length).ToArray();
    }

    /// <summary>Whether the query allows every song through.</summary>
    public bool IsEmpty => terms.Length == 0;

    /// <summary>Checks a song against all terms in any order.</summary>
    /// <param name="song">Catalog entry to check.</param>
    /// <returns>True for an empty query or a match on every term.</returns>
    public bool Matches(Song song) => IsEmpty || Matches(Text(song));

    /// <summary>Applies the query without changing the catalog order.</summary>
    /// <param name="songs">Candidate songs.</param>
    /// <returns>Matching songs, or the original sequence for an empty query.</returns>
    public IEnumerable<Song> Filter(IEnumerable<Song> songs)
    {
        if (IsEmpty)
            return songs;
        return songs is Song[] snapshot ? FilterSnapshot(snapshot) : songs.Where(Matches);
    }

    /// <summary>Builds a lazy search index in catalog traversal order.</summary>
    /// <remarks>
    /// The catalog publishes immutable arrays. Keep references in their traversal order
    /// to avoid a hash lookup per song per keystroke. Suggestions can stop partway through.
    /// </remarks>
    /// <param name="songs">Immutable catalog array.</param>
    /// <returns>Matching entries in the same order.</returns>
    IEnumerable<Song> FilterSnapshot(Song[] songs)
    {
        var index = indexes.GetValue(songs, static source => new string?[source.Length]);
        for (int i = 0; i < songs.Length; i++)
            if (Matches(index[i] ??= Text(songs[i])))
                yield return songs[i];
    }

    /// <summary>Caches searchable metadata for a single catalog entry.</summary>
    /// <param name="song">Catalog entry to check.</param>
    /// <returns>Folded metadata and chart path.</returns>
    static string Text(Song song) => metadata.GetValue(song, static s => Fold(
        $"{s.Artist}\n{s.Title}\n{s.Genre}\n{s.Edition}\n{s.Language}\n{s.Collection}\n" +
        $"{s.Creator}\n{s.Year}\n{s.ProvidedBy}\n{s.Comment}\n{s.File}"));

    /// <summary>Tests normalized metadata against the prepared terms.</summary>
    /// <param name="text">Folded searchable metadata.</param>
    /// <returns>True when every term is a substring.</returns>
    bool Matches(string text)
    {
        foreach (var term in terms)
            if (!text.Contains(term, StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>Normalizes width, case, combining marks and common letter variants.</summary>
    /// <param name="text">Search input or song metadata.</param>
    /// <returns>Text suitable for ordinal substring matching.</returns>
    static string Fold(string text)
    {
        if (Ascii.IsValid(text))
            return text.ToUpperInvariant();

        var decomposed = text.Normalize(NormalizationForm.FormKD).ToUpperInvariant();
        return MarksAndVariants().Replace(decomposed, static match => match.ValueSpan[0] switch
        {
            // These common accent-insensitive matches don't decompose into base letters.
            'Æ' => "AE",
            'Œ' => "OE",
            'ß' or 'ẞ' => "SS",
            'Ø' => "O",
            'Ł' => "L",
            'Ð' or 'Đ' => "D",
            _ => ""
        });
    }

    /// <summary>Identifies decomposed accents and special letter variants.</summary>
    /// <returns>Compiled pattern used by the search normalizer.</returns>
    [GeneratedRegex(@"\p{Mn}+|[ÆŒßẞØŁÐĐ]")]
    private static partial Regex MarksAndVariants();
}
