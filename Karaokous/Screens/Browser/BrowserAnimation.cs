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
        double pulse = BeatOpacity(browser.PreviewTime, idle, bpm);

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
            MoveBackground(browser.Artwork, now - entered, height);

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

    /// <summary>
    /// Brighten the original colors for a short peak on each audible beat.
    /// The theme uses linear light, so doubling intensity means multiplying
    /// the displayed color by the square root of two at the peak.
    /// </summary>
    internal static double BeatOpacity(double? playback, double idle, double bpm)
    {
        // Without playback, the original browser pulses every other chart
        // beat. Songs without tempo metadata use a two-second idle cycle.
        double beatsPerSecond = double.IsFinite(bpm) && bpm > 0 ? bpm / 60 : 0;
        double phase = playback.HasValue && beatsPerSecond > 0
            ? playback.Value * beatsPerSecond
            : .5 + idle * (beatsPerSecond > 0 ? beatsPerSecond : 1) / 2;

        double brightness = 1 + Math.Pow(Math.Cos(Math.PI * phase), 10);
        return Math.Sqrt(brightness) - 1;
    }

    /// <summary>Applies the idle pan to the browser's background brush.</summary>
    public static void MoveBackground(ImageBrush brush, double elapsed, double height)
    {
        if (brush.TileMode == TileMode.Tile && brush.Source is IImage artwork)
        {
            // Performous repeats the image five times across a width-sized,
            // vertically centered surface. The viewport clips the top and bottom.
            double width = Math.Round(Canvas.Width / 5d);
            var image = artwork.Size;
            double tileHeight = Math.Max(1, Math.Round(width * image.Height / image.Width));

            // Avalonia samples the repeated brush from this offset. Advancing
            // the sample origin moves the visible artwork to the left.
            double x = elapsed % 20 / 20 * width;
            double y = (tileHeight - height) / 2;

            brush.DestinationRect = new RelativeRect(x, y, width, tileHeight, RelativeUnit.Absolute);
        }
        else
        {
            double size = 1.15 + .15 * Math.Sin(elapsed);
            double edge = (1 - size) / 2;
            brush.DestinationRect = new RelativeRect(edge, edge, size, size, RelativeUnit.Relative);
        }
    }
}
