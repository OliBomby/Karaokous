using System.Runtime.InteropServices;

namespace Karaokous;

internal sealed partial class Desktop
{
    // SDL owns the dropped path. Its C# package omits this deallocator.
    [DllImport("SDL2")]
    static extern void SDL_free(nint pointer);

    const SDL_Keymod Shortcut = SDL_Keymod.KMOD_CTRL | SDL_Keymod.KMOD_GUI;

    static string On(bool value) => value ? "On" : "Off";

    unsafe void Input(SDL_Event e)
    {
        switch (e.type)
        {
            case SDL_EventType.SDL_QUIT:
                running = false;
                break;
            case SDL_EventType.SDL_DROPFILE:
                AddDroppedFolder(e.drop.file);
                break;
            case SDL_EventType.SDL_TEXTINPUT when screen == Screen.Browser:
                if ((SDL_GetModState() & Shortcut) != 0) return;
                browser.Type(Marshal.PtrToStringUTF8((nint)e.text.text));
                Refresh();
                break;
            case SDL_EventType.SDL_KEYDOWN when loaded:
                idle = Now;
                var key = e.key.keysym.sym;
                KeyDown(key == SDLK_KP_ENTER ? SDLK_RETURN : key, e.key.keysym.mod);
                break;
        }
    }

    void AddDroppedFolder(nint pointer)
    {
        var path = Marshal.PtrToStringUTF8(pointer);
        SDL_free(pointer);
        if (path == null) return;

        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
        settings.Folders = settings.Folders.Append(folder).Distinct().ToArray();
        settings.Save();
        jobs.Scan();
    }

    void KeyDown(SDL_Keycode key, SDL_Keymod modifiers)
    {
        bool ctrl = (modifiers & Shortcut) != 0;
        bool shift = (modifiers & SDL_Keymod.KMOD_SHIFT) != 0;
        bool alt = (modifiers & SDL_Keymod.KMOD_ALT) != 0;

        if (key == SDLK_F11 || (alt && key == SDLK_RETURN))
            SetFullscreen(!settings.Fullscreen);
        else if (key == SDLK_PRINTSCREEN || (ctrl && key == SDLK_F12))
            screenshot = true;
        else if ((key == SDLK_PAUSE || (ctrl && key == SDLK_p)) && stage != null)
        {
            if (screen == Screen.Stage) TogglePause();
            else stage.Audio.Pause(!stage.Audio.Paused);
        }
        else if (ctrl && (key is SDLK_UP or SDLK_DOWN) && screen != Screen.Queue)
        {
            int change = key == SDLK_UP ? 5 : -5;
            settings.Volume = Math.Clamp(settings.Volume + change, 0, 100);
            notifications.Flash($"Volume {settings.Volume}%");
        }
        else Navigate(key, ctrl, shift);
    }

    void Navigate(SDL_Keycode key, bool ctrl, bool shift)
    {
        switch (screen)
        {
            case Screen.Home: home.HandleKey(key); break;
            case Screen.Configure: Configure(key, ctrl); break;
            case Screen.Devices:
                if (key == SDLK_ESCAPE) screen = Screen.Configure;
                else if (key == SDLK_RETURN || (ctrl && key == SDLK_s))
                {
                    settings.Output = devices.Output;
                    settings.Save();
                    screen = Screen.Configure;
                }
                else devices.HandleKey(key, ctrl);
                break;

            case Screen.Folders:
                if (key == SDLK_ESCAPE)
                {
                    screen = Screen.Configure;
                    settings.Save();
                    jobs.Scan();
                }
                else if (ctrl && key == SDLK_s) settings.Save();
                else folders.HandleKey(key);
                break;

            case Screen.Browser or Screen.Jukebox: BrowserKey(key, ctrl, shift); break;
            case Screen.Queue:
                playlistMenu.HandleKey(key, ctrl);
                if (key == SDLK_ESCAPE) Browse();
                if (key == SDLK_RETURN) PlayEntry(playlistMenu.Index);
                break;

            case Screen.Parts: PartKey(key, selection!); break;
            case Screen.Stage: StageKey(key, ctrl, shift); break;
        }
    }

    void PartKey(SDL_Keycode key, SongSelection choice)
    {
        switch (key)
        {
            case SDLK_ESCAPE:
                if (choice.Request == null) Browse();
                else OpenQueue();
                break;
            case SDLK_LEFT or SDLK_UP: choice.Move(-1); break;
            case SDLK_RIGHT or SDLK_DOWN: choice.Move(1); break;
            case SDLK_RETURN: BeginSong(); break;
        }
    }
}
