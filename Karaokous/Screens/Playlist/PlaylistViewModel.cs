using Avalonia;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>One displayed request with its selection state and formatted start time.</summary>
/// <param name="Title">Full request caption.</param>
/// <param name="Time">Formatted start time, or null for a menu action.</param>
/// <param name="Face">Theme text style name.</param>
/// <param name="Step">Vertical distance between rows.</param>
/// <param name="TextHeight">Target caption height.</param>
/// <param name="Lift">Selection offset applied to the row.</param>
/// <param name="Command">Action for this request, or null for a placeholder.</param>
internal sealed record PlaylistRow(string Title, string? Time, string Face, double Step, double TextHeight,
    Thickness Lift, ICommand? Command)
{
    /// <summary>Caption shortened to fit without changing the full request title.</summary>
    public string DisplayTitle { get; init; } = Title;
}

/// <summary>
/// Reconciles host selection and popup actions with concurrent edits from guest phones.
/// </summary>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
internal sealed class PlaylistViewModel(Playlist queue) : ScreenViewModel
{
    /// <summary>Requests navigation to the browser or playback of a specific queue entry.</summary>
    public readonly record struct Result(Request? Play = null, bool Browse = false, bool Continue = false);

    const int VisibleRows = 7;

    /// <summary>Horizontal space available for the request caption in theme units.</summary>
    public const double TitleWidth = .675 * Width;

    string? backgroundPath;
    long? selectedId;
    bool optionsSelected;
    PlaylistPopup? popup;

    public int Index { get; private set; }
    public PlaylistPopup? Popup => popup;

    /// <summary>Whether a modal action menu currently prevents an automatic playlist start.</summary>
    public bool HasPopup => popup != null;

    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public PlaylistRow[] Rows { get; private set => SetProperty(ref field, value); } = [];
    public Cover[] Covers { get; private set => SetProperty(ref field, value); } = [];
    public bool Full { get; private set; }

    /// <summary>Projects a consistent queue snapshot into menu rows, covers and commands.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="actions">Commands scoped to this presentation of the screen.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <returns>The updated screen model for the view.</returns>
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
            string remote = entry is { Song.Available: false } ? "  [Remote]" : "";
            string title = entry == null ? "View more options" : $"#{i + 1}: {singer}{entry.Song.Caption}{remote}";
            string face = active ? "mainmenu_option_selected" : "mainmenu_option";
            double lift = active ? .02 * (i - first) * step : 0;

