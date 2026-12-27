namespace Karaokous;

internal sealed partial class Desktop
{
    void StageKey(SDL_Keycode key, bool ctrl, bool shift)
    {
        if (pause != null)
        {
            PauseKey(key, pause);
            return;
        }

        var live = stage!;
        switch (key)
        {
            case SDLK_ESCAPE:
                if (live.Position < 1) Leave(advance: false);
                else TogglePause();
                break;

            case SDLK_RETURN:
                if (!live.SkipBreak()) Leave(advance: true);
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
    }

    void TogglePause()
    {
        bool canSkip = queue.Count > 0 || settings.Autoplay;
        pause = pause == null ? new PauseMenu(canSkip) : null;
        stage!.Audio.Pause(pause != null);
    }

    void PauseKey(SDL_Keycode key, PauseMenu menu)
    {
        switch (key)
        {
            case SDLK_UP: menu.Move(-1); return;
            case SDLK_DOWN: menu.Move(1); return;
            case SDLK_ESCAPE: TogglePause(); return;
        }

        if (key != SDLK_RETURN) return;
        switch (menu.Selected)
        {
            case PauseMenu.Action.Resume: TogglePause(); break;
            case PauseMenu.Action.Restart: BeginSong(restartAt: -1); break;
            case PauseMenu.Action.Skip: Leave(advance: true); break;
            case PauseMenu.Action.Quit: Leave(advance: false); break;
            case PauseMenu.Action.Abort:
                settings.Broken.Add(stage!.Song.File);
                settings.Save();
                Leave(advance: false);
                break;
        }
    }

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
                selection!.Reload();
                BeginSong(restartAt: shift ? live.Position : -1);
                break;
        }
    }
}
