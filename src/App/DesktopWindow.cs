namespace Karaokous;

// A theme or monitor change replaces the window and its texture cache.
// Screens always fetch the current canvas when opening a preview or song.
internal sealed class DesktopWindow(Settings settings) : IDisposable
{
    public Canvas Canvas { get; private set; } = new(settings);

    public void SetFullscreen(bool enabled)
    {
        settings.Fullscreen = enabled;
        Canvas.Fullscreen(enabled);
    }

    public void Reopen()
    {
        var old = Canvas;
        Canvas = new Canvas(settings);
        old.Dispose();
    }

    public void Dispose() => Canvas.Dispose();
}
