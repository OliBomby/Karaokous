using System.Windows.Input;

namespace Karaokous;

/// <summary>
/// Describes the actions available for a browser queue, playlist or individual request.
/// </summary>
internal sealed class PlaylistPopup
{
    /// <summary>Operation associated with a playlist popup row.</summary>
    internal enum Action { Next, Add, View, Shuffle, Clear, Play, Remove, Up, Down, Back }

    /// <summary>A selectable playlist action with its visible label and hint.</summary>
    record Choice(Action Action, string Name, string Hint);

    readonly Choice[] choices;
    readonly string[] labels;
    int index;

    public long? Target { get; }
    public Action Selected => choices[index].Action;

    /// <summary>Captures the actions and optional request identity for one popup.</summary>
    PlaylistPopup(long? target, List<Choice> items, string backHint = "Back to playlist viewer")
    {
        Target = target;
        items.Add(new(Action.Back, "Back", backHint));
        choices = items.ToArray();
        labels = choices.Select(item => item.Name).ToArray();
    }

    /// <summary>Builds the queue actions offered inside the song browser.</summary>
    public static PlaylistPopup Browser() => new(null,
    [
        new(Action.Next, "Play", ""),
        new(Action.Shuffle, "Shuffle", ""),
        new(Action.View, "View playlist", ""),
        new(Action.Clear, "Clear playlist", "")
    ], backHint: "");

    /// <summary>Builds the actions that apply to the playlist as a whole.</summary>
    public static PlaylistPopup Options() => new(null,
    [
        new(Action.Next, "Continue", "Continue playing"),
        new(Action.Add, "Add songs", "Open the song browser to add more songs"),
        new(Action.Shuffle, "Shuffle", "Randomize the order of the playlist"),
        new(Action.Clear, "Clear and exit", "Remove all the songs from the list")
    ]);

    /// <summary>
    /// Builds the actions for one request while retaining its identity across phone edits.
    /// </summary>
    public static PlaylistPopup Song(long id, int position, int count)
    {
        List<Choice> choices =
        [
            position == 0
                ? new(Action.Play, "Continue", "Start the song already!")
                : new(Action.Play, "Play first", "Ignore the playlist's order and play this song first"),
            new(Action.Remove, "Remove", "Remove this song from the list")
        ];

        if (position > 0)
            choices.Add(new(Action.Up, "Move up", "Move this song up the list"));
        if (position + 1 < count)
            choices.Add(new(Action.Down, "Move down", "Move this song down the list"));

        return new PlaylistPopup(id, choices);
    }

    /// <summary>Moves the popup selection within the available choices.</summary>
    public void Move(int direction) => index = Math.Clamp(index + direction, 0, choices.Length - 1);

    /// <summary>Moves the popup selection within the available choices.</summary>
    public void Move(Key key)
    {
        if (key is Key.Up or Key.Left)
            Move(-1);
        if (key is Key.Down or Key.Right)
            Move(1);
    }

    public int Index => index;
    string Hint => choices[index].Hint;

    public void Select(int row) => index = row;

    public PopupViewModel CreateView(MenuTheme theme, double height, Func<int, ICommand> choose, bool full) =>
        PopupViewModel.List(theme, height, labels, index, Hint, full ? .105 : .12, choose);
}
