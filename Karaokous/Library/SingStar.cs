using System.Xml.Linq;
using static Karaokous.Charts;

namespace Karaokous;

internal static class SingStar
{
    public static Chart Read(string text, Dictionary<string, string> tags)
    {
        var xml = XDocument.Parse(text);
        var root = xml.Root!;
        if (root.Name.LocalName != "MELODY") throw new InvalidDataException("Not a SingStar melody");
        foreach (var comment in xml.DescendantNodes().OfType<XComment>())
        {
            var item = comment.Value.Split(':', 2);
            if (item.Length == 2) tags[item[0].Trim()] = item[1].Trim().Replace("&amp;", "&");
        }

        var ns = root.Name.Namespace;
        var tracks = root.Elements(ns + "TRACK").ToArray();
        var unit = ((string?)root.Attribute("Resolution") == "Demisemiquaver" ? 7.5 : 15) / Number((string?)root.Attribute("Tempo"));
        if (!double.IsFinite(unit) || unit <= 0) throw new InvalidDataException("Invalid tempo");

        var parts = new List<Part>();
        var sections = new SortedSet<double>();
        for (int i = 0; i < Math.Max(1, tracks.Length); i++)
        {
            var track = tracks.ElementAtOrDefault(i) ?? root;
            var source = root.Elements(ns + "SENTENCE").Any() ? root : track;
            var lines = new List<Phrase>();
            string? singer = "Solo 1";
            double t = 0;
            foreach (var sentence in source.Elements(ns + "SENTENCE"))
            {
                singer = (string?)sentence.Attribute("Singer") ?? singer;
                if (sentence.Attribute("Part") != null) sections.Add(t);
                bool skip = source == root && tracks.Length > 1 && (singer == "Solo 1" && i != 0 || singer == "Solo 2" && i != 1);
                var notes = new List<Syllable>();
                foreach (var note in sentence.Elements(ns + "NOTE"))
                {
                    var start = t;
                    t += unit * (int)note.Attribute("Duration")!;
                    var pitch = (int)note.Attribute("MidiNote")!;
                    if (skip || pitch == 0) continue;
                    var word = (string?)note.Attribute("Lyric") ?? "";
                    word = word.EndsWith(" -") ? word[..^2] : word.EndsWith('-') ? word[..^1] + "~" : word + " ";
                    notes.Add(new(start, t, word, pitch - 36));
                }
                if (notes.Count > 0) lines.Add(new(notes.ToArray()));
            }
            if (lines.Count > 0)
                parts.Add(new((string?)track.Attribute("Artist") ?? (string?)track.Attribute("Name") ?? tags["ARTIST"], lines.ToArray()));
        }
        return new(parts.ToArray(), sections.ToArray());
    }
}
