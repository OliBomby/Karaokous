using System.Runtime.InteropServices;

namespace Karaoke;

internal sealed partial class Desktop
{
    // The SDL package does not expose the allocator used for drop events.
    [DllImport("SDL2")] static extern void SDL_free(nint pointer);

    static string On(bool value) => value ? "On" : "Off";

    unsafe void Input(SDL_Event e)
    {
        if (e.type == SDL_EventType.SDL_QUIT) running = false;
        if (e.type == SDL_EventType.SDL_DROPFILE)
        {
            var path = Marshal.PtrToStringUTF8(e.drop.file);
            SDL_free(e.drop.file);
            if (path == null) return;
            var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            settings.Folders = settings.Folders.Append(folder).Distinct().ToArray();
            settings.Save();
            Scan();
            return;
        }
        if (e.type == SDL_EventType.SDL_TEXTINPUT && screen == Screen.Browser &&
            (SDL_GetModState() & (SDL_Keymod.KMOD_CTRL | SDL_Keymod.KMOD_GUI)) == 0)
        {
            var input = Marshal.PtrToStringUTF8((nint)e.text.text);
            browser.Type(input);
            Refresh();
            return;
        }
        if (e.type != SDL_EventType.SDL_KEYDOWN) return;
        if (!loaded) return;
        idle = Now;
        var key = e.key.keysym.sym;
        if (key == SDLK_KP_ENTER) key = SDLK_RETURN;
        var mods = e.key.keysym.mod;
        bool ctrl = (mods & (SDL_Keymod.KMOD_CTRL | SDL_Keymod.KMOD_GUI)) != 0;
        bool shift = (mods & SDL_Keymod.KMOD_SHIFT) != 0;

        if (key == SDLK_F11 || key == SDLK_RETURN && (mods & SDL_Keymod.KMOD_ALT) != 0)
            ToggleFullscreen();
        else if (key == SDLK_PRINTSCREEN || ctrl && key == SDLK_F12) screenshot = true;
        else if ((key == SDLK_PAUSE || ctrl && key == SDLK_p) && stage != null)
        {
            if (screen == Screen.Stage) TogglePause();
            else stage.Audio.Pause(!stage.Audio.Paused);
        }
        else if (ctrl && (key == SDLK_UP || key == SDLK_DOWN) && screen != Screen.Queue)
        {
            settings.Volume = Math.Clamp(settings.Volume + (key == SDLK_UP ? 5 : -5), 0, 100);
            Flash($"Volume {settings.Volume}%");
        }
        else Navigate(key, ctrl, shift);
    }

    void Navigate(SDL_Keycode key, bool ctrl, bool shift)
    {
        switch (screen)
        {
            case Screen.Home: home.HandleKey(key); break;
            case Screen.Folders:
                if (key == SDLK_ESCAPE)
                {
                    screen = Screen.Configure;
                    settings.Save();
                    Scan();
                }
                else folders.HandleKey(key);
                break;
            case Screen.Configure: Configure(key, ctrl); break;
            case Screen.Browser or Screen.Jukebox: BrowserKey(key, ctrl, shift); break;
            case Screen.Queue: QueueKey(key, ctrl); break;
            case Screen.Parts:
                int count = chart!.Parts.Length + 1;
                if (key == SDLK_ESCAPE)
                {
                    if (request == null) Browse();
                    else OpenQueue();
                }
                if (key is SDLK_LEFT or SDLK_UP) part = (part + count - 1) % count;
                if (key is SDLK_RIGHT or SDLK_DOWN) part = (part + 1) % count;
                if (key == SDLK_RETURN) BeginSong();
                break;
            case Screen.Stage: StageKey(key, ctrl, shift); break;
        }
    }
}
