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
        var text = canvas.Text;
        var normal = text.StyleFor("instrumentmenu_option");
        var selected = text.StyleFor("instrumentmenu_option_selected");
        var labels = items.Select(item => text.Raster(item.ToString(), item == Selected ? selected : normal, false)).ToArray();

        double step = labels[index].Height * .85;
        double width = labels.Max(label => label.Advance) + 2 * step;
        double height = (labels.Length + 1) * step;
        double left = (Canvas.Width - width) / 2;
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), left, top, width, height);

        for (int i = 0; i < labels.Length; i++)
            text.Draw(labels[i], left + step + labels[i].Advance / 2, top + (i + 1) * step);

        string hint = Selected switch
        {
            Action.Resume => "Back to performing!",
            Action.Restart => "Start the song from the beginning",
            Action.Skip => "Skip current song",
            Action.Abort => "Exit to song browser and mark song broken",
            _ => "Exit to song browser"
        };
        text.Label("instrumentmenu_comment", hint, Canvas.Width / 2, canvas.Height - .08 * Canvas.Width, center: true);
    }
}
