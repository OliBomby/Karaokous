namespace Karaokous;

/// <summary>Category lists navigate identically at every depth. Only option pages edit values.</summary>
internal sealed class ConfigurationMenu(ConfigurationMenu.Section[] sections)
{
    internal record Section(string Title, string Hint, Option[]? Options = null, Action? Open = null,
        Section[]? Children = null, bool Lyrics = false);

    internal record Option(string Title, string Hint, Func<string> Value, Action<int> Step, Action Reset);

    readonly Stack<(Section Page, int Selected)> history = new();
    Section page = new("", "", Children: sections);

    public int Selected { get; private set; }
    public bool Editing => page.Options != null;
    public int PreviewRevision { get; private set; }
    public bool PreviewLyrics => Editing && history.Peek().Page.Lyrics;
    public int Count => page.Options?.Length ?? page.Children!.Length;
    public string Hint => page.Options?[Selected].Hint ?? page.Children![Selected].Hint;
    public string Title(int index) => page.Options?[index].Title ?? page.Children![index].Title;
    public string Value => page.Options![Selected].Value();

    public void Open()
    {
        history.Clear();
        page = new("", "", Children: sections);
        Selected = 0;
    }

    public bool Back()
    {
        if (!history.TryPop(out var previous))
            return false;

        (page, Selected) = previous;
        return true;
    }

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

    public void Select(int index) => Selected = Math.Clamp(index, 0, Count - 1);
    public void Move(int direction) => Select(Selected + direction);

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
