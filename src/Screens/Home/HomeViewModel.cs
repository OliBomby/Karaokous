using Avalonia;

namespace Karaokous;

internal sealed class HomeViewModel(Action perform, Action playlist, Action configure, Action quit) : ChoiceListViewModel
{
    sealed record Item(string Label, string Hint, string Artwork, Action Activate);

    readonly Item[] items =
    [
        new("Perform",   "Start performing!",                "intro_sing.svg",      perform),
        new("Playlist",  "View playlist",                    "intro_sing.svg",      playlist),
        new("Configure", "Configure audio and game options.", "intro_configure.svg", configure),
        new("Quit",      "Quit",                             "intro_quit.svg",      quit)
    ];

    int selected;

    void Activate(int index)
    {
        selected = index;
        items[index].Activate();
    }

    public void Move(int direction) => selected = (selected + direction + items.Length) % items.Length;

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Enter: Activate(selected); break;
            case Key.Escape: quit(); break;
        }
    }

    public NoticeViewModel? Notice { get; private set => SetProperty(ref field, value); }
    public Footer? Hint { get; private set => SetProperty(ref field, value); }
    public Thickness Offset { get; private set => SetProperty(ref field, value); }

    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height,
        bool loaded, GuestAddress? address)
    {
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        Notice = address == null ? null : NoticeViewModel.Create(theme, height, address);

        var item = items[selected];
        Background = theme.Picture(item.Artwork);
        Hint = new Footer(theme, loaded ? item.Hint : "Scanning songs…");

        Step = Math.Min(89, height / 8);
        BarWidth = 306;
        BarHeight = 51;
        SelectionY = selected * Step + .5;
        Offset = new Thickness(164, 0, 0, .1 * Step);
        Rows = items.Select((entry, i) => new MenuRow(entry.Label, selected == i, Step,
            actions.Run(() => Activate(i)))).ToArray();
        return this;
    }
}
