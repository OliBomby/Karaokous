using Avalonia.Threading;
using static Karaokous.Canvas;

namespace Karaokous;

// Previews and jukebox tracks share one player. Neither takes a turn in
// the playlist. The desktop host disposes this player before the window.
internal sealed class BrowserPlayback(SongBrowser browser, Settings settings, Display display, Notifications notifications) : IDisposable
{
    const double RefreshDelay = .35;
    const double SelectionDelay = .30;
    const double JukeboxTitleSeconds = 4;

    IDisposable? preview;
    IDisposable? title;
    bool open;
    Stage? player;

    public event Action? PlayerChanged;

    public bool Jukebox { get; private set; }

    public void OpenBrowser()
    {
        Stop();
        open = true;
        Jukebox = false;
        SchedulePreview();
    }

    // Wait for scrolling to settle. Never start a preview for a hidden browser.
    public void SchedulePreview(double delay = RefreshDelay)
    {
        preview?.Dispose();
        if (open && !Jukebox && settings.Preview)
            preview = DispatcherTimer.RunOnce(PlaySelection, TimeSpan.FromSeconds(delay));
    }

    public void Select(int index)
    {
        browser.Select(index);
        if (Jukebox) PlaySelection();
        else SchedulePreview(SelectionDelay);
    }

    public void StartJukebox()
    {
        preview?.Dispose();
        Jukebox = true;
        PlaySelection();
    }

    void OnEnded()
    {
        if (player?.Audio.Error is string error)
        {
            notifications.Report(new IOException(error));
            Jukebox = false;
            StopPlayer();
        }
        else if (Jukebox && browser.Count > 0) Select((browser.Index + 1) % browser.Count);
        else StopPlayer();
    }

    void PlaySelection()
    {
        StopPlayer();
        if (browser.Selected is not Song song)
        {
            Jukebox = false;
            return;
        }

        try
        {
            double start = 0;
            if (!Jukebox)
                start = song.Preview > 0 ? song.Preview : Math.Min(30, MediaInfo.DurationOf(song) / 3);

            player = new Stage(display.Canvas, settings, song, null, [], start);
            player.Audio.Ended += OnEnded;
        }
        catch (Exception error)
        {
            notifications.Report(error);
            Jukebox = false;
        }
        PlayerChanged?.Invoke();
    }

    public void TogglePause()
    {
        if (player != null) player.Audio.Pause(!player.Audio.Paused);
    }

    public void Jump(int direction) => player?.Jump(direction);

    public bool ShowVideo => Jukebox || player is { HasVideo: true } && player.Song == browser.Selected;

    // Expire the caption even when the paused stage holds a still image.
    public void ShowTitle()
    {
        if (!Jukebox) return;
        title?.Dispose();
        title = DispatcherTimer.RunOnce(() =>
        {
            title = null;
            PlayerChanged?.Invoke();
        }, TimeSpan.FromSeconds(JukeboxTitleSeconds));
    }

    public StageScene? CreateScene()
    {
        if (!ShowVideo || player is not { } current) return null;

        var canvas = display.Canvas;
        bool paused = Jukebox && current.Audio.Paused;
        string? caption = Jukebox && title != null ? browser.Selected?.Caption : null;
        return canvas.CreateScene(() =>
        {
            current.Draw();
            if (paused)
                canvas.Text.Label("songs_song", "Paused", Width / 2, canvas.Height / 2, center: true);
            if (caption != null)
                canvas.Text.Label("songs_song", caption, 42, canvas.Height - 75);
        });
    }

    // A track can finish while the next selection is still waiting for its
    // preview delay. Stopping the old player must leave that timer intact.
    void StopPlayer()
    {
        if (player == null) return;
        player.Dispose();
        player = null;
        PlayerChanged?.Invoke();
    }

    public void Stop()
    {
        open = false;
        title?.Dispose();
        title = null;
        preview?.Dispose();
        preview = null;
        StopPlayer();
    }

    public void Dispose() => Stop();
}
