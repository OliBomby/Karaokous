namespace Karaokous;

/// <summary>Assign the same symbols in the part picker and throughout the performance.</summary>
internal static class SingerSymbols
{
    // Single-character marks available in the bundled fallback fonts.
    const string Shapes = "●★▲■♥◆♣♠▼✚☀☾✿✖♪☂♞✦○☆△□♡◇♧♤♜✤◎☃◀▶◢◣◥◤" +
                          "☁♕♙❖✉⚑✂✈☘☕✽✓✺❄✪✩✸❀✱✶❋⚙☑♟♫♩⚓☻☺➤✎✫⚡";

    /// <summary>Keeps chart marks and fills gaps from unused symbols when enabled.</summary>
    /// <param name="parts">Selected parts in picker order.</param>
    /// <param name="options">Lyric display preferences for the performance.</param>
    /// <returns>Marks by lead singer, empty outside combined mode or when disabled.</returns>
    public static Dictionary<Part, string> Assign(Part[] parts, LyricPreferences options)
    {
        var symbols = new Dictionary<Part, string>();
        if (options.SingerSymbols == SingerStyleMode.Off)
            return symbols;

        var singers = parts.Where(p => !p.Backing).Distinct().ToArray();
        if (!options.UsesCombinedLayout(singers.Length))
            return symbols;

        // Only solo lines identify one specific singer.
        foreach (var singer in singers)
            if (singer.Lines.FirstOrDefault(l => !l.Shared && l.SingerSymbols.Length > 0) is { } line)
                symbols[singer] = line.SingerSymbols;

        if (options.SingerSymbols == SingerStyleMode.Chart)
            return symbols;

        // Reserve even symbols introduced later in the chart. Text and emoji
        // variants of a shape should never go to two different singers.
        var used = singers.SelectMany(p => p.Lines).Where(l => l.SingerSymbols.Length > 0)
            .SelectMany(l => l.SingerSymbols.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(mark => mark.TrimEnd('\uFE0E', '\uFE0F')).ToHashSet();
        int next = 0;
        foreach (var singer in singers)
        {
            if (symbols.ContainsKey(singer))
                continue;
            string mark;
            do
            {
                mark = next < Shapes.Length ? Shapes[next].ToString() : $"#{next + 1}";
                next++;
            } while (!used.Add(mark));
            symbols[singer] = mark;
        }
        return symbols;
    }
}
