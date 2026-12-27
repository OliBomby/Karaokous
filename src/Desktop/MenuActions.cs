using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace Karaokous;

// A pointer can go down before a timeout and come up on a different menu.
// Retiring the page also retires every command it handed to a button.
internal sealed class MenuActions(Desktop desktop)
{
    bool active = true;

    public void Retire() => active = false;

    public ICommand Run(Action action) => new RelayCommand(() =>
    {
        if (active) desktop.Interact(action);
    });

    public Func<int, ICommand> Choose(Action<int> choose) => index => Run(() => choose(index));
}
