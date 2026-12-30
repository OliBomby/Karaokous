using static Karaokous.ConfigurationMenu;

namespace Karaokous;

/// <summary>Defines the categories, labels, defaults and effects of each configurable value.</summary>
internal sealed partial class SettingsOptions(Settings settings, Display display, GuestServer guests, Action editAddress,
    Action<string, string, string, Action<string>> edit, BackgroundJobs jobs)
{
    static readonly Settings Defaults = new();
    static readonly string[] JumpLabels = ["Off", "Gaps only", "Every syllable"];
    static readonly string[] BarLabels = ["Black", "Background", "Darkened background", "Blurred video"];
    static readonly string[] PhoneModes = ["Off", "This computer", "Local network"];

    /// <summary>Connects the settings categories to the current profile and dedicated submenus.</summary>
    public ConfigurationMenu CreateMenu(Action openDevices, Action openFolders) => new(
    [
        new("Game", "Gameplay related options.", GameOptions()),
        new("Graphic", "Configure rendering and video settings.", GraphicOptions()),
        new("Audio Devices", "Choose the playback device.", [], openDevices),
        new("Audio", "Configure general audio settings.", AudioOptions()),
        new("Paths", "Choose where Karaokous looks for songs.", [], openFolders),
        new("Lyrics", "Customize lyric layout, singers, effects and readings.", LyricOptions()),
        new("Repositories", "Manage Karaoke Mugen catalogs and offline media.", RepositoryOptions())
    ]);

    /// <summary>Builds an on/off option with the corresponding display text and reset action.</summary>
    Option Toggle(string title, string hint, Func<Settings, bool> read, Action<bool> write,
        string on = "On", string off = "Off") =>
        new(title, hint, () => read(settings) ? on : off,
            _ => write(!read(settings)), () => write(read(Defaults)));

    Option[] LyricOptions() =>
    [
        Toggle("Karaoke mode", "Choose normal or centered lyrics.",
            s => s.Centered, value => settings.Centered = value, "On - centered text", "On - normal text"),

        Toggle("Lyric highlight style", "Choose how lyrics are highlighted as you sing.",
            s => s.Progressive, value => settings.Progressive = value, "Asian mode", "Western mode"),

        Toggle("Dynamic word wrap", "Split long lyrics into shorter lines when possible. Otherwise, shrink the text to fit.",
            s => s.Wrap, value => settings.Wrap = value),

        Toggle("Lyric shadow", "Place a soft, translucent black background behind the current and upcoming lyrics.",
            s => s.Shadow, value => settings.Shadow = value),

        new("Lyric font size", "Resize both lyric lines. While singing, use Ctrl + or Ctrl - to adjust and Ctrl 0 to reset.",
            () => $"{settings.LyricSize}%", settings.ChangeLyricSize,
            () => settings.LyricSize = Defaults.LyricSize),

        new("Lyric jump", "Lift every syllable or just the first one after a pause of at least 1.5 seconds.",
            () => JumpLabels[(int)settings.LyricJump], CycleLyricJump, () => settings.LyricJump = Defaults.LyricJump),

        new("Lyric jump height", "Set how far syllables rise before their cue, from 1 to 100 pixels.",
            () => $"{settings.LyricJumpHeight} px", step => settings.LyricJumpHeight += step,
            () => settings.LyricJumpHeight = Defaults.LyricJumpHeight),

        Group("Appearance", Appearance()),
        Group("Colors and singers", Colors()),
        Group("Effects", Effects()),
        Group("Languages and readings", Languages()),
        Group("Chart styling", ChartStyling())
    ];

    Option[] GameOptions() =>
    [
        Toggle("Autoplay", "Keep playing random songs after the playlist is empty.",
            s => s.Autoplay, value => settings.Autoplay = value),

        new("Webserver address", "Press Enter to edit the guest link and QR code. Clear the address for automatic detection.",
            () => string.IsNullOrEmpty(settings.Url) ? "Automatic" : settings.Url,
            _ => editAddress(), () => guests.SetUrl("")),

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

    /// <summary>Defines theme, display and video preferences.</summary>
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

    /// <summary>Defines output volumes, preview, gain and off-vocal preferences.</summary>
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

    /// <summary>Cycles through the lyric jump modes in menu order.</summary>
    void CycleLyricJump(int direction)
    {
        int count = JumpLabels.Length;
        settings.LyricJump = (LyricJumpMode)(((int)settings.LyricJump + direction + count) % count);
    }

    /// <summary>Selects the next display mode and applies it to the window.</summary>
    void CycleDisplay(int direction)
    {
        int count = Math.Max(1, display.MonitorCount);
        display.SetMonitor((settings.Monitor + count + direction) % count);
    }

    /// <summary>Switches guest access and restarts the listener with the chosen scope.</summary>
    void CycleAccess(int direction)
    {
        int count = PhoneModes.Length;
        int next = ((int)guests.Access + direction + count) % count;
        guests.SetAccess((GuestAccess)next);
    }

    /// <summary>Cycles through available palettes and applies the selected theme.</summary>
    void CycleTheme(int direction)
    {
        var themes = Assets.Themes();
        int index = Array.IndexOf(themes, settings.Theme);
        display.SetTheme(themes[(index + direction + themes.Length) % themes.Length]);
    }
}
