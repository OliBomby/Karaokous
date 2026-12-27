namespace Karaokous;

// Configuration, folders, playlist and vocal parts share this scrolling panel.
internal static class MenuList
{
    public static void Draw(Canvas canvas, string title, string[] items, int selection, string footer)
    {
        canvas.DrawMenuBackground((long)SDL_GetTicks64());
        canvas.Box(92, 161, 1182, canvas.Height - 246, 165);
        canvas.Text.Label("mainmenu_option_selected", title, 137, 200, 1050);

        // Reserve room for the title and footer. Center the selection until
        // either end of the list reaches the edge of the panel.
        const int rowHeight = 53;
        const int firstRowY = 265;
        int capacity = Math.Max(1, (int)((canvas.Height - 326) / rowHeight));
        int lastPage = Math.Max(0, items.Length - capacity);
        int start = Math.Clamp(selection - capacity / 2, 0, lastPage);
        int end = Math.Min(items.Length, start + capacity);

        for (int i = start; i < end; i++)
        {
            double y = firstRowY + (i - start) * rowHeight;
            if (i == selection)
                canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 112, y - 26, 1100, 52);

            double opacity = i == selection ? 1 : .68;
            canvas.Text.Label("mainmenu_option_selected", items[i], 139, y, 1080, .8, opacity);
        }

        DrawFooter(canvas, footer);
    }

    public static void DrawFooter(Canvas canvas, string message)
    {
        canvas.Draw(canvas.Image("mainmenu_comment_bg.svg"), 0, canvas.Height - 62, Canvas.Width, 48);
        canvas.Text.Label("mainmenu_comment", message, 27, canvas.Height - 38);
    }
}
