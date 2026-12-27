using System.Drawing;
using static Karaokous.Canvas;

namespace Karaokous;

internal static class PlaylistView
{
    public const int VisibleRows = 7;
    public const int VisibleCovers = 9;

    public static void Draw(Canvas canvas, string? background, Upcoming[] rows, int selected)
    {
        canvas.Background(canvas.Image(background));

        // The extra row is a real menu entry. Scroll with one song above
        // the cursor until the last page is fully visible.
        int count = rows.Length + 1;
        int first = Math.Clamp(selected - 1, 0, Math.Max(0, count - VisibleRows));
        int end = Math.Min(count, first + VisibleRows);
        double top = Math.Max(158, canvas.Height / 2 - .15 * Width);
        double spacing = Math.Clamp((canvas.Height - top - .12 * Width) / (VisibleRows - 1), 1, .05 * Width);
        double height = Math.Min(.029 * Width, spacing * .8);

        if (rows.Length == 0)
        {
            Label(canvas, "No songs queued", top, height, selected: false);
            top += spacing;
        }

        for (int i = first; i < end; i++)
        {
            bool active = i == selected;
            double y = top + (i - first) * spacing * (active ? .98 : 1);
            if (i == rows.Length)
            {
                Label(canvas, "View more options", y, height, active);
                continue;
            }

            var row = rows[i];
            var request = row.Entry;
            string singer = request.Name == null ? "" : $"[{request.Name}] ";
            Label(canvas, $"#{i + 1}: {singer}{request.Song.Caption}", y, height, active);
            Label(canvas, StartTime(row), y, height, active, time: true);
        }

        DrawCovers(canvas, rows, stacked: false);
    }

    internal static string StartTime(Upcoming row)
    {
        int seconds = (int)row.StartsIn;
        string estimate = row.Confirmed ? "" : "~";
        string hours = seconds >= 3600 ? $"{seconds / 3600}:" : "";
        return $"{estimate}{hours}{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    static void Label(Canvas canvas, string value, double y, double height, bool selected, bool time = false)
    {
        var text = canvas.Text;
        var style = text.StyleFor(selected ? "mainmenu_option_selected" : "mainmenu_option");
        // Performous blends in linear light. SDL blends in display space,
        // which otherwise makes the translucent, unselected rows too faint.
        if (style.Fill.A is > 0 and < 255)
        {
            double alpha = style.Fill.A / 255d;
            int opacity = (int)Math.Round(255 * Math.Sqrt(alpha));
            style = style with { Fill = Color.FromArgb(opacity, style.Fill) };
        }

        var glyph = text.Raster(value, style, false);
        double width = (time ? .18 : .675) * Width;
        double scale = Math.Min(width / glyph.Advance, height / glyph.Height);
        double half = glyph.Advance * scale / 2;
        double x = time ? .94 * Width - half : .06 * Width + half;
        text.Draw(glyph, x, y, scale);
    }

    // The full playlist lays covers out across the bottom. The song browser
    // shows the same requests in a small stack, front song drawn last.
    public static void DrawCovers(Canvas canvas, Upcoming[] rows, bool stacked)
    {
        for (int i = Math.Min(VisibleCovers, rows.Length) - 1; i >= 0; i--)
        {
            var song = rows[i].Entry.Song;
            var cover = canvas.Image(song.Cover ?? song.Background ?? "no_cover.svg");
            if (cover == null) continue;

            double scale = 1;
            double center = (.1 + .1 * i) * Width;
            double bottom = canvas.Height - .015 * Width;
            if (stacked)
            {
                double position = i / (double)Math.Max(5, rows.Length);
                scale = 1.5 / (1.2 + .2 * position);
                center = Width * (.5 + (-.35 + .06 * position) * scale);
                double baseline = canvas.Height / 2 + (canvas.Height / 2 - .06 * Width) * scale;
                bottom = Math.Min(canvas.Height - 5, baseline);
            }

            double w = .08 * Width * scale * Math.Min(1, cover.Aspect);
            double h = w / cover.Aspect;
            canvas.Draw(cover, center - w / 2, bottom - h, w, h);
        }
    }
}
