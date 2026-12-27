using Avalonia.Media;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

// Start sings all parts. A singer's name is a shortcut to just that part.
// Duets share one name row, while larger groups show every name at once.
internal sealed class VocalSelectionViewModel(SongSelection selection, Action drawBackground) : ScreenViewModel
{
    internal enum Result { Stay, Start, Cancel }

    readonly string[] names = PartNames(selection.Chart.Parts);
    int cursor;
    int duetPart;

    public SongSelection Selection => selection;
    public bool CanAutoStart { get; private set; } = true;
    bool Duet => names.Length == 2;
    int Quit => Duet ? 2 : names.Length + 1;

    static string[] PartNames(Part[] parts)
    {
        var counts = parts.CountBy(part => part.Name).ToDictionary();
        return parts.Select((part, i) => counts[part.Name] == 1
            ? part.Name
            : $"{part.Name} (P{i + 1})").ToArray();
    }

    public Result HandleKey(Key key, double height)
    {
        switch (key)
        {
            case Key.Escape: return Result.Cancel;
            case Key.Enter: return Choose(cursor);

            case Key.Left or Key.Right:
                int direction = key == Key.Left ? -1 : 1;
                if (Duet)
                {
                    if (cursor == 1) duetPart = (duetPart + direction + names.Length) % names.Length;
                    cursor = 1;
                }
                else cursor = Math.Clamp(cursor + direction, 0, Quit);
                break;

            case Key.Up or Key.Down:
                MoveRow(key == Key.Up ? -1 : 1, height);
                break;
            default: return Result.Stay;
        }

        // Once the singer interacts, wait for a deliberate choice.
        CanAutoStart = false;
        return Result.Stay;
    }

    public void MoveRow(int direction, double height)
    {
        int columns = VoiceGrid.Fit(names.Length, height).Columns;
        if (direction > 0) cursor = cursor == 0 ? 1 : Math.Min(Quit, cursor + columns);
        else cursor = cursor == Quit ? Quit - 1 : Math.Max(0, cursor - columns);
        CanAutoStart = false;
    }

    public void DrawReady() => drawBackground();

    string Hint => cursor == 0 ? "Start performing"
        : cursor == Quit ? "Exit to song browser"
        : Duet ? "Change vocal track" : "Sing this part";

    public Result Choose(int index)
    {
        CanAutoStart = false;
        cursor = index;
        if (cursor == Quit) return Result.Cancel;
        if (cursor != 0) selection.PartIndex = Duet ? duetPart : cursor - 1;
        return Result.Start;
    }

    public PopupViewModel? Parts { get; private set => SetProperty(ref field, value); }

    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action<int> choose)
    {
        var select = actions.Choose(choose);
        Parts = Duet
            ? PopupViewModel.List(theme, height, ["Start", names[duetPart], "Quit"], cursor, Hint, .08, select)
            : Group(theme, height, select);
        return this;
    }

    PopupViewModel Group(MenuTheme theme, double height, Func<int, ICommand> choose)
    {
        var grid = VoiceGrid.Fit(names.Length, height);
        int lines = grid.Rows + 2;
        double step = Math.Min(.046 * Width, Math.Max(1, height - .16 * Width) / lines);
        double panelHeight = lines * step;

        // Preserve the open space either side of each name in the original theme.
        double widest = names.Select((name, i) =>
            theme.Label(PopupViewModel.Face(cursor == i + 1), name).Advance).Max();
        double cell = Math.Min(.9 * Width / grid.Columns, widest + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);

        PopupOption Option(string name, int index, double slot, double w, double h) =>
            new(name, PopupViewModel.Face(cursor == index), slot, w, h, TextAlignment.Center,
                choose(index));

        PopupRow Edge(string title, int index) =>
            new([Option(title, index, width, width - .03 * Width, .63 * step)], step);

        var singers = names.Select((name, i) => Option(name, i + 1, cell, cell - 2 * inset, inset));
        var rows = singers.Chunk(grid.Columns).Select(parts => new PopupRow(parts, step));
        double comment = (height + panelHeight) / 2 + .04 * Width;
        return new PopupViewModel(theme, width, panelHeight, [Edge("Start", 0), .. rows, Edge("Quit", names.Length + 1)],
            Hint, comment, .63 * step);
    }
}
