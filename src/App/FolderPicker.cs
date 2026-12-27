namespace Karaokous;

internal sealed class FolderPicker(Settings settings)
{
    const int Toggle = 0;
    const int Parent = 1;
    const int FirstChild = 2;

    string directory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    string[] children = [];
    int selected;

    public void Open()
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        children = Directory.EnumerateDirectories(directory, "*", options)
            .OrderBy(Path.GetFileName)
            .ToArray();

        selected = Toggle;
    }

    public void Draw(Canvas canvas)
    {
        bool saved = settings.Folders.Contains(directory);
        string toggle = saved ? "Remove this folder" : "Add this folder";
        string[] rows = [toggle, "..", .. children.Select(path => Path.GetFileName(path))];

        MenuList.Draw(canvas, directory, rows, selected,
            "Enter choose     Backspace parent     Home first     Esc save and rescan");
    }

    public void HandleKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_UP: selected = Math.Max(0, selected - 1); break;
            case SDLK_DOWN: selected = Math.Min(children.Length + 1, selected + 1); break;
            case SDLK_HOME: selected = Toggle; break;
            case SDLK_RETURN when selected == Toggle:
                ToggleFolder();
                break;
            case SDLK_BACKSPACE:
            case SDLK_RETURN when selected == Parent:
                directory = Directory.GetParent(directory)?.FullName ?? directory;
                Open();
                break;
            case SDLK_RETURN:
                directory = children[selected - FirstChild];
                Open();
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
