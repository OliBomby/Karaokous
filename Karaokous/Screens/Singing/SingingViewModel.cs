namespace Karaokous;

/// <summary>
/// Translates singing screen input into player operations, pause options and navigation
/// decisions.
/// </summary>
/// <param name="playback">Current performance and its playback resources.</param>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="queue">Playlist shared by the host and guest requests.</param>
/// <param name="jobs">Background scans, media preparation and exports.</param>
/// <param name="notifications">Desktop status and error messages.</param>
internal sealed class SingingViewModel(PlaybackSession playback, Settings settings, Playlist queue,
    BackgroundJobs jobs, Notifications notifications) : ScreenViewModel
{
    /// <summary>Destination requested by the current performance or pause action.</summary>
    public enum Result { Stay, Next, Browse }

    PauseMenu? pause;

    /// <summary>Height of the active seek target, zero while paused or unavailable.</summary>
    public double ProgressHeight { get; private set => SetProperty(ref field, value); }

    /// <summary>Action accepting the horizontal position in theme units, or null when seeking is disabled.</summary>
    public Action<double>? SeekAt { get; private set; }

    /// <summary>Actions and selection shown in the pause menu, or null while it is closed.</summary>
    public PopupViewModel? PauseOptions { get; private set => SetProperty(ref field, value); }

    /// <summary>Builds the pause overlay only while the performance menu is open.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="actions">Commands scoped to this presentation of the screen.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <param name="choose">Invokes the selected pause action by index.</param>
    /// <returns>The updated screen model for the view.</returns>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action<int> choose)
    {
        ProgressHeight = pause == null ? playback.Live.ProgressHeight : 0;
        SeekAt = ProgressHeight > 0 ? x => actions.Invoke(() =>
        {
            var live = playback.Live;
            live.Seek(StageView.ProgressFraction(x) * live.Audio.Duration);
        }) : null;
        PauseOptions = pause?.CreateView(theme, height, actions.Choose(choose));
        return this;
    }

    /// <summary>Opens the stage background before the user commits to a vocal part.</summary>
    public void Prepare(Song song)
    {
        notifications.Clear();
        playback.Prepare(song);
    }

    /// <summary>Begins the selected performance and resets its transient controls.</summary>
    public bool Start(SongSelection choice)
    {
        pause = null;
        notifications.Clear();

        return playback.TryStart(choice);
    }

    public PauseMenu? Pause => pause;

    /// <summary>Waiting requests take priority, even if they arrived during a standalone song.</summary>
    public bool ContinuePlaylist => queue.Count > 0 || playback.Autoplay;

    public event Action<string?> Ended
    {
        add => playback.Ended += value;
        remove => playback.Ended -= value;
    }

    public void Finish() => playback.Finish();

    /// <summary>
    /// Opens or dismisses the pause menu, allowing an immediate exit just after starting.
    /// </summary>
    public Result Back()
    {
        if (pause == null && playback.Live.Position < 1)
            return Result.Browse;

        TogglePause();

        return Result.Stay;
    }

    /// <summary>Dispatches input according to whether the pause menu owns the keyboard.</summary>
    /// <param name="key">Key pressed on the active screen.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <returns>Navigation requested after the key is handled.</returns>
    public Result HandleKey(Key key, bool ctrl, bool shift)
    {
        if (pause != null)
            return PauseKey(key, pause);

        var live = playback.Live;

        switch (key)
        {
            case Key.Enter:
                if (!live.SkipBreak())
                    return Result.Next;
                break;

            case Key.Left or Key.Right when !ctrl:
                // Use the audio clock so the video delay doesn't accumulate on repeated seeks.
                live.Seek(Math.Max(0, live.Audio.Position) + (key == Key.Right ? 5 : -5));
                break;

            case Key.F8:
                notifications.Flash(live.ToggleLyrics());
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
                if (ctrl)
                    StageShortcut(live, key, shift);
                break;
        }

        return Result.Stay;
    }

    /// <summary>Synchronizes the pause overlay with the audio device's state.</summary>
    public void TogglePause()
    {
        bool canSkip = playback.FromPlaylist && ContinuePlaylist;
        pause = pause == null ? new PauseMenu(canSkip) : null;
        playback.Live.Audio.Pause(pause != null);
    }

    /// <summary>Moves or activates the current pause menu choice.</summary>
    Result PauseKey(Key key, PauseMenu menu)
    {
        switch (key)
        {
            case Key.Up:
                menu.Move(-1);
                break;

            case Key.Down:
                menu.Move(1);
                break;
            case Key.Enter:
                return ChoosePauseAction(menu.Index);
        }

        return Result.Stay;
    }

    /// <summary>Applies the selected action to this turn and returns any requested transition.</summary>
    public Result ChoosePauseAction(int index)
    {
        if (pause == null)
            return Result.Stay;

        pause.Select(index);

        switch (pause.Selected)
        {
            case PauseMenu.Action.Resume:
                TogglePause();
                break;

            case PauseMenu.Action.Restart:
                pause = null;
                notifications.Clear();
                playback.Restart();
                break;

            case PauseMenu.Action.Skip:
                return Result.Next;

            case PauseMenu.Action.Quit:
                return Result.Browse;

            case PauseMenu.Action.Abort:
                settings.MarkBroken(playback.Live.Song, true);
                return Result.Browse;
        }

        return Result.Stay;
    }

    static string On(bool value) => value ? "On" : "Off";

    /// <summary>Handles timing, seeking, effects and track changes during a live song.</summary>
    /// <param name="live">Current performance stage.</param>
    /// <param name="key">Key pressed on the active screen.</param>
    /// <param name="shift">Whether Shift is held.</param>
    void StageShortcut(Stage live, Key key, bool shift)
    {
        var audio = live.Audio;

        switch (key)
        {
            case Key.B when shift:
                jobs.Separate(live.Song);
                break;

            case Key.B:
                notifications.Flash(audio.CycleMix());
                break;

            case Key.S:
                if (!live.HasPitch)
                {
                    notifications.Flash("No guide pitches in this part");
                    break;
                }
                audio.Guide = !audio.Guide;
                notifications.Flash($"Guide {On(audio.Guide)}");
                break;

            case Key.H:
                settings.Progressive = !settings.Progressive;
                notifications.Flash(settings.Progressive ? "Highlight whole line" : "Highlight current syllable");
                break;

            case Key.L:
                settings.Shadow = !settings.Shadow;
                if (settings.Shadow && settings.Lyrics.ShadowOpacity == 0)
                    settings.Lyrics.ShadowOpacity = LyricPreferences.DefaultShadowOpacity;
                notifications.Flash($"Lyric shadow {On(settings.Shadow)}");
                break;

            case Key.K:
                settings.Centered = !settings.Centered;
                notifications.Flash(settings.Centered ? "Centered lyrics" : "Normal lyrics");
                break;

            case Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.D0 or Key.NumPad0:
                if (key is Key.D0 or Key.NumPad0)
                    settings.LyricSize = 100;
                else
                    settings.ChangeLyricSize(key is Key.OemPlus or Key.Add ? 1 : -1);

                notifications.Flash($"Lyric font size {settings.LyricSize}%");
                break;

            case Key.OemComma or Key.OemPeriod:
                settings.VideoDelayMs += key == Key.OemComma ? -10 : 10;
                notifications.Flash($"Video delay {settings.VideoDelayMs} ms");
                break;

            case Key.Left:
                live.Jump(-1);
                break;

            case Key.Right:
                live.Jump(1);
                break;

            case Key.Home:
                live.Seek(0);
                break;

            case Key.R:
                notifications.Clear();
                playback.Restart(reload: true, keepPosition: shift);
                break;
        }
    }
}