            visible.Add(new PlaylistRow(title, row == null ? null : StartTime(row), face, step, textHeight,
                new Thickness(0, -lift, 0, lift), actions.Run(() => OpenActions(entry?.Id)))
            {
                DisplayTitle = entry == null ? title : FitTitle(theme, face, textHeight, i + 1, entry, remote, title)
            });
        }

        Rows = visible.ToArray();
        Covers = Cover.Requests(theme, height, rows, stacked: false,
            entry => actions.Run(() => OpenActions(entry.Id)));

        return this;
    }

    /// <summary>Preserves the song title by shortening long credits and guest names first.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="face">Theme text style name.</param>
    /// <param name="height">Target text height in theme units.</param>
    /// <param name="number">One-based queue position.</param>
    /// <param name="entry">Requested song and optional guest name.</param>
    /// <param name="remote">Suffix for an uncached recording, otherwise empty.</param>
    /// <param name="full">Complete request caption.</param>
    /// <returns>Caption that fits the request column.</returns>
    static string FitTitle(MenuTheme theme, string face, double height, int number, Request entry, string remote, string full)
    {
        double width = TitleWidth * theme.Label(face, "...").Height / (MenuTheme.MinLabelScale * height);
        if (theme.LabelWidth(face, full) <= width)
            return full;

        string prefix = $"#{number}: ";
        if (entry.Name != null)
            prefix += $"[{theme.TruncateLabel(face, entry.Name, width * .35)}] ";

        double available = width - theme.LabelWidth(face, prefix + remote);
        var song = entry.Song;
        double credits = available - theme.LabelWidth(face, " - " + song.Title);
        if (credits < width * .1)
            return prefix + theme.TruncateLabel(face, song.Title, available) + remote;

        string artist = theme.TruncateLabel(face, song.Artist, credits);
        int comma = artist.LastIndexOf(',');
        if (artist != song.Artist && comma > 0)
            artist = artist[..comma] + "...";
        return $"{prefix}{artist} - {song.Title}{remote}";
    }

    /// <summary>Formats an estimated wait and prefixes tentative starts with a tilde.</summary>
    internal static string StartTime(Upcoming row)
    {
        int seconds = (int)row.StartsIn;
        string estimate = row.Confirmed ? "" : "~";
        string hours = seconds >= 3600 ? $"{seconds / 3600}:" : "";

        return $"{estimate}{hours}{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    /// <summary>Initializes the selection for a newly opened playlist.</summary>
    public void Open(string theme)
    {
        backgroundPath = Assets.RandomBackground(theme);
        popup = null;
        selectedId = null;
        optionsSelected = false;
        Index = 0;
    }

    /// <summary>Refreshes the snapshot and clamps the cursor after remote edits.</summary>
    /// <remarks>An empty queue follows the first new arrival. A removed selection falls back to the nearest row.</remarks>
    Upcoming[] ReadQueue()
    {
        var rows = queue.Snapshot();
        int found = selectedId == null ? -1 : Array.FindIndex(rows, row => row.Entry.Id == selectedId);

        if (found >= 0)
            Index = found;

        Index = optionsSelected ? rows.Length : Math.Min(Index, Math.Max(0, rows.Length - 1));
        selectedId = rows.ElementAtOrDefault(Index)?.Entry.Id;

        return rows;
    }

    /// <summary>Opens choices for the selected request or the playlist as a whole.</summary>
    void OpenActions(long? id)
    {
        // A guest may have moved or removed this request since the last frame.
        var rows = queue.Snapshot();
        int index = id == null ? rows.Length : Array.FindIndex(rows, row => row.Entry.Id == id);

        if (index < 0)
            return;

        Index = index;
        selectedId = id;
        optionsSelected = id == null && rows.Length > 0;
        popup = id == null ? PlaylistPopup.Options() : PlaylistPopup.Song(id.Value, index, rows.Length);
    }

    /// <summary>Dismisses the popup before returning to the browser.</summary>
    public Result Back()
    {
        if (popup == null)
            return new(Browse: true);

        popup = null;

        return default;
    }

    /// <summary>Moves the cursor or the selected request, keeping the cursor with a moved entry.</summary>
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

    /// <summary>Routes input to the visible action menu or the queue selection.</summary>
    public Result HandleKey(Key key, bool ctrl)
    {
        if (key == Key.Escape)
            return Back();

        if (popup != null)
        {
            if (key == Key.Enter)
                return ChooseAction(popup.Index);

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
            case Key.Enter when entry != null:
                return new(Play: entry);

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

    /// <summary>Resolves the original request by identity before applying a popup action.</summary>
    public Result ChooseAction(int row)
    {
        if (popup is not { } menu)
            return default;

        menu.Select(row);
        popup = null;

        var rows = ReadQueue();

        // A popup belongs to the original request, even if a guest has
        // moved or removed it while the operator was reading the choices.
        int index = Array.FindIndex(rows, row => row.Entry.Id == menu.Target);

        if (menu.Target != null && index < 0)
            return default;

        switch (menu.Selected)
        {
            case PlaylistPopup.Action.Next:
                return new(Continue: true);

            case PlaylistPopup.Action.Add:
                return new(Browse: true);

            case PlaylistPopup.Action.Shuffle:
                queue.Shuffle();
                break;

            case PlaylistPopup.Action.Clear:
                queue.Clear();
                return new(Browse: true);

            case PlaylistPopup.Action.Play:
                return new(Play: rows[index].Entry);

            case PlaylistPopup.Action.Remove:
                queue.Edit(index, menu.Target);
                break;

            case PlaylistPopup.Action.Up:
                queue.Edit(index, menu.Target, index - 1);
                break;

            case PlaylistPopup.Action.Down:
                queue.Edit(index, menu.Target, index + 1);
                break;
        }

        return default;
    }
}
