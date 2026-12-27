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

    public void HandleKey(Key key, bool ctrl)
    {
        if (option is int index)
        {
            var item = Current.Options[index];
            switch (key)
            {
                case Key.Up: option = Math.Max(0, index - 1); break;
                case Key.Down: option = Math.Min(Current.Options.Length - 1, index + 1); break;
                case Key.Left: item.Step(-1); break;
                case Key.Right or Key.Enter: item.Step(1); break;
                case Key.R when ctrl: item.Reset(); break;
            }
            return;
        }

        switch (key)
        {
            case Key.Left or Key.Up: section = Math.Max(0, section - 1); break;
            case Key.Right or Key.Down: section = Math.Min(sections.Length - 1, section + 1); break;
            case Key.Enter when Current.Open != null: Current.Open(); break;
            case Key.Enter:
                option = 0;
                break;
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
