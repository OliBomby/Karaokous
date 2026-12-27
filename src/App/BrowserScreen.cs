using System.Diagnostics;
using static Karaokous.Canvas;

namespace Karaokous;

// The browser owns its preview from selection through shutdown. Jukebox
// mode uses the same player, starting at zero and advancing at song end.
internal sealed class BrowserScreen(SongBrowser browser, Settings settings, DesktopWindow window,
    Playlist queue, BackgroundJobs jobs, Notifications notifications) : IDisposable
{
    public enum Result { Stay, Home, Queue, PlayQueue, Perform }

    readonly Stopwatch clock = Stopwatch.StartNew();
    double Now => clock.Elapsed.TotalSeconds;
    double previewAt;
    Stage? preview;
    PlaylistPopup? popup;

    public bool HasPreview => preview != null;
    public bool Jukebox { get; private set; }
    public Song? Selected => browser.Selected;
    public Song? PickForAutoplay() => browser.PickForAutoplay();

    public void Open()
    {
        ClosePreview();
        popup = null;
        Jukebox = false;
        previewAt = Now + .35;
        browser.FocusSongs();
        SDL_StartTextInput();
    }

    public void ClosePreview()
    {
        preview?.Dispose();
        preview = null;
    }

    public void TogglePause()
    {
        if (preview != null) preview.Audio.Pause(!preview.Audio.Paused);
    }

    public void Type(string? text)
    {
        if (Jukebox || popup != null) return;
        browser.Type(text);
        Refresh();
    }

    public void Update()
    {
        if (!Jukebox && Now >= previewAt)
        {
            previewAt = double.PositiveInfinity;
            if (settings.Preview) Preview();
            else ClosePreview();
        }

        if (preview == null) return;
        if (preview.Audio.Error is string error) throw new IOException(error);
        if (!preview.Audio.Finished) return;

        if (Jukebox && browser.Count > 0) Select((browser.Index + 1) % browser.Count);
        else ClosePreview();
    }

    public void Draw(Canvas canvas, double idleSeconds)
    {
        if (!Jukebox)
        {
            browser.Draw(canvas, preview, queue);
            popup?.Draw(canvas);
            return;
        }

        preview?.Draw();
        if (preview?.Audio.Paused == true)
            canvas.Text.Label("songs_song", "Paused", Width / 2, canvas.Height / 2, center: true);
        if (idleSeconds < 4)
            canvas.Text.Label("songs_song", browser.Selected?.Caption ?? "", 42, canvas.Height - 75);
    }

    public void Refresh()
    {
        browser.Refresh();
        previewAt = Now + .35;
    }

    void Select(int index)
    {
        browser.Select(index);
        previewAt = Now + .3;
        if (Jukebox) Preview();
    }

    void Preview()
    {
        ClosePreview();
        if (browser.Selected is not Song song) return;

        double start = 0;
        if (!Jukebox)
            start = song.Preview > 0 ? song.Preview : Math.Min(30, Media.Duration(song) / 3);

        preview = new Stage(window.Canvas, settings, song, null, [], start);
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
        if (Jukebox)
        {
            Open();
            return;
        }

        Jukebox = true;
        Preview();
    }

    void JukeboxKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_ESCAPE: Open(); break;
            case SDLK_LEFT: Select(browser.Index - 1); break;
            case SDLK_RIGHT: Select(browser.Index + 1); break;
            case SDLK_UP: preview?.Jump(1); break;
            case SDLK_DOWN: preview?.Jump(-1); break;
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
            case SDLK_HOME: Select(0); break;
            case SDLK_END: Select(browser.Count - 1); break;
            case SDLK_PAGEUP: Select(browser.Index - 10); break;
            case SDLK_PAGEDOWN: Select(browser.Index + 10); break;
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

    public void Dispose() => ClosePreview();
}
