namespace Karaokous;

// Home and Configure share one track. Changing a setting should only
// restart it when the theme resolves to a different file or output device.
internal sealed class MenuMusic(Settings settings) : IDisposable
{
    AudioPlayer? player;
    string? theme;
    string? output;

    public void Update()
    {
        if (theme != settings.Theme || output != settings.Output) PlayTheme();

        if (player?.Error is string error)
        {
            Console.Error.WriteLine($"Skipping menu music: {error}");
            ClosePlayer();
        }
        else if (player?.Finished == true) ClosePlayer();
    }

    void PlayTheme()
    {
        theme = settings.Theme;
        string? path = Assets.Find(theme, "menu.ogg");
        if (player?.Mix == path && output == settings.Output) return;

        ClosePlayer();
        output = settings.Output;
        if (path == null) return;

        // An unavailable audio device must not block access to Configure.
        try { player = AudioPlayer.PlayMenuMusic(settings, path); }
        catch (IOException error) { Console.Error.WriteLine($"Skipping menu music: {error.Message}"); }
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
