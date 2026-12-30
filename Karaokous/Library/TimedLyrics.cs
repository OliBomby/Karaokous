namespace Karaokous;

/// <summary>Collects cues in media seconds. Overlapping vocals need independent rows on stage.</summary>
internal sealed class TimedLyrics
{
    readonly List<(string Voice, Phrase Phrase, bool Backing, string? Color)> cues = [];
    readonly List<Phrase> shared = [];
    public SortedSet<double> Sections { get; } = [];

    public void Add(string voice, Phrase phrase, bool backing = false, string? color = null, bool everyone = false)
    {
        if (phrase.Notes.Length == 0 || !phrase.Notes.Any(n => !string.IsNullOrWhiteSpace(n.Text)))
            return;

        if (phrase.Notes.Length > 4096 || phrase.Notes.Any(n => !double.IsFinite(n.Start) ||
            !double.IsFinite(n.End) || n.End < n.Start || n.Text.Length > 8192))
            throw new InvalidDataException("Invalid lyric timing or length");

        if (everyone)
            shared.Add(phrase with { Shared = true });
        else
            cues.Add((voice, phrase, backing, color));
    }

    public Chart Build()
    {
        var parts = new List<Part>();
        var voices = cues.GroupBy(c => (c.Voice, c.Backing))
            .OrderBy(g => g.Key.Backing);

        foreach (var voice in voices)
        {
            var lanes = new List<List<Phrase>>();
            var phrases = voice.Select(c => c.Phrase);
            if (!voice.Key.Backing)
                phrases = phrases.Concat(shared);

            foreach (var line in phrases.OrderBy(p => p.Start))
            {
                var lane = lanes.FirstOrDefault(l => l[^1].End <= line.Start + .001);
                if (lane == null)
                {
                    if (parts.Count + lanes.Count >= 64)
                        throw new InvalidDataException("Too many concurrent voices");
                    lane = [];
                    lanes.Add(lane);
                }
                lane.Add(line);
            }

            foreach (var lane in lanes)
                parts.Add(new Part(voice.Key.Voice, lane.ToArray())
                {
                    Color = voice.First().Color,
                    Backing = voice.Key.Backing
                });
        }

        if (parts.All(p => p.Backing) && shared.Count > 0)
            parts.Insert(0, new Part("Together", shared.OrderBy(p => p.Start).ToArray()));

        return new Chart(parts.ToArray(), Sections.ToArray());
    }

    public static double Time(string value)
    {
        if (value.EndsWith("ms"))
            return Charts.Number(value[..^2]) / 1000;
        var fields = value.TrimEnd('s').Split(':');
        if (fields.Length is < 1 or > 3 || fields.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid timestamp");
        return fields.Aggregate(0d, (time, field) => 60 * time + Charts.Number(field));
    }

    public static void DefaultTags(string file, Dictionary<string, string> tags)
    {
        var names = Path.GetFileNameWithoutExtension(file).Split(" - ", 2);
        tags.TryAdd("ARTIST", names.Length == 2 ? names[0] : "Unknown artist");
        tags.TryAdd("TITLE", names[^1]);
    }
}
