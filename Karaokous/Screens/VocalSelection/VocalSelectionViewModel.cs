using Avalonia.Media;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Lets singers select parts and previews their placement before committing a playlist turn.
/// </summary>
internal sealed class VocalSelectionViewModel(SongSelection selection, Settings? settings = null) : ScreenViewModel
{
    /// <summary>Indicates whether to keep selecting, start singing or cancel the turn.</summary>
    internal enum Result { Stay, Start, Cancel }

    readonly string[] names = PartNames(selection.Chart.Parts);
    int cursor;

    public SongSelection Selection => selection;

    /// <summary>Whether the current selection may start after the inactivity timeout.</summary>
    public bool CanAutoStart { get; private set; } = true;
    int Quit => names.Length + 1;

    /// <summary>Creates distinct labels for the vocal parts in the chart.</summary>
    static string[] PartNames(Part[] parts)
    {
        var counts = parts.CountBy(part => part.Name).ToDictionary();
        return parts.Select((part, i) => counts[part.Name] == 1
            ? part.Name
            : $"{part.Name} (P{i + 1})").ToArray();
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

            case Key.C when cursor > 0 && cursor < Quit && settings != null:
                ChangeColor(settings, cursor - 1);
                break;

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

    void ChangeColor(Settings profile, int index)
    {
        string file = selection.Song.File;
        if (!profile.VoiceColors.TryGetValue(file, out var saved))
            profile.VoiceColors[file] = saved = [];
        int key = selection.Chart.Parts[index].Index;
        var colors = profile.Lyrics.Colors;
        int next = Array.IndexOf(colors, saved.GetValueOrDefault(key)) + 1;
        if (next == colors.Length)
            saved.Remove(key);
        else
            saved[key] = colors[next];
        profile.SaveSongs();
    }

    string SingerLabel(int index)
    {
        var part = selection.Chart.Parts[index];
        string? value = settings?.VoiceColors.GetValueOrDefault(selection.Song.File)?.GetValueOrDefault(part.Index);
        return value == null ? names[index] : $"{names[index]}  {value}";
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
    string Hint => cursor == 0 ? "Start performing"
        : cursor == Quit ? "Exit to song browser"
        : "Sing this part   •   C changes this singer’s color";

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

        // Preserve the open space either side of each name in the original theme.
        double widest = names.Select((name, i) =>
            theme.Label(PopupViewModel.Face(cursor == i + 1), SingerLabel(i)).Advance).Max();
        double cell = Math.Min(.9 * Width / grid.Columns, widest + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);

        PopupOption Option(string name, int index, double slot, double w, double h) =>
            new(name, PopupViewModel.Face(cursor == index), slot, w, h, TextAlignment.Center,
                choose(index));

        PopupRow Edge(string title, int index) =>
            new([Option(title, index, width, width - .03 * Width, .63 * step)], step);

        var singers = names.Select((name, i) => Option(SingerLabel(i), i + 1, cell, cell - 2 * inset, inset));
        var rows = singers.Chunk(grid.Columns).Select(parts => new PopupRow(parts, step));
        double comment = (height + panelHeight) / 2 + .04 * Width;

        return new PopupViewModel(theme, width, panelHeight, [Edge("Start", 0), .. rows, Edge("Quit", Quit)],
            Hint, comment, .63 * step);
    }
}
