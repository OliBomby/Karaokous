using System.Windows.Input;

namespace Karaokous;

/// <summary>
/// Freezes the choices when pausing. A phone edit must never move the host's
/// selection to a different action while the pause menu is open.
/// </summary>
internal sealed class PauseMenu(bool canSkip)
{
    /// <summary>Operation requested from a paused performance.</summary>
    internal enum Action { Resume, Restart, Skip, Abort, Quit }

    readonly Action[] items = canSkip
        ? [Action.Resume, Action.Restart, Action.Skip, Action.Abort, Action.Quit]
        : [Action.Resume, Action.Restart, Action.Abort, Action.Quit];

    int index;

    public Action Selected => items[index];

    public void Move(int direction) => index = (index + direction + items.Length) % items.Length;

    public string[] Labels => items.Select(item => item.ToString()).ToArray();
    public int Index => index;

    public void Select(int row) => index = row;

    /// <summary>Describes the consequence of activating the highlighted action.</summary>
    public string Hint => Selected switch
    {
        Action.Resume => "Back to performing!",
        Action.Restart => "Start the song\nfrom the beginning",
        Action.Skip => "Skip current song",
        Action.Abort => "Exit to song browser and mark song broken",
        _ => "Exit to song browser"
    };

    public PopupViewModel CreateView(MenuTheme theme, double height, Func<int, ICommand>? choose) =>
        PopupViewModel.List(theme, height, Labels, index, Hint, .08, choose);
}
