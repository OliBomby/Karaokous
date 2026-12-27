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
        background = Assets.PlaylistBackground(theme);
        popup = null;
        selectedId = null;
        optionsSelected = false;
        Index = 0;
    }

    // Follow the highlighted request across phone edits. If it disappears,
    // stay on the nearest song. An empty queue selects the first new arrival.
    Upcoming[] Rows()
    {
        var rows = queue.Snapshot();
        int found = selectedId == null ? -1 : Array.FindIndex(rows, row => row.Entry.Id == selectedId);
        if (found >= 0) Index = found;
        Index = optionsSelected ? rows.Length : Math.Min(Index, Math.Max(0, rows.Length - 1));
        selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;
        return rows;
    }

    public void Draw(Canvas canvas)
    {
        var rows = Rows();
        PlaylistView.Draw(canvas, background, rows, Index);
        popup?.Draw(canvas, fullPage: rows.Length + 1 >= PlaylistView.VisibleRows);
    }

    public Result HandleKey(SDL_Keycode key, bool ctrl)
    {
        var rows = Rows();
        if (popup != null) return PopupKey(popup, key, rows);
        var entry = rows.ElementAtOrDefault(Index)?.Entry;

        switch (key)
        {
            case SDLK_ESCAPE: return new(Browse: true);
            case SDLK_RETURN when entry != null: return new(Play: entry);
            case SDLK_LEFT:
                popup = PlaylistPopup.Options();
                break;
            case SDLK_RETURN or SDLK_RIGHT or SDLK_SPACE:
                popup = entry == null ? PlaylistPopup.Options() : PlaylistPopup.Song(entry.Id, Index, rows.Length);
                break;
            case SDLK_s when ctrl:
                queue.Shuffle();
                break;
            case SDLK_DELETE when entry != null:
                queue.Edit(Index, entry.Id);
                break;
            case SDLK_UP or SDLK_DOWN:
                int direction = key == SDLK_UP ? -1 : 1;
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

    Result PopupKey(PlaylistPopup menu, SDL_Keycode key, Upcoming[] rows)
    {
        if (key is not (SDLK_RETURN or SDLK_ESCAPE))
        {
            menu.Move(key);
            return default;
        }

        popup = null;
        if (key == SDLK_ESCAPE) return default;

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
