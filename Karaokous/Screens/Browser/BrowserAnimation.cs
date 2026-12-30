using Avalonia;
using Avalonia.Media;

namespace Karaokous;

/// <summary>
/// Keeps carousel motion continuous when a preview or queue change replaces the cover list.
/// </summary>
internal sealed class BrowserAnimation
{
    const double TapSeconds = .22;
    readonly Queue<(double Start, double Duration, int Distance)> steps = [];
    double lastStep;
    double duration;
    Song[]? songs;
    double entered;
    double pulse;
    int target;

    internal double Cursor { get; private set; }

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

        int distance = picker.Slot - target;
        if (Jumped(picker))
        {
            // Only a new list or a deliberate jump (e.g. Page Down) skips the transition.
            songs = picker.Visible;
            steps.Clear();
        }
        else if (distance != 0)
        {
            // Blend about four repeats at a time. Smooth out frame timing variations
            // and leave steps already in flight on their original easing curves.
            // Ignore a stalled frame that outlasted the active steps.
            double interval = now - lastStep;
            if (steps.Count == 0)
                duration = TapSeconds;
            else if (interval < duration)
                duration = Math.Min(TapSeconds, .8 * duration + .2 * (4 * interval));

            steps.Enqueue((now, duration, distance));
            lastStep = now;
        }

        target = picker.Slot;
        bool moving = steps.Count > 0;
        Cursor = Position(now);
        pulse = PulseOpacity(now - entered);

        UpdateCovers(browser, moving);

        foreach (var cover in browser.Requests)
            cover.Pulse = picker.Focus == SongBrowser.Row.Playlist ? pulse : 0;

        if (browser.Artwork != null)
            ZoomBackground(browser.Artwork, now - entered);
        else if (browser.Tile != null)
            browser.TileTime = now - entered;

        // A search with no results and a stationary list need no more frames.
        return browser.Artwork != null || browser.Tile != null || steps.Count > 0
            || picker.Focus == SongBrowser.Row.Songs && browser.Songs.Length > 0
            || picker.Focus == SongBrowser.Row.Playlist && browser.Requests.Length > 0;
    }

    /// <summary>
    /// Keep each step's easing curve running when another begins. Subtracting the
    /// unfinished distances gives continuous motion and settles exactly on the target.
    /// </summary>
    double Position(double now)
    {
        while (steps.TryPeek(out var oldest) && now - oldest.Start >= oldest.Duration)
            steps.Dequeue();

        double position = target;
        foreach (var step in steps)
        {
            // A faster step can finish before an older one.
            double remaining = Math.Max(0, 1 - (now - step.Start) / step.Duration);
            position -= step.Distance * remaining * remaining * (3 - 2 * remaining);
        }

        return position;
    }

    bool Jumped(SongBrowser picker) => songs != picker.Visible || Math.Abs(picker.Slot - target) > 2;

    /// <summary>Newly bound artwork can arrive between animation frames.</summary>
    public void RefreshCovers(BrowserViewModel browser)
    {
        if (!Jumped(browser.Picker))
            UpdateCovers(browser, place: true);
    }

    void UpdateCovers(BrowserViewModel browser, bool place)
    {
        var picker = browser.Picker;
        foreach (var cover in browser.Songs)
        {
            bool selected = picker.Focus == SongBrowser.Row.Songs && cover.Index == picker.Index;
            if (place)
                cover.Place(Cursor, browser.CarouselSize, selected);

            cover.Pulse = selected ? pulse : 0;
        }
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
