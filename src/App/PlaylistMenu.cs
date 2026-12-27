namespace Karaokous;

internal sealed class PlaylistMenu(Playlist queue)
{
    public readonly record struct Result(Request? Play = null, bool Browse = false, bool Continue = false);

    string? background;
    long? selectedId;
    bool optionsSelected;
    PlaylistPopup? popup;

    public int Index { get; private set; }
    public bool HasPopup => popup != null;

    public void Open(string theme)
    {
        background = Assets.RandomBackground(theme);
        popup = null;
        selectedId = null;
        optionsSelected = false;
        Index = 0;
    }

    // Follow the highlighted request across phone edits. If it disappears,
    // stay on the nearest song. An empty queue selects the first new arrival.
    public Upcoming[] Rows()
    {
        var rows = queue.Snapshot();
        int found = selectedId == null ? -1 : Array.FindIndex(rows, row => row.Entry.Id == selectedId);
        if (found >= 0) Index = found;
        Index = optionsSelected ? rows.Length : Math.Min(Index, Math.Max(0, rows.Length - 1));
        selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;
        return rows;
    }

    public string? Background => background;
    public PlaylistPopup? Popup => popup;

    public void OpenActions(long? id)
    {
        // A guest may have moved or removed this request since the last frame.
        var rows = queue.Snapshot();
        int index = id == null ? rows.Length : Array.FindIndex(rows, row => row.Entry.Id == id);
        if (index < 0) return;
        Index = index;
        selectedId = id;
        optionsSelected = id == null && rows.Length > 0;
        popup = id == null ? PlaylistPopup.Options() : PlaylistPopup.Song(id.Value, index, rows.Length);
    }

    public Result HandleKey(Key key, bool ctrl)
    {
        var rows = Rows();
        if (popup != null) return PopupKey(popup, key, rows);
        var entry = rows.ElementAtOrDefault(Index)?.Entry;

        switch (key)
        {
            case Key.Escape: return new(Browse: true);
            case Key.Enter when entry != null: return new(Play: entry);
            case Key.Left:
                popup = PlaylistPopup.Options();
                break;
            case Key.Enter or Key.Right or Key.Space:
                popup = entry == null ? PlaylistPopup.Options() : PlaylistPopup.Song(entry.Id, Index, rows.Length);
                break;
            case Key.S when ctrl:
                queue.Shuffle();
                break;
            case Key.Delete when entry != null:
                queue.Edit(Index, entry.Id);
                break;
            case Key.Up or Key.Down:
                int direction = key == Key.Up ? -1 : 1;
                if (ctrl)
                {
                    if (entry != null) queue.Edit(Index, entry.Id, Index + direction);
                    Rows();
                    break;
                }
                Index = Math.Clamp(Index + direction, 0, rows.Length);
                optionsSelected = Index == rows.Length && rows.Length > 0;
                selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;
                break;
        }
        return default;
    }

    Result PopupKey(PlaylistPopup menu, Key key, Upcoming[] rows)
    {
        if (key is not (Key.Enter or Key.Escape))
        {
            menu.Move(key);
            return default;
        }

        popup = null;
        if (key == Key.Escape) return default;

        // A popup belongs to the original request, even if a guest has
        // moved or removed it while the operator was reading the choices.
        int index = Array.FindIndex(rows, row => row.Entry.Id == menu.Target);
        if (menu.Target != null && index < 0) return default;

        switch (menu.Selected)
        {
            case PlaylistPopup.Action.Next: return new(Continue: true);
            case PlaylistPopup.Action.Add: return new(Browse: true);
            case PlaylistPopup.Action.Shuffle: queue.Shuffle(); break;
            case PlaylistPopup.Action.Clear:
                queue.Clear();
                return new(Browse: true);
            case PlaylistPopup.Action.Play: return new(Play: rows[index].Entry);
            case PlaylistPopup.Action.Remove: queue.Edit(index, menu.Target); break;
            case PlaylistPopup.Action.Up: queue.Edit(index, menu.Target, index - 1); break;
            case PlaylistPopup.Action.Down: queue.Edit(index, menu.Target, index + 1); break;
        }
        return default;
    }
}
