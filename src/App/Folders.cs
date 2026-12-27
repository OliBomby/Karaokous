namespace Karaoke;

internal sealed partial class Desktop
{
    string directory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    string[] children = [];
    int folderIndex;

    void OpenFolders()
    {
        children = Directory.EnumerateDirectories(directory, "*", new EnumerationOptions { IgnoreInaccessible = true })
            .OrderBy(Path.GetFileName).ToArray();
        folderIndex = 0;
        screen = Screen.Folders;
    }

    void ShowFolders()
    {
        var saved = settings.Folders.Contains(directory);
        string toggle = saved ? "Remove this folder" : "Add this folder";
        string[] rows = [toggle, "..", .. children.Select(d => Path.GetFileName(d))];
        List(directory, rows, folderIndex, "Enter choose     Backspace parent     Home first     Esc save and rescan");
    }

    void FolderKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_ESCAPE:
                screen = Screen.Configure;
                settings.Save();
                Scan();
                break;
            case SDLK_UP: folderIndex = Math.Max(0, folderIndex - 1); break;
            case SDLK_DOWN: folderIndex = Math.Min(children.Length + 1, folderIndex + 1); break;
            case SDLK_HOME: folderIndex = 0; break;
            case SDLK_RETURN when folderIndex == 0:
                settings.Folders = settings.Folders.Contains(directory)
                    ? settings.Folders.Where(d => d != directory).ToArray()
                    : [.. settings.Folders, directory];
                break;
            case SDLK_BACKSPACE:
            case SDLK_RETURN:
                directory = key == SDLK_BACKSPACE || folderIndex == 1
                    ? Directory.GetParent(directory)?.FullName ?? directory
                    : children[folderIndex - 2];
                OpenFolders();
                break;
        }
    }
}
