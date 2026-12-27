namespace Karaokous;

internal sealed class ConfigurationMenu(ConfigurationMenu.Section[] sections)
{
    internal record Section(string Title, string Hint, Option[] Options, Action? Open = null);
    internal record Option(string Title, string Hint, Func<string> Value, Action<int> Step, Action Reset);

    int section;
    int? option;
    Section Current => sections[section];

    public void Open()
    {
        section = 0;
        option = null;
    }

    public bool Back()
    {
        if (option == null) return false;
        option = null;
        return true;
    }

    public void Activate(int index)
    {
        Select(index);
        if (Editing) Step(1);
        else if (Current.Open != null) Current.Open();
        else option = 0;
    }

    public void Step(int direction)
    {
        if (Editing) Current.Options[Selected].Step(direction);
        else Move(direction);
    }

    public void Move(int direction) => Select(Math.Clamp(Selected + direction, 0, Count - 1));

    public void HandleKey(Key key, bool ctrl)
    {
        switch (key)
        {
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Left: Step(-1); break;
            case Key.Right: Step(1); break;
            case Key.Enter: Activate(Selected); break;
            case Key.R when ctrl && Editing: Current.Options[Selected].Reset(); break;
        }
    }

    public int Selected => option ?? section;
    public bool Editing => option != null;
    public int Count => Editing ? Current.Options.Length : sections.Length;
    public string Hint => Editing ? Current.Options[Selected].Hint : Current.Hint;
    public string Title(int index) => Editing ? Current.Options[index].Title : sections[index].Title;
    public string Value => Current.Options[Selected].Value();

    public void Select(int index)
    {
        if (Editing) option = index;
        else section = index;
    }
}
