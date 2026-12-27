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
        ChangePage();
    }

    public bool Back()
    {
        if (option == null) return false;
        option = null;
        ChangePage();
        return true;
    }

    public void HandleKey(SDL_Keycode key, bool ctrl)
    {
        if (option is int index)
        {
            var item = Current.Options[index];
            switch (key)
            {
                case SDLK_UP: option = Math.Max(0, index - 1); break;
                case SDLK_DOWN: option = Math.Min(Current.Options.Length - 1, index + 1); break;
                case SDLK_LEFT: item.Step(-1); break;
                case SDLK_RIGHT or SDLK_RETURN: item.Step(1); break;
                case SDLK_r when ctrl: item.Reset(); break;
            }
            return;
        }

        switch (key)
        {
            case SDLK_LEFT or SDLK_UP: section = Math.Max(0, section - 1); break;
            case SDLK_RIGHT or SDLK_DOWN: section = Math.Min(sections.Length - 1, section + 1); break;
            case SDLK_RETURN when Current.Open != null: Current.Open(); break;
            case SDLK_RETURN:
                option = 0;
                ChangePage();
                break;
        }
    }

    double? lastFrame;
    double pageStart = -1;
    double cursor;

    void ChangePage()
    {
        pageStart = lastFrame ?? -1;
        lastFrame = null;
    }

    public void Draw(Canvas canvas, double now)
    {
        canvas.DrawMenuBackground((long)SDL_GetTicks64());
        if (option == null) canvas.Background(canvas.Image("intro_configure.svg"));

        // The original menu has five lines. An open option uses one for its value.
        int selected = option ?? section;
        int capacity = option == null ? 5 : 4;
        int count = option == null ? sections.Length : Current.Options.Length;
        int first = Math.Clamp(selected - 1, 0, Math.Max(0, count - capacity));
        int end = Math.Min(first + capacity, count);

        double top = Math.Max(170, canvas.Height / 2 - 136.6);
        double spacing = Math.Clamp((canvas.Height - 143 - top) / 4, 1, 88.79);
        double scale = Math.Min(1, spacing / 53);
        double opacity = Math.Clamp((now - pageStart) * 3, 0, 1);
        MoveCursor(selected - first, now);

        string Title(int i) => option == null ? sections[i].Title : Current.Options[i].Title;
        string Style(int i) => i == selected ? "mainmenu_option_selected" : "mainmenu_option";

        // Only visible titles determine the width of the selection bar.
        double width = 0;
        for (int i = first; i < end; i++)
            width = Math.Max(width, Measure(canvas, Style(i), Title(i)) * scale);

        double y = top + cursor * spacing;
        canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 164, y - 26 * scale,
            Math.Min(width, 1100) + 82, 52 * scale, opacity);

        for (int i = first; i < end; i++)
        {
            int row = i - first;
            if (option != null && i > selected) row++;
            canvas.Text.Label(Style(i), Title(i), 205, top + row * spacing, 1100, scale, opacity);
        }

        string hint = Current.Hint;
        if (option != null)
        {
            var item = Current.Options[selected];
            canvas.Text.Label("mainmenu_option_selected", $"<  {item.Value()}  >", 246, y + spacing, 1080, scale, opacity);
            hint = item.Hint;
        }

        DrawHelp(canvas, hint);
    }

    void MoveCursor(int row, double now)
    {
        // Start on the right line when opening a page. Slide between lines at
        // ten rows per second, even when the visible titles scroll underneath.
        if (lastFrame is double previous)
        {
            double travel = (now - previous) * 10;
            cursor += Math.Clamp(row - cursor, -travel, travel);
        }
        else cursor = row;

        lastFrame = now;
    }

    static void DrawHelp(Canvas canvas, string hint)
    {
        const string help = "Ctrl + S to save, Ctrl + R to reset defaults";
        double helpWidth = Measure(canvas, "mainmenu_short_comment", help);
        canvas.Draw(canvas.Image("mainmenu_scomment_bg.svg"), -55, canvas.Height - 108, helpWidth + 89, 34);
        canvas.Text.Label("mainmenu_short_comment", help, 27, canvas.Height - 91.5);
        MenuList.DrawFooter(canvas, hint);
    }

    static double Measure(Canvas canvas, string style, string text) =>
        canvas.Text.Raster(text, canvas.Text.StyleFor(style), lyric: false).Advance;
}
