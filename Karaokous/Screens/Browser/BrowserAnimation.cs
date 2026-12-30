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
    /// <param name="now">Avalonia frame timestamp in seconds.</param>
    public bool Tick(BrowserViewModel browser, double now)
    {
        var picker = browser.Picker;

        if (songs == null)
            entered = now;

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
        double pulse = PulseOpacity(now - entered);

        foreach (var cover in browser.Songs)
        {
            bool selected = picker.Focus == SongBrowser.Row.Songs && cover.Index == target;

            if (from != target)
                cover.Place(cursor, browser.CarouselSize, selected);

            cover.Pulse = selected ? pulse : 0;
        }

        if (cursor == target)
            from = target;

        foreach (var cover in browser.Requests)
            cover.Pulse = picker.Focus == SongBrowser.Row.Playlist ? pulse : 0;

        if (browser.Artwork != null)
            ZoomBackground(browser.Artwork, now - entered);
        else if (browser.Tile != null)
            browser.TileTime = now - entered;

        // A search with no results and a stationary list need no more frames.
        return browser.Artwork != null || browser.Tile != null || from != target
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

    /// <summary>Pulse at 1.5 Hz on the animation clock, including while previews are paused.</summary>
    internal static double PulseOpacity(double elapsed)
    {
        const double frequency = 1.5;
        double brightness = 1 + Math.Pow(Math.Sin(Math.PI * frequency * elapsed), 10);

        // Convert linear light to the displayed color multiplier.
        return Math.Sqrt(brightness) - 1;
    }

    /// <summary>Gently zooms a wide photo around its center.</summary>
    public static void ZoomBackground(ImageBrush brush, double elapsed)
    {
        double size = 1.15 + .15 * Math.Sin(elapsed);
        double edge = (1 - size) / 2;
        brush.DestinationRect = new RelativeRect(edge, edge, size, size, RelativeUnit.Relative);
    }
}
