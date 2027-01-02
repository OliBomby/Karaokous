using static Karaokous.ConfigurationMenu;

namespace Karaokous;

/// <summary>Defines the categories, labels, defaults and effects of each configurable value.</summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="display">Owner of the stage canvas and display settings.</param>
/// <param name="guests">Guest server and its current endpoint.</param>
/// <param name="editAddress">Opens the guest address editor.</param>
/// <param name="edit">Opens a text prompt with title, hint, initial text and save callback.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
internal sealed partial class SettingsOptions(Settings settings, Display display, GuestServer guests, Action editAddress,
    Action<string, string, string, Action<string>> edit, BackgroundJobs jobs)
{
    static readonly Settings Defaults = new();
    static readonly string[] JumpLabels = ["Off", "Gaps only", "Every syllable"];
    static readonly string[] BarLabels = ["Black", "Background", "Darkened background", "Blurred video"];
    static readonly string[] PhoneModes = ["Off", "This computer", "Local network"];

    /// <summary>Connects the settings categories to the current profile and dedicated submenus.</summary>
    /// <param name="openDevices">Opens the audio device picker.</param>
    /// <param name="openFolders">Opens the song folder picker.</param>
    /// <returns>Root menu for this settings session.</returns>
    public ConfigurationMenu CreateMenu(Action openDevices, Action openFolders) => new(
    [
        new("Game", "Gameplay related options.", GameOptions()),
        new("Lyrics", "Customize lyric layout, singers, effects and readings.", Children: LyricSections(), Lyrics: true),
        new("Graphic", "Configure rendering and video settings.", GraphicOptions()),
        new("Audio Devices", "Choose the playback device.", Open: openDevices),
        new("Audio", "Configure general audio settings.", AudioOptions()),
        new("Paths", "Choose where Karaokous looks for songs.", Open: openFolders),
        new("Repositories", "Manage Karaoke Mugen catalogs and offline media.", Children: RepositorySections())
    ]);

    /// <summary>Builds an on/off option with the corresponding display text and reset action.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads a flag from a supplied profile.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="on">Label for the enabled state.</param>
    /// <param name="off">Label for the disabled state.</param>
    /// <returns>Boolean option reset from the default profile.</returns>
    Option Toggle(string title, string hint, Func<Settings, bool> read, Action<bool> write,
        string on = "On", string off = "Off") =>
        Switch(title, hint, () => read(settings), write, read(Defaults), on, off);

    /// <summary>Steps a numeric preference within inclusive bounds.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="min">Lowest allowed value.</param>
    /// <param name="max">Highest allowed value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <param name="step">Change per key press.</param>
    /// <param name="suffix">Unit appended to the displayed value.</param>
    /// <returns>Option displaying the current number and its unit.</returns>
    static Option Count(string title, string hint, Func<int> read, Action<int> write, int min, int max, int initial,
        int step = 5, string suffix = "%") => new(title, hint,
            () => read() + suffix, d => write(Math.Clamp(read() + step * d, min, max)), () => write(initial));

    /// <summary>Toggles a preference and supplies its reset behavior.</summary>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <param name="on">Label for the enabled state.</param>
    /// <param name="off">Label for the disabled state.</param>
    /// <returns>Option with distinct labels for each state.</returns>
    static Option Switch(string title, string hint, Func<bool> read, Action<bool> write, bool initial = false,
        string on = "On", string off = "Off") =>
        new(title, hint, () => read() ? on : off, _ => write(!read()), () => write(initial));

    /// <summary>Cycles through a list of values in menu order.</summary>
    /// <typeparam name="T">Type of the stored setting and its available choices.</typeparam>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <param name="values">Choices in display order.</param>
    /// <param name="label">Formats a stored value for the menu.</param>
    /// <returns>Option that wraps at both ends of the list.</returns>
    static Option Choice<T>(string title, string hint, Func<T> read, Action<T> write, T initial, T[] values,
        Func<T, string> label) =>
        new(title, hint, () => label(read()),
            d => write(values[(Array.IndexOf(values, read()) + d + values.Length) % values.Length]), () => write(initial));

    /// <summary>Builds a choice from an enumeration and separates words in the display names.</summary>
    /// <typeparam name="T">Enumeration containing the available modes.</typeparam>
    /// <param name="title">Label displayed for this option.</param>
    /// <param name="hint">Help text for the selected option.</param>
    /// <param name="read">Reads the current setting.</param>
    /// <param name="write">Applies a selected value.</param>
    /// <param name="initial">Value restored by the reset shortcut.</param>
    /// <returns>Option cycling through the enumeration values.</returns>
    static Option Mode<T>(string title, string hint, Func<T> read, Action<T> write, T initial = default) where T : struct, Enum =>
        Choice(title, hint, read, write, initial, Enum.GetValues<T>(),
            value => System.Text.RegularExpressions.Regex.Replace(value.ToString(), "(?<=[a-z])([A-Z])", " $1"));

    /// <summary>Binds gameplay preferences to their menu actions.</summary>
    /// <returns>Rows displayed in Game.</returns>
    Option[] GameOptions() =>
    [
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
            () => PhoneModes[(int)guests.Access], CycleAccess, () => guests.SetAccess(GuestAccess.Off)),

        new("Webserver address", "Press Enter to edit the guest link and QR code. Clear the address for automatic detection.",
            () => string.IsNullOrEmpty(settings.Url) ? "Automatic" : settings.Url,
            _ => editAddress(), () => guests.SetUrl(Defaults.Url))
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
