using Avalonia.Media;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Lets singers select parts and previews their placement before committing a playlist turn.
/// </summary>
internal sealed class VocalSelectionViewModel(SongSelection selection, LyricPreferences? lyrics = null) : ScreenViewModel
{
    /// <summary>Indicates whether to keep selecting, start singing or cancel the turn.</summary>
    internal enum Result { Stay, Start, Cancel }

    readonly string[] names = PartNames(selection.Chart.Parts);
    Dictionary<Part, System.Drawing.Color>? colors;
    int cursor;

    public SongSelection Selection => selection;

    /// <summary>Whether the current selection may start after the inactivity timeout.</summary>
    public bool CanAutoStart { get; private set; } = true;
    int Quit => names.Length + 1;

    /// <summary>Distinguishes simultaneous lines of one voice from different singers with the same name.</summary>
    static string[] PartNames(Part[] parts)
    {
        bool singleLead = parts.Count(p => !p.Backing && p.OverlapIndex is null or 0) == 1;
        var overlaps = parts.Where(p => p.OverlapIndex > 0).CountBy(p => (p.Name, p.Backing)).ToDictionary();
        string Label(Part part)
        {
            if (part.OverlapIndex is not int index)
                return part.Name;

            // P1 is the fallback when the chart supplies no singer names.
            bool unnamed = singleLead && part.Name == "P1";
            if (index == 0)
                return unnamed ? "Main lyrics" : part.Name;

            string number = overlaps[(part.Name, part.Backing)] > 1 ? $" {index}" : "";
            return unnamed ? $"Overlapping lyrics{number}" : $"{part.Name} (overlap{number})";
        }

        var labels = parts.Select(Label).ToArray();
        var counts = labels.CountBy(label => label).ToDictionary();
        return labels.Select((label, i) => counts[label] == 1 ? label : $"{label} (P{i + 1})").ToArray();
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
        0 when selection.Chart.Parts.Any(p => p.OverlapIndex > 0) => "Sing all parts, including overlapping lines",
        0 => "Start performing",
        _ when cursor == Quit => "Exit to song browser",
        _ => selection.Chart.Parts[cursor - 1] switch
        {
            { Backing: true, OverlapIndex: > 0 } => "Sing only the overlapping backing vocals",
            { Backing: true } => "Sing the backing vocals",
            { OverlapIndex: > 0 } => "Sing only the lines that overlap the main lyrics",
            { OverlapIndex: 0 } => "Sing only the main lines of this part",
            _ => "Sing this part"
        }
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

    /// <summary>Places group choices in the same grid used by the lyric renderer.</summary>
    PopupViewModel Group(MenuTheme theme, double height, Func<int, ICommand> choose)
    {
        var grid = VoiceGrid.Fit(names.Length, height);
        int lines = grid.Rows + 2;
        double step = Math.Min(.046 * Width, Math.Max(1, height - .16 * Width) / lines);
        double panelHeight = lines * step;

        colors ??= lyrics == null ? [] : new LyricStyles(theme.Style, lyrics).Palette(selection.Chart.Parts);
        System.Drawing.Color? SingerColor(int index)
        {
            if (index == 0 || index == Quit)
                return null;
            var part = selection.Chart.Parts[index - 1];
            return colors.TryGetValue(part, out var color) ? color : null;
        }

        // Preserve the open space either side of each name in the original theme.
        double widest = names.Select((name, i) =>
            theme.Label(PopupViewModel.Face(cursor == i + 1), name, SingerColor(i + 1)).Advance).Max();
        double cell = Math.Min(.9 * Width / grid.Columns, widest + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);

        PopupOption Option(string name, int index, double slot, double w, double h) =>
            new(name, PopupViewModel.Face(cursor == index), slot, w, h, TextAlignment.Center,
                choose(index), SingerColor(index));

        PopupRow Edge(string title, int index) =>
            new([Option(title, index, width, width - .03 * Width, .63 * step)], step);

        var singers = names.Select((name, i) => Option(name, i + 1, cell, cell - 2 * inset, inset));
        var rows = singers.Chunk(grid.Columns).Select(parts => new PopupRow(parts, step));
        double comment = (height + panelHeight) / 2 + .04 * Width;

        return new PopupViewModel(theme, width, panelHeight, [Edge("Start", 0), .. rows, Edge("Quit", Quit)],
            Hint, comment, .63 * step);
    }
}
