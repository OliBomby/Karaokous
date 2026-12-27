namespace Karaokous;

internal sealed class PerformanceViewModel(PlaybackSession playback, Settings settings, Playlist queue,
    BackgroundJobs jobs, Notifications notifications) : ScreenViewModel
{
    public enum Result { Stay, Next, Browse }

    PauseMenu? pause;

    public PopupViewModel? PauseOptions { get; private set => SetProperty(ref field, value); }

    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action<int> choose)
    {
        PauseOptions = pause?.CreateView(theme, height, actions.Choose(choose));
        return this;
    }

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

    public PauseMenu? Pause => pause;
    public void DrawStage() => playback.Live.Draw(showLyrics: pause == null);

    public event Action<string?> Ended
    {
        add => playback.Ended += value;
        remove => playback.Ended -= value;
    }

    public void Finish() => playback.Finish();

    public Result Back()
    {
        if (pause == null && playback.Live.Position < 1) return Result.Browse;
        TogglePause();
        return Result.Stay;
    }

    public Result HandleKey(Key key, bool ctrl, bool shift)
    {
        if (pause != null) return PauseKey(key, pause);

        var live = playback.Live;
        switch (key)
        {
            case Key.Enter:
                if (!live.SkipBreak()) return Result.Next;
                break;

            case Key.F5 or Key.F6 or Key.F7:
                int step = shift ? 100 : 10;
                int? change = key switch
                {
                    Key.F5 => -step,
                    Key.F6 => step,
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
        bool canSkip = playback.FromPlaylist && (queue.Count > 0 || settings.Autoplay);
        pause = pause == null ? new PauseMenu(canSkip) : null;
        playback.Live.Audio.Pause(pause != null);
    }

    Result PauseKey(Key key, PauseMenu menu)
    {
        switch (key)
        {
            case Key.Up: menu.Move(-1); break;
            case Key.Down: menu.Move(1); break;
            case Key.Enter: return ChoosePauseAction(menu.Index);
        }
        return Result.Stay;
    }

    public Result ChoosePauseAction(int index)
    {
        if (pause == null) return Result.Stay;
        pause.Select(index);
        switch (pause.Selected)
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

    void StageShortcut(Stage live, Key key, bool shift)
    {
        var audio = live.Audio;
        switch (key)
        {
            case Key.B when shift: jobs.Separate(live.Song); break;
            case Key.B: notifications.Flash(audio.CycleMix()); break;
            case Key.C:
                settings.Suppress = !settings.Suppress;
                notifications.Flash($"Center suppression {On(settings.Suppress)}");
                break;
            case Key.V:
                settings.MutedVocals = !settings.MutedVocals;
                notifications.Flash($"Vocal track muted {On(settings.MutedVocals)}");
                break;
            case Key.S:
                audio.Guide = !audio.Guide;
                notifications.Flash($"Guide {On(audio.Guide)}");
                break;

            case Key.H:
                settings.Progressive = !settings.Progressive;
                notifications.Flash(settings.Progressive ? "Asian mode" : "Western mode");
                break;
            case Key.L:
                settings.Shadow = !settings.Shadow;
                notifications.Flash($"Lyric shadow {On(settings.Shadow)}");
                break;
            case Key.K:
                settings.Centered = !settings.Centered;
                notifications.Flash(settings.Centered ? "Centered lyrics" : "Normal lyrics");
                break;

            case Key.OemComma or Key.OemPeriod:
                settings.VideoDelayMs += key == Key.OemComma ? -10 : 10;
                notifications.Flash($"Video delay {settings.VideoDelayMs} ms");
                break;
            case Key.Left: live.Jump(-1); break;
            case Key.Right: live.Jump(1); break;
            case Key.Home: live.Seek(0); break;
            case Key.R:
                playback.Restart(reload: true, keepPosition: shift);
                notifications.Clear();
                break;
        }
    }
}
