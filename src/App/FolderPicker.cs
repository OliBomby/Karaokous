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
    public void Select(int index) => selected = index;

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

    public void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Up: selected = Math.Max(0, selected - 1); break;
            case Key.Down: selected = Math.Min(FirstChild + children.Length - 1, selected + 1); break;
            case Key.Home: selected = Hidden; break;
            case Key.Enter when selected == Hidden:
                settings.ShowHiddenFolders = !settings.ShowHiddenFolders;
                Open();
                break;
            case Key.Enter when selected == Toggle:
                ToggleFolder();
                break;
            case Key.Back:
            case Key.Enter when selected == Parent:
                Visit(Directory.GetParent(directory)?.FullName ?? directory);
                break;
            case Key.Enter:
                Visit(children[selected - FirstChild]);
                break;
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
