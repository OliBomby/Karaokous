namespace Karaokous;

internal sealed partial class Desktop
{
    const int PartSelectionSeconds = 5;

    SongSelection? selection;
    Stage? stage;
    PauseMenu? pause;
    double lastProgress;

    void OpenQueue()
    {
        StopStage();
        screen = Screen.Queue;
        playlistMenu.Reset();
        idle = Now;
    }

    void PlayEntry(int index)
    {
        var entry = queue.Snapshot().ElementAtOrDefault(index)?.Entry;
        if (entry != null) Choose(entry.Song, entry);
        else if (settings.Autoplay && browser.PickForAutoplay() is Song song) Choose(song);
        else Browse();
    }

    void Choose(Song song, Request? request = null)
    {
        // Parse before closing a preview so a malformed chart leaves it intact.
        selection = new SongSelection(song.File, request);
        StopStage();

        if (selection.Chart.Parts.Length == 1)
        {
            BeginSong();
            return;
        }

        screen = Screen.Parts;
        idle = Now;
    }

    void BeginSong(double? restartAt = null)
    {
        var choice = selection!;
        var song = choice.Song;
        bool firstStart = restartAt == null;
        double start = restartAt ?? (song.Start > 0 ? song.Start : -1);

        StopStage();
        if (firstStart) canvas.ClearImages();
        try
        {
            stage = new Stage(canvas, settings, song, choice.Chart, choice.Voices, start);
        }
        catch
        {
            Leave(advance: false);
            throw;
        }

        screen = Screen.Stage;
        notifications.Clear();
        lastProgress = Math.Max(0, stage.Position);

        // A restart or chart reload continues the same turn. Only the first
        // successful start takes a request and increments the play counter.
        if (!firstStart) return;
        if (!queue.Start(choice.Request, stage.Audio.Duration))
        {
            OpenQueue();
            notifications.Flash("That request was cancelled");
            return;
        }

        settings.Plays[song.File] = settings.Plays.GetValueOrDefault(song.File) + 1;
    }

    void Leave(bool advance)
    {
        if (screen == Screen.Stage) queue.Finish();

        if (advance && (queue.Count != 0 || settings.Autoplay)) OpenQueue();
        else Browse();
    }

    void StopStage()
    {
        stage?.Dispose();
        stage = null;
        pause = null;
    }

    void Update()
    {
        if (!loaded) return;

        UpdateTimers();
        if (stage == null) return;

        var audio = stage.Audio;
        if (audio.Error != null)
        {
            notifications.Report(new IOException(audio.Error));
            Leave(advance: false);
            return;
        }

        if (screen == Screen.Stage) ReportPlaybackTime(audio);
        if (!audio.Finished) return;

        switch (screen)
        {
            case Screen.Stage: Leave(advance: true); break;
            case Screen.Jukebox when browser.Count > 0: Select((browser.Index + 1) % browser.Count); break;
            case Screen.Browser: StopStage(); break;
        }
    }

    void UpdateTimers()
    {
        try
        {
            if (screen == Screen.Queue && settings.Timeout > 0 && Now - idle >= settings.Timeout)
            {
                idle = Now;
                PlayEntry(0);
            }

            if (screen == Screen.Parts && Now - idle >= PartSelectionSeconds)
                BeginSong();
        }
        catch (Exception error)
        {
            notifications.Report(error);
            Browse();
        }

        if (screen != Screen.Browser || Now < previewAt) return;
        try
        {
            if (settings.Preview) Preview();
            else StopStage();
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }
    }

    void ReportPlaybackTime(AudioPlayer audio)
    {
        double position = Math.Max(0, audio.Position);
        double elapsed = position - lastProgress;
        if (Math.Abs(elapsed) <= .25) return;

        // A seek changes the next start time without charging the singer
        // for the skipped section. The clock normally advances every 250 ms.
        double sung = elapsed is > 0 and < 1 ? elapsed : 0;
        queue.Progress(Math.Max(0, audio.Duration - position), sung);
        lastProgress = position;
    }
}
