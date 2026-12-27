using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed record QueueRow(string Title, string? Time, string Face, double Step, double TextHeight,
    Thickness Lift, ICommand? Command);

internal sealed class QueuePage
{
    const int VisibleRows = 7;

    public Bitmap? Background { get; }
    public Thickness Offset { get; }
    public List<QueueRow> Rows { get; } = [];
    public Cover[] Covers { get; }
    public bool Full { get; }

    public QueuePage(PlaylistMenu menu, MenuActions actions, MenuTheme theme, double height)
    {
        Background = theme.Picture(menu.Background);
        var rows = menu.Rows();
        int count = rows.Length + 1;
        Full = count >= VisibleRows;
        int first = Math.Clamp(menu.Index - 1, 0, Math.Max(0, count - VisibleRows));

        // Fit seven rows between the logo and the strip of album covers.
        const double spacing = .05 * Width;
        double top = Math.Max(158, height / 2 - 3 * spacing);
        double step = Math.Clamp((height - top - .12 * Width) / (VisibleRows - 1), 1, spacing);
        double textHeight = Math.Min(.029 * Width, step * .8);
        Offset = new Thickness(.06 * Width, top - step / 2, .06 * Width, 0);

        if (rows.Length == 0)
            Rows.Add(new QueueRow("No songs queued", null, "mainmenu_option", step, textHeight, default, null));

        for (int i = first; i < Math.Min(count, first + VisibleRows); i++)
        {
            bool active = i == menu.Index;
            var row = rows.ElementAtOrDefault(i);
            var entry = row?.Entry;
            string singer = entry?.Name == null ? "" : $"[{entry.Name}] ";
            string title = entry == null ? "View more options" : $"#{i + 1}: {singer}{entry.Song.Caption}";
            string face = active ? "mainmenu_option_selected" : "mainmenu_option";
            double lift = active ? .02 * (i - first) * step : 0;
            Rows.Add(new QueueRow(title, row == null ? null : StartTime(row), face, step, textHeight,
                new Thickness(0, -lift, 0, lift), actions.Run(() => menu.OpenActions(entry?.Id))));
        }

        Covers = Cover.Requests(theme, height, rows, stacked: false,
            entry => actions.Run(() => menu.OpenActions(entry.Id)));
    }

    internal static string StartTime(Upcoming row)
    {
        int seconds = (int)row.StartsIn;
        string estimate = row.Confirmed ? "" : "~";
        string hours = seconds >= 3600 ? $"{seconds / 3600}:" : "";
        return $"{estimate}{hours}{seconds / 60 % 60:00}:{seconds % 60:00}";
    }
}
