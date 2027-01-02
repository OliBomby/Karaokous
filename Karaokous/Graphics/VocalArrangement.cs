using System.Drawing;
using static Karaokous.CombinedGrid;

namespace Karaokous;

/// <summary>
/// Turns the selected vocal parts into the panels shown on stage. Separate mode keeps one
/// panel per part. Combined mode lets singers take turns in the center and opens more
/// panels when their lines overlap.
/// </summary>
/// <remarks>
/// A panel can change singers. Colors and symbols therefore follow the displayed phrase,
/// even when its final hold was shortened to make room for the next singer. The original
/// parts remain available for the part picker and audio playback.
/// </remarks>
internal sealed class VocalArrangement
{
    readonly Dictionary<Phrase, Color> colors = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Phrase, string> symbols = new(ReferenceEqualityComparer.Instance);
    readonly bool useGroupColors;

    /// <summary>Consecutive stretches of the song that each keep the same panel positions.</summary>
    public Passage[] Passages { get; }

    /// <summary>Whether the selected lead singers share panels. Backing parts do not count as leads.</summary>
    public bool Combined { get; }

    /// <summary>Plans the entire performance before any lines are measured or wrapped.</summary>
    /// <param name="parts">Selected singers and backing parts in picker order.</param>
    /// <param name="options">Layout, color and symbol preferences for this performance.</param>
    /// <param name="styles">Resolves the singer palette against the active theme.</param>
    public VocalArrangement(Part[] parts, LyricPreferences options, LyricStyles styles)
    {
        var leads = parts.Where(part => !part.Backing).Select(CreateLead).ToArray();
        var backing = parts.Where(part => part.Backing).ToArray();
        int voices = leads.Select(lead => lead.Singer).Distinct().Count();

        Combined = options.UsesCombinedLayout(voices);
        useGroupColors = voices > 1 && options.SingerColors != SingerStyleMode.Off;

        var palette = styles.Palette(parts);
        var marks = Combined && options.SingerSymbols == SingerStyleMode.ChartAndGenerated
            ? SingerSymbols.Assign(parts, options) : [];
        var shared = FindSharedLines(leads, voices, marks);

        Passages = Combined
            ? Combine(leads, backing, shared, palette, marks, options.SingerSymbols)
            : Separate(leads, backing, shared, palette);
    }

    /// <summary>Gives a nonwhite chart group color priority over the individual singer's accent.</summary>
    /// <param name="phrase">A displayed phrase from <see cref="Passages"/>.</param>
    /// <returns>The effective accent, or null to leave the highlight unchanged.</returns>
    public Color? Accent(Phrase phrase)
    {
        if (useGroupColors && LyricStyles.Parse(phrase.GroupColor) is { } group && group.ToArgb() != Color.White.ToArgb())
            return group;

        return colors.TryGetValue(phrase, out var color) ? color : null;
    }

    /// <summary>Looks up the marks assigned to this phrase after overlapping holds were trimmed.</summary>
    /// <param name="phrase">Displayed phrase from the current passage.</param>
    /// <returns>Chart or generated symbols, or null when no marks apply.</returns>
    public string? Symbols(Phrase phrase) => symbols.GetValueOrDefault(phrase);

    /// <summary>Pairs the original singer used for palette lookup with their on-stage copy.</summary>
    /// <param name="Singer">Original part used as the palette key.</param>
    /// <param name="Panel">Part with separate copies of any shared lines.</param>
    readonly record struct Lead(Part Singer, Part Panel);

    /// <summary>Gives each singer their own copy of shared phrases so their colors can differ.</summary>
    /// <param name="singer">Selected lead in the source chart.</param>
    /// <returns>The original singer paired with their display part.</returns>
    static Lead CreateLead(Part singer)
    {
        if (!singer.Lines.Any(line => line.Shared))
            return new(singer, singer);

        var lines = singer.Lines.Select(line => line.Shared ? line with { } : line).ToArray();
        return new(singer, singer with { Lines = lines });
    }

    /// <summary>Copies of a shared line can have different end times when singers release a hold separately.</summary>
    /// <param name="phrase">One singer's copy of the shared line.</param>
    /// <returns>Onset in seconds and exact sung text, excluding the release time.</returns>
    static (double Start, string Text) SharedKey(Phrase phrase) =>
        (phrase.Start, string.Concat(phrase.Notes.Select(note => note.Text)));

    /// <summary>Tracks the individual copies of a chorus and the one version used in combined mode.</summary>
    sealed class SharedLines
    {
        /// <summary>All individual copies to skip when drawing a single chorus.</summary>
        public readonly HashSet<Phrase> ChorusCopies = new(ReferenceEqualityComparer.Instance);

        /// <summary>One copy per chorus, ending at the earliest release.</summary>
        public readonly List<Phrase> Choruses = [];

        /// <summary>Marks for every participating singer keyed by onset and words.</summary>
        public readonly Dictionary<(double Start, string Text), string> GroupMarks = [];
    }

