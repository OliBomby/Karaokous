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

    public SongQuery(string query)
    {
        terms = Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // Longer terms usually rule out more songs than short ones.
        if (terms.Length > 1)
            terms = terms.Distinct().OrderByDescending(term => term.Length).ToArray();
    }

    public bool IsEmpty => terms.Length == 0;

    public bool Matches(Song song) => IsEmpty || Matches(Text(song));

    public IEnumerable<Song> Filter(IEnumerable<Song> songs)
    {
        if (IsEmpty)
            return songs;
        return songs is Song[] snapshot ? FilterSnapshot(snapshot) : songs.Where(Matches);
    }

    // The catalog publishes immutable arrays. Keep references in their traversal order
    // to avoid a hash lookup per song per keystroke. Suggestions can stop partway through.
    IEnumerable<Song> FilterSnapshot(Song[] songs)
    {
        var index = indexes.GetValue(songs, static source => new string?[source.Length]);
        for (int i = 0; i < songs.Length; i++)
            if (Matches(index[i] ??= Text(songs[i])))
                yield return songs[i];
    }

    static string Text(Song song) => metadata.GetValue(song, static s => Fold(
        $"{s.Artist}\n{s.Title}\n{s.Genre}\n{s.Edition}\n{s.Language}\n{s.Collection}\n" +
        $"{s.Creator}\n{s.Year}\n{s.ProvidedBy}\n{s.Comment}\n{s.File}"));

    bool Matches(string text)
    {
        foreach (var term in terms)
            if (!text.Contains(term, StringComparison.Ordinal))
                return false;
        return true;
    }

    // Fold accents, character width and case once, then use ordinal substring searches.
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

    [GeneratedRegex(@"\p{Mn}+|[ÆŒßẞØŁÐĐ]")]
    private static partial Regex MarksAndVariants();
}
