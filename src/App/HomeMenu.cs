namespace Karaokous;

internal sealed class HomeMenu(Action perform, Action playlist, Action configure, Action quit)
{
    internal record Item(string Label, string Hint, string Artwork, Action Activate);

    public Item[] Items { get; } =
    [
        new("Perform",   "Start performing!",                "intro_sing.svg",      perform),
        new("Playlist",  "View playlist",                    "intro_sing.svg",      playlist),
        new("Configure", "Configure audio and game options.", "intro_configure.svg", configure),
        new("Quit",      "Quit",                             "intro_quit.svg",      quit)
    ];

    public int Selected { get; private set; }

    public void Activate(int index)
    {
        Selected = index;
        Items[index].Activate();
    }

    public void Move(int direction) => Selected = (Selected + direction + Items.Length) % Items.Length;

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Enter: Activate(Selected); break;
            case Key.Escape: quit(); break;
        }
    }
}
