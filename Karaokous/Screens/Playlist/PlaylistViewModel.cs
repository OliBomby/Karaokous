using Avalonia;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed record PlaylistRow(string Title, string? Time, string Face, double Step, double TextHeight,
    Thickness Lift, ICommand? Command);

internal sealed class PlaylistViewModel(Playlist queue) : ScreenViewModel
{
    public readonly record struct Result(Request? Play = null, bool Browse = false, bool Continue = false);

    const int VisibleRows = 7;

    string? backgroundPath;
    long? selectedId;
    bool optionsSelected;
    PlaylistPopup? popup;

    public int Index { get; private set; }
    public PlaylistPopup? Popup => popup;
    public bool HasPopup => popup != null;

    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public PlaylistRow[] Rows { get; private set => SetProperty(ref field, value); } = [];
    public Cover[] Covers { get; private set => SetProperty(ref field, value); } = [];
    public bool Full { get; private set; }

    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height)
    {
        Background = theme.Picture(backgroundPath);
        var rows = ReadQueue();
        var visible = new List<PlaylistRow>();
        int count = rows.Length + 1;
        Full = count >= VisibleRows;
        int first = Math.Clamp(Index - 1, 0, Math.Max(0, count - VisibleRows));

        // Fit seven rows between the logo and the strip of album covers.
        const double spacing = .05 * Width;
        double top = Math.Max(158, height / 2 - 3 * spacing);
        double step = Math.Clamp((height - top - .12 * Width) / (VisibleRows - 1), 1, spacing);
        double textHeight = Math.Min(.029 * Width, step * .8);
        Offset = new Thickness(.06 * Width, top - step / 2, .06 * Width, 0);

        if (rows.Length == 0)
            visible.Add(new PlaylistRow("No songs queued", null, "mainmenu_option", step, textHeight, default, null));

        for (int i = first; i < Math.Min(count, first + VisibleRows); i++)
        {
            bool active = i == Index;
            var row = rows.ElementAtOrDefault(i);
            var entry = row?.Entry;
            string singer = entry?.Name == null ? "" : $"[{entry.Name}] ";
            string title = entry == null ? "View more options" : $"#{i + 1}: {singer}{entry.Song.Caption}";
            string face = active ? "mainmenu_option_selected" : "mainmenu_option";
            double lift = active ? .02 * (i - first) * step : 0;
            visible.Add(new PlaylistRow(title, row == null ? null : StartTime(row), face, step, textHeight,
                new Thickness(0, -lift, 0, lift), actions.Run(() => OpenActions(entry?.Id))));
        }

        Rows = visible.ToArray();
        Covers = Cover.Requests(theme, height, rows, stacked: false,
            entry => actions.Run(() => OpenActions(entry.Id)));
        return this;
    }

    internal static string StartTime(Upcoming row)
    {
        int seconds = (int)row.StartsIn;
        string estimate = row.Confirmed ? "" : "~";
        string hours = seconds >= 3600 ? $"{seconds / 3600}:" : "";
        return $"{estimate}{hours}{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    public void Open(string theme)
    {
        backgroundPath = Assets.RandomBackground(theme);
        popup = null;
        selectedId = null;
        optionsSelected = false;
        Index = 0;
    }

    // Follow the highlighted request across phone edits. If it disappears,
    // stay on the nearest song. An empty queue selects the first new arrival.
    Upcoming[] ReadQueue()
    {
        var rows = queue.Snapshot();
        int found = selectedId == null ? -1 : Array.FindIndex(rows, row => row.Entry.Id == selectedId);
        if (found >= 0) Index = found;
        Index = optionsSelected ? rows.Length : Math.Min(Index, Math.Max(0, rows.Length - 1));
        selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;
        return rows;
    }

    void OpenActions(long? id)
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

    public Result Back()
    {
        if (popup == null) return new(Browse: true);
        popup = null;
        return default;
    }

    public void Move(int direction)
    {
        if (popup != null)
        {
            popup.Move(direction);
            return;
        }

        var rows = ReadQueue();
        Index = Math.Clamp(Index + direction, 0, rows.Length);
        optionsSelected = Index == rows.Length && rows.Length > 0;
        selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;
    }

    public Result HandleKey(Key key, bool ctrl)
    {
        if (key == Key.Escape) return Back();
        if (popup != null)
        {
            if (key == Key.Enter) return ChooseAction(popup.Index);
            popup.Move(key);
            return default;
        }

        if (!ctrl && key is Key.Up or Key.Down)
        {
            Move(key == Key.Up ? -1 : 1);
            return default;
        }

        var rows = ReadQueue();
        var entry = rows.ElementAtOrDefault(Index)?.Entry;

        switch (key)
        {
            case Key.Enter when entry != null: return new(Play: entry);
            case Key.Left:
                popup = PlaylistPopup.Options();
                break;
            case Key.Enter or Key.Right or Key.Space:
                OpenActions(entry?.Id);
                break;
            case Key.S when ctrl:
                queue.Shuffle();
                break;
            case Key.Delete when entry != null:
                queue.Edit(Index, entry.Id);
                break;
            case Key.Up or Key.Down when ctrl && entry != null:
                int direction = key == Key.Up ? -1 : 1;
                queue.Edit(Index, entry.Id, Index + direction);
                ReadQueue();
                break;
        }
        return default;
    }

    public Result ChooseAction(int row)
    {
        if (popup is not { } menu) return default;
        menu.Select(row);
        popup = null;
        var rows = ReadQueue();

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
