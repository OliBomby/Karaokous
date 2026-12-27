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

    public void Draw(Canvas canvas)
    {
        canvas.Background(canvas.Image("audiodevices_bg.svg"));

        bool saved = settings.Folders.Contains(directory);
        string hidden = settings.ShowHiddenFolders ? "Hide hidden folders" : "Show hidden folders";
        string toggle = saved ? "Remove this folder" : "Add this folder";

        double top = Math.Max(170, canvas.Height / 2 - 205);
        int capacity = Math.Clamp((int)((canvas.Height - top - 83) / 41) + 1, 1, 13);
        int count = FirstChild + children.Length;
        int first = Math.Clamp(selected - 1, 0, Math.Max(0, count - capacity));
        for (int i = first; i < Math.Min(first + capacity, count); i++)
        {
            string label = i switch
            {
                Hidden => hidden,
                Toggle => toggle,
                Parent => "..",
                _ => children[i - FirstChild]
            };
            canvas.Text.Label("mainmenu_comment", label, 68, top + (i - first) * 41, 1230,
                opacity: i == selected ? 1 : .65);
        }

        string hint = selected switch
        {
            Hidden => hidden,
            Toggle => saved ? "Remove current folder from song folders" : "Add current folder to song folders",
            Parent => "Go to parent folder",
            _ => "Open folder"
        };
        MenuList.DrawFooter(canvas, hint);
    }

    public void HandleKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_UP: selected = Math.Max(0, selected - 1); break;
            case SDLK_DOWN: selected = Math.Min(FirstChild + children.Length - 1, selected + 1); break;
            case SDLK_HOME: selected = Hidden; break;
            case SDLK_RETURN when selected == Hidden:
                settings.ShowHiddenFolders = !settings.ShowHiddenFolders;
                Open();
                break;
            case SDLK_RETURN when selected == Toggle:
                ToggleFolder();
                break;
            case SDLK_BACKSPACE:
            case SDLK_RETURN when selected == Parent:
                Visit(Directory.GetParent(directory)?.FullName ?? directory);
                break;
            case SDLK_RETURN:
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
