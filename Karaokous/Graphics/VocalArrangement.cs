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

    // True overlap tracks inherit the main part's color. Two distinct parts
    // with the same display name (e.g. Sam P1 and Sam P2) still get their own.
    public static IEnumerable<(Part Singer, Part Part)> Leads(Part[] parts)
    {
        var leads = parts.Where(p => !p.Backing);
        var main = leads.Where(p => p.OverlapIndex == 0).ToDictionary(p => p.Name);
        foreach (var part in leads)
            yield return (part.OverlapIndex > 0 ? main.GetValueOrDefault(part.Name, part) : part, part);
    }

    public VocalArrangement(Part[] parts, LyricPreferences options, LyricStyles styles, Part[]? allParts = null)
    {
        // Keep the part picker's order. Give each singer a display copy of
        // group cues so two members of a trio can sing in their own colors.
        var leads = Leads(parts).Select(l => (l.Singer, Part: CopyShared(l.Part))).ToArray();
        int voices = leads.Select(l => l.Singer).Distinct().Count();
        var backing = parts.Where(p => p.Backing).ToArray();
        Combined = voices > 1 && (options.Layout == SingerLayout.Combined ||
            options.Layout == SingerLayout.Automatic && voices > 2 && options.SingerColors != SingerColorMode.Off);

        var together = new List<Phrase>();
        if (voices > 1)
        {
            // Holds can be trimmed differently in two singers' copies of a group line.
            // A duet in a trio still belongs to just the two named singers.
            var groups = leads.SelectMany(p => p.Part.Lines.Where(l => l.Shared).Select(l => (p.Singer, Line: l)))
                .GroupBy(c => (c.Line.Start, Text: string.Concat(c.Line.Notes.Select(n => n.Text))));
            foreach (var group in groups.Where(g => g.Select(c => c.Singer).Distinct().Count() == voices))
            {
                chorus.UnionWith(group.Select(c => c.Line));
                together.Add(group.MinBy(c => c.Line.End).Line);
            }
            if (!Combined && together.Count > 0)
                Chorus = [.. Merge(together), .. backing];
        }

        // Resolve against the full cast even when only one singer was selected.
        var palette = styles.Palette(allParts ?? parts);
        foreach (var (singer, part) in leads)
            if (palette.TryGetValue(singer, out var accent))
                foreach (var line in part.Lines)
                    if (!Everyone(line))
                        colors[line] = accent;

        if (Combined)
        {
            // One chronological stream, including simultaneous cues. Reserving a panel
            // per overlap would split the screen even during a solo elsewhere in the song.
            var lines = leads.SelectMany(p => p.Part.Lines).Where(l => !Everyone(l)).Concat(together);
            var main = new Part("", Timeline(lines));
            Panels = [main, .. backing];
        }
        else
            Panels = [.. leads.Select(p => p.Part), .. backing];
    }

    static Part CopyShared(Part part) => part.Lines.Any(l => l.Shared)
        ? part with { Lines = part.Lines.Select(line => line.Shared ? line with { } : line).ToArray() }
        : part;

    // A held final syllable can extend a few frames into the next singer's
    // entrance. Apply the same tolerance as the ASS importer to the display copy.
    Phrase[] Timeline(IEnumerable<Phrase> lines)
    {
        var ordered = lines.OrderBy(l => l.Start).ToArray();
        for (int i = 1; i < ordered.Length; i++)
        {
            var previous = ordered[i - 1];
            var next = ordered[i];
            if (previous.End <= next.Start || previous.Notes[^1].Start >= next.Start ||
                !TimedLyrics.CanFollow(previous, next, .5))
                continue;

            var trimmed = TimedLyrics.TrimHold(previous, next.Start);
            ordered[i - 1] = trimmed;
            if (colors.TryGetValue(previous, out var color))
                colors[trimmed] = color;
            if (Everyone(previous))
                chorus.Add(trimmed);
        }
        return ordered;
    }

    // In separate mode the central chorus replaces the fixed singer grid.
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
