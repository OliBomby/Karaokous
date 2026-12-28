namespace Karaokous;

/// <summary>
/// Owns one playlist turn from part selection through restarts and final playback accounting.
/// </summary>
internal sealed class PlaybackSession(Display display, Settings settings, Playlist queue) : IDisposable
{
    SongSelection? choice;
    StageView? prepared;
    Stage? stage;
    (StageScene? Scene, bool ShowLyrics, bool Autoplay) performance;
    double lastProgress;

    public event Action<string?>? Ended;

    /// <summary>
    /// Whether the current performance started from the playlist.
    /// </summary>
    public bool FromPlaylist => choice is { FromPlaylist: true };

    /// <summary>Whether this performance may continue with a random song when the queue empties.</summary>
    public bool Autoplay => FromPlaylist && settings.Autoplay;

    /// <summary>Current performance stage, valid only after the selected recording has opened.</summary>
    public Stage Live => stage ?? throw new InvalidOperationException("No performance is active.");

    /// <summary>Loads the part picker's background without starting audio or claiming a request.</summary>
    public void Prepare(Song song)
    {
        display.Canvas.ClearImages();
        prepared = new StageView(display.Canvas, settings, song);
        prepared.OpenVideo(Math.Max(0, song.Start));
    }

    /// <summary>Exposes the prepared background to the compositor before playback begins.</summary>
    public StageScene? ReadyScene() =>
        prepared == null ? null : display.Canvas.CreateScene(prepared.DrawReady);

    /// <summary>Captures the current stage with the requested lyric visibility.</summary>
    /// <param name="showLyrics">Whether the compositor should draw the selected vocals over the video.</param>
    public StageScene? PerformanceScene(bool showLyrics)
    {
        if (stage is not { } current)
            return null;

        var canvas = display.Canvas;
        bool autoplay = Autoplay;

        // Live settings such as the lyric shadow are read during each paint.
        // Retiring an unchanged scene would leave queued compositor frames blank.
        if (canvas.CurrentScene is { } active && performance == (active, showLyrics, autoplay))
            return active;

        var scene = canvas.CreateScene(() => current.Draw(showLyrics, autoplay));
        performance = (scene, showLyrics, autoplay);
        return scene;
    }

    /// <summary>
    /// Opens audio before claiming the request in case a guest cancelled during part selection.
    /// </summary>
    /// <param name="selection">Chart, chosen singers and optional pending request.</param>
    /// <returns>False if the guest withdrew the request during part selection.</returns>
    public bool TryStart(SongSelection selection)
    {
        if (prepared == null)
            display.Canvas.ClearImages();

        var song = selection.Song;
        stage = Open(selection, song.Start > 0 ? song.Start : -1);

        // A guest may cancel during part selection. Claim the request only
        // after audio opens, and count only a successful first start.
        if (!queue.Start(selection.Request, stage.Audio.Duration))
        {
            CloseStage();
            return false;
        }

        choice = selection;
        settings.Plays[song.File] = settings.Plays.GetValueOrDefault(song.File) + 1;

        return true;
    }

    /// <summary>
    /// Transfers the prepared stage resources to a live performance and attaches playback events.
    /// </summary>
    Stage Open(SongSelection selection, double start)
    {
        var next = new Stage(display.Canvas, settings, selection.Song, selection.Chart, selection.Voices, start, prepared);
        prepared = null; // The live stage now owns the background and video decoder.
        lastProgress = Math.Max(0, next.Position);
        next.Audio.Progressed += ReportPlaybackTime;
        next.Audio.Ended += OnEnded;

        return next;
    }

    /// <summary>
    /// Reopens the same turn without claiming the request or incrementing its play count again.
    /// </summary>
    /// <param name="reload">Whether to reread the chart from disk.</param>
    /// <param name="keepPosition">Whether to resume at the current position.</param>
    public void Restart(bool reload = false, bool keepPosition = false)
    {
        var selection = choice ?? throw new InvalidOperationException("No song to restart.");

        if (reload)
            selection.Reload();

        double start = keepPosition ? Live.Position : -1;

        CloseStage();
        stage = Open(selection, start);
    }

    /// <summary>Forwards completion or decoder failure to navigation on the UI thread.</summary>
    void OnEnded()
    {
        ReportPlaybackTime();
        Ended?.Invoke(Live.Audio.Error);
    }

    /// <summary>Disconnects player notifications and releases the active stage.</summary>
    void CloseStage()
    {
        prepared?.Dispose();
        prepared = null;
        stage?.Dispose();
        stage = null;
        performance = default;
    }

    /// <summary>Ends the current turn and releases any unused preview resources.</summary>
    public void Finish()
    {
        CloseStage();

        if (choice == null)
            return;

        choice = null;
        queue.Finish();
    }

    public void Dispose() => Finish();

    /// <summary>
    /// Updates the queue forecast while excluding skipped sections from the singer's time.
    /// </summary>
    void ReportPlaybackTime()
    {
        var audio = Live.Audio;
        double position = Math.Max(0, audio.Position);
        double elapsed = position - lastProgress;

        if (elapsed == 0)
            return;

        // A seek changes the next start time without charging the singer
        // for the skipped section. The clock normally advances every 250 ms.
        double sung = elapsed is > 0 and < 1 ? elapsed : 0;

        queue.Progress(Math.Max(0, audio.Duration - position), sung);
        lastProgress = position;
    }
}
