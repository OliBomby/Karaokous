namespace Karaokous;

internal sealed partial class Desktop
{
    double previewAt;

    void Browse()
    {
        StopStage();
        screen = Screen.Browser;
        previewAt = Now + .35;
        browser.FocusSongs();
        SDL_StartTextInput();
    }

    void Refresh()
    {
        browser.Refresh();
        previewAt = Now + .35;
    }

    void Select(int index)
    {
        browser.Select(index);
        previewAt = Now + .3;
        if (screen == Screen.Jukebox) Preview();
    }

    void Preview()
    {
        StopStage();
        previewAt = double.PositiveInfinity;
        if (browser.Selected is not Song song) return;

        double start = 0;
        if (screen != Screen.Jukebox)
            start = song.Preview > 0 ? song.Preview : Math.Min(30, Media.Duration(song) / 3);

        stage = new Stage(canvas, settings, song, null, [], start);
    }

    void BrowserKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        var song = browser.Selected;
        if (ctrl && key == SDLK_r) jobs.Scan();
        else if (ctrl && shift && key == SDLK_b && song != null) jobs.Separate(song);
        else if (ctrl && key == SDLK_b && song != null) ToggleBroken(song);
        else if (ctrl && key == SDLK_f && song != null) ToggleFavorite(song);
        else if (key == SDLK_F4 && song != null) ToggleJukebox();
        else if (screen == Screen.Jukebox) JukeboxKey(key);
        else PickerKey(key, song);
    }

    void ToggleBroken(Song song)
    {
        if (!settings.Broken.Add(song.File)) settings.Broken.Remove(song.File);
        settings.Save();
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
        if (screen == Screen.Jukebox)
        {
            Browse();
            return;
        }

        screen = Screen.Jukebox;
        Preview();
    }

    void JukeboxKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_ESCAPE: Browse(); break;
            case SDLK_LEFT: Select(browser.Index - 1); break;
            case SDLK_RIGHT: Select(browser.Index + 1); break;
            case SDLK_UP: stage?.Jump(1); break;
            case SDLK_DOWN: stage?.Jump(-1); break;
        }
    }

    void PickerKey(SDL_Keycode key, Song? song)
    {
        switch (key)
        {
            case SDLK_ESCAPE:
                if (browser.ClearSearchOrFilter()) Refresh();
                else
                {
                    StopStage();
                    screen = Screen.Home;
                }
                break;
            case SDLK_BACKSPACE:
                if (browser.Backspace()) Refresh();
                break;
            case SDLK_TAB: ChangeOrder(1); break;
            case SDLK_F5: ChangeFilter(1); break;
            case SDLK_HOME: Select(0); break;
            case SDLK_END: Select(browser.Count - 1); break;
            case SDLK_PAGEUP: Select(browser.Index - 10); break;
            case SDLK_PAGEDOWN: Select(browser.Index + 10); break;
            case SDLK_UP: browser.MoveFocus(-1); break;
            case SDLK_DOWN: browser.MoveFocus(1); break;
            case SDLK_LEFT: MoveAcross(-1); break;
            case SDLK_RIGHT: MoveAcross(1); break;

            case SDLK_RETURN when browser.Focus == SongBrowser.Row.Playlist:
                if (queue.Count == 0 && song != null) queue.Add(song, Media.Duration(song));
                OpenQueue();
                break;

            case SDLK_INSERT or SDLK_RETURN when song != null:
                if (key == SDLK_RETURN && queue.Count == 0) Choose(song);
                else
                {
                    queue.Add(song, Media.Duration(song));
                    notifications.Flash($"Queued {song.Title}");
                }
                break;
        }
    }

    void MoveAcross(int direction)
    {
        switch (browser.Focus)
        {
            case SongBrowser.Row.Sort: ChangeOrder(direction); break;
            case SongBrowser.Row.Filter: ChangeFilter(direction); break;
            default: Select(browser.Index + direction); break;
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
