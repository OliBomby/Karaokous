using System.Drawing;

namespace Karaokous;

/// <summary>Assigns stage rows without changing the singer timelines used by the part picker.</summary>
internal sealed class VocalArrangement
{
    readonly Dictionary<Phrase, Color> colors = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<Phrase> chorus = new(ReferenceEqualityComparer.Instance);

    public Part[] Panels { get; }
    public Part[] Chorus { get; } = [];
    public bool Combined { get; }
    public Color? Accent(Phrase phrase) => colors.TryGetValue(phrase, out var color) ? color : null;
    public bool Everyone(Phrase phrase) => chorus.Contains(phrase);

    public VocalArrangement(Part[] parts, LyricPreferences options, LyricStyles styles)
    {
        // The same group phrase can be shared by reference across singers. Each
        // participant in a smaller group still needs a distinct color on stage.
        var leads = parts.Where(p => !p.Backing).Select(p => p.Lines.Any(l => l.Shared)
            ? p with { Lines = p.Lines.Select(line => line.Shared ? line with { } : line).ToArray() }
            : p).ToArray();
        var backing = parts.Where(p => p.Backing).ToArray();
        var voices = leads.GroupBy(p => p.Name).ToArray();
        Combined = voices.Length > 1 && (options.Layout == SingerLayout.Combined ||
            options.Layout == SingerLayout.Automatic && voices.Length > 2 && options.SingerColors != SingerColorMode.Off);

        var together = new List<Phrase>();
        if (voices.Length > 1)
        {
            // Holds can be trimmed differently in two singers' copies of a group line.
            // A duet in a trio still belongs to just the two named singers.
            var groups = leads.SelectMany(p => p.Lines.Where(l => l.Shared).Select(l => (p.Name, Line: l)))
                .GroupBy(c => (c.Line.Start, Text: string.Concat(c.Line.Notes.Select(n => n.Text))));
            foreach (var group in groups.Where(g => g.Select(c => c.Name).Distinct().Count() == voices.Length))
            {
                chorus.UnionWith(group.Select(c => c.Line));
                together.Add(group.MinBy(c => c.Line.End).Line);
            }
            if (together.Count > 0)
                Chorus = [.. Merge(together), .. backing];
        }

        if (Combined || options.SingerColors != SingerColorMode.Off)
        {
            var palette = styles.Palette(voices.Select(g => g.First()).ToArray());
            for (int i = 0; i < voices.Length; i++)
                foreach (var line in voices[i].SelectMany(p => p.Lines))
                    if (!Everyone(line))
                        colors[line] = palette[i];
        }

        Panels = Combined
            ? [.. Merge(leads.SelectMany(p => p.Lines).Where(l => !Everyone(l)).Concat(together)), .. backing]
            : [.. leads, .. backing];
    }

    // Sequential singers share one timeline. Only simultaneous lines need extra rows.
    static IEnumerable<Part> Merge(IEnumerable<Phrase> phrases)
    {
        var rows = new List<List<Phrase>>();
        foreach (var line in phrases.OrderBy(p => p.Start))
        {
            var row = rows.FirstOrDefault(r => r[^1].End <= line.Start);
            if (row == null)
            {
                row = [];
                rows.Add(row);
            }
            row.Add(line);
        }
        return rows.Select(row => new Part("", row.ToArray()));
    }
}
