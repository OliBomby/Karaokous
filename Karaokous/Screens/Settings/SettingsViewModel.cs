using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal union SettingsPage(ConfigurationMenu, AudioDevicesViewModel, FolderPickerViewModel);

internal sealed class SettingsViewModel(Settings settings, Display display, Playlist queue,
    GuestServer guests, BackgroundJobs jobs, Notifications notifications) : ChoiceListViewModel
{
    SettingsPage? page;
    string[] scannedFolders = [];
    readonly AudioDevicesViewModel devices = new();
    readonly FolderPickerViewModel folders = new(settings);
    ConfigurationMenu? menu;
    ConfigurationMenu Menu => menu ??= new SettingsOptions(settings, display, guests).CreateMenu(OpenDevices, OpenFolders);

    SettingsPage Current => page ?? Menu;

    public Bitmap? ShortBar { get; private set => SetProperty(ref field, value); }
    public string Shortcut => "Ctrl + S to save, Ctrl + R to reset defaults";
    public double ShortWidth { get; private set => SetProperty(ref field, value); }
    public Footer? Hint { get; private set => SetProperty(ref field, value); }

    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public double Zoom { get; private set => SetProperty(ref field, value); }
    public int Target { get; private set; }
    public bool Editing { get; private set => SetProperty(ref field, value); }
    public string? Value { get; private set => SetProperty(ref field, value); }
    public ICommand? Previous { get; private set => SetProperty(ref field, value); }
    public ICommand? Next { get; private set => SetProperty(ref field, value); }

    public double Opacity { get; set => SetProperty(ref field, value); } = 1;
    public double ValueY { get; set => SetProperty(ref field, value); }

    // Configure owns the two pickers. Returning from either one keeps
    // the same category highlighted.
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height) => Current switch
    {
        AudioDevicesViewModel audio => audio.RefreshView(theme, actions, height, UseDevice),
        FolderPickerViewModel picker => picker.RefreshView(theme, actions, height),
        ConfigurationMenu options => RefreshOptions(options, theme, actions, height)
    };

    ScreenViewModel RefreshOptions(ConfigurationMenu menu, MenuTheme theme, MenuActions actions, double height)
    {
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        Editing = menu.Editing;
        Background = Editing ? null : theme.Picture("intro_configure.svg");
        ShortBar = theme.Picture("mainmenu_scomment_bg.svg");
        ShortWidth = theme.Label("mainmenu_short_comment", Shortcut).Advance + 89;
        Hint = new Footer(theme, menu.Hint);
        Value = Editing ? $"  {menu.Value}  >" : null;
        Previous = actions.Run(() => menu.Step(-1));
        Next = actions.Run(() => menu.Step(1));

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

    public void Open()
    {
        Menu.Open();
        page = Menu;
    }

    void UseDevice(int index)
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

        bool rescan = Current is FolderPickerViewModel;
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
            case AudioDevicesViewModel audio: audio.Move(direction); break;
            case FolderPickerViewModel picker: picker.Move(direction); break;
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
                case AudioDevicesViewModel: UseDevice(devices.Selected); break;
                case FolderPickerViewModel: SaveFolders(announceScan: false); break;
                case ConfigurationMenu: SaveOptions(); break;
            }
            notifications.Flash("Settings saved");
            return;
        }

        switch (Current)
        {
            case AudioDevicesViewModel:
                if (key == Key.Enter) UseDevice(devices.Selected);
                else devices.HandleKey(key, ctrl);
                break;
            case FolderPickerViewModel: folders.HandleKey(key); break;
            case ConfigurationMenu: Menu.HandleKey(key, ctrl); break;
        }
    }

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
}
