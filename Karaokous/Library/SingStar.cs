using System.Xml.Linq;
using static Karaokous.Charts;

namespace Karaokous;

/// <summary>Parses melody XML into vocal parts, accounting for rests and named sections.</summary>
internal static class SingStar
{
    /// <summary>Converts melody durations and resolution to seconds on the chart timeline.</summary>
    /// <param name="text">Decoded melody XML, including any metadata comments.</param>
    /// <param name="tags">Header values to pass back to the catalog.</param>
    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        var xml = XDocument.Parse(text);
        var root = xml.Root!;

        if (root.Name.LocalName != "MELODY")
            throw new InvalidDataException("Not a SingStar melody");

        foreach (var comment in xml.DescendantNodes().OfType<XComment>())
        {
            var item = comment.Value.Split(':', 2);

            if (item.Length == 2)
                tags[item[0].Trim()] = item[1].Trim().Replace("&amp;", "&");
        }

        var ns = root.Name.Namespace;
        var tracks = root.Elements(ns + "TRACK").ToArray();
        bool shortTicks = (string?)root.Attribute("Resolution") == "Demisemiquaver";
        double bpm = Number((string?)root.Attribute("Tempo"));
        double secondsPerTick = (shortTicks ? 7.5 : 15) / bpm;

        if (!double.IsFinite(secondsPerTick) || secondsPerTick <= 0)
            throw new InvalidDataException("Invalid tempo");

        var parts = new List<Part>();
        var sections = new SortedSet<double>();

        for (int i = 0; i < Math.Max(1, tracks.Length); i++)
        {
            var track = tracks.ElementAtOrDefault(i) ?? root;
            var source = root.Elements(ns + "SENTENCE").Any() ? root : track;
            var lines = new List<Phrase>();
            string? singer = "Solo 1";
            double time = 0;

            foreach (var sentence in source.Elements(ns + "SENTENCE"))
            {
                singer = (string?)sentence.Attribute("Singer") ?? singer;

                if (sentence.Attribute("Part") != null)
                    sections.Add(time);

                bool sharedTimeline = source == root && tracks.Length > 1;
                bool otherSinger = singer switch
                {
                    "Solo 1" => i != 0,
                    "Solo 2" => i != 1,
                    _ => false
                };

                var notes = new List<Syllable>();

                foreach (var note in sentence.Elements(ns + "NOTE"))
                {
                    // Rests and the other singer's notes still advance this track's clock.
                    double start = time;
                    time += secondsPerTick * (int)note.Attribute("Duration")!;
                    int pitch = (int)note.Attribute("MidiNote")!;

                    if (pitch == 0 || (sharedTimeline && otherSinger))
                        continue;

                    string word = (string?)note.Attribute("Lyric") ?? "";
                    notes.Add(new Syllable(start, time, Lyric(word), pitch - 36));
                }

                if (notes.Count > 0)
                    lines.Add(new(notes.ToArray()));
            }

            if (lines.Count == 0)
                continue;

            string name = (string?)track.Attribute("Artist") ?? (string?)track.Attribute("Name") ?? tags["ARTIST"];
            parts.Add(new Part(name, lines.ToArray()));
        }

        return new(parts.ToArray(), sections.ToArray());
    }

    /// <summary>Distinguishes a joined word from a held syllable by the space before the hyphen.</summary>
    static string Lyric(string word)
    {
        if (word.EndsWith(" -"))
            return word[..^2];

        return word.EndsWith('-') ? word[..^1] + "~" : word + " ";
    }
}
