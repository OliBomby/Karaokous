namespace Karaokous;

// Guest edits can arrive between any two keystrokes. Read one snapshot per
// operation and send the entry ID back with edits so stale positions are safe.
internal sealed class PlaylistMenu(Playlist queue)
{
    public int Index { get; private set; }

    public void Reset() => Index = 0;

    public void HandleKey(SDL_Keycode key, bool ctrl)
    {
        var entries = queue.Snapshot();
        int last = entries.Length - 1;
        Index = Math.Clamp(Index, 0, Math.Max(0, last));
        var entry = entries.ElementAtOrDefault(Index)?.Entry;

        switch (key)
        {
            case SDLK_s when ctrl:
                queue.Shuffle();
                break;
            case SDLK_DELETE when entry != null:
                queue.Edit(Index, entry.Id);
                break;
            case SDLK_UP or SDLK_DOWN when entry != null:
                int direction = key == SDLK_UP ? -1 : 1;
                int destination = Math.Clamp(Index + direction, 0, last);
                if (ctrl) queue.Edit(Index, entry.Id, destination);
                Index = destination;
                break;
        }
    }

    public void Draw(Canvas canvas, int remaining)
    {
        var rows = queue.Snapshot().Select(FormatEntry).ToArray();
        string title = "Playlist";
        if (remaining > 0 && rows.Length > 0)
            title += $"    ·    Next song in {remaining}s";

        if (rows.Length == 0) rows = ["No songs queued"];
        MenuList.Draw(canvas, title, rows, Index,
            "Enter play     Ctrl+↑↓ move     Ctrl+S shuffle     Delete remove     Esc browse");
    }

    static string FormatEntry(Upcoming upcoming)
    {
        var entry = upcoming.Entry;
        string guest = entry.Name == null ? "" : $"[{entry.Name}] ";
        string estimate = upcoming.Confirmed ? "" : "~";
        int seconds = (int)upcoming.StartsIn;
        return $"{estimate}{seconds / 60:00}:{seconds % 60:00}   {guest}{entry.Song.Caption}";
    }
}
