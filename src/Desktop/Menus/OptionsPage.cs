using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;

namespace Karaokous;

internal sealed class OptionsPage : ObservableObject
{
    public Bitmap? Artwork { get; }
    public Bitmap? Highlight { get; }
    public Bitmap? ShortBar { get; }
    public string Shortcut => "Ctrl + S to save, Ctrl + R to reset defaults";
    public double ShortWidth { get; }
    public Footer Hint { get; }
    public MenuRow[] Rows { get; }

    public Thickness Offset { get; }
    public double BarWidth { get; }
    public double BarHeight => 52 * Zoom;
    public double Step { get; }
    public double Zoom { get; }
    public int Target { get; }
    public bool Editing { get; }
    public string? Value { get; }
    public ICommand Previous { get; }
    public ICommand Next { get; }

    public double Opacity { get; set => SetProperty(ref field, value); }
    public Thickness Cursor { get; set => SetProperty(ref field, value); }
    public Thickness ValueOffset { get; set => SetProperty(ref field, value); }

    public OptionsPage(ConfigurationMenu menu, MenuActions actions, MenuTheme theme, double height)
    {
        Editing = menu.Editing;
        Artwork = Editing ? null : theme.Picture("intro_configure.svg");
        Highlight = theme.Picture("mainmenu_back_highlight.svg");
        ShortBar = theme.Picture("mainmenu_scomment_bg.svg");
        ShortWidth = theme.Label("mainmenu_short_comment", Shortcut).Advance + 89;
        Hint = new Footer(theme, menu.Hint);
        Value = Editing ? $"  {menu.Value}  >" : null;
        Previous = actions.Run(() => menu.HandleKey(Key.Left, false));
        Next = actions.Run(() => menu.HandleKey(Key.Right, false));

        // Fit five lines between the logo and help bar. The value occupies
        // the line directly below the current option.
        double top = Math.Max(170, height / 2 - .1 * Canvas.Width);
        Step = Math.Clamp((height - 143 - top) / 4, 1, .065 * Canvas.Width);
        Zoom = Math.Min(1, Step / 53);
        Offset = new Thickness(164, top - Step / 2, 0, 0);

        int capacity = Editing ? 4 : 5;
        int first = Math.Clamp(menu.Selected - 1, 0, Math.Max(0, menu.Count - capacity));
        Target = menu.Selected - first;
        var rows = new List<MenuRow>();
        double widest = 0;
        for (int i = first; i < Math.Min(first + capacity, menu.Count); i++)
        {
            int index = i;
            bool selected = i == menu.Selected;
            ICommand command = Editing && !selected
                ? actions.Run(() => menu.Select(index))
                : actions.Activate(() => menu.Select(index));
            var row = new MenuRow(menu.Title(i), selected, Step, command, Zoom, Editing && selected);
            rows.Add(row);
            widest = Math.Max(widest, theme.Label(row.Face, row.Title).Advance);
        }
        Rows = rows.ToArray();
        BarWidth = Math.Min(widest * Zoom, 1100) + 82;
    }
}

// Keep animation time independent of the rate of keyboard repeats.
internal sealed class OptionAnimation
{
    double? previous;
    double start;
    double cursor;
    bool editing;

    public void Reset() => previous = null;

    public void Tick(OptionsPage page, double now)
    {
        if (previous == null || editing != page.Editing)
        {
            start = previous ?? -1;
            editing = page.Editing;
            cursor = page.Target;
        }
        else
        {
            double travel = (now - previous.Value) * 10;
            cursor += Math.Clamp(page.Target - cursor, -travel, travel);
        }

        page.Opacity = Math.Clamp((now - start) * 3, 0, 1);
        page.Cursor = new Thickness(0, (cursor + .5) * page.Step - page.BarHeight / 2, 0, 0);
        page.ValueOffset = new Thickness(82, (cursor + 1) * page.Step, 0, 0);
        previous = now;
    }
}
