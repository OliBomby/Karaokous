using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal sealed class SettingsScreen(Settings settings, DesktopWindow window, Playlist queue,
    GuestServer guests, BackgroundJobs jobs)
{
    enum Page { Closed, Options, Devices, Folders }

    Page page;
    readonly AudioDevices devices = new();
    readonly FolderPicker folders = new(settings);
    ConfigurationMenu? menu;
    ConfigurationMenu Menu => menu ??= CreateConfiguration();

    public bool IsOpen => page != Page.Closed;

    public void Open()
    {
        Menu.Open();
        page = Page.Options;
    }

    public void Draw(Canvas canvas, double now)
    {
        switch (page)
        {
            case Page.Options: Menu.Draw(canvas, now); break;
            case Page.Devices: devices.Draw(canvas); break;
            case Page.Folders: folders.Draw(canvas); break;
        }
    }

    public void HandleKey(SDL_Keycode key, bool ctrl)
    {
        bool save = ctrl && key == SDLK_s;
        switch (page)
        {
            case Page.Devices:
                if (key == SDLK_ESCAPE) page = Page.Options;
                else if (key == SDLK_RETURN || save)
                {
                    settings.Output = devices.Output;
                    settings.Save();
                    page = Page.Options;
                }
                else devices.HandleKey(key, ctrl);
                break;

            case Page.Folders:
                if (key == SDLK_ESCAPE)
                {
                    page = Page.Options;
                    settings.Save();
                    jobs.Scan();
                }
                else if (save) settings.Save();
                else folders.HandleKey(key);
                break;

            case Page.Options:
                if (key == SDLK_ESCAPE)
                {
                    if (!Menu.Back()) page = Page.Closed;
                }
                else Menu.HandleKey(key, ctrl);

                if (key == SDLK_ESCAPE || save)
                {
                    settings.Save();
                    queue.Reconsider();
                    jobs.Analyze();
                }
                break;
        }
    }

    static readonly Settings Defaults = new();
    static readonly string[] BarLabels = ["Black", "Background", "Darkened background", "Blurred video"];
    static readonly string[] PhoneModes = ["Off", "This computer", "Local network"];

    ConfigurationMenu CreateConfiguration() => new(
    [
        new("Game", "Gameplay related options.", GameOptions()),
        new("Graphic", "Configure rendering and video settings.", GraphicOptions()),
        new("Audio Devices", "Choose the playback device.", [], OpenDevices),
        new("Audio", "Configure general audio settings.", AudioOptions()),
        new("Paths", "Choose where Karaokous looks for songs.", [], OpenFolders)
    ]);

    // Read the current value on demand. Shortcuts can change it outside the menu.
    Option Toggle(string title, string hint, Func<Settings, bool> read, Action<bool> write,
        string on = "On", string off = "Off") =>
        new(title, hint, () => read(settings) ? on : off,
            _ => write(!read(settings)), () => write(read(Defaults)));

    Option[] GameOptions() =>
    [
        Toggle("Karaoke mode", "Choose normal or centered lyrics.",
            s => s.Centered, value => settings.Centered = value, "On - centered text", "On - normal text"),

        Toggle("Lyric highlight style", "Choose how lyrics are highlighted as you sing.",
            s => s.Progressive, value => settings.Progressive = value, "Asian mode", "Western mode"),

        Toggle("Dynamic word wrap", "Split long lyrics into shorter lines when possible. Otherwise, shrink the text to fit.",
            s => s.Wrap, value => settings.Wrap = value),

        Toggle("Lyric shadow", "Place a soft, translucent black background behind the current and upcoming lyrics.",
            s => s.Shadow, value => settings.Shadow = value),

        Toggle("Autoplay", "Keep playing random songs after the playlist is empty.",
            s => s.Autoplay, value => settings.Autoplay = value),

        new("Theme", "Name of the theme to use.",
            () => settings.Theme, CycleTheme, () => SetTheme(Defaults.Theme)),

        new("Confirm songs ahead (minutes)", "Keep upcoming positions fixed. Choose 0 for a flexible queue or Always for submission order.",
            () => settings.Horizon == 61 ? "Always" : $"{settings.Horizon} min",
            step => settings.Horizon = Math.Clamp(settings.Horizon + step, 0, 61),
            () => settings.Horizon = Defaults.Horizon),

        new("Playlist screen timeout", "How long to wait before starting the next song automatically.",
            () => $"{settings.Timeout} s",
            step => settings.Timeout = Math.Clamp(settings.Timeout + step, 0, 120),
            () => settings.Timeout = Defaults.Timeout),

        new("Webserver access", "Choose who can control Karaokous through the web interface. Changes take effect immediately.",
            () => PhoneModes[PhoneMode],
            step => SetPhoneMode((PhoneMode + step + PhoneModes.Length) % PhoneModes.Length),
            () => SetPhoneMode(1))
    ];

    Option[] GraphicOptions() =>
    [
        Toggle("Fullscreen mode", "Switch between fullscreen and windowed mode.",
            s => s.Fullscreen, window.SetFullscreen),

        new("Display", "Choose which display to use for karaoke.",
            () => (settings.Monitor + 1).ToString(), CycleDisplay, () => SetDisplay(Defaults.Monitor)),

        Toggle("Video playback", "Play background videos when available.",
            s => s.Video, value => settings.Video = value),

        new("Video bars", "Choose how to fill the space beside or above and below a video.",
            () => BarLabels[settings.Bars],
            step => settings.Bars = (settings.Bars + BarLabels.Length + step) % BarLabels.Length,
            () => settings.Bars = Defaults.Bars)
    ];

    Option[] AudioOptions() =>
    [
        Toggle("Audio preview", "Play a preview of the selected song while browsing.",
            s => s.Preview, value => settings.Preview = value),

        Toggle("Off-vocal generation model", "Choose the model used to remove vocals when generating a new mix.",
            s => s.Roformer, value => settings.Roformer = value, "BS-RoFormer", "MDX-Net HQ 3"),

        Toggle("Normalize loudness of songs", "Use ReplayGain or R128 tags to even out playback volume.",
            s => s.Normalize, value => settings.Normalize = value),

        Toggle("Write ReplayGain tags to files", "Save measured loudness to supported audio files.",
            s => s.WriteTags, value => settings.WriteTags = value)
    ];

    void OpenDevices()
    {
        devices.Open(settings.Output);
        page = Page.Devices;
    }

    void OpenFolders()
    {
        folders.Open();
        page = Page.Folders;
    }

    void CycleDisplay(int direction)
    {
        int count = Math.Max(1, SDL_GetNumVideoDisplays());
        SetDisplay((settings.Monitor + count + direction) % count);
    }

    void SetDisplay(int monitor)
    {
        if (settings.Monitor == monitor) return;
        settings.Monitor = monitor;
        window.Reopen();
    }

    int PhoneMode => settings.Port == 0 ? 0 : settings.Lan ? 2 : 1;

    void SetPhoneMode(int choice)
    {
        settings.Lan = choice == 2;
        if (choice == 0) settings.Port = 0;
        else if (settings.Port == 0) settings.Port = Settings.DefaultPort;

        guests.Restart();
    }

    void CycleTheme(int direction)
    {
        var themes = Assets.Themes();
        int index = Array.IndexOf(themes, settings.Theme);
        SetTheme(themes[(index + direction + themes.Length) % themes.Length]);
    }

    void SetTheme(string theme)
    {
        if (settings.Theme == theme) return;
        settings.Theme = theme;
        window.Reopen();
    }
}
