namespace Karaokous;

internal sealed partial class Desktop
{
    static readonly string[] BarLabels = Enum.GetNames<VideoBars>();
    static readonly string[] PhoneModes = ["Off", "This computer", "Local network"];
    int option;

    int PhoneMode => settings.Port == 0 ? 0 : settings.Lan ? 2 : 1;

    record Option(string Label, string Value, Action<int> Step);

    Option[] Options() =>
    [
        new("Theme", settings.Theme, CycleTheme),
        new("Lyric placement", settings.Centered ? "Centered" : "Normal", _ => settings.Centered = !settings.Centered),
        new("Lyric highlight", settings.Progressive ? "Asian" : "Western", _ => settings.Progressive = !settings.Progressive),
        new("Dynamic word wrap", On(settings.Wrap), _ => settings.Wrap = !settings.Wrap),
        new("Lyric shadow", On(settings.Shadow), _ => settings.Shadow = !settings.Shadow),

        new("Audio output", settings.Output == "" ? "Default" : settings.Output, CycleOutput),
        new("Audio preview", On(settings.Preview), _ => settings.Preview = !settings.Preview),
        new("Normalize volume", On(settings.Normalize), _ => settings.Normalize = !settings.Normalize),
        new("Write ReplayGain tags to audio files", On(settings.WriteTags), _ => settings.WriteTags = !settings.WriteTags),

        new("Video", On(settings.Video), _ => settings.Video = !settings.Video),
        new("Video bars", BarLabels[settings.Bars],
            d => settings.Bars = (settings.Bars + BarLabels.Length + d) % BarLabels.Length),

        new("Autoplay", On(settings.Autoplay), _ => settings.Autoplay = !settings.Autoplay),
        new("Playlist timeout", $"{settings.Timeout} s", d => settings.Timeout = Math.Clamp(settings.Timeout + d, 0, 120)),
        new("Confirm ahead", settings.Horizon == 61 ? "Always" : $"{settings.Horizon} min",
            d => settings.Horizon = Math.Clamp(settings.Horizon + d, 0, 61)),

        new("Off-vocal model", settings.Roformer ? "BS-RoFormer" : "MDX-Net HQ 3", _ => settings.Roformer = !settings.Roformer),
        new("Phone access", PhoneModes[PhoneMode], PhoneAccess),
        new("Song folders", settings.Folders.Length.ToString(), _ => OpenFolders()),
        new("Display", (settings.Monitor + 1).ToString(), CycleDisplay),
        new("Fullscreen", On(settings.Fullscreen), _ => ToggleFullscreen())
    ];

    void DrawOptions()
    {
        var labels = Options().Select(item => $"{item.Label}    ‹ {item.Value} ›").ToArray();
        MenuList.Draw(canvas, "Configure", labels, option, "← → change     Ctrl+S save     Esc back");
    }

    void ToggleFullscreen()
    {
        settings.Fullscreen = !settings.Fullscreen;
        canvas.Fullscreen(settings.Fullscreen);
    }

    void CycleDisplay(int direction)
    {
        int count = Math.Max(1, SDL_GetNumVideoDisplays());
        settings.Monitor = (settings.Monitor + count + direction) % count;
        ReopenWindow();
    }

    void OpenFolders()
    {
        folders.Open();
        screen = Screen.Folders;
    }

    void PhoneAccess(int direction)
    {
        int choice = (PhoneMode + direction + PhoneModes.Length) % PhoneModes.Length;
        settings.Lan = choice == 2;
        if (choice == 0) settings.Port = 0;
        else if (settings.Port == 0) settings.Port = Settings.DefaultPort;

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

        if (key == SDLK_ESCAPE || (ctrl && key == SDLK_s))
        {
            settings.Save();
            queue.Reconsider();
            Analyze();
        }
    }
}
