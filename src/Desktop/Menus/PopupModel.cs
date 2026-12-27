using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed record PopupOption(string Title, string Face, double CellWidth, double TextWidth,
    double TextHeight, TextAlignment Alignment, ICommand? Command);

internal sealed record PopupRow(PopupOption[] Options, double Height);

// The same themed panel hosts a list of actions or a grid of vocal parts.
// Each row centers its own buttons, including an incomplete final singer row.
internal sealed class PopupModel
{
    const double MaxWidth = .94 * Width;
    public Bitmap? Background { get; }
    public double PanelWidth { get; }
    public double PanelHeight { get; }
    public PopupRow[] Rows { get; }
    public Thickness CommentOffset { get; }
    public double CommentWidth { get; }
    public double LineHeight { get; }
    public string[] Lines { get; }

    PopupModel(MenuTheme theme, double width, double height, PopupRow[] rows,
        string hint, double commentCenter, double maxLineHeight = double.PositiveInfinity)
    {
        Background = theme.Picture("instrumentmenu_bg.svg");
        PanelWidth = width;
        PanelHeight = height;
        Rows = rows;
        Lines = hint.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (Lines.Length == 0) return;

        var labels = Lines.Select(line => theme.Label("instrumentmenu_comment", line)).ToArray();
        double widest = labels.Max(label => label.Advance);
        double scale = Math.Min(1, Math.Min(MaxWidth / widest, maxLineHeight / labels[0].Height));
        CommentWidth = widest * scale;
        LineHeight = labels[0].Height * scale;
        CommentOffset = new Thickness(0, commentCenter - Lines.Length * LineHeight / 2, 0, 0);
    }

    static string Face(bool selected) => selected ? "instrumentmenu_option_selected" : "instrumentmenu_option";

    public static PopupModel Pause(MenuTheme theme, double height, PauseMenu menu, Func<int, ICommand>? choose) =>
        List(theme, height, menu.Labels, menu.Index, menu.Hint, .08, choose);

    public static PopupModel Playlist(MenuTheme theme, double height, PlaylistPopup menu, Func<int, ICommand> choose, bool full) =>
        List(theme, height, menu.Labels, menu.Index, menu.Hint, full ? .105 : .12, choose);

    public static PopupModel Vocals(MenuTheme theme, double height, VocalMenu menu, Func<int, ICommand> choose) =>
        menu.Duet
            ? List(theme, height, menu.Labels, menu.Cursor, menu.Hint, .08, choose)
            : Group(theme, height, menu, choose);

    static PopupModel List(MenuTheme theme, double height, string[] titles, int selected, string hint,
        double bottomMargin, Func<int, ICommand>? choose)
    {
        // The theme's font box includes blank space. Use 85% for line spacing.
        const double spacing = .85;
        var labels = titles.Select((name, i) => theme.Label(Face(i == selected), name)).ToArray();
        int lines = titles.Length + 1;
        double step = Math.Min(labels[selected].Height * spacing, height * .56 / lines);
        double width = Math.Min(MaxWidth, labels.Max(label => label.Advance) + 2 * step);

        var rows = titles.Select((title, i) =>
        {
            var option = new PopupOption(title, Face(i == selected), width, width - 2 * step,
                step / spacing, TextAlignment.Left, choose?.Invoke(i));
            return new PopupRow([option], step);
        }).ToArray();

        return new PopupModel(theme, width, lines * step, rows, hint, height - bottomMargin * Width);
    }

    static PopupModel Group(MenuTheme theme, double height, VocalMenu menu, Func<int, ICommand> choose)
    {
        var names = menu.Labels;
        var grid = VoiceGrid.Fit(names.Length, height);
        int lines = grid.Rows + 2;
        double step = Math.Min(.046 * Width, Math.Max(1, height - .16 * Width) / lines);
        double panelHeight = lines * step;

        // Preserve the open space either side of each name in the original theme.
        double widest = names.Select((name, i) => theme.Label(Face(menu.Cursor == i + 1), name).Advance).Max();
        double cell = Math.Min(.9 * Width / grid.Columns, widest + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);

        PopupOption Option(string name, int index, double slot, double w, double h) =>
            new(name, Face(menu.Cursor == index), slot, w, h, TextAlignment.Center,
                choose(index));

        PopupRow Edge(string title, int index) =>
            new([Option(title, index, width, width - .03 * Width, .63 * step)], step);

        var singers = names.Select((name, i) => Option(name, i + 1, cell, cell - 2 * inset, inset));
        var rows = singers.Chunk(grid.Columns).Select(parts => new PopupRow(parts, step));
        double comment = (height + panelHeight) / 2 + .04 * Width;
        return new PopupModel(theme, width, panelHeight, [Edge("Start", 0), .. rows, Edge("Quit", names.Length + 1)],
            menu.Hint, comment, .63 * step);
    }
}
