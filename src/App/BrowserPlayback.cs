using System.Diagnostics;
using static Karaokous.Canvas;

namespace Karaokous;

// Previews and jukebox tracks share one player. Neither takes a turn in
// the playlist. The desktop host disposes this player before the window.
internal sealed class BrowserPlayback(SongBrowser browser, Settings settings, DesktopWindow window) : IDisposable
{
    const double RefreshDelay = .35;
    const double SelectionDelay = .30;
    const double JukeboxTitleSeconds = 4;

    readonly Stopwatch clock = Stopwatch.StartNew();
    double previewAt = double.PositiveInfinity;
    Stage? player;

    public bool Active => player != null;
    public bool Jukebox { get; private set; }

    public void OpenBrowser()
    {
        Stop();
        Jukebox = false;
        SchedulePreview();
    }

    public void SchedulePreview() => previewAt = clock.Elapsed.TotalSeconds + RefreshDelay;

    public void Select(int index)
    {
        browser.Select(index);
        if (Jukebox) PlaySelection();
        else previewAt = clock.Elapsed.TotalSeconds + SelectionDelay;
    }

    public void StartJukebox()
    {
        Jukebox = true;
        PlaySelection();
    }

    public void Update()
    {
        // Wait for scrolling or a library refresh to settle before decoding.
        if (!Jukebox && clock.Elapsed.TotalSeconds >= previewAt)
        {
            previewAt = double.PositiveInfinity;
            if (settings.Preview) PlaySelection();
            else Stop();
        }

        if (player == null) return;
        if (player.Audio.Error is string error) throw new IOException(error);
        if (!player.Audio.Finished) return;

        if (Jukebox && browser.Count > 0) Select((browser.Index + 1) % browser.Count);
        else Stop();
    }

    void PlaySelection()
    {
        Stop();
        if (browser.Selected is not Song song) return;

        double start = 0;
        if (!Jukebox)
            start = song.Preview > 0 ? song.Preview : Math.Min(30, Media.Duration(song) / 3);

        player = new Stage(window.Canvas, settings, song, null, [], start);
    }

    public void TogglePause()
    {
        if (player != null) player.Audio.Pause(!player.Audio.Paused);
    }

    public void Jump(int direction) => player?.Jump(direction);

    public void Draw(Canvas canvas, double idleSeconds)
    {
        if (!Jukebox)
        {
            // The previous preview can still be playing while the cursor moves.
            var song = browser.Selected;
            if (player != null && player.Song == song) player.Draw();
            else canvas.Background(canvas.Image(song?.Background ?? "songs_bg_default.svg"));
            return;
        }

        player?.Draw();
        if (player?.Audio.Paused == true)
            canvas.Text.Label("songs_song", "Paused", Width / 2, canvas.Height / 2, center: true);
        if (idleSeconds < JukeboxTitleSeconds)
            canvas.Text.Label("songs_song", browser.Selected?.Caption ?? "", 42, canvas.Height - 75);
    }

    // A track can finish while the next selection is still waiting for its
    // preview delay. Stopping the old player must leave that timer intact.
    public void Stop()
    {
        player?.Dispose();
        player = null;
    }

    public void Dispose() => Stop();
}
