namespace Karaokous;

// Home and Configure share one track. Changing a setting should only
// restart it when the theme resolves to a different file or output device.
internal sealed class MenuMusic(Settings settings) : IDisposable
{
    AudioPlayer? player;
    string? theme;
    string? output;

    public void Play()
    {
        if (theme == settings.Theme && output == settings.Output) return;
        theme = settings.Theme;
        string? path = Assets.Find(theme, "menu.ogg");
        if (player?.Mix == path && output == settings.Output) return;

        ClosePlayer();
        output = settings.Output;
        if (path == null) return;

        // An unavailable audio device must not block access to Configure.
        try
        {
            player = AudioPlayer.PlayMenuMusic(settings, path);
            player.Ended += OnEnded;
        }
        catch (IOException error) { Console.Error.WriteLine($"Skipping menu music: {error.Message}"); }
    }

    void OnEnded()
    {
        if (player?.Error is string error) Console.Error.WriteLine($"Skipping menu music: {error}");
        ClosePlayer();
    }

    public void TogglePause()
    {
        if (player != null) player.Pause(!player.Paused);
    }

    void ClosePlayer()
    {
        player?.Dispose();
        player = null;
    }

    public void Stop()
    {
        ClosePlayer();
        theme = null;
    }

    public void Dispose() => Stop();
}
