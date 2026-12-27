namespace Karaoke;

internal sealed partial class Desktop
{
    readonly string[] orders = ["Artist", "Title", "Edition", "Genre", "Language", "Year", "Most sung", "Random"];
    readonly string[] filters = ["All songs", "Solo", "Duets and groups", "Favorites"];
    Song[] visible = [];
    string search = "";
    int selected, order, filter, row = 1;
    double previewAt;
    Song? Selected => visible.ElementAtOrDefault(selected);

    void Refresh()
    {
        string? path = Selected?.File;
        var songs = catalog.Songs.Where(s => s.Matches(search) && filter switch
        {
            1 => s.Voices == 1,
            2 => s.Voices > 1,
            3 => settings.Favorites.Contains(s.File),
            _ => true
        });
        visible = (order switch
        {
            1 => songs.OrderBy(s => s.Title),
            2 => songs.OrderBy(s => s.Edition),
            3 => songs.OrderBy(s => s.Genre),
            4 => songs.OrderBy(s => s.Language),
            5 => songs.OrderBy(s => s.Year),
            6 => songs.OrderByDescending(s => settings.Plays.GetValueOrDefault(s.File)),
            7 => songs.OrderBy(_ => Random.Shared.Next()),
            _ => songs
        }).ToArray();
        selected = Math.Max(0, Array.FindIndex(visible, s => s.File == path));
        previewAt = Now + .35;
    }

    void Browse()
    {
        StopStage();
        screen = Screen.Browser;
        previewAt = Now + .35;
        row = 1;
        SDL_StartTextInput();
    }

    void Select(int index)
    {
        selected = Math.Clamp(index, 0, Math.Max(0, visible.Length - 1));
        previewAt = Now + .3;
        if (screen == Screen.Jukebox) Preview();
    }

    void Preview()
    {
        StopStage();
        previewAt = double.PositiveInfinity;
        if (Selected is not Song song) return;
        var jukebox = screen == Screen.Jukebox;
        var start = jukebox ? 0 : song.Preview > 0 ? song.Preview : Math.Min(30, Media.Duration(song) / 3);
        stage = new(canvas, settings, song, null, [], start);
    }

    void BrowserKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        var song = Selected;
        if (ctrl && key == SDLK_r) Scan();
        else if (ctrl && shift && key == SDLK_b && song != null) Separate(song);
        else if (ctrl && key == SDLK_b && song != null)
        {
            if (!settings.Broken.Add(song.File)) settings.Broken.Remove(song.File);
            settings.Save();
        }
        else if (ctrl && key == SDLK_f && song != null)
        {
            if (!settings.Favorites.Add(song.File)) settings.Favorites.Remove(song.File);
            settings.Save();
            Flash(settings.Favorites.Contains(song.File) ? "Added to favorites" : "Removed from favorites");
            Refresh();
        }
        else if (key == SDLK_F4 && song != null)
        {
            if (screen == Screen.Jukebox) Browse();
            else { screen = Screen.Jukebox; Preview(); }
        }
        else if (screen == Screen.Jukebox)
        {
            switch (key)
            {
                case SDLK_ESCAPE: Browse(); break;
                case SDLK_LEFT: Select(selected - 1); break;
                case SDLK_RIGHT: Select(selected + 1); break;
                case SDLK_UP: stage?.Jump(1); break;
                case SDLK_DOWN: stage?.Jump(-1); break;
            }
        }
        else PickerKey(key, song);
    }

    void PickerKey(SDL_Keycode key, Song? song)
    {
        switch (key)
        {
            case SDLK_ESCAPE:
                if (search.Length > 0) { search = ""; Refresh(); }
                else if (filter != 0) { filter = 0; Refresh(); }
                else { StopStage(); screen = Screen.Home; }
                break;
            case SDLK_BACKSPACE when search.Length > 0:
                search = search[..System.Globalization.StringInfo.ParseCombiningCharacters(search)[^1]];
                Refresh();
                break;
            case SDLK_TAB: order = (order + 1) % orders.Length; Refresh(); break;
            case SDLK_F5: filter = (filter + 1) % filters.Length; Refresh(); break;
            case SDLK_HOME: Select(0); break;
            case SDLK_END: Select(visible.Length - 1); break;
            case SDLK_PAGEUP: Select(selected - 10); break;
            case SDLK_PAGEDOWN: Select(selected + 10); break;
            case SDLK_UP: row = (row + 4) % 5; break;
            case SDLK_DOWN: row = (row + 1) % 5; break;
            case SDLK_LEFT or SDLK_RIGHT:
                int d = key == SDLK_LEFT ? -1 : 1;
                if (row == 2) order = (order + d + orders.Length) % orders.Length;
                else if (row == 3) filter = (filter + d + filters.Length) % filters.Length;
                else
                {
                    Select(selected + d);
                    break;
                }
                Refresh();
                break;
            case SDLK_RETURN when row == 0:
                if (queue.Count == 0 && song != null) queue.Add(song, Media.Duration(song));
                OpenQueue();
                break;
            case SDLK_INSERT or SDLK_RETURN when song != null:
                if (key == SDLK_INSERT || queue.Count > 0)
                {
                    queue.Add(song, Media.Duration(song));
                    Flash($"Queued {song.Title}");
                }
                else Choose(song);
                break;
        }
    }
}
