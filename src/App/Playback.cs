namespace Karaoke;

internal sealed partial class Desktop
{
    int queueIndex, part;
    Song? chosen;
    Chart? chart;
    Request? request;
    PauseMenu? pause;
    double lastProgress;

    void StopStage()
    {
        stage?.Dispose();
        stage = null;
        pause = null;
    }

    void Choose(Song song, Request? entry = null)
    {
        var parsed = Charts.Read(song.File);
        StopStage();
        chosen = parsed.Song;
        chart = parsed.Chart;
        request = entry;
        part = 0;
        if (chart.Parts.Length == 1) BeginSong();
        else
        {
            screen = Screen.Parts;
            idle = Now;
        }
    }

    void BeginSong(double? time = null)
    {
        var song = chosen!;
        var voices = chart!.Parts;
        if (part != 0) voices = [voices[part - 1]];
        StopStage();
        if (time == null) canvas.ClearImages();
        double start = time ?? (song.Start > 0 ? song.Start : -1);
        try { stage = new(canvas, settings, song, chart, voices, start); }
        catch
        {
            Leave(false);
            throw;
        }
        screen = Screen.Stage;
        expires = 0;
        lastProgress = Math.Max(0, stage.Position);
        if (time == null)
        {
            if (!queue.Start(request, stage.Audio.Duration))
            {
                OpenQueue();
                Flash("That request was cancelled");
                return;
            }
            settings.Plays[song.File] = settings.Plays.GetValueOrDefault(song.File) + 1;
        }
    }

    void Leave(bool next)
    {
        if (screen == Screen.Stage) queue.Finish();
        if (next && (queue.Count != 0 || settings.Autoplay)) OpenQueue();
        else Browse();
    }

    void OpenQueue()
    {
        StopStage();
        screen = Screen.Queue;
        queueIndex = 0;
        idle = Now;
    }

    void PlayEntry(int index)
    {
        var entry = queue.Snapshot().ElementAtOrDefault(index)?.Entry;
        if (entry == null)
        {
            if (settings.Autoplay && visible.Length != 0) Choose(visible[Random.Shared.Next(visible.Length)]);
            else Browse();
            return;
        }
        Choose(entry.Song, entry);
    }

    void QueueKey(SDL_Keycode key, bool ctrl)
    {
        var entries = queue.Snapshot();
        int last = entries.Length - 1;
        queueIndex = Math.Clamp(queueIndex, 0, Math.Max(0, last));
        var entry = entries.ElementAtOrDefault(queueIndex)?.Entry;
        switch (key)
        {
            case SDLK_ESCAPE: Browse(); break;
            case SDLK_RETURN: PlayEntry(queueIndex); break;
            case SDLK_s when ctrl: queue.Shuffle(); break;
            case SDLK_DELETE when entry != null: queue.Edit(queueIndex, entry.Id); break;
            case SDLK_UP or SDLK_DOWN when entry != null:
                var dest = Math.Clamp(queueIndex + (key == SDLK_UP ? -1 : 1), 0, last);
                if (ctrl) queue.Edit(queueIndex, entry.Id, dest);
                queueIndex = dest;
                break;
        }
    }

    void Update()
    {
        if (!loaded) return;
        if (screen == Screen.Queue && settings.Timeout > 0 && Now - idle >= settings.Timeout)
        {
            idle = Now;
            try { PlayEntry(0); }
            catch (Exception e) { Report(e); Browse(); }
        }
        if (screen == Screen.Parts && Now - idle >= 5)
        {
            try { BeginSong(); }
            catch (Exception e) { Report(e); Browse(); }
        }
        if (screen == Screen.Browser && Now >= previewAt)
        {
            try { if (settings.Preview) Preview(); else StopStage(); }
            catch (Exception e) { Report(e); }
        }
        if (stage == null) return;
        var audio = stage.Audio;
        if (audio.Error != null) { Report(new IOException(audio.Error)); Leave(false); return; }
        if (screen == Screen.Stage)
        {
            var t = Math.Max(0, audio.Position);
            if (Math.Abs(t - lastProgress) > .25)
            {
                double elapsed = t - lastProgress;
                queue.Progress(Math.Max(0, audio.Duration - t), elapsed is > 0 and < 1 ? elapsed : 0);
                lastProgress = t;
            }
        }
        if (!audio.Finished) return;
        if (screen == Screen.Stage) Leave(true);
        else if (screen == Screen.Jukebox && visible.Length > 0) Select((selected + 1) % visible.Length);
        else if (screen == Screen.Browser) StopStage();
    }

    void TogglePause()
    {
        pause = pause == null ? new PauseMenu(queue.Count > 0 || settings.Autoplay) : null;
        stage!.Audio.Pause(pause != null);
    }

    void StageKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        var live = stage!;
        var audio = live.Audio;
        if (pause != null)
        {
            if (key == SDLK_UP) pause.Move(-1);
            if (key == SDLK_DOWN) pause.Move(1);
            if (key == SDLK_ESCAPE) TogglePause();
            else if (key == SDLK_RETURN)
            {
                switch (pause.Selected)
                {
                    case PauseMenu.Action.Resume: TogglePause(); break;
                    case PauseMenu.Action.Restart: BeginSong(-1); break;
                    case PauseMenu.Action.Skip: Leave(true); break;
                    case PauseMenu.Action.Abort:
                        settings.Broken.Add(live.Song.File);
                        settings.Save();
                        Leave(false);
                        break;
                    case PauseMenu.Action.Quit: Leave(false); break;
                }
            }
            return;
        }

        if (key == SDLK_ESCAPE)
        {
            if (live.Position < 1) Leave(false);
            else TogglePause();
            return;
        }
        if (key == SDLK_RETURN && !live.SkipBreak()) Leave(true);
        if (key is SDLK_F5 or SDLK_F6 or SDLK_F7)
        {
            live.AdjustGap(key == SDLK_F7 ? null : (key == SDLK_F5 ? -1 : 1) * (shift ? 100 : 10));
            Flash($"Song gap {live.Gap:+0;-0;0} ms");
        }
        if (!ctrl) return;
        switch (key)
        {
            case SDLK_b when shift: Separate(live.Song); break;
            case SDLK_b: Flash(audio.CycleMix()); break;
            case SDLK_c: Flash($"Center suppression {On(settings.Suppress ^= true)}"); break;
            case SDLK_v: Flash($"Vocal track muted {On(settings.MutedVocals ^= true)}"); break;
            case SDLK_s: Flash($"Guide {On(audio.Guide ^= true)}"); break;
            case SDLK_h: Flash((settings.Progressive ^= true) ? "Asian mode" : "Western mode"); break;
            case SDLK_l: Flash($"Lyric shadow {On(settings.Shadow ^= true)}"); break;
            case SDLK_k: Flash((settings.Centered ^= true) ? "Centered lyrics" : "Normal lyrics"); break;
            case SDLK_COMMA or SDLK_PERIOD:
                settings.VideoDelayMs += key == SDLK_COMMA ? -10 : 10;
                Flash($"Video delay {settings.VideoDelayMs} ms");
                break;
            case SDLK_LEFT: live.Jump(-1); break;
            case SDLK_RIGHT: live.Jump(1); break;
            case SDLK_HOME: live.Seek(0); break;
            case SDLK_r:
                (chosen, chart) = Charts.Read(live.Song.File);
                if (part > chart.Parts.Length) part = 0;
                BeginSong(shift ? live.Position : -1);
                break;
        }
    }
}
