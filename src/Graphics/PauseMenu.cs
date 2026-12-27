namespace Karaokous;

// Freeze the choices when pausing. A guest changing the queue should never
// move the operator's selection to a different action.
internal sealed class PauseMenu(bool canSkip)
{
    internal enum Action { Resume, Restart, Skip, Abort, Quit }

    readonly Action[] items = canSkip
        ? [Action.Resume, Action.Restart, Action.Skip, Action.Abort, Action.Quit]
        : [Action.Resume, Action.Restart, Action.Abort, Action.Quit];

    int index;
    public Action Selected => items[index];

    public void Move(int direction) => index = (index + direction + items.Length) % items.Length;

    public void Draw(Canvas canvas)
    {
        string hint = Selected switch
        {
            Action.Resume => "Back to performing!",
            Action.Restart => "Start the song\nfrom the beginning",
            Action.Skip => "Skip current song",
            Action.Abort => "Exit to song browser and mark song broken",
            _ => "Exit to song browser"
        };
        MenuOverlay.Draw(canvas, items.Select(item => item.ToString()).ToArray(), index, hint);
    }
}
