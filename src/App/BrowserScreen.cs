namespace Karaokous;

// Route browser input to the picker, playlist popup or jukebox. Navigation
// handles requests to leave this screen or start a performance.
internal sealed class BrowserScreen(SongBrowser browser, BrowserPlayback playback, Settings settings,
    Playlist queue, BackgroundJobs jobs, Notifications notifications)
{
    public enum Result { Stay, Home, Queue, PlayQueue, Perform }

    PlaylistPopup? popup;

    public bool HasPreview => playback.Active;
    public bool Jukebox => playback.Jukebox;
    public Song? Selected => browser.Selected;
    public Song? PickForAutoplay() => browser.PickForAutoplay();

    public void Open()
    {
        popup = null;
        playback.OpenBrowser();
        browser.FocusSongs();
    }

    public void ClosePreview() => playback.Stop();
    public void TogglePause() => playback.TogglePause();
    public void Update() => playback.Update();

    public void Type(string? text)
    {
        if (Jukebox || popup != null) return;
        browser.Type(text);
        Refresh();
    }

    public void Refresh()
    {
        browser.Refresh();
        playback.SchedulePreview();
    }

    public SongBrowser Picker => browser;
    public PlaylistPopup? Popup => popup;
    public bool ShowVideo => playback.ShowVideo;
    public void DrawVideo(Canvas canvas, double idleSeconds) => playback.Draw(canvas, idleSeconds);

    public void Select(int index)
    {
        browser.FocusSongs();
        playback.Select(index);
    }

    public Result HandleKey(Key key, bool ctrl, bool shift)
    {
        if (popup != null)
        {
            if (key == Key.Enter) return ChooseAction(popup.Index);
            popup.Move(key);
            return Result.Stay;
        }

        var song = browser.Selected;
        if (ctrl && key == Key.R) jobs.Scan();
        else if (ctrl && shift && key == Key.B && song != null) jobs.Separate(song);
        else if (ctrl && key == Key.B && song != null) ToggleBroken(song);
        else if (ctrl && key == Key.F && song != null) ToggleFavorite(song);
        else if (key == Key.F4 && song != null) ToggleJukebox();
        else if (Jukebox) JukeboxKey(key);
        else return PickerKey(key, song);
        return Result.Stay;
    }

    public Result Back()
    {
        if (popup != null) ClosePopup();
        else if (Jukebox) Open();
        else if (browser.ClearSearchOrFilter()) Refresh();
        else
        {
            ClosePreview();
            return Result.Home;
        }
        return Result.Stay;
    }

    public void Scroll(int direction)
    {
        if (popup != null) popup.Move(direction);
        else if (Jukebox) playback.Jump(-direction);
        else MoveAcross(direction);
    }

    void ClosePopup()
    {
        popup = null;
        browser.FocusSongs();
    }

    public Result ChooseAction(int row)
    {
        if (popup is not { } menu) return Result.Stay;
        menu.Select(row);
        ClosePopup();

        switch (menu.Selected)
        {
            case PlaylistPopup.Action.Next: return Result.PlayQueue;
            case PlaylistPopup.Action.View:
                ClosePreview();
                return Result.Queue;
            case PlaylistPopup.Action.Shuffle: queue.Shuffle(); break;
            case PlaylistPopup.Action.Clear: queue.Clear(); break;
        }
        return Result.Stay;
    }

    void ToggleBroken(Song song)
    {
        settings.MarkBroken(song, !settings.Broken.Contains(song.File));
    }

    void ToggleFavorite(Song song)
    {
        bool added = settings.Favorites.Add(song.File);
        if (!added) settings.Favorites.Remove(song.File);
        settings.Save();

        notifications.Flash(added ? "Added to favorites" : "Removed from favorites");
        Refresh();
    }

    void ToggleJukebox()
    {
        if (Jukebox) Open();
        else playback.StartJukebox();
    }

    void JukeboxKey(Key key)
    {
        switch (key)
        {
            case Key.Left: playback.Select(browser.Index - 1); break;
            case Key.Right: playback.Select(browser.Index + 1); break;
            case Key.Up: playback.Jump(1); break;
            case Key.Down: playback.Jump(-1); break;
        }
    }

    Result PickerKey(Key key, Song? song)
    {
        switch (key)
        {
            case Key.Back:
                if (browser.Backspace()) Refresh();
                break;
            case Key.Tab: ChangeOrder(1); break;
            case Key.F5: ChangeFilter(1); break;
            case Key.Home: playback.Select(0); break;
            case Key.End: playback.Select(browser.Count - 1); break;
            case Key.PageUp: playback.Select(browser.Index - 10); break;
            case Key.PageDown: playback.Select(browser.Index + 10); break;
            case Key.Up: browser.MoveFocus(-1); break;
            case Key.Down: browser.MoveFocus(1); break;
            case Key.Left: MoveAcross(-1); break;
            case Key.Right: MoveAcross(1); break;

            case Key.Enter when browser.Focus == SongBrowser.Row.Playlist:
                OpenPlaylist();
                break;
            case Key.Enter: return ChooseSong();
            case Key.Insert when song != null: Enqueue(song); break;
        }
        return Result.Stay;
    }

    public void OpenPlaylist()
    {
        browser.FocusPlaylist();
        notifications.Clear();
        if (queue.Count > 0) popup = PlaylistPopup.Browser();
        else if (Selected is { } song)
        {
            queue.Add(song, Media.Duration(song));
            browser.FocusSongs();
        }
    }

    public void AdvanceCaption()
    {
        if (browser.Focus is SongBrowser.Row.Sort or SongBrowser.Row.Filter) MoveAcross(1);
        else browser.MoveFocus(1);
    }

    public Result ChooseSong()
    {
        if (Selected is not { } song) return Result.Stay;
        if (queue.Count == 0) return Result.Perform;
        Enqueue(song);
        return Result.Stay;
    }

    void Enqueue(Song song)
    {
        queue.Add(song, Media.Duration(song));
        notifications.Flash($"Queued {song.Title}");
    }

    void MoveAcross(int direction)
    {
        switch (browser.Focus)
        {
            case SongBrowser.Row.Sort: ChangeOrder(direction); break;
            case SongBrowser.Row.Filter: ChangeFilter(direction); break;
            default: playback.Select(browser.Index + direction); break;
        }
    }

    void ChangeOrder(int direction)
    {
        browser.ChangeSort(direction);
        Refresh();
    }

    void ChangeFilter(int direction)
    {
        browser.ChangeFilter(direction);
        Refresh();
    }
}
