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
        SDL_StartTextInput();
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

    public void Draw(Canvas canvas, double idleSeconds)
    {
        playback.Draw(canvas, idleSeconds);
        if (Jukebox) return;

        browser.DrawPicker(canvas, queue);
        popup?.Draw(canvas);
    }

    public Result HandleKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        if (popup != null) return PopupKey(popup, key);

        var song = browser.Selected;
        if (ctrl && key == SDLK_r) jobs.Scan();
        else if (ctrl && shift && key == SDLK_b && song != null) jobs.Separate(song);
        else if (ctrl && key == SDLK_b && song != null) ToggleBroken(song);
        else if (ctrl && key == SDLK_f && song != null) ToggleFavorite(song);
        else if (key == SDLK_F4 && song != null) ToggleJukebox();
        else if (Jukebox) JukeboxKey(key);
        else return PickerKey(key, song);
        return Result.Stay;
    }

    Result PopupKey(PlaylistPopup menu, SDL_Keycode key)
    {
        if (key is not (SDLK_RETURN or SDLK_ESCAPE))
        {
            menu.Move(key);
            return Result.Stay;
        }

        popup = null;
        browser.FocusSongs();
        if (key == SDLK_ESCAPE) return Result.Stay;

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

    void JukeboxKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_ESCAPE: Open(); break;
            case SDLK_LEFT: playback.Select(browser.Index - 1); break;
            case SDLK_RIGHT: playback.Select(browser.Index + 1); break;
            case SDLK_UP: playback.Jump(1); break;
            case SDLK_DOWN: playback.Jump(-1); break;
        }
    }

    Result PickerKey(SDL_Keycode key, Song? song)
    {
        switch (key)
        {
            case SDLK_ESCAPE:
                if (browser.ClearSearchOrFilter()) Refresh();
                else
                {
                    ClosePreview();
                    return Result.Home;
                }
                break;
            case SDLK_BACKSPACE:
                if (browser.Backspace()) Refresh();
                break;
            case SDLK_TAB: ChangeOrder(1); break;
            case SDLK_F5: ChangeFilter(1); break;
            case SDLK_HOME: playback.Select(0); break;
            case SDLK_END: playback.Select(browser.Count - 1); break;
            case SDLK_PAGEUP: playback.Select(browser.Index - 10); break;
            case SDLK_PAGEDOWN: playback.Select(browser.Index + 10); break;
            case SDLK_UP: browser.MoveFocus(-1); break;
            case SDLK_DOWN: browser.MoveFocus(1); break;
            case SDLK_LEFT: MoveAcross(-1); break;
            case SDLK_RIGHT: MoveAcross(1); break;

            case SDLK_RETURN when browser.Focus == SongBrowser.Row.Playlist:
                notifications.Clear();
                if (queue.Count > 0) popup = PlaylistPopup.Browser();
                else if (song != null)
                {
                    queue.Add(song, Media.Duration(song));
                    browser.FocusSongs();
                }
                break;

            case SDLK_INSERT or SDLK_RETURN when song != null:
                if (key == SDLK_RETURN && queue.Count == 0) return Result.Perform;
                queue.Add(song, Media.Duration(song));
                notifications.Flash($"Queued {song.Title}");
                break;
        }
        return Result.Stay;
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
