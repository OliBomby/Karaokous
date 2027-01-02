using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

/// <summary>Identifies the active settings menu or dedicated device or directory page.</summary>
internal union SettingsPage(ConfigurationMenu, AudioDevicesViewModel, FolderPickerViewModel);

/// <summary>
/// Coordinates Configure, the device selector and the folder picker, including save and
/// rescan actions.
/// </summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="display">Owner of the stage canvas and display settings.</param>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
/// <param name="guests">Guest server and its current endpoint.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
/// <param name="notifications">Desktop status and error messages.</param>
internal sealed class SettingsViewModel(Settings settings, Display display, Playlist queue,
    GuestServer guests, BackgroundJobs jobs, Notifications notifications) : ChoiceListViewModel
{
    SettingsPage? page;
    string[] scannedFolders = [];
    readonly AudioDevicesViewModel devices = new();
    readonly FolderPickerViewModel folders = new(settings);
    ConfigurationMenu? menu;

    ConfigurationMenu Menu => menu ??= new SettingsOptions(settings, display, guests, EditAddress, EditField, jobs)
        .CreateMenu(OpenDevices, OpenFolders);

    SettingsPage Current => page ?? Menu;

    /// <summary>Whether the compact highlight is used for this settings page.</summary>
    public Bitmap? ShortBar { get; private set => SetProperty(ref field, value); }
    public string Shortcut => "Ctrl + S to save, Ctrl + R to reset defaults";
    public double ShortWidth { get; private set => SetProperty(ref field, value); }
    public Footer? Hint { get; private set => SetProperty(ref field, value); }

    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public double Zoom { get; private set => SetProperty(ref field, value); }
    public bool Editing { get; private set => SetProperty(ref field, value); }
    public string? Value { get; private set => SetProperty(ref field, value); }
    public ICommand? Previous { get; private set => SetProperty(ref field, value); }
    public ICommand? Next { get; private set => SetProperty(ref field, value); }

    (string Theme, int Revision)? preview;

    /// <summary>Live settings for the stage preview, or null outside lyric options.</summary>
    public Settings? Sample => Menu.PreviewLyrics ? settings : null;

    /// <summary>Heading of the current text prompt.</summary>
    public string FieldTitle { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>Instructions for the current text prompt.</summary>
    public string FieldHint { get; private set => SetProperty(ref field, value); } = "";
    Action<string>? applyField;

    /// <summary>Whether the text editor currently owns input.</summary>
    public bool EditingField { get; private set => SetProperty(ref field, value); }

    /// <summary>Pending text, applied only after confirmation.</summary>
    public string FieldText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Command that validates and saves the open field.</summary>
    public ICommand? ApplyField { get; private set => SetProperty(ref field, value); }

    /// <summary>Command that closes the editor without saving.</summary>
    public ICommand? CancelField { get; private set => SetProperty(ref field, value); }

    public double Opacity { get; set => SetProperty(ref field, value); } = 1;
    public double ValueY { get; set => SetProperty(ref field, value); }

    /// <summary>Presents the active settings page with the current palette and viewport.</summary>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height) => Current switch
    {
        AudioDevicesViewModel audio => audio.RefreshView(theme, actions, height, UseDevice),
        FolderPickerViewModel picker => picker.RefreshView(theme, actions, height),
        ConfigurationMenu options => RefreshOptions(options, theme, actions, height)
    };

    /// <summary>Updates category labels and the previous, selected and next values.</summary>
    /// <param name="menu">Current menu and selection.</param>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="actions">Commands scoped to this presentation of the screen.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <returns>The updated screen model for the view.</returns>
    ScreenViewModel RefreshOptions(ConfigurationMenu menu, MenuTheme theme, MenuActions actions, double height)
    {
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        Editing = menu.Editing;
        (string, int)? next = menu.PreviewLyrics ? (settings.Theme, menu.PreviewRevision) : null;
        if (preview != next)
        {
            preview = next;
            OnPropertyChanged(nameof(Sample));
        }
        Background = Editing ? null : theme.Picture("intro_configure.svg");
        ShortBar = theme.Picture("mainmenu_scomment_bg.svg");
        ShortWidth = theme.Label("mainmenu_short_comment", Shortcut).Advance + 89;
        Hint = new Footer(theme, menu.Hint);
        string value = Editing ? menu.Value : "";
        Value = Editing ? $"  {(value.Length <= 28 ? value : value[..25] + "...")}  >" : null;
        Previous = actions.Run(() => menu.Step(-1));
        Next = actions.Run(() => menu.Step(1));
        ApplyField = actions.Run(SaveField);
        CancelField = actions.Run(CloseField);

        // Fit five lines between the logo and help bar. The value occupies
        // the line directly below the current option.
        double top = Math.Max(170, height / 2 - .1 * Canvas.Width);
        Step = Math.Clamp((height - 143 - top) / 4, 1, .065 * Canvas.Width);
        Zoom = Math.Min(1, Step / 53);
        Offset = new Thickness(164, top - Step / 2, 0, 0);

        int capacity = Editing ? 4 : 5;
        int first = Math.Clamp(menu.Selected - 1, 0, Math.Max(0, menu.Count - capacity));
        Target = menu.Selected - first;

        var rows = new List<MenuRow>();
        double widest = 0;

        for (int i = first; i < Math.Min(first + capacity, menu.Count); i++)
        {
            int index = i;
            bool selected = i == menu.Selected;
            ICommand command = Editing && !selected
                ? actions.Run(() => menu.Select(index))
                : actions.Run(() => menu.Activate(index));
            var row = new MenuRow(menu.Title(i), selected, Step, command, Zoom, Editing && selected);

            rows.Add(row);
            widest = Math.Max(widest, theme.Label(row.Face, row.Title).Advance);
        }

        Rows = rows.ToArray();
        BarHeight = 52 * Zoom;
        BarWidth = Math.Min(widest * Zoom, 1100) + 82;

        return this;
    }

    /// <summary>Returns to the settings categories for a new Configure visit.</summary>
    public void Open()
    {
        Menu.Open();
        page = Menu;
    }

    /// <summary>Opens the guest server address prompt with the current value.</summary>
    void EditAddress()
    {
        EditField("Webserver address", "Enter the link guests should open. Leave it blank for automatic detection.",
            settings.Url, ApplyWebAddress);
    }

    /// <summary>Opens the shared settings editor for an address or confirmation.</summary>
    /// <param name="title">Prompt heading.</param>
    /// <param name="hint">Input guidance.</param>
    /// <param name="current">Initial text.</param>
    /// <param name="save">Callback receiving the submitted text.</param>
    void EditField(string title, string hint, string current, Action<string> save)
    {
        FieldTitle = title;
        FieldHint = hint;
        applyField = save;
        FieldText = current;
        EditingField = true;
    }

    /// <summary>Returns input to the settings page and releases the pending callback.</summary>
    void CloseField()
    {
        notifications.Clear();
        EditingField = false;
        applyField = null;
    }

    /// <summary>Submits the entered value and reports validation errors to the host.</summary>
    void SaveField()
    {
        try
        {
            notifications.Clear();
            applyField?.Invoke(FieldText?.Trim() ?? "");
            settings.Save();
            EditingField = false;
            applyField = null;
        }
        catch (ArgumentException error)
        {
            notifications.Flash(error.Message);
        }
    }

    /// <summary>Applies the guest server address entered in the editor.</summary>
    /// <param name="url">Submitted address text.</param>
    void ApplyWebAddress(string url)
    {
        if (url.Length > 0)
        {
            if (!url.Contains("://"))
                url = "http://" + url;

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                || uri.Host.Length == 0 || uri.UserInfo.Length != 0 || url.Any(char.IsWhiteSpace))
            {
                throw new ArgumentException("Enter an HTTP or HTTPS address, or leave it blank for automatic detection.");
            }
        }

        guests.SetUrl(url);
    }

    /// <summary>Applies the selected device to the current profile.</summary>
    void UseDevice(int index)
    {
        devices.Select(index);
        settings.Output = devices.Output;
        settings.Save();
        page = Menu;
    }

    /// <summary>Returns from a nested page and reports whether Configure handled the request.</summary>
    /// <returns>False at the category list, where navigation takes the user home.</returns>
    public bool TryGoBack()
    {
        if (EditingField)
        {
            CloseField();
            return true;
        }

        if (Current is ConfigurationMenu options)
        {
            bool handled = options.Back();
            SaveOptions();

            return handled;
        }

        bool rescan = Current is FolderPickerViewModel;
        page = Menu;

        if (rescan)
            SaveFolders(announceScan: true);

        return true;
    }

    /// <summary>Persists changes to the song roots and refreshes the library when needed.</summary>
    void SaveFolders(bool announceScan)
    {
        settings.Save();

        if (settings.Folders.SequenceEqual(scannedFolders))
            return;

        scannedFolders = settings.Folders;
        jobs.Scan(announceScan);
    }

    /// <summary>Applies a navigation step to the active settings page.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    public void Move(int direction)
    {
        if (EditingField)
            return;

        switch (Current)
        {
            case ConfigurationMenu options:
                options.Move(direction);
                break;

            case AudioDevicesViewModel audio:
                audio.Move(direction);
                break;

            case FolderPickerViewModel picker:
                picker.Move(direction);
                break;
        }
    }

    /// <summary>Saves the current profile and confirms the action without leaving the menu.</summary>
    void SaveOptions()
    {
        settings.Save();
        queue.Reconsider();
        jobs.Analyze();
    }

    /// <summary>
    /// Handles shared shortcuts before delegating navigation to the active settings page.
    /// </summary>
    /// <param name="key">Key pressed on the active screen.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    public void HandleKey(Key key, bool ctrl)
    {
        if (EditingField)
        {
            if (key == Key.Enter || ctrl && key == Key.S)
                SaveField();
            else if (ctrl && key == Key.R)
                FieldText = "";

            return;
        }

        if (ctrl && key == Key.S)
        {
            switch (Current)
            {
                case AudioDevicesViewModel:
                    UseDevice(devices.Selected);
                    break;

                case FolderPickerViewModel:
                    SaveFolders(announceScan: false);
                    break;

                case ConfigurationMenu:
                    SaveOptions();
                    break;
            }

            notifications.Flash("Settings saved");

            return;
        }

        switch (Current)
        {
            case AudioDevicesViewModel:
                if (key == Key.Enter)
                    UseDevice(devices.Selected);
                else
                    devices.HandleKey(key, ctrl);
                break;

            case FolderPickerViewModel:
                folders.HandleKey(key);
                break;

            case ConfigurationMenu:
                Menu.HandleKey(key, ctrl);
                break;
        }
    }

    /// <summary>Refreshes the available outputs before showing the device selector.</summary>
    void OpenDevices()
    {
        devices.Open(settings.Output);
        page = devices;
    }

    /// <summary>Opens the directory picker for editing song roots.</summary>
    void OpenFolders()
    {
        scannedFolders = settings.Folders;
        folders.Open();
        page = folders;
    }
}
