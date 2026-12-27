using static Karaokous.ConfigurationMenu;

namespace Karaokous;

internal union SettingsPage(ConfigurationMenu, AudioDevices, FolderPicker);

internal sealed class SettingsScreen(Settings settings, Display display, Playlist queue,
    GuestServer guests, BackgroundJobs jobs, Notifications notifications)
{
    SettingsPage? page;
    string[] scannedFolders = [];
    readonly AudioDevices devices = new();
    readonly FolderPicker folders = new(settings);
    ConfigurationMenu? menu;
    ConfigurationMenu Menu => menu ??= CreateConfiguration();

    public SettingsPage Current => page ?? Menu;

    public void Open()
    {
        Menu.Open();
        page = Menu;
    }

    public void UseDevice(int index)
    {
        devices.Select(index);
        settings.Output = devices.Output;
        settings.Save();
        page = Menu;
    }

    // Return false at the top level so Navigation can take us home.
    public bool TryGoBack()
    {
        if (Current is ConfigurationMenu options)
        {
            bool handled = options.Back();
            SaveOptions();
            return handled;
        }

        bool rescan = Current is FolderPicker;
        page = Menu;
        if (rescan) SaveFolders(announceScan: true);
        return true;
    }

    void SaveFolders(bool announceScan)
    {
        settings.Save();
        if (settings.Folders.SequenceEqual(scannedFolders)) return;
        scannedFolders = settings.Folders;
        jobs.Scan(announceScan);
    }

    public void Move(int direction)
    {
        switch (Current)
        {
            case ConfigurationMenu options: options.Move(direction); break;
            case AudioDevices audio: audio.Move(direction); break;
            case FolderPicker picker: picker.Move(direction); break;
        }
    }

    void SaveOptions()
    {
        settings.Save();
        queue.Reconsider();
        jobs.Analyze();
    }

    public void HandleKey(Key key, bool ctrl)
    {
        if (ctrl && key == Key.S)
        {
            switch (Current)
            {
                case AudioDevices: UseDevice(devices.Selected); break;
                case FolderPicker: SaveFolders(announceScan: false); break;
                case ConfigurationMenu: SaveOptions(); break;
            }
            notifications.Flash("Settings saved");
            return;
        }

        switch (Current)
        {
            case AudioDevices:
                if (key == Key.Enter) UseDevice(devices.Selected);
                else devices.HandleKey(key, ctrl);
                break;
            case FolderPicker: folders.HandleKey(key); break;
            case ConfigurationMenu: Menu.HandleKey(key, ctrl); break;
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
            () => settings.Theme, CycleTheme, () => display.SetTheme(Defaults.Theme)),

        new("Confirm songs ahead (minutes)", "Keep upcoming positions fixed. Choose 0 for a flexible queue or Always for submission order.",
            () => settings.Horizon == 61 ? "Always" : $"{settings.Horizon} min",
            step => settings.Horizon = Math.Clamp(settings.Horizon + step, 0, 61),
            () => settings.Horizon = Defaults.Horizon),

        new("Playlist screen timeout", "How long to wait before starting the next song automatically.",
            () => $"{settings.Timeout} s",
            step => settings.Timeout = Math.Clamp(settings.Timeout + step, 0, 120),
            () => settings.Timeout = Defaults.Timeout),

        new("Webserver access", "Choose who can control Karaokous through the web interface. Changes take effect immediately.",
            () => PhoneModes[(int)guests.Access], CycleAccess, () => guests.SetAccess(GuestAccess.Local))
    ];

    Option[] GraphicOptions() =>
    [
        Toggle("Fullscreen mode", "Switch between fullscreen and windowed mode.",
            s => s.Fullscreen, display.SetFullscreen),

        new("Display", "Choose which display to use for karaoke.",
            () => (settings.Monitor + 1).ToString(), CycleDisplay, () => display.SetMonitor(Defaults.Monitor)),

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

        new("Menu volume", "Adjust menu music, song previews and jukebox playback.",
            () => $"{settings.MenuVolume}%",
            step => settings.ChangeVolume(music: false, step),
            () => settings.MenuVolume = Defaults.MenuVolume),

        new("Music volume", "Adjust the volume while singing.",
            () => $"{settings.Volume}%",
            step => settings.ChangeVolume(music: true, step),
            () => settings.Volume = Defaults.Volume),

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
        page = devices;
    }

    void OpenFolders()
    {
        scannedFolders = settings.Folders;
        folders.Open();
        page = folders;
    }

    void CycleDisplay(int direction)
    {
        int count = Math.Max(1, display.MonitorCount);
        display.SetMonitor((settings.Monitor + count + direction) % count);
    }

    void CycleAccess(int direction)
    {
        int count = PhoneModes.Length;
        int next = ((int)guests.Access + direction + count) % count;
        guests.SetAccess((GuestAccess)next);
    }

    void CycleTheme(int direction)
    {
        var themes = Assets.Themes();
        int index = Array.IndexOf(themes, settings.Theme);
        display.SetTheme(themes[(index + direction + themes.Length) % themes.Length]);
    }
}
