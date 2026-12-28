using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace Karaokous;

// A pointer can go down before a timeout and come up on a different menu.
// Each refresh retires the previous commands, even on the same screen.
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
