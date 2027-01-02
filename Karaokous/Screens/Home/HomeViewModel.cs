using Avalonia;

namespace Karaokous;

/// <summary>
/// Presents the four home actions and tracks which one keyboard or pointer input will
/// activate.
/// </summary>
internal sealed class HomeViewModel(Action perform, Action playlist, Action configure, Action quit) : ChoiceListViewModel
{
    /// <summary>A home menu entry with its themed artwork, text and destination.</summary>
    sealed record Item(string Label, string Hint, string Artwork, Action Activate);

    readonly Item[] items =
    [
        new("Perform",   "Start performing!",                "intro_sing.svg",      perform),
        new("Playlist",  "View playlist",                    "intro_sing.svg",      playlist),
        new("Configure", "Configure audio and game options.", "intro_configure.svg", configure),
        new("Quit",      "Quit",                             "intro_quit.svg",      quit)
    ];

    int selected;

    /// <summary>Invokes the destination associated with the selected home menu entry.</summary>
    void Activate(int index)
    {
        selected = index;
        items[index].Activate();
    }

    public void Move(int direction) => selected = (selected + direction + items.Length) % items.Length;

    /// <summary>Wraps the selection around the menu and activates it on confirmation.</summary>
    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up:
                Move(-1);
                break;

            case Key.Down:
                Move(1);
                break;

            case Key.Enter:
                Activate(selected);
                break;

            case Key.Escape:
                int quitIndex = items.Length - 1;
                if (selected == quitIndex)
                    Activate(quitIndex);
                else
                    selected = quitIndex;
                break;
        }
    }

    public NoticeViewModel? Notice { get; private set => SetProperty(ref field, value); }
    public Footer? Hint { get; private set => SetProperty(ref field, value); }
    public Thickness Offset { get; private set => SetProperty(ref field, value); }

    /// <summary>Binds the selection, hints and guest notice to the current menu theme.</summary>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height,
        bool loaded, GuestAddress? address)
    {
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        Notice = address == null ? null : NoticeViewModel.Create(theme, height, address);

        var item = items[selected];
        Background = theme.Picture(item.Artwork);
        Hint = new Footer(theme, loaded ? item.Hint : "Scanning songs...");

        Step = Math.Min(89, height / 8);
        BarWidth = 306;
        BarHeight = 51;
        Target = selected;
        Offset = new Thickness(164, 0, 0, .1 * Step);
        Rows = items.Select((entry, i) => new MenuRow(entry.Label, selected == i, Step,
            actions.Run(() => Activate(i)))).ToArray();

        return this;
    }
}
