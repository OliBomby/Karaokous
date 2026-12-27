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
internal abstract class ChoiceListViewModel : ScreenViewModel
{
    public Bitmap? Highlight { get; protected set => SetProperty(ref field, value); }
    public MenuRow[] Rows { get; protected set => SetProperty(ref field, value); } = [];
    public double Step { get; protected set => SetProperty(ref field, value); }
    public double BarHeight { get; protected set => SetProperty(ref field, value); }
    public double BarWidth { get; protected set => SetProperty(ref field, value); }
    public double SelectionY { get; set => SetProperty(ref field, value); }
}
