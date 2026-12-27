using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal sealed record MenuRow(string Title, bool Selected, double Height, ICommand Command, double Zoom = 1, bool Gap = false)
{
    public string Face => Selected ? "mainmenu_option_selected" : "mainmenu_option";
    public double Opacity => Selected ? 1 : .65;
}

internal sealed record Footer(Bitmap? Background, string Text)
{
    public Footer(MenuTheme theme, string text) : this(theme.Picture("mainmenu_comment_bg.svg"), text) { }
}

// Home and Configure share the same button stack and highlight artwork.
internal abstract class ChoicePage(MenuTheme theme) : MenuPage
{
    public Bitmap? Highlight { get; } = theme.Picture("mainmenu_back_highlight.svg");
    public MenuRow[] Rows { get; protected init; } = [];
    public double Step { get; protected init; }
    public double BarHeight { get; protected init; }
    public double BarWidth { get; protected init; }
    public double SelectionY { get; set => SetProperty(ref field, value); }
}
