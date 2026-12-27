using System.Runtime.InteropServices;

namespace Karaoke;

internal sealed partial class Desktop
{
    // The SDL package does not expose the allocator used for drop events.
    [DllImport("SDL2")] static extern void SDL_free(nint pointer);

    int home, option;
    static readonly string[] HomeItems = ["Perform", "Playlist", "Configure", "Quit"];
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
            if (search.Length < 150) search += input;
            row = 1;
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
            canvas.Fullscreen(settings.Fullscreen ^= true);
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
            case Screen.Home:
                if (key == SDLK_ESCAPE) running = false;
                if (key == SDLK_UP) home = (home + 3) % 4;
                if (key == SDLK_DOWN) home = (home + 1) % 4;
                if (key != SDLK_RETURN) break;
                switch (home)
                {
                    case 0: Browse(); break;
                    case 1: OpenQueue(); break;
                    case 2: screen = Screen.Configure; break;
                    case 3: running = false; break;
                }
                break;
            case Screen.Folders: FolderKey(key); break;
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

    record Option(string Label, string Value, Action<int> Step);

    Option[] Options() =>
    [
        new("Theme", settings.Theme, CycleTheme),
        new("Lyric placement", settings.Centered ? "Centered" : "Normal", _ => settings.Centered ^= true),
        new("Lyric highlight", settings.Progressive ? "Asian" : "Western", _ => settings.Progressive ^= true),
        new("Dynamic word wrap", On(settings.Wrap), _ => settings.Wrap ^= true),
        new("Lyric shadow", On(settings.Shadow), _ => settings.Shadow ^= true),
        new("Audio output", settings.Output == "" ? "Default" : settings.Output, CycleOutput),
        new("Audio preview", On(settings.Preview), _ => settings.Preview ^= true),
        new("Normalize volume", On(settings.Normalize), _ => settings.Normalize ^= true),
        new("Write ReplayGain tags to audio files", On(settings.WriteTags), _ => settings.WriteTags ^= true),
        new("Video", On(settings.Video), _ => settings.Video ^= true),
        new("Video bars", new[] { "Black", "Background", "Darkened", "Blurred" }[settings.Bars],
            d => settings.Bars = (settings.Bars + 4 + d) % 4),
        new("Autoplay", On(settings.Autoplay), _ => settings.Autoplay ^= true),
        new("Playlist timeout", $"{settings.Timeout} s", d => settings.Timeout = Math.Clamp(settings.Timeout + d, 0, 120)),
        new("Confirm ahead", settings.Horizon == 61 ? "Always" : $"{settings.Horizon} min",
            d => settings.Horizon = Math.Clamp(settings.Horizon + d, 0, 61)),
        new("Off-vocal model", settings.Roformer ? "BS-RoFormer" : "MDX-Net HQ 3", _ => settings.Roformer ^= true),
        new("Phone access", settings.Port == 0 ? "Off" : settings.Lan ? "Local network" : "This computer", PhoneAccess),
        new("Song folders", settings.Folders.Length.ToString(), _ => OpenFolders()),
        new("Display", (settings.Monitor + 1).ToString(), d =>
        {
            int count = Math.Max(1, SDL_GetNumVideoDisplays());
            settings.Monitor = (settings.Monitor + count + d) % count;
            ReopenWindow();
        }),
        new("Fullscreen", On(settings.Fullscreen), _ => canvas.Fullscreen(settings.Fullscreen ^= true))
    ];

    void PhoneAccess(int direction)
    {
        int current = settings.Port == 0 ? 0 : settings.Lan ? 2 : 1;
        int choice = (current + direction + 3) % 3;
        settings.Lan = choice == 2;
        settings.Port = choice == 0 ? 0 : settings.Port == 0 ? 8000 : settings.Port;
        Listen();
    }

    void CycleOutput(int direction)
    {
        var devices = Enumerable.Range(0, Math.Max(0, SDL_GetNumAudioDevices(0)))
            .Select(i => SDL_GetAudioDeviceName(i, 0)).Prepend("").ToArray();
        int index = Math.Max(0, Array.IndexOf(devices, settings.Output));
        settings.Output = devices[(index + direction + devices.Length) % devices.Length];
    }

    void CycleTheme(int direction)
    {
        var themes = Assets.Themes();
        int index = Array.IndexOf(themes, settings.Theme);
        settings.Theme = themes[(index + direction + themes.Length) % themes.Length];
        ReopenWindow();
    }

    void ReopenWindow()
    {
        var old = canvas;
        canvas = new(settings);
        old.Dispose();
    }

    void Configure(SDL_Keycode key, bool ctrl)
    {
        var options = Options();
        if (key == SDLK_ESCAPE) screen = Screen.Home;
        if (key == SDLK_UP) option = (option + options.Length - 1) % options.Length;
        if (key == SDLK_DOWN) option = (option + 1) % options.Length;
        if (key is SDLK_LEFT or SDLK_RIGHT or SDLK_RETURN) options[option].Step(key == SDLK_LEFT ? -1 : 1);
        if (key == SDLK_ESCAPE || ctrl && key == SDLK_s)
        {
            settings.Save();
            queue.Reconsider();
            Analyze();
        }
    }
}
