using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>A measured button with its text style, alignment and optional command.</summary>
/// <param name="Text">Button caption without the singer mark.</param>
/// <param name="Face">Theme text style name.</param>
/// <param name="CellWidth">Total space assigned to the button.</param>
/// <param name="TextWidth">Width available for the caption.</param>
/// <param name="TextHeight">Desired caption height.</param>
/// <param name="Alignment">Placement of the caption within its cell.</param>
/// <param name="Command">Action invoked by a press, if enabled.</param>
/// <param name="TextColor">Optional singer color override.</param>
/// <param name="Symbol">Optional mark before the caption.</param>
internal sealed record PopupOption(string Text, string Face, double CellWidth, double TextWidth,
    double TextHeight, TextAlignment Alignment, ICommand? Command, System.Drawing.Color? TextColor = null,
    string? Symbol = null)
{
    /// <summary>Accessible caption including the singer mark when present.</summary>
    public string Title => Symbol == null ? Text : $"{Symbol} {Text}";
}

/// <summary>One centered row of buttons in the action menu or vocal grid.</summary>
internal sealed record PopupRow(PopupOption[] Options, double Height);

/// <summary>Lays out popup rows and contextual help around the current selection.</summary>
internal sealed class PopupViewModel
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

    /// <summary>Measures the panel and centers the buttons in each row.</summary>
    public PopupViewModel(MenuTheme theme, double width, double height, PopupRow[] rows,
        string hint, double commentCenter, double maxLineHeight = double.PositiveInfinity)
    {
        Background = theme.Picture("instrumentmenu_bg.svg");
        PanelWidth = width;
        PanelHeight = height;
        Rows = rows;
        Lines = hint.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        if (Lines.Length == 0)
            return;

        var labels = Lines.Select(line => theme.Label("instrumentmenu_comment", line)).ToArray();
        double widest = labels.Max(label => label.Advance);
        double scale = Math.Min(1, Math.Min(MaxWidth / widest, maxLineHeight / labels[0].Height));
        CommentWidth = widest * scale;
        LineHeight = labels[0].Height * scale;
        CommentOffset = new Thickness(0, commentCenter - Lines.Length * LineHeight / 2, 0, 0);
    }

    public static string Face(bool selected) => selected ? "instrumentmenu_option_selected" : "instrumentmenu_option";

    /// <summary>Builds the visible rows and binds each command to the matching action index.</summary>
    public static PopupViewModel List(MenuTheme theme, double height, string[] titles, int selected, string hint,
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

        return new PopupViewModel(theme, width, lines * step, rows, hint, height - bottomMargin * Width);
    }
}
