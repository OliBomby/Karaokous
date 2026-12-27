namespace Karaokous;

internal sealed class PerformanceScreen(PlaybackSession playback, Settings settings, Playlist queue,
    BackgroundJobs jobs, Notifications notifications)
{
    public enum Result { Stay, Next, Browse }

    PauseMenu? pause;

    public void DrawReady() => playback.DrawReady();

    public void Prepare(Song song)
    {
        notifications.Clear();
        playback.Prepare(song);
    }

    public bool Start(SongSelection choice)
    {
        pause = null;
        notifications.Clear();
        return playback.TryStart(choice);
    }

    public void Draw(Canvas canvas)
    {
        playback.Live.Draw(showLyrics: pause == null);
        pause?.Draw(canvas);
    }

    public Result Update() => playback.Update() ? Result.Next : Result.Stay;
    public void Finish() => playback.Finish();

    public Result HandleKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        if (pause != null) return PauseKey(key, pause);

        var live = playback.Live;
        switch (key)
        {
            case SDLK_ESCAPE:
                if (live.Position < 1) return Result.Browse;
                TogglePause();
                break;

            case SDLK_RETURN:
                if (!live.SkipBreak()) return Result.Next;
                break;

            case SDLK_F5 or SDLK_F6 or SDLK_F7:
                int step = shift ? 100 : 10;
                int? change = key switch
                {
                    SDLK_F5 => -step,
                    SDLK_F6 => step,
                    _ => null // F7 resets the song's timing correction.
                };
                live.AdjustGap(change);
                notifications.Flash($"Song gap {live.Gap:+0;-0;0} ms");
                break;

            default:
                if (ctrl) StageShortcut(live, key, shift);
                break;
        }
        return Result.Stay;
    }

    public void TogglePause()
    {
        bool canSkip = queue.Count > 0 || settings.Autoplay;
        pause = pause == null ? new PauseMenu(canSkip) : null;
        playback.Live.Audio.Pause(pause != null);
    }

    Result PauseKey(SDL_Keycode key, PauseMenu menu)
    {
        switch (key)
        {
            case SDLK_UP: menu.Move(-1); break;
            case SDLK_DOWN: menu.Move(1); break;
            case SDLK_ESCAPE: TogglePause(); break;
            case SDLK_RETURN: return Activate(menu.Selected);
        }
        return Result.Stay;
    }

    Result Activate(PauseMenu.Action action)
    {
        switch (action)
        {
            case PauseMenu.Action.Resume:
                TogglePause();
                break;
            case PauseMenu.Action.Restart:
                playback.Restart();
                pause = null;
                notifications.Clear();
                break;
            case PauseMenu.Action.Skip: return Result.Next;
            case PauseMenu.Action.Quit: return Result.Browse;
            case PauseMenu.Action.Abort:
                settings.MarkBroken(playback.Live.Song, true);
                return Result.Browse;
        }
        return Result.Stay;
    }

    static string On(bool value) => value ? "On" : "Off";

    void StageShortcut(Stage live, SDL_Keycode key, bool shift)
    {
        var audio = live.Audio;
        switch (key)
        {
            case SDLK_b when shift: jobs.Separate(live.Song); break;
            case SDLK_b: notifications.Flash(audio.CycleMix()); break;
            case SDLK_c:
                settings.Suppress = !settings.Suppress;
                notifications.Flash($"Center suppression {On(settings.Suppress)}");
                break;
            case SDLK_v:
                settings.MutedVocals = !settings.MutedVocals;
                notifications.Flash($"Vocal track muted {On(settings.MutedVocals)}");
                break;
            case SDLK_s:
                audio.Guide = !audio.Guide;
                notifications.Flash($"Guide {On(audio.Guide)}");
                break;

            case SDLK_h:
                settings.Progressive = !settings.Progressive;
                notifications.Flash(settings.Progressive ? "Asian mode" : "Western mode");
                break;
            case SDLK_l:
                settings.Shadow = !settings.Shadow;
                notifications.Flash($"Lyric shadow {On(settings.Shadow)}");
                break;
            case SDLK_k:
                settings.Centered = !settings.Centered;
                notifications.Flash(settings.Centered ? "Centered lyrics" : "Normal lyrics");
                break;

            case SDLK_COMMA or SDLK_PERIOD:
                settings.VideoDelayMs += key == SDLK_COMMA ? -10 : 10;
                notifications.Flash($"Video delay {settings.VideoDelayMs} ms");
                break;
            case SDLK_LEFT: live.Jump(-1); break;
            case SDLK_RIGHT: live.Jump(1); break;
            case SDLK_HOME: live.Seek(0); break;
            case SDLK_r:
                playback.Restart(reload: true, keepPosition: shift);
                notifications.Clear();
                break;
        }
    }
}
