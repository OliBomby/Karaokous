using System.Drawing;
using static Karaokous.CombinedGrid;

namespace Karaokous;

/// <summary>Assigns stage rows without changing the singer timelines used by the part picker.</summary>
internal sealed class VocalArrangement
{
    readonly Dictionary<Phrase, Color> colors = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Phrase, string> symbols = new(ReferenceEqualityComparer.Instance);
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
    public string? Symbols(Phrase phrase) => symbols.GetValueOrDefault(phrase);

    static (double Start, string Text) SharedKey(Phrase phrase) =>
        (phrase.Start, string.Concat(phrase.Notes.Select(n => n.Text)));

    public VocalArrangement(Part[] parts, LyricPreferences options, LyricStyles styles)
    {
        // Keep the part picker's order. Give each singer a display copy of
        // group cues so two members of a trio can sing in their own colors.
        var leads = parts.Where(p => !p.Backing).Select(p => (Singer: p, Part: CopyShared(p))).ToArray();
        int voices = leads.Select(l => l.Singer).Distinct().Count();
        useGroupColors = voices > 1 && options.SingerColors != SingerStyleMode.Off;
        var backing = parts.Where(p => p.Backing).ToArray();
        Combined = options.UsesCombinedLayout(voices);

        bool generate = Combined && options.SingerSymbols == SingerStyleMode.ChartAndGenerated;
        var assigned = generate ? SingerSymbols.Assign(parts, options) : [];
        var groupSymbols = new Dictionary<(double Start, string Text), string>();
        var together = new List<Phrase>();
        if (voices > 1)
        {
            // Holds can be trimmed differently in two singers' copies of a group line.
            // A duet in a trio still belongs to just the two named singers.
            var groups = leads.SelectMany(p => p.Part.Lines.Where(l => l.Shared).Select(l => (p.Singer, Line: l)))
                .GroupBy(c => SharedKey(c.Line));
            foreach (var group in groups)
            {
                var members = group.Select(c => c.Singer).Distinct().ToArray();
                if (generate)
                {
                    // Keep the words readable when a large cast sings together.
                    string separator = members.Length <= 3 ? " " : "";
                    groupSymbols[group.Key] = string.Join(separator, members.Select(s => assigned[s]));
                }
                if (members.Length != voices)
                    continue;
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
            // A chart-supplied group label and color already identify the subgroup.
            // Show one copy on the combined stage while retaining all selectable parts.
            if (options.SingerSymbols != SingerStyleMode.Off && useGroupColors)
            {
                var shown = new HashSet<((double, string) Key, double End, string Label, string Color)>();
                individual = individual.Where(c => !c.Line.Shared || c.Line.SingerSymbols.Length == 0 ||
                    c.Line.GroupColor is not { } color ||
                    shown.Add((SharedKey(c.Line), c.Line.End, c.Line.SingerSymbols, color)));
            }
            var support = backing.SelectMany(p => p.Lines.Select(l => new Cue(p, l)));
            var timeline = Timeline(individual.Concat(together.Select(l => new Cue(null, l))).Concat(support));
            foreach (var cue in timeline)
            {
                if (cue.Singer == null)
                    chorus.Add(cue.Line);
                else if (palette.TryGetValue(cue.Singer, out var accent))
                    colors[cue.Line] = accent;

                // Attach marks after trimming holds, while we still know the
                // singer. A grid cell may contain several different singers.
                if (options.SingerSymbols == SingerStyleMode.Off || cue.Singer?.Backing == true)
                    continue;
                if (cue.Line.SingerSymbols.Length > 0)
                    symbols[cue.Line] = cue.Line.SingerSymbols;
                else if (generate)
                    symbols[cue.Line] = cue.Line.Shared ? groupSymbols[SharedKey(cue.Line)] : assigned[cue.Singer!];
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
