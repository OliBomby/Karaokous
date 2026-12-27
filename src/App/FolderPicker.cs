namespace Karaokous;

internal sealed class FolderPicker(Settings settings)
{
    const int Hidden = 0;
    const int Toggle = 1;
    const int Parent = 2;
    const int FirstChild = 3;

    string directory = Storage.UserProfile;
    string[] children = [];
    int selected;

    public void Open() => Visit(directory);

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
        selected = Hidden;
    }

    public int Selected => selected;
    public int Count => FirstChild + children.Length;

    public string Label(int index) => index switch
    {
        Hidden => settings.ShowHiddenFolders ? "Hide hidden folders" : "Show hidden folders",
        Toggle => settings.Folders.Contains(directory) ? "Remove this folder" : "Add this folder",
        Parent => "..",
        _ => children[index - FirstChild]
    };

    public string Hint => selected switch
    {
        Hidden => Label(Hidden),
        Toggle => settings.Folders.Contains(directory)
            ? "Remove current folder from song folders" : "Add current folder to song folders",
        Parent => "Go to parent folder",
        _ => "Open folder"
    };

    public void Move(int direction) => selected = Math.Clamp(selected + direction, 0, Count - 1);

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Home: selected = Hidden; break;
            case Key.Back: Activate(Parent); break;
            case Key.Enter: Activate(selected); break;
        }
    }

    public void Activate(int index)
    {
        selected = index;
        switch (index)
        {
            case Hidden:
                settings.ShowHiddenFolders = !settings.ShowHiddenFolders;
                Open();
                break;
            case Toggle: ToggleFolder(); break;
            case Parent: Visit(Directory.GetParent(directory)?.FullName ?? directory); break;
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
