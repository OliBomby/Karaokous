namespace Karaokous;

// A performance owns one turn in the playlist, even when the host restarts
// or reloads the chart. Previews never enter this session.
internal sealed class PlaybackSession(Display display, Settings settings, Playlist queue) : IDisposable
{
    SongSelection? choice;
    StageView? prepared;
    Stage? stage;
    double lastProgress;

    public event Action<string?>? Ended;

    public bool FromPlaylist => choice?.Request != null;
    public Stage Live => stage ?? throw new InvalidOperationException("No performance is active.");

    public void Prepare(Song song)
    {
        display.Canvas.ClearImages();
        prepared = new StageView(display.Canvas, settings, song);
        prepared.OpenVideo(Math.Max(0, song.Start));
    }

    public StageScene? ReadyScene() =>
        prepared == null ? null : display.Canvas.CreateScene(prepared.DrawReady);

    public StageScene? PerformanceScene(bool showLyrics)
    {
        if (stage is not { } current) return null;
        return display.Canvas.CreateScene(() => current.Draw(showLyrics));
    }

    public bool TryStart(SongSelection selection)
    {
        if (prepared == null) display.Canvas.ClearImages();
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

    Stage Open(SongSelection selection, double start)
    {
        var next = new Stage(display.Canvas, settings, selection.Song, selection.Chart, selection.Voices, start, prepared);
        prepared = null; // The live stage now owns the background and video decoder.
        lastProgress = Math.Max(0, next.Position);
        next.Audio.Progressed += ReportPlaybackTime;
        next.Audio.Ended += OnEnded;
        return next;
    }

    public void Restart(bool reload = false, bool keepPosition = false)
    {
        var selection = choice ?? throw new InvalidOperationException("No song to restart.");
        if (reload) selection.Reload();
        double start = keepPosition ? Live.Position : -1;
        CloseStage();
        stage = Open(selection, start);
    }

    void OnEnded()
    {
        ReportPlaybackTime();
        Ended?.Invoke(Live.Audio.Error);
    }

    void CloseStage()
    {
        prepared?.Dispose();
        prepared = null;
        stage?.Dispose();
        stage = null;
    }

    public void Finish()
    {
        CloseStage();
        if (choice == null) return;

        choice = null;
        queue.Finish();
    }

    public void Dispose() => Finish();

    void ReportPlaybackTime()
    {
        var audio = Live.Audio;
        double position = Math.Max(0, audio.Position);
        double elapsed = position - lastProgress;
        if (elapsed == 0) return;

        // A seek changes the next start time without charging the singer
        // for the skipped section. The clock normally advances every 250 ms.
        double sung = elapsed is > 0 and < 1 ? elapsed : 0;
        queue.Progress(Math.Max(0, audio.Duration - position), sung);
        lastProgress = position;
    }
}
