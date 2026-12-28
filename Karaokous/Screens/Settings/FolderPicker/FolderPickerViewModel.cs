using Avalonia;

namespace Karaokous;

internal sealed class FolderPickerViewModel(Settings settings, string initialFolder, Func<string[]>? listDrives) : ScreenViewModel
{
    const int Hidden = 0;
    const int Toggle = 1;
    const int Parent = 2;
    const int FirstChild = 3;

    string directory = initialFolder;
    string[] children = [];
    string[]? drives;
    int selected;

    public FolderPickerViewModel(Settings settings) : this(settings, Storage.UserProfile,
        OperatingSystem.IsWindows() ? Directory.GetLogicalDrives : null)
    { }

    bool AtDriveRoot => listDrives != null && Path.GetDirectoryName(directory) == null;

    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public MenuRow[] Rows { get; private set => SetProperty(ref field, value); } = [];
    public Footer? Footer { get; private set => SetProperty(ref field, value); }

    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height)
    {
        Background = theme.Picture("audiodevices_bg.svg");
        Footer = new Footer(theme, Hint);
        double top = Math.Max(170, height / 2 - 205);
        Offset = new Thickness(68, top - 20.5, 68, 0);
        int capacity = Math.Clamp((int)((height - top - 83) / 41) + 1, 1, 13);
        int first = Math.Clamp(Selected - 1, 0, Math.Max(0, Count - capacity));
        Rows = Enumerable.Range(first, Math.Min(Count, capacity))
            .Select(i => new MenuRow(Label(i), Selected == i, 41,
                actions.Run(() => Activate(i)))).ToArray();
        return this;
    }

    public void Open()
    {
        // A removable drive may have disappeared since the last visit.
        if (listDrives != null && (drives != null || !Directory.Exists(directory)))
            ShowDrives(listDrives());
        else
            Visit(directory);
    }

    void GoUp()
    {
        if (drives != null) return;

        if (Directory.GetParent(directory) is { } parent) Visit(parent.FullName);
        else if (listDrives != null) ShowDrives(listDrives());
    }

    void ShowDrives(string[] roots)
    {
        // List drive letters without opening every network share or removable disk.
        if (roots.Length == 0) return;
        drives = roots;
        selected = Math.Max(0, Array.FindIndex(roots, root =>
            root.Equals(directory, StringComparison.OrdinalIgnoreCase)));
    }

    void Visit(string path)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = settings.ShowHiddenFolders ? FileAttributes.System : FileAttributes.System | FileAttributes.Hidden
        };

        // Keep the old selection if the target disappeared while browsing.
        children = Directory.EnumerateDirectories(path, "*", options).OrderBy(Path.GetFileName).ToArray();
        directory = path;
        drives = null;
        selected = Hidden;
    }

    public int Selected => selected;
    public int Count => drives?.Length ?? FirstChild + children.Length;

    public string Label(int index) => drives != null ? drives[index] : index switch
    {
        Hidden => settings.ShowHiddenFolders ? "Hide hidden folders" : "Show hidden folders",
        Toggle => settings.Folders.Contains(directory) ? "Remove this folder" : "Add this folder",
        Parent => AtDriveRoot ? ".. (Drives)" : "..",
        _ => children[index - FirstChild]
    };

    public string Hint => drives != null ? "Open drive" : selected switch
    {
        Hidden => Label(Hidden),
        Toggle => settings.Folders.Contains(directory)
            ? "Remove current folder from song folders" : "Add current folder to song folders",
        Parent => AtDriveRoot ? "Show drives" : "Go to parent folder",
        _ => "Open folder"
    };

    public void Move(int direction) => selected = Math.Clamp(selected + direction, 0, Count - 1);

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Home: selected = 0; break;
            case Key.Back: GoUp(); break;
            case Key.Enter: Activate(selected); break;
        }
    }

    public void Activate(int index)
    {
        selected = index;
        if (drives != null)
        {
            Visit(drives[index]);
            return;
        }

        switch (index)
        {
            case Hidden:
                settings.ShowHiddenFolders = !settings.ShowHiddenFolders;
                Open();
                break;
            case Toggle: ToggleFolder(); break;
            case Parent: GoUp(); break;
            default: Visit(children[index - FirstChild]); break;
        }
    }

    void ToggleFolder()
    {
        if (settings.Folders.Contains(directory))
            settings.Folders = settings.Folders.Where(path => path != directory).ToArray();
        else
            settings.Folders = [.. settings.Folders, directory];
    }
}
