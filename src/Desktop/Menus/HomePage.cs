using Avalonia;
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

internal sealed class HomePage
{
    public Bitmap? Artwork { get; }
    public Bitmap? Highlight { get; }
    public Footer Hint { get; }
    public MenuRow[] Rows { get; }
    public Thickness Offset { get; }
    public Thickness Cursor { get; }

    public HomePage(HomeMenu home, MenuActions actions, MenuTheme theme, double height, bool loaded)
    {
        var item = home.Items[home.Selected];
        Artwork = theme.Picture(item.Artwork);
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        Hint = new Footer(theme, loaded ? item.Hint : "Scanning songs…");

        double step = Math.Min(89, height / 8);
        Offset = new Thickness(164, height / 2 - 2.05 * step, 0, 0);
        Cursor = new Thickness(0, (home.Selected + .5) * step - 25, 0, 0);
        Rows = home.Items.Select((entry, i) => new MenuRow(entry.Label, home.Selected == i, step,
            actions.Run(() => home.Activate(i)))).ToArray();
    }
}
