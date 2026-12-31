using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace Karaokous;

/// <summary>
/// Binds commands to one presentation of a menu so stale pointer releases cannot act on its
/// successor.
/// </summary>
internal sealed class MenuActions(Desktop desktop)
{
    bool active = true;

    /// <summary>Disables all commands handed out during this presentation.</summary>
    public void Retire() => active = false;

    /// <summary>Wraps a menu action in the same interaction handling used by the keyboard.</summary>
    public ICommand Run(Action action) => new RelayCommand(() => Invoke(action));

    /// <summary>Guards pointer actions that depend on the exact position of the press.</summary>
    public void Invoke(Action action)
    {
        if (active)
            desktop.Interact(action);
    }

    /// <summary>Creates commands that carry a row index from the current menu.</summary>
    /// <param name="choose">Handler for the selected row of the current menu.</param>
    public Func<int, ICommand> Choose(Action<int> choose) => index => Run(() => choose(index));
}
