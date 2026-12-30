using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Reads synchronized PAGEV2 blocks. Lowercase styles are static captions.</summary>
internal static class KaraokeBuilder
{
    static readonly Regex Line = new(@"^[LCR]/([a-zA-Z])(?:/-?\d+){5}$");

    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        var lyrics = new TimedLyrics();
        var notes = new List<Syllable>();
        string? voice = null;

        void Finish()
        {
            if (voice != null && notes.Count > 0)
                lyrics.Add(voice, new(notes.ToArray()));
            notes.Clear();
            voice = null;
        }

        foreach (var row in text.Replace("\r", "").Split('\n'))
        {
            var header = Line.Match(row);
            if (header.Success || string.IsNullOrWhiteSpace(row))
            {
                Finish();
                if (header.Success && char.IsUpper(header.Groups[1].Value[0]))
                    voice = "Style " + header.Groups[1].Value;
                continue;
            }

            if (voice == null)
            {
                var info = row.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (info.Length == 2 && info[0].ToUpperInvariant() is "TITLE" or "ARTIST")
                    tags[info[0]] = info[1].Trim();
                continue;
            }

            var fields = row.Split('/');
            if (fields.Length != 4 || fields[0].Length == 0)
                continue;

            string word = fields[0].Replace("{-}", "/").Replace("{~}", "/");
            notes.Add(new Syllable(Charts.Number(fields[1]) / 100, Charts.Number(fields[2]) / 100, word)
            { Hints = new(Transition: HighlightTransition.Wipe) });
        }
        Finish();
        return lyrics.Build();
    }
}
