using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

/// <summary>Text, appearance and command for a single selectable menu row.</summary>
internal sealed record MenuRow(string Title, bool Selected, double Height, ICommand Command, double Zoom = 1, bool Gap = false)
{
    public string Face => Selected ? "mainmenu_option_selected" : "mainmenu_option";
    public double Opacity => Selected ? 1 : .65;
}

/// <summary>Text and commands for the navigation strip at the bottom of a menu.</summary>
internal sealed record Footer(Bitmap? Background, string Text)
{
    public Footer(MenuTheme theme, string text) : this(theme.Picture("mainmenu_comment_bg.svg"), text) { }
}

/// <summary>Positions the shared selection bar and rows for Home and Configure.</summary>
internal abstract class ChoiceListViewModel : ScreenViewModel
{
    /// <summary>Theme artwork for the selected menu row.</summary>
    public Bitmap? Highlight { get; protected set => SetProperty(ref field, value); }
    public MenuRow[] Rows { get; protected set => SetProperty(ref field, value); } = [];
    public double Step { get; protected set => SetProperty(ref field, value); }
    public double BarHeight { get; protected set => SetProperty(ref field, value); }
    public double BarWidth { get; protected set => SetProperty(ref field, value); }

    /// <summary>Destination row relative to the visible portion of the list.</summary>
    public int Target { get; protected set; }

    /// <summary>Vertical position of the highlight in theme coordinates.</summary>
    public double SelectionY { get; set => SetProperty(ref field, value); }
}
