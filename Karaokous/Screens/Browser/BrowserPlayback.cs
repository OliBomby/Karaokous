using Avalonia.Threading;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Owns the delayed song preview and full-track jukebox while the browser is visible.
/// </summary>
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

    /// <summary>Resets the browser playback state and schedules the current selection.</summary>
    public void OpenBrowser()
    {
        Stop();
        open = true;
        Jukebox = false;
        SchedulePreview();
    }

    /// <summary>Restarts the delay so a rapid scroll opens only the last selected preview.</summary>
    /// <param name="delay">Seconds to wait for further selection changes before opening a decoder.</param>
    public void SchedulePreview(double delay = RefreshDelay)
    {
        preview?.Dispose();

        if (open && !Jukebox && settings.Preview)
            preview = DispatcherTimer.RunOnce(PlaySelection, TimeSpan.FromSeconds(delay));
    }

    /// <summary>Changes the highlighted song and schedules playback for that selection.</summary>
    public void Select(int index)
    {
        browser.Select(index);

        if (Jukebox)
            PlaySelection();
        else
            SchedulePreview(SelectionDelay);
    }

    /// <summary>Switches from short previews to continuous full-track playback.</summary>
    public void StartJukebox()
    {
        preview?.Dispose();
        Jukebox = true;
        PlaySelection();
    }

    /// <summary>Handles the current track's completion without reviving a hidden browser.</summary>
    void OnEnded()
    {
        if (player?.Audio.Error is string error)
        {
            notifications.Report(new IOException(error));
            Jukebox = false;
            StopPlayer();
        }
        else if (Jukebox && browser.Count > 0)
            Select((browser.Index + 1) % browser.Count);
        else
            StopPlayer();
    }

    /// <summary>Opens the selected song at the preview or jukebox start position.</summary>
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

    /// <summary>Pauses or resumes the browser player.</summary>
    public void TogglePause()
    {
        if (player != null)
            player.Audio.Pause(!player.Audio.Paused);
    }

    public void Jump(int direction) => player?.Jump(direction);

    /// <summary>Whether the stage belongs behind the current selection or the jukebox.</summary>
    public bool ShowVideo => Jukebox || player is { HasVideo: true } && player.Song == browser.Selected;

    /// <summary>Shows the track caption temporarily, including while playback is paused.</summary>
    public void ShowTitle()
    {
        if (!Jukebox)
            return;

        title?.Dispose();
        title = DispatcherTimer.RunOnce(() =>
        {
            title = null;
            PlayerChanged?.Invoke();
        }, TimeSpan.FromSeconds(JukeboxTitleSeconds));
    }

    /// <summary>Captures the current browser stage and title for the compositor.</summary>
    public StageScene? CreateScene()
    {
        if (!ShowVideo || player is not { } current)
            return null;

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

    /// <summary>Releases the decoder without cancelling a pending preview for the next song.</summary>
    void StopPlayer()
    {
        if (player == null)
            return;

        player.Dispose();
        player = null;
        PlayerChanged?.Invoke();
    }

    /// <summary>Cancels timers and releases playback when leaving the browser.</summary>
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
