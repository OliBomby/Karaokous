using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Karaokous;

/// <summary>
/// Parses the vocal track and lyric events paired with a Frets on Fire song.ini file.
/// </summary>
internal static class Midi
{
    /// <summary>Converts MIDI note and lyric events to timed phrases using the file's tempo map.</summary>
    /// <param name="text">Decoded song.ini contents.</param>
    /// <param name="files">Sibling files used to locate the MIDI recording.</param>
    /// <param name="tags">Metadata to populate with the chart title, artist and timing overrides.</param>
    public static Chart Read(string text, string[] files, Dictionary<string, string> tags)
    {
        ReadMetadata(text, tags);

        var midi = MidiFile.Read(files.First(f => f.EndsWith(".mid", StringComparison.OrdinalIgnoreCase)));
        var tempo = midi.GetTempoMap();

        double Seconds(long tick) => TimeConverter.ConvertTo<MetricTimeSpan>(tick, tempo).TotalMicroseconds / 1e6;

        var parts = new List<Part>();
        var sections = new SortedSet<double>();

        foreach (var track in midi.GetTrackChunks())
        {
            string name = track.Events.OfType<SequenceTrackNameEvent>().FirstOrDefault()?.Text ?? "";
            var events = track.GetTimedEvents()
                .Where(entry => entry.Event is TextEvent or LyricEvent)
                .Select(entry => (entry.Time, Text: ((BaseTextEvent)entry.Event).Text))
                .ToArray();

            // Section markers can appear on tracks without a vocal part.
            foreach (var marker in events.Where(entry => entry.Text.StartsWith("[section ")))
                sections.Add(Seconds(marker.Time));

            if (!name.Contains("VOCALS") && !name.Contains("HARM"))
                continue;

            var words = events
                .Where(entry => !entry.Text.StartsWith('['))
                .ToLookup(entry => entry.Time, entry => entry.Text);

            var notes = track.GetNotes().OrderBy(note => note.Time).ToArray();
            var breaks = notes
                .Where(note => (byte)note.NoteNumber is 105 or 106)
                .Select(note => note.Time)
                .ToArray();

            var phrases = notes
                .Where(note => (byte)note.NoteNumber is >= 36 and <= 84)
                .GroupBy(note => breaks.Count(tick => tick <= note.Time));

            var lines = new List<Phrase>();

            foreach (var phrase in phrases)
            {
                var line = new List<Syllable>();

                foreach (var note in phrase)
                {
                    string lyric = Lyric(words[note.Time].FirstOrDefault());
                    line.Add(new Syllable(Seconds(note.Time), Seconds(note.EndTime), lyric, note.NoteNumber - 36));
                }

                lines.Add(new Phrase(line.ToArray()));
            }

            if (lines.Count > 0)
                parts.Add(new(name, lines.ToArray()));
        }

        return new(parts.ToArray(), sections.ToArray());
    }

    /// <summary>Converts song.ini names and millisecond offsets to the shared catalog fields.</summary>
    static void ReadMetadata(string text, Dictionary<string, string> tags)
    {
        foreach (var row in text.Split('\n'))
        {
            var field = row.Split('=', 2);

            if (field.Length == 2)
                tags[field[0].Trim()] = field[1].Trim();
        }

        tags["TITLE"] = tags["NAME"];
        tags["PREVIEWSTART"] = (Charts.Number(tags.GetValueOrDefault("preview_start_time")) / 1000).ToString();
        tags["VIDEOGAP"] = (Charts.Number(tags.GetValueOrDefault("video_start_time")) / 1000).ToString();
    }

    /// <summary>A plus continues the previous syllable. A hyphen joins the next one without a space.</summary>
    static string Lyric(string? text)
    {
        string word = text?.TrimEnd('#', '^') ?? "+";

        if (word == "+")
            return "~";

        return word.EndsWith('-') ? word[..^1] : word + " ";
    }
}
