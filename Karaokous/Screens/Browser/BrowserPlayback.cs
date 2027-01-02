using Avalonia.Threading;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Owns the delayed song preview and full-track jukebox while the browser is visible.
/// </summary>
/// <param name="browser">Song selection used for previews.</param>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="display">Owner of the stage canvas and display settings.</param>
/// <param name="notifications">Desktop status and error messages.</param>
internal sealed class BrowserPlayback(SongBrowser browser, Settings settings, Display display, Notifications notifications) : IDisposable
{
    const double SelectionDelay = .30;
    const double JukeboxTitleSeconds = 4;

    IDisposable? preview;
    IDisposable? title;
    bool open;
    Stage? player;
    Song? requested;
    Task<Stage>? opening;
    Task closing = Task.CompletedTask;
    CancellationTokenSource? cancellation;

    public event Action? PlayerChanged;

    public bool Jukebox { get; private set; }

    /// <summary>Keep the last settled background while the carousel moves, even with audio disabled.</summary>
    public Song? Backdrop { get; private set; }

    public Song? Playing => player?.Song;

    /// <summary>Resets the browser playback state and schedules the current selection.</summary>
    public void OpenBrowser()
    {
        Stop();
        open = true;
        SchedulePreview();
    }

    /// <summary>Restarts the delay so a rapid scroll opens only the last selected preview.</summary>
    /// <param name="delay">Seconds to wait for further selection changes before opening a decoder.</param>
    public void SchedulePreview(double delay = SelectionDelay)
    {
        preview?.Dispose();
        preview = null;

        if (!open || Jukebox)
            return;

        var song = browser.Selected;
        if (requested != song)
            CancelOpening();

        // The first result and an empty search need no transition.
        if (song == null)
        {
            Backdrop = null;
            StopPlayer();
            return;
        }

        Backdrop ??= song;
        if (!settings.Preview && Backdrop == song)
            return;

        // A sort or rescan often leaves the same recording under the cursor.
        // Keep its playback position and video buffers intact.
        if (opening != null || Playing == song)
            return;

        preview = DispatcherTimer.RunOnce(Settle, TimeSpan.FromSeconds(delay));
    }

    void Settle()
    {
        preview = null;
        Backdrop = browser.Selected;

        if (settings.Preview)
            PlaySelection();
        else
            PlayerChanged?.Invoke();
    }

    /// <summary>Changes the highlighted song and schedules playback for that selection.</summary>
    public void Select(int index)
    {
        browser.Select(index);

        if (Jukebox)
            PlaySelection();
        else
            SchedulePreview();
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
            Select(browser.Index + 1);
        else
            StopPlayer();
    }

    /// <summary>
    /// Retires the old scene on the dispatcher and opens the selected recording on a worker.
    /// Only the request that still owns the player may start audio or report an error.
    /// </summary>
    async void PlaySelection()
    {
        CancelOpening();
        StopPlayer();

        if (browser.Selected is not Song song || !song.Available)
        {
            Jukebox = false;
            return;
        }

        requested = song;
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;

        // Capture the canvas and playback mode before leaving the dispatcher.
        var canvas = display.Canvas;
        bool jukebox = Jukebox;
        var previous = closing;

        // Wait for the previous decoder to release the audio device before opening another.
        var task = opening = Task.Run(async () =>
        {
            await previous;
            token.ThrowIfCancellationRequested();

            if (song.IsRemote && settings.Normalize)
                await Loudness.PrepareAsync(song.Audio, token);

            double start = 0;

            if (!jukebox)
                start = song.Preview > 0
                    ? song.Preview
                    : Math.Min(30, song.PlaybackLimit(MediaInfo.DurationOf(song)) / 3);

            // Probing the duration can outlast the selection.
            token.ThrowIfCancellationRequested();

            return new Stage(canvas, settings, song, null, [], start);
        });

        // Resume on the dispatcher to publish the player and update the browser.
        try
        {
            var next = await task;

            // Cancellation transfers ownership to the cleanup task, even if
            // the decoder finished just before this continuation ran.
            if (opening != task)
                return;

            player = next;
            player.Audio.Ended += OnEnded;
            player.Audio.Pause(false);
        }
        catch (Exception error)
        {
            if (opening != task)
                return;

            notifications.Report(error);
            Jukebox = false;
        }
        finally
        {
            if (opening == task)
            {
                opening = null;
                cancellation.Dispose();
                cancellation = null;
                requested = null;
                PlayerChanged?.Invoke();
            }
        }
    }

    /// <summary>Transfers a superseded preview to a worker that releases its output device.</summary>
    void CancelOpening()
    {
        if (opening is not { } pending)
            return;

        opening = null;
        requested = null;
        cancellation!.Cancel();
        cancellation.Dispose();
        cancellation = null;

        closing = Task.Run(async () =>
        {
            Stage stale;

            try
            {
                stale = await pending;
            }
            catch (Exception)
            {
                // An abandoned request that never opened owns no stage.
                return;
            }

            stale.Dispose();
        });
    }

    /// <summary>Pauses or resumes the browser player.</summary>
    public void TogglePause()
    {
        if (player != null)
            player.Audio.Pause(!player.Audio.Paused);
    }

    /// <summary>Seeks within the active browser recording, if one is open.</summary>
    public void Jump(int direction) => player?.Jump(direction);

    /// <summary>The playing video remains on screen until the next preview starts opening.</summary>
    public bool ShowVideo => Jukebox || player is { HasVideo: true };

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
        }, current);
    }

    /// <summary>Releases the decoder without cancelling a pending preview for the next song.</summary>
    void StopPlayer()
    {
        if (player == null)
            return;

        display.Canvas.StopDrawing();

        var previous = player;
        player = null;
        previous.Audio.Ended -= OnEnded;
        previous.Audio.Pause(true);
        closing = Task.Run(previous.Dispose);
        PlayerChanged?.Invoke();
    }

    /// <summary>Cancels timers and releases playback when leaving the browser.</summary>
    public void Stop()
    {
        open = false;
        Backdrop = null;
        Jukebox = false;
        title?.Dispose();
        title = null;
        preview?.Dispose();
        preview = null;
        CancelOpening();
        StopPlayer();

        // Leaving the browser hands the same SDL device to the next screen.
        // Switching between previews never waits on the dispatcher.
        closing.GetAwaiter().GetResult();
    }

    public void Dispose() => Stop();
}
