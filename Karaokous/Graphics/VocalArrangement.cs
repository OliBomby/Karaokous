using System.Drawing;
using static Karaokous.CombinedGrid;

namespace Karaokous;

/// <summary>Assigns stage rows without changing the singer timelines used by the part picker.</summary>
internal sealed class VocalArrangement
{
    readonly Dictionary<Phrase, Color> colors = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<Phrase> chorus = new(ReferenceEqualityComparer.Instance);
    readonly bool useGroupColors;

    public Passage[] Passages { get; }
    public Part[] Chorus { get; } = [];
    public bool Combined { get; }
    public Color? Accent(Phrase phrase)
    {
        if (useGroupColors && LyricStyles.Parse(phrase.GroupColor) is { } group && group.ToArgb() != Color.White.ToArgb())
            return group;
        return colors.TryGetValue(phrase, out var color) ? color : null;
    }
    public bool Everyone(Phrase phrase) => chorus.Contains(phrase);

    public VocalArrangement(Part[] parts, LyricPreferences options, LyricStyles styles)
    {
        // Keep the part picker's order. Give each singer a display copy of
        // group cues so two members of a trio can sing in their own colors.
        var leads = parts.Where(p => !p.Backing).Select(p => (Singer: p, Part: CopyShared(p))).ToArray();
        int voices = leads.Select(l => l.Singer).Distinct().Count();
        useGroupColors = voices > 1 && options.SingerColors != SingerColorMode.Off;
        var backing = parts.Where(p => p.Backing).ToArray();
        Combined = options.UsesCombinedLayout(voices);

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
                Chorus = [new Part("", together.OrderBy(l => l.Start).ToArray()), .. backing];
        }

        var palette = styles.Palette(parts);
        if (Combined)
        {
            var individual = leads.SelectMany(p => p.Part.Lines.Where(l => !Everyone(l)).Select(l => new Cue(p.Singer, l)));
            var support = backing.SelectMany(p => p.Lines.Select(l => new Cue(p, l)));
            var timeline = Timeline(individual.Concat(together.Select(l => new Cue(null, l))).Concat(support));
            foreach (var cue in timeline)
            {
                if (cue.Singer == null)
                    chorus.Add(cue.Line);
                else if (palette.TryGetValue(cue.Singer, out var accent))
                    colors[cue.Line] = accent;
            }
            Passages = Plan(timeline);
        }
        else
        {
            Part[] panels = [.. leads.Select(p => p.Part), .. backing];
            Passages = [new(double.NegativeInfinity, panels)];
            foreach (var (singer, part) in leads)
                if (palette.TryGetValue(singer, out var accent))
                    foreach (var line in part.Lines)
                        if (!Everyone(line))
                            colors[line] = accent;
        }
    }

    static Part CopyShared(Part part) => part.Lines.Any(l => l.Shared)
        ? part with { Lines = part.Lines.Select(line => line.Shared ? line with { } : line).ToArray() }
        : part;
}
