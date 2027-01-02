namespace Karaokous;

/// <summary>Keeps a single looping player alive while moving between Home and Configure.</summary>
/// <param name="settings">Active profile and playback preferences.</param>
internal sealed class MenuMusic(Settings settings) : IDisposable
{
    AudioPlayer? player;
    string? theme;
    string? output;

    /// <summary>
    /// Starts or retains the current theme's menu track, including its default fallback.
    /// </summary>
    public void Play()
    {
        if (theme == settings.Theme && output == settings.Output)
            return;

        theme = settings.Theme;

        string? path = Assets.Find(theme, "menu.ogg");

        if (player?.Mix == path && output == settings.Output)
            return;

        ClosePlayer();
        output = settings.Output;

        if (path == null)
            return;

        // An unavailable audio device must not block access to Configure.
        try
        {
            player = AudioPlayer.PlayMenuMusic(settings, path);
            player.Ended += OnEnded;
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"Skipping menu music: {error.Message}");
        }
    }

    /// <summary>The decoder loops the track. Release the player if decoding stops.</summary>
    void OnEnded()
    {
        if (player?.Error is string error)
            Console.Error.WriteLine($"Skipping menu music: {error}");

        ClosePlayer();
    }

    /// <summary>Toggles playback without forgetting the current position.</summary>
    public void TogglePause()
    {
        if (player != null)
            player.Pause(!player.Paused);
    }

    /// <summary>Detaches end notifications before releasing the player.</summary>
    void ClosePlayer()
    {
        player?.Dispose();
        player = null;
    }

    /// <summary>Ends the menu music session when leaving the menu screens.</summary>
    public void Stop()
    {
        ClosePlayer();
        theme = null;
    }

    public void Dispose() => Stop();
}
