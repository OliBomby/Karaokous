using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace Karaokous;

/// <summary>
/// Binds commands to one presentation of a menu so stale pointer releases cannot act on its
/// successor.
/// </summary>
/// <param name="desktop">Desktop receiving interactions for this presentation.</param>
internal sealed class MenuActions(Desktop desktop)
{
    bool active = true;

    /// <summary>Disables all commands handed out during this presentation.</summary>
    public void Retire() => active = false;

    /// <summary>Wraps a menu action in the same interaction handling used by the keyboard.</summary>
    /// <param name="action">Action for the currently displayed item.</param>
    /// <returns>Command that stops acting when this menu is retired.</returns>
    public ICommand Run(Action action) => new RelayCommand(() => Invoke(action));

    /// <summary>Guards pointer actions that depend on the exact position of the press.</summary>
    /// <param name="action">Pointer action to run only while this presentation is active.</param>
    public void Invoke(Action action)
    {
        if (active)
            desktop.Interact(action);
    }

    /// <summary>Creates commands that carry a row index from the current menu.</summary>
    /// <param name="choose">Handler for the selected row of the current menu.</param>
    public Func<int, ICommand> Choose(Action<int> choose) => index => Run(() => choose(index));
}
