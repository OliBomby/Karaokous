namespace Karaokous;

/// <summary>Category lists navigate identically at every depth. Only option pages edit values.</summary>
/// <param name="sections">Top-level settings categories.</param>
internal sealed class ConfigurationMenu(ConfigurationMenu.Section[] sections)
{
    /// <summary>A settings category, editable page or action that opens a separate screen.</summary>
    /// <param name="Title">Category label.</param>
    /// <param name="Hint">Help text shown when selected.</param>
    /// <param name="Options">Editable rows for a leaf page.</param>
    /// <param name="Open">Optional action to run in place of navigation.</param>
    /// <param name="Children">Nested categories when this is a parent page.</param>
    /// <param name="Lyrics">Whether child option pages show the lyric sample.</param>
    internal record Section(string Title, string Hint, Option[]? Options = null, Action? Open = null,
        Section[]? Children = null, bool Lyrics = false);

    /// <summary>An editable row backed by the current settings.</summary>
    /// <param name="Title">Name shown in the menu.</param>
    /// <param name="Hint">Help text shown while the row is selected.</param>
    /// <param name="Value">Reads and formats the current setting for display.</param>
    /// <param name="Step">Adjusts the setting in the requested direction, negative for left and positive for right.</param>
    /// <param name="Reset">Restores the default value.</param>
    internal record Option(string Title, string Hint, Func<string> Value, Action<int> Step, Action Reset);

    readonly Stack<(Section Page, int Selected)> history = new();
    Section page = new("", "", Children: sections);

    /// <summary>Zero-based selection within the current page.</summary>
    public int Selected { get; private set; }

    /// <summary>Whether the current page contains values that can be adjusted.</summary>
    public bool Editing => page.Options != null;

    /// <summary>Counter advanced after changing or resetting a lyric option.</summary>
    public int PreviewRevision { get; private set; }

    /// <summary>Whether the current option page should show the stage sample.</summary>
    public bool PreviewLyrics => Editing && history.Peek().Page.Lyrics;

    /// <summary>Number of rows in the current page.</summary>
    public int Count => page.Options?.Length ?? page.Children!.Length;

    /// <summary>Help text for the selected row.</summary>
    public string Hint => page.Options?[Selected].Hint ?? page.Children![Selected].Hint;

    /// <summary>Looks up an option or child category on the current page.</summary>
    /// <param name="index">Zero-based row index on the current page.</param>
    /// <returns>Text displayed for the row.</returns>
    public string Title(int index) => page.Options?[index].Title ?? page.Children![index].Title;

    /// <summary>Formatted value of the selected editable option.</summary>
    public string Value => page.Options![Selected].Value();

    /// <summary>Clears navigation history and selects the first top-level category.</summary>
    public void Open()
    {
        history.Clear();
        page = new("", "", Children: sections);
        Selected = 0;
    }

    /// <summary>Restores the parent page and its previous selection.</summary>
    /// <returns>False at the root, true after returning to a parent.</returns>
    public bool Back()
    {
        if (!history.TryPop(out var previous))
            return false;

        (page, Selected) = previous;
        return true;
    }

    /// <summary>Enters a category, invokes its action or advances an editable option.</summary>
    /// <param name="index">Zero-based row index on the current page.</param>
    public void Activate(int index)
    {
        Select(index);
        if (Editing)
        {
            Step(1);
            return;
        }

        var next = page.Children![index];
        if (next.Open != null)
        {
            next.Open();
            return;
        }

        history.Push((page, Selected));
        page = next;
        Selected = 0;
    }

    /// <summary>Adjusts the active value or moves through a list of categories.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    public void Step(int direction)
    {
        if (page.Options is { } options)
        {
            options[Selected].Step(direction);
            if (PreviewLyrics)
                PreviewRevision++;
        }
        else
            Move(direction);
    }

    /// <summary>Clamps the requested selection to the current page.</summary>
    /// <param name="index">Zero-based row index on the current page.</param>
    public void Select(int index) => Selected = Math.Clamp(index, 0, Count - 1);

    /// <summary>Moves the selection without wrapping at the page edges.</summary>
    /// <param name="direction">Signed movement, negative for the previous item and positive for the next.</param>
    public void Move(int direction) => Select(Selected + direction);

    /// <summary>Routes navigation, adjustment and reset shortcuts to the current page.</summary>
    /// <param name="key">Key pressed on the active screen.</param>
    /// <param name="ctrl">Whether Control is held.</param>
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
                page.Options![Selected].Reset();
                if (PreviewLyrics)
                    PreviewRevision++;
                break;
        }
    }
}
