using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Karaokous;

internal static class Midi
{
    public static Chart Read(string text, string[] files, Dictionary<string, string> tags)
    {
        foreach (var row in text.Split('\n'))
        {
            var field = row.Split('=', 2);
            if (field.Length == 2) tags[field[0].Trim()] = field[1].Trim();
        }
        tags["TITLE"] = tags["NAME"];
        tags["PREVIEWSTART"] = (Charts.Number(tags.GetValueOrDefault("preview_start_time")) / 1000).ToString();
        tags["VIDEOGAP"] = (Charts.Number(tags.GetValueOrDefault("video_start_time")) / 1000).ToString();

        var midi = MidiFile.Read(files.First(f => f.EndsWith(".mid", StringComparison.OrdinalIgnoreCase)));
        var tempo = midi.GetTempoMap();
        double Seconds(long tick) => TimeConverter.ConvertTo<MetricTimeSpan>(tick, tempo).TotalMicroseconds / 1e6;
        var parts = new List<Part>();
        var sections = new SortedSet<double>();

        foreach (var track in midi.GetTrackChunks())
        {
            var name = track.Events.OfType<SequenceTrackNameEvent>().FirstOrDefault()?.Text ?? "";
            var events = track.GetTimedEvents().Where(e => e.Event is TextEvent or LyricEvent)
                .Select(e => (e.Time, Text: ((BaseTextEvent)e.Event).Text)).ToArray();
            foreach (var e in events.Where(e => e.Text.StartsWith("[section "))) sections.Add(Seconds(e.Time));
            if (!name.Contains("VOCALS") && !name.Contains("HARM")) continue;

            var words = events.Where(e => !e.Text.StartsWith('[')).ToLookup(e => e.Time, e => e.Text);
            var notes = track.GetNotes().OrderBy(n => n.Time).ToArray();
            var breaks = notes.Where(n => (byte)n.NoteNumber is 105 or 106).Select(n => n.Time).ToArray();
            var lines = new List<Phrase>();
            foreach (var phrase in notes.Where(n => (byte)n.NoteNumber is >= 36 and <= 84)
                         .GroupBy(n => breaks.Count(t => t <= n.Time)))
            {
                var line = new List<Syllable>();
                foreach (var n in phrase)
                {
                    var word = words[n.Time].FirstOrDefault()?.TrimEnd('#', '^') ?? "+";
                    var syllable = word == "+" ? "~" : word.EndsWith('-') ? word[..^1] : word + " ";
                    line.Add(new(Seconds(n.Time), Seconds(n.EndTime), syllable, n.NoteNumber - 36));
                }
                lines.Add(new(line.ToArray()));
            }
            if (lines.Count > 0) parts.Add(new(name, lines.ToArray()));
        }
        return new(parts.ToArray(), sections.ToArray());
    }
}
