using Avalonia;
using Avalonia.Media.Imaging;

namespace Karaokous;

internal sealed class FolderPage
{
    public Bitmap? Background { get; }
    public Thickness Offset { get; }
    public MenuRow[] Rows { get; }
    public Footer Hint { get; }

    public FolderPage(FolderPicker folders, MenuActions actions, MenuTheme theme, double height)
    {
        Background = theme.Picture("audiodevices_bg.svg");
        Hint = new Footer(theme, folders.Hint);
        double top = Math.Max(170, height / 2 - 205);
        Offset = new Thickness(68, top - 20.5, 68, 0);
        int capacity = Math.Clamp((int)((height - top - 83) / 41) + 1, 1, 13);
        int first = Math.Clamp(folders.Selected - 1, 0, Math.Max(0, folders.Count - capacity));
        Rows = Enumerable.Range(first, Math.Min(folders.Count, capacity))
            .Select(i => new MenuRow(folders.Label(i), folders.Selected == i, 41,
                actions.Activate(() => folders.Select(i)))).ToArray();
    }
}
