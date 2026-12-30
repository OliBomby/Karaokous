namespace Karaokous;

/// <summary>
/// Tracks the selected category, optional group and setting in the Configure menu.
/// </summary>
internal sealed class ConfigurationMenu(ConfigurationMenu.Section[] sections)
{
    /// <summary>A settings category containing adjustable values or a dedicated screen.</summary>
    internal record Section(string Title, string Hint, Option[] Options, Action? Open = null);

    /// <summary>A labeled setting with functions to read, change and restore its value.</summary>
    internal record Option(string Title, string Hint, Func<string> Value, Action<int> Step, Action Reset,
        Option[]? Children = null, Action? Activate = null);

    int section;
    int? option;
    int? parent;
    Option[] Options => parent is int index ? Current.Options[index].Children! : Current.Options;
    public bool PreviewLyrics => Editing && Current.Title == "Lyrics";

    Section Current => sections[section];

    /// <summary>Resets the menu to the category list.</summary>
    public void Open()
    {
        section = 0;
        parent = null;
        option = null;
    }

    /// <summary>Leaves the current category and reports whether the key was consumed.</summary>
    public bool Back()
    {
        if (option == null)
            return false;

        option = parent;
        parent = null;

        return true;
    }

    /// <summary>Enters a category, opens a dedicated screen or activates its selected option.</summary>
    public void Activate(int index)
    {
        Select(index);

        if (Editing && Options[index].Activate is Action action)
            action();
        else if (Editing)
            Step(1);
        else if (Current.Open != null)
            Current.Open();
        else
            option = 0;
    }

    /// <summary>Adjusts the current setting in the requested direction.</summary>
    public void Step(int direction)
    {
        if (Editing && Options[Selected].Children != null)
        {
            parent = Selected;
            option = 0;
        }
        else if (Editing)
            Options[Selected].Step(direction);
        else
            Move(direction);
    }

    public void Move(int direction) => Select(Math.Clamp(Selected + direction, 0, Count - 1));

    /// <summary>Handles category navigation, value changes and restoring defaults.</summary>
    public void HandleKey(Key key, bool ctrl)
    {
        switch (key)
        {
            case Key.Up:
                Move(-1);
                break;

            case Key.Down:
                Move(1);
                break;

            case Key.Left:
                Step(-1);
                break;

            case Key.Right:
                Step(1);
                break;

            case Key.Enter:
                Activate(Selected);
                break;

            case Key.R when ctrl && Editing:
                Options[Selected].Reset();
                break;
        }
    }

    /// <summary>Index within the visible list, either categories or the options of one category.</summary>
    public int Selected => option ?? section;
    public bool Editing => option != null;
    public int Count => Editing ? Options.Length : sections.Length;
    public string Hint => Editing ? Options[Selected].Hint : Current.Hint;

    public string Title(int index) => Editing ? Options[index].Title : sections[index].Title;
    public string Value => Options[Selected].Value();

    /// <summary>Changes the cursor within the currently visible list.</summary>
    public void Select(int index)
    {
        if (Editing)
            option = index;
        else
            section = index;
    }
}
