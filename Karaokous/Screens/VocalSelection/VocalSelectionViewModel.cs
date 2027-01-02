using Avalonia.Media;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Lets singers select parts and previews their placement before committing a playlist turn.
/// </summary>
/// <param name="selection">Selected song and available vocal parts.</param>
/// <param name="lyrics">Optional preferences for singer colors and symbols.</param>
internal sealed class VocalSelectionViewModel(SongSelection selection, LyricPreferences? lyrics = null) : ScreenViewModel
{
    /// <summary>Indicates whether to keep selecting, start singing or cancel the turn.</summary>
    internal enum Result { Stay, Start, Cancel }

    readonly (string Name, string? Symbol)[] names = PartNames(selection.Chart.Parts, lyrics);
    Dictionary<Part, System.Drawing.Color>? colors;
    int cursor;

    public SongSelection Selection => selection;

    /// <summary>Whether the current selection may start after the inactivity timeout.</summary>
    public bool CanAutoStart { get; private set; } = true;
    int Quit => names.Length + 1;

    /// <summary>Distinguish different singers with the same display name.</summary>
    /// <param name="parts">Vocal parts in chart order.</param>
    /// <param name="options">Optional preferences used to select marks.</param>
    /// <returns>One distinct name and optional mark for each part in picker order.</returns>
    static (string Name, string? Symbol)[] PartNames(Part[] parts, LyricPreferences? options)
    {
        bool singleLead = parts.Count(p => !p.Backing) == 1;
        var symbols = options == null ? null : SingerSymbols.Assign(parts, options);
        var labels = parts.Select(p => (
            Name: singleLead && !p.Backing && p.Name == "P1" ? "Main lyrics" : p.Name,
            Symbol: symbols?.GetValueOrDefault(p))).ToArray();
        var counts = labels.CountBy(label => label).ToDictionary();
        return labels.Select((label, i) => counts[label] == 1 ? label : ($"{label.Name} (P{i + 1})", label.Symbol)).ToArray();
    }

    /// <summary>Routes input between part choices, group layout and confirmation.</summary>
    public Result HandleKey(Key key, double height)
    {
        switch (key)
        {
            case Key.Escape:
                return Result.Cancel;

            case Key.Enter:
                return Choose(cursor);

            case Key.Left or Key.Right:
                int direction = key == Key.Left ? -1 : 1;
                cursor = Math.Clamp(cursor + direction, 0, Quit);
                break;

            case Key.Up or Key.Down:
                MoveRow(key == Key.Up ? -1 : 1, height);
                break;

            default:
                return Result.Stay;
        }

        // Once the singer interacts, wait for a deliberate choice.
        CanAutoStart = false;

        return Result.Stay;
    }

    /// <summary>Navigates vertically using the same grid as the performance.</summary>
    public void MoveRow(int direction, double height)
    {
        int columns = VoiceGrid.Fit(names.Length, height).Columns;

        if (direction > 0)
            cursor = cursor == 0 ? 1 : Math.Min(Quit, cursor + columns);
        else
            cursor = cursor == Quit ? Quit - 1 : Math.Max(0, cursor - columns);

        CanAutoStart = false;
    }

    /// <summary>Describes the currently highlighted part or action.</summary>
    string Hint => cursor switch
    {
        0 => "Start performing",
        _ when cursor == Quit => "Exit to song browser",
        _ when selection.Chart.Parts[cursor - 1].Backing => "Sing the backing vocals",
        _ => "Sing this part"
    };

    /// <summary>Applies a part choice and determines whether the performance can begin.</summary>
    /// <remarks>Start sings all parts. Choosing a singer by name starts only that part.</remarks>
    public Result Choose(int index)
    {
        CanAutoStart = false;
        cursor = index;

        if (cursor == Quit)
            return Result.Cancel;

        selection.PartIndex = cursor == 0 ? null : cursor - 1;

        return Result.Start;
    }

    public PopupViewModel? Parts { get; private set => SetProperty(ref field, value); }

    /// <summary>Builds the solo, duet or group options for the current stage dimensions.</summary>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action<int> choose)
    {
        Parts = Group(theme, height, actions.Choose(choose));

        return this;
    }

    /// <summary>Uses the stage palette for singer buttons only.</summary>
    /// <param name="index">Button index with Start at zero.</param>
    /// <returns>Singer accent, or null for a command or unassigned part.</returns>
    System.Drawing.Color? SingerColor(int index)
    {
        if (index == 0 || index == Quit || colors == null)
            return null;
        var part = selection.Chart.Parts[index - 1];
        return colors.TryGetValue(part, out var color) ? color : null;
    }

    /// <summary>Places group choices in the same grid used by the lyric renderer.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <param name="choose">Creates a command for a button index.</param>
    /// <returns>Measured popup with singer and action rows.</returns>
    PopupViewModel Group(MenuTheme theme, double height, Func<int, ICommand> choose)
    {
        var grid = VoiceGrid.Fit(names.Length, height);
        int lines = grid.Rows + 2;
        double step = Math.Min(.046 * Width, Math.Max(1, height - .16 * Width) / lines);
        double panelHeight = lines * step;

        colors ??= lyrics == null ? [] : new LyricStyles(theme.Style, lyrics).Palette(selection.Chart.Parts);
        // Preserve the open space either side of each name in the original theme.
        double widest = names.Select((label, i) =>
            theme.Label(PopupViewModel.Face(cursor == i + 1), label.Name, SingerColor(i + 1), label.Symbol).Advance).Max();
        double cell = Math.Min(.9 * Width / grid.Columns, widest + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);

        PopupOption Option(string name, int index, double slot, double w, double h, string? symbol = null) =>
            new(name, PopupViewModel.Face(cursor == index), slot, w, h, TextAlignment.Center,
                choose(index), SingerColor(index), symbol);

        PopupRow Edge(string title, int index) =>
            new([Option(title, index, width, width - .03 * Width, .63 * step)], step);

        var singers = names.Select((label, i) => Option(label.Name, i + 1, cell, cell - 2 * inset, inset, label.Symbol));
        var rows = singers.Chunk(grid.Columns).Select(parts => new PopupRow(parts, step));
        double comment = (height + panelHeight) / 2 + .04 * Width;

        return new PopupViewModel(theme, width, panelHeight, [Edge("Start", 0), .. rows, Edge("Quit", Quit)],
            Hint, comment, .63 * step);
    }
}
