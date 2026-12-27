using Avalonia;

namespace Karaokous;

internal sealed class HomePage : ChoicePage
{
    public Footer Hint { get; }
    public Thickness Offset { get; }

    public HomePage(HomeMenu home, MenuActions actions, MenuTheme theme, double height, bool loaded) : base(theme)
    {
        var item = home.Items[home.Selected];
        Background = theme.Picture(item.Artwork);
        Hint = new Footer(theme, loaded ? item.Hint : "Scanning songs…");

        Step = Math.Min(89, height / 8);
        BarWidth = 306;
        BarHeight = 51;
        SelectionY = home.Selected * Step + .5;
        Offset = new Thickness(164, 0, 0, .1 * Step);
        Rows = home.Items.Select((entry, i) => new MenuRow(entry.Label, home.Selected == i, Step,
            actions.Run(() => home.Activate(i)))).ToArray();
    }
}
