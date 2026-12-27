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

        // Fit the list between the logo and the strip of album covers.
        const double logoClearance = 158;
        const double coverClearance = .12 * Width;
        const double rowSpacing = .05 * Width;
        const double labelHeight = .029 * Width;
        double top = Math.Max(logoClearance, canvas.Height / 2 - 3 * rowSpacing);
        double available = canvas.Height - top - coverClearance;
        double spacing = Math.Clamp(available / (VisibleRows - 1), 1, rowSpacing);
        double height = Math.Min(labelHeight, spacing * .8);

        if (rows.Length == 0)
        {
            Label(canvas, "No songs queued", top, height, selected: false);
            top += spacing;
        }

        for (int i = first; i < end; i++)
        {
            bool active = i == selected;
            // The original theme draws the active row slightly higher.
            double rowOffset = (i - first) * spacing;
            double y = top + (active ? rowOffset * .98 : rowOffset);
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
        var glyph = text.Raster(value, style, false);

        // Align the titles and times to opposite edges of the same column.
        const double margin = .06 * Width;
        const double titleWidth = .675 * Width;
        const double timeWidth = .18 * Width;
        double width = time ? timeWidth : titleWidth;
        double scale = Math.Min(width / glyph.Advance, height / glyph.Height);
        double half = glyph.Advance * scale / 2;
        double x = time ? Width - margin - half : margin + half;
        text.Draw(glyph, x, y, scale);
    }

    // The full playlist lays covers out across the bottom. The song browser
    // shows the same requests in a small stack, front song drawn last.
    public static void DrawCovers(Canvas canvas, Upcoming[] rows, bool stacked)
    {
        const double coverSize = .08 * Width;
        const double slot = .1;
        const double bottomMargin = .015 * Width;
        for (int i = Math.Min(VisibleCovers, rows.Length) - 1; i >= 0; i--)
        {
            var song = rows[i].Entry.Song;
            var cover = canvas.Image(song.Cover ?? song.Background ?? "no_cover.svg");
            if (cover == null) continue;

            double scale = 1;
            double center = (slot + slot * i) * Width;
            double bottom = canvas.Height - bottomMargin;
            if (stacked)
            {
                // Project the stack from the same camera as the carousel.
                // Keep short queues compact by using at least five slots.
                const double frontDistance = 1.2;
                const double stackDepth = .2;
                const double leftOffset = -.35;
                const double stackWidth = .06;
                double position = i / (double)Math.Max(5, rows.Length);
                scale = CoverCarousel.CameraDistance / (frontDistance + stackDepth * position);
                center = Width * (.5 + (leftOffset + stackWidth * position) * scale);
                double baseline = canvas.Height / 2 + (canvas.Height / 2 - .06 * Width) * scale;
                bottom = Math.Min(canvas.Height - 5, baseline);
            }

            double w = coverSize * scale * Math.Min(1, cover.Aspect);
            double h = w / cover.Aspect;
            canvas.Draw(cover, center - w / 2, bottom - h, w, h);
        }
    }
}
