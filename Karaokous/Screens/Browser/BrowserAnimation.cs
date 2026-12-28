using Avalonia;
using Avalonia.Media;

namespace Karaokous;

/// <summary>
/// Keeps carousel motion continuous when a preview or queue change replaces the cover list.
/// </summary>
internal sealed class BrowserAnimation
{
    Song[]? songs;
    double entered;
    double moved;
    double from;
    int target;

    public void Reset() => songs = null;

    /// <summary>
    /// Places covers and reflections for the current animation time and reports whether motion
    /// continues.
    /// </summary>
    /// <param name="browser">Current selection, artwork and visible covers.</param>
    /// <param name="height">Viewport height in theme units.</param>
    /// <param name="now">Avalonia frame timestamp in seconds.</param>
    /// <param name="idle">Seconds since the last browser interaction.</param>
    public bool Tick(BrowserViewModel browser, double height, double now, double idle)
    {
        var picker = browser.Picker;

        if (songs == null)
            entered = now;

        idle = Math.Min(idle, now - entered);

        if (songs != picker.Visible)
        {
            // Search and sort can replace every cover at once.
            songs = picker.Visible;
            from = target = picker.Index;
        }
        else if (target != picker.Index)
        {
            from = Position(now);
            target = picker.Index;
            moved = now;

            if (Math.Abs(target - from) > 2)
                from = target;
        }

        double cursor = Position(now);
        double bpm = picker.Selected?.Bpm ?? 0;
        double period = bpm > 0 ? 120 / bpm : 2;
        double pulse = .28 * Math.Pow(Math.Sin(Math.PI * idle / period), 10);

        foreach (var cover in browser.Songs)
        {
            bool selected = picker.Focus == SongBrowser.Row.Songs && cover.Index == target;

            if (from != target)
                cover.Place(cursor, height, selected);

            cover.Pulse = selected ? pulse : 0;
        }

        if (cursor == target)
            from = target;

        foreach (var cover in browser.Requests)
            cover.Pulse = picker.Focus == SongBrowser.Row.Playlist ? pulse : 0;

        if (browser.Artwork != null)
            MoveBackground(browser.Artwork, now - entered);

        // A search with no results and a stationary list need no more frames.
        return browser.Artwork != null || from != target
            || picker.Focus == SongBrowser.Row.Songs && browser.Songs.Length > 0
            || picker.Focus == SongBrowser.Row.Playlist && browser.Requests.Length > 0;
    }

    /// <summary>
    /// Interpolates the carousel cursor from the previous position to the selected cover.
    /// </summary>
    double Position(double now)
    {
        const double seconds = .22;
        double progress = Math.Clamp((now - moved) / seconds, 0, 1);

        return from + (target - from) * progress * progress * (3 - 2 * progress);
    }

    /// <summary>Applies the idle pan to the browser's background brush.</summary>
    public static void MoveBackground(ImageBrush brush, double elapsed)
    {
        // Wide pictures breathe slowly. Small or square artwork scrolls
        // across the five repeating tiles used by the original browser.
        if (brush.TileMode == TileMode.Tile)
            brush.DestinationRect = new RelativeRect(-.01 * elapsed % .2, 0, .2, .2, RelativeUnit.Relative);
        else
        {
            double size = 1.15 + .15 * Math.Sin(elapsed);
            double edge = (1 - size) / 2;
            brush.DestinationRect = new RelativeRect(edge, edge, size, size, RelativeUnit.Relative);
        }
    }
}