    /// <summary>
    /// A chorus includes every lead. A duet in a trio keeps its two singers' identities,
    /// even if the chart gives them identical words. Both kinds of group can have marks.
    /// </summary>
    /// <param name="leads">Selected leads and their display copies.</param>
    /// <param name="voices">Number of distinct lead singers.</param>
    /// <param name="marks">Generated and chart marks by singer, empty when generation is disabled.</param>
    /// <returns>Chorus membership, representative lines and any generated group marks.</returns>
    static SharedLines FindSharedLines(Lead[] leads, int voices, Dictionary<Part, string> marks)
    {
        var shared = new SharedLines();
        if (voices < 2)
            return shared;

        var groups = from lead in leads
                     from line in lead.Panel.Lines
                     where line.Shared
                     group (lead.Singer, Line: line) by SharedKey(line);

        foreach (var group in groups)
        {
            var members = group.Select(copy => copy.Singer).Distinct().ToArray();

            if (marks.Count > 0)
            {
                string separator = members.Length <= 3 ? " " : "";
                shared.GroupMarks[group.Key] = string.Join(separator, members.Select(singer => marks[singer]));
            }

            if (members.Length != voices)
                continue;

            shared.ChorusCopies.UnionWith(group.Select(copy => copy.Line));
            shared.Choruses.Add(group.MinBy(copy => copy.Line.End).Line);
        }

        return shared;
    }

    /// <summary>Keeps all copies of a chorus in their own panels with the common highlight.</summary>
    /// <param name="leads">Selected leads and their display copies.</param>
    /// <param name="backing">Backing parts in chart order.</param>
    /// <param name="shared">Chorus membership and marks for shared lines.</param>
    /// <param name="palette">Accent colors indexed by original singer.</param>
    /// <returns>One passage covering the whole performance, with backing parts last.</returns>
    Passage[] Separate(Lead[] leads, Part[] backing, SharedLines shared, Dictionary<Part, Color> palette)
    {
        foreach (var (singer, panel) in leads)
        {
            if (!palette.TryGetValue(singer, out var accent))
                continue;

            foreach (var line in panel.Lines)
                if (!shared.ChorusCopies.Contains(line))
                    colors[line] = accent;
        }

        Part[] panels = [.. leads.Select(lead => lead.Panel), .. backing];
        return [new(double.NegativeInfinity, panels)];
    }

    /// <summary>Places each chorus once in the center and assigns the remaining lines in singing order.</summary>
    /// <param name="leads">Selected leads and their display copies.</param>
    /// <param name="backing">Backing parts in chart order.</param>
    /// <param name="shared">Chorus membership and marks for shared lines.</param>
    /// <param name="palette">Accent colors indexed by original singer.</param>
    /// <param name="marks">Generated and chart marks by singer, empty when generation is disabled.</param>
    /// <param name="symbolMode">Whether to use chart marks, fill gaps or hide all marks.</param>
    /// <returns>Passages with a stable panel arrangement between shared rests.</returns>
    Passage[] Combine(Lead[] leads, Part[] backing, SharedLines shared, Dictionary<Part, Color> palette,
        Dictionary<Part, string> marks, SingerStyleMode symbolMode)
    {
        var individual = from lead in leads
                         from line in lead.Panel.Lines
                         where !shared.ChorusCopies.Contains(line)
                         select new Cue(lead.Singer, line);

        if (symbolMode != SingerStyleMode.Off && useGroupColors)
            individual = DistinctSubgroups(individual);

        var choruses = shared.Choruses.Select(line => new Cue(null, line));
        var support = from part in backing
                      from line in part.Lines
                      select new Cue(part, line);
        var timeline = Timeline(individual.Concat(choruses).Concat(support));

        // Timeline can replace a phrase when trimming a hold. Attach styles to the final copies.
        foreach (var cue in timeline)
        {
            if (cue.Singer != null && palette.TryGetValue(cue.Singer, out var accent))
                colors[cue.Line] = accent;

            if (symbolMode != SingerStyleMode.Off && cue.Singer?.Backing != true)
                AssignSymbols(cue, shared, marks);
        }

        return Plan(timeline);
    }

    /// <summary>One copy identifies the whole subgroup only when the chart supplies both a label and a color.</summary>
    /// <param name="cues">Lead cues excluding full choruses.</param>
    /// <returns>All solos and unmarked copies, plus one cue per matching marked subgroup.</returns>
    static IEnumerable<Cue> DistinctSubgroups(IEnumerable<Cue> cues)
    {
        var shown = new HashSet<((double, string) Key, double End, string Label, string Color)>();

        foreach (var cue in cues)
        {
            var line = cue.Line;
            if (!line.Shared || line.SingerSymbols.Length == 0 || line.GroupColor is not { } color ||
                shown.Add((SharedKey(line), line.End, line.SingerSymbols, color)))
                yield return cue;
        }
    }

    /// <summary>Prefers the chart's label over generated marks for the group or solo singer.</summary>
    /// <param name="cue">Final cue after any hold trimming.</param>
    /// <param name="shared">Chorus membership and marks for shared lines.</param>
    /// <param name="marks">Generated and chart marks by singer, empty when generation is disabled.</param>
    void AssignSymbols(Cue cue, SharedLines shared, Dictionary<Part, string> marks)
    {
        var line = cue.Line;

        if (line.SingerSymbols.Length > 0)
            symbols[line] = line.SingerSymbols;
        else if (marks.Count > 0 && line.Shared)
            symbols[line] = shared.GroupMarks[SharedKey(line)];
        else if (cue.Singer != null && marks.TryGetValue(cue.Singer, out var mark))
            symbols[line] = mark;
    }
}
