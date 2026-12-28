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

    /// <summary>
    /// Brighten the original colors for a short peak on each audible beat.
    /// The theme uses linear light, so doubling intensity means multiplying
    /// the displayed color by the square root of two at the peak.
    /// </summary>
    /// <param name="playback">Seconds into the selected recording, or null before playback.</param>
    /// <param name="idle">Seconds since the last interaction, used when the playback beat is unavailable.</param>
    /// <param name="bpm">Chart tempo in beats per minute.</param>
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

    /// <summary>Gently zooms a wide photo around its center.</summary>
    public static void ZoomBackground(ImageBrush brush, double elapsed)
    {
        double size = 1.15 + .15 * Math.Sin(elapsed);
        double edge = (1 - size) / 2;
        brush.DestinationRect = new RelativeRect(edge, edge, size, size, RelativeUnit.Relative);
    }
}
