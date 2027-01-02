using System.Windows.Input;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Coordinates browser selection, search, preview playback and requests to change screen.
/// </summary>
/// <param name="browser">Browser selection and filters.</param>
/// <param name="playback">Song preview controller.</param>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
/// <param name="notifications">Desktop status and error messages.</param>
internal sealed class BrowserViewModel(SongBrowser browser, BrowserPlayback playback, Settings settings,
    Playlist queue, BackgroundJobs jobs, Notifications notifications) : ScreenViewModel
{
    /// <summary>Navigation requested after the browser finishes handling input.</summary>
    public enum Result { Stay, Home, Queue, PlayQueue, Perform }

    PlaylistPopup? popup;
    string? titleTheme;

    public void ShowTitle() => playback.ShowTitle();

    public SongBrowser Picker => browser;
    public PlaylistPopup? Popup => popup;
    public bool ShowVideo => playback.ShowVideo;

    public bool Jukebox => playback.Jukebox;
    public Song? Selected => browser.Selected;

    public Song? PickForAutoplay() => browser.PickForAutoplay();

    /// <summary>Wide background photo whose brush retains its zoom between menu refreshes.</summary>
    public ImageBrush? Artwork { get; private set => SetProperty(ref field, value); }

    /// <summary>Small or nearly square artwork repeated across the browser background.</summary>
    public SKImage? Tile { get; private set => SetProperty(ref field, value); }

    /// <summary>Elapsed browser time in seconds, sampled at the display refresh rate.</summary>
    public double TileTime { get; set => SetProperty(ref field, value); }

    public Bitmap? Ground { get; private set => SetProperty(ref field, value); }
    public Bitmap? Mask { get; private set => SetProperty(ref field, value); }
    public DrawingImage? Icon { get; private set => SetProperty(ref field, value); }
    public string Title { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>Lines measured for the current selection, theme and carousel width.</summary>
    public string[] WrappedTitle { get; private set => SetProperty(ref field, value); } = [];
    public string Caption { get; private set => SetProperty(ref field, value); } = "";
    public Size CarouselSize { get; private set => SetProperty(ref field, value); }
    public Cover[] Songs { get; private set => SetProperty(ref field, value); } = [];
    public Cover[] Requests { get; private set => SetProperty(ref field, value); } = [];
    public ICommand? CaptionCommand { get; private set => SetProperty(ref field, value); }

    /// <summary>
    /// Builds bindable artwork, titles, covers and queue controls for the current selection.
    /// </summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="actions">Commands scoped to this presentation of the screen.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <param name="chooseSong">Opens the currently selected song.</param>
    /// <returns>The updated screen model for the view.</returns>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action chooseSong)
    {
        var song = Selected;

        // Update the title and controls immediately, but never flash a placeholder
        // between a settled photo and the next one while it decodes.
        var backdrop = ShowVideo ? null : playback.Backdrop ?? song;
        if (BrowserArtwork.TryBackground(theme, backdrop, out var picture) || Artwork == null && Tile == null)
        {
            Tile = picture?.Tile;
            Artwork = BrowserArtwork.Photo(picture?.Background, Artwork);
            Background = ShowVideo || picture != null ? null : theme.Picture("songs_bg_default.svg");
        }

        Ground = theme.Picture("songs_bg_ground.svg");
        Mask = theme.Picture("songs_bg.svg");
        var title = song == null && !jobs.InitialLoad.IsCompleted ? "Scanning songs..." : browser.Title(song);
        var size = BrowserArtwork.CarouselSize(height);
        if (Title != title || CarouselSize.Width != size.Width || titleTheme != theme.Name)
        {
            titleTheme = theme.Name;
            Title = title;
            WrappedTitle = WrapTitle(theme, title, size.Width - 44 - 72);
        }
        Caption = browser.Caption(song, queue.Count);

        Icon = BrowserArtwork.VocalIcon(theme, song);

        var playlist = actions.Run(OpenPlaylist);
        CaptionCommand = browser.Focus == SongBrowser.Row.Playlist ? playlist : actions.Run(AdvanceCaption);

        CarouselSize = size;
        Songs = BrowserArtwork.Carousel(theme, CarouselSize, browser, i => i == browser.Index
            ? actions.Run(chooseSong)
            : actions.Run(() => Select(i)));
        Requests = Cover.Requests(theme, CarouselSize.Height, queue.Snapshot(9), stacked: true, _ => playlist);

        return this;
    }

    /// <summary>Fits the browser heading to the space beside the singer icon.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="title">Full artist and title or browser status.</param>
    /// <param name="width">Available width in theme units.</param>
    /// <returns>Title lines in reading order.</returns>
    static string[] WrapTitle(MenuTheme theme, string title, double width)
    {
        var lines = theme.WrapLabel("songs_song", title, width);
        if (lines.Length == 1)
            return [];
        if (lines.Length <= 3)
            return lines;

        // The title band will scale down tall blocks. Reflow at that smaller
        // size to use the full width and keep the song name after a long artist list.
        lines = theme.WrapLabel("songs_song", title, width * 1.6);
        return lines.Length <= 4 ? lines : [lines[0], lines[1] + " ...", lines[^1]];
    }

    /// <summary>Refreshes the list and enables previews when the browser becomes active.</summary>
    public void Open()
    {
        popup = null;
        playback.OpenBrowser();
        browser.FocusSongs();
    }

    public void ClosePreview()
    {
        playback.Stop();
        Artwork = null;
        Tile = null;
    }

    public void TogglePause() => playback.TogglePause();

    /// <summary>Applies committed text to the search and refreshes the matching songs.</summary>
    public void Type(string? text)
    {
        if (Jukebox || popup != null)
            return;

        browser.Type(text);
        RefreshSongs();
    }

    /// <summary>Raised after the latest song list is applied and the preview schedule is updated.</summary>
    public event Action? SongsChanged;

    /// <summary>Refreshes the visible songs and schedules a preview only if this request is still current.</summary>
    public async void RefreshSongs()
    {
        try
        {
            if (!await browser.RefreshAsync())
                return;

            playback.SchedulePreview();
            SongsChanged?.Invoke();
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }
    }

    /// <summary>Routes cover selection to the preview player.</summary>
    void Select(int index)
    {
        browser.FocusSongs();
        playback.Select(index);
    }

    /// <summary>Handles the current popup, jukebox or focused browser row in priority order.</summary>
    /// <param name="key">Key pressed on the active screen.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <returns>Requested navigation or playback action.</returns>
    public Result HandleKey(Key key, bool ctrl, bool shift)
    {
        if (popup != null)
        {
            if (key == Key.Enter)
                return ChooseAction(popup.Index);

            popup.Move(key);

            return Result.Stay;
        }

        var song = browser.Selected;

        if (ctrl && key == Key.R)
            jobs.Scan();
        else if (ctrl && key == Key.D && song != null)
            jobs.Prepare(song);
        else if (ctrl && shift && key == Key.B && song != null)
            jobs.Separate(song);
        else if (ctrl && key == Key.B && song != null)
            ToggleBroken(song);
        else if (ctrl && key == Key.F && song != null)
            ToggleFavorite(song);
        else if (key == Key.F4 && song != null)
            ToggleJukebox();
        else if (Jukebox)
            JukeboxKey(key);
        else
            return PickerKey(key, song);

        return Result.Stay;
    }

    /// <summary>Dismisses the innermost browser mode before allowing navigation away.</summary>
    public Result Back()
    {
        if (popup != null)
            ClosePopup();
        else if (Jukebox)
            Open();
        else if (browser.ClearSearchOrFilter())
            RefreshSongs();
        else
        {
            ClosePreview();
            return Result.Home;
        }

        return Result.Stay;
    }

    /// <summary>Moves the active control in response to a wheel step.</summary>
    public void Scroll(int direction)
    {
        if (popup != null)
            popup.Move(direction);
        else if (Jukebox)
            playback.Jump(-direction);
        else
            MoveAcross(direction);
    }

    /// <summary>Dismisses queue actions and restores the browser focus.</summary>
    void ClosePopup()
    {
        popup = null;
        browser.FocusSongs();
    }

    /// <summary>Applies a playlist popup action to the selected recording or queue.</summary>
    public Result ChooseAction(int row)
    {
        if (popup is not { } menu)
            return Result.Stay;

        menu.Select(row);
        ClosePopup();

        switch (menu.Selected)
        {
            case PlaylistPopup.Action.Next:
                return Result.PlayQueue;

            case PlaylistPopup.Action.View:
                ClosePreview();
                return Result.Queue;

            case PlaylistPopup.Action.Shuffle:
                queue.Shuffle();
                break;

            case PlaylistPopup.Action.Clear:
                queue.Clear();
                break;
        }

        return Result.Stay;
    }

    /// <summary>Marks or unmarks the selection for exclusion from autoplay.</summary>
    void ToggleBroken(Song song)
    {
        settings.MarkBroken(song, !settings.Broken.Contains(song.File));
    }

    /// <summary>Updates the favorite set and refreshes the visible selection.</summary>
    void ToggleFavorite(Song song)
    {
        bool added = settings.Favorites.Add(song.File);

        if (!added)
            settings.Favorites.Remove(song.File);

        settings.SaveSongs();

        notifications.Flash(added ? "Added to favorites" : "Removed from favorites");
        RefreshSongs();
    }

    /// <summary>Switches between browsing and full-track playback.</summary>
    void ToggleJukebox()
    {
        if (Jukebox)
            Open();
        else
            playback.StartJukebox();
    }

    /// <summary>Handles playback and song changes while the jukebox is active.</summary>
    void JukeboxKey(Key key)
    {
        switch (key)
        {
            case Key.Left:
                playback.Select(browser.Index - 1);
                break;

            case Key.Right:
                playback.Select(browser.Index + 1);
                break;

            case Key.Up:
                playback.Jump(1);
                break;

            case Key.Down:
                playback.Jump(-1);
                break;
        }
    }

    /// <summary>Applies keyboard input to the playlist action picker.</summary>
    Result PickerKey(Key key, Song? song)
    {
        switch (key)
        {
            case Key.Back:
                if (browser.Backspace())
                    RefreshSongs();
                break;

            case Key.Tab:
                ChangeOrder(1);
                break;

            case Key.F5:
                ChangeFilter(1);
                break;

            case Key.Home:
                playback.Select(0);
                break;

            case Key.End:
                playback.Select(browser.Count - 1);
                break;

            case Key.PageUp:
                playback.Select(browser.Index - 10);
                break;

            case Key.PageDown:
                playback.Select(browser.Index + 10);
                break;

            case Key.Up:
                browser.MoveFocus(1);
                break;

            case Key.Down:
                browser.MoveFocus(-1);
                break;

            case Key.Left:
                MoveAcross(-1);
                break;

            case Key.Right:
                MoveAcross(1);
                break;

            case Key.Enter when browser.Focus == SongBrowser.Row.Playlist:
                OpenPlaylist();
                break;

            case Key.Enter:
                return ChooseSong();

            case Key.Insert when song != null:
                Enqueue(song);
                break;
        }

        return Result.Stay;
    }

    /// <summary>Shows the available actions for the current queue.</summary>
    void OpenPlaylist()
    {
        browser.FocusPlaylist();
        notifications.Clear();

        if (queue.Count > 0)
            popup = PlaylistPopup.Browser();
        else if (Selected is { } song)
        {
            queue.Add(song);
            browser.FocusSongs();
        }
    }

    /// <summary>Advances the focused information row from a pointer command.</summary>
    void AdvanceCaption()
    {
        if (browser.Focus is SongBrowser.Row.Sort or SongBrowser.Row.Filter or SongBrowser.Row.Source)
            MoveAcross(1);
        else if (browser.Focus == SongBrowser.Row.Details)
            browser.FocusPlaylist();
        else
            browser.MoveFocus(1);
    }

    /// <summary>
    /// Starts an immediate performance when the queue is empty, otherwise adds a host request.
    /// </summary>
    public Result ChooseSong()
    {
        if (Selected is not { } song)
            return Result.Stay;
        if (queue.Count == 0)
            return Result.Perform;

        Enqueue(song);

        return Result.Stay;
    }

    /// <summary>Measures the recording before adding it and showing the confirmation.</summary>
    void Enqueue(Song song)
    {
        queue.Add(song);
        notifications.Flash($"Queued {song.Title}");
    }

    /// <summary>Changes the sort, filter or selected song according to the focused row.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    void MoveAcross(int direction)
    {
        switch (browser.Focus)
        {
            case SongBrowser.Row.Sort:
                ChangeOrder(direction);
                break;

            case SongBrowser.Row.Filter:
                ChangeFilter(direction);
                break;

            case SongBrowser.Row.Source:
                browser.ChangeSource(direction);
                RefreshSongs();
                break;

            default:
                playback.Select(browser.Index + direction);
                break;
        }
    }

    /// <summary>Changes sort order while trying to retain the selected chart.</summary>
    void ChangeOrder(int direction)
    {
        browser.ChangeSort(direction);
        RefreshSongs();
    }

    /// <summary>Applies the next filter and updates the selection and preview.</summary>
    void ChangeFilter(int direction)
    {
        browser.ChangeFilter(direction);
        RefreshSongs();
    }
}
