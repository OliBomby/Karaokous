using System.Windows.Input;

namespace Karaokous;

internal sealed class PlaylistPopup
{
    internal enum Action { Next, Add, View, Shuffle, Clear, Play, Remove, Up, Down, Back }

    record Choice(Action Action, string Name, string Hint);

    readonly Choice[] choices;
    readonly string[] labels;
    int index;

    public long? Target { get; }
    public Action Selected => choices[index].Action;

    PlaylistPopup(long? target, List<Choice> items, string backHint = "Back to playlist viewer")
    {
        Target = target;
        items.Add(new(Action.Back, "Back", backHint));
        choices = items.ToArray();
        labels = choices.Select(item => item.Name).ToArray();
    }

    public static PlaylistPopup Browser() => new(null,
    [
        new(Action.Next, "Play", ""),
        new(Action.Shuffle, "Shuffle", ""),
        new(Action.View, "View playlist", ""),
        new(Action.Clear, "Clear playlist", "")
    ], backHint: "");

    public static PlaylistPopup Options() => new(null,
    [
        new(Action.Next, "Continue", "Continue playing"),
        new(Action.Add, "Add songs", "Open the song browser to add more songs"),
        new(Action.Shuffle, "Shuffle", "Randomize the order of the playlist"),
        new(Action.Clear, "Clear and exit", "Remove all the songs from the list")
    ]);

    public static PlaylistPopup Song(long id, int position, int count)
    {
        List<Choice> choices =
        [
            position == 0
                ? new(Action.Play, "Continue", "Start the song already!")
                : new(Action.Play, "Play first", "Ignore the playlist's order and play this song first"),
            new(Action.Remove, "Remove", "Remove this song from the list")
        ];

        if (position > 0) choices.Add(new(Action.Up, "Move up", "Move this song up the list"));
        if (position + 1 < count) choices.Add(new(Action.Down, "Move down", "Move this song down the list"));
        return new PlaylistPopup(id, choices);
    }

    public void Move(int direction) => index = Math.Clamp(index + direction, 0, choices.Length - 1);

    public void Move(Key key)
    {
        if (key is Key.Up or Key.Left) Move(-1);
        if (key is Key.Down or Key.Right) Move(1);
    }

    public int Index => index;
    string Hint => choices[index].Hint;
    public void Select(int row) => index = row;

    public PopupViewModel CreateView(MenuTheme theme, double height, Func<int, ICommand> choose, bool full) =>
        PopupViewModel.List(theme, height, labels, index, Hint, full ? .105 : .12, choose);
}
