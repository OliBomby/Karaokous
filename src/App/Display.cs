namespace Karaokous;

// The active song owns textures on this canvas. Changing displays only
// moves the window. A theme switch replaces the canvas and its font cache.
internal sealed class Display(Settings settings) : IDisposable
{
    Canvas? canvas;
    public Canvas Canvas => canvas ??= new(settings);
    public string Theme => settings.Theme;
    public int MonitorCount { get; set; } = 1;
    public int Monitor => settings.Monitor;
    public bool Fullscreen => settings.Fullscreen;

    public event Action? Changed;

    public void SetFullscreen(bool enabled)
    {
        settings.Fullscreen = enabled;
        Changed?.Invoke();
    }

    public void SetMonitor(int monitor)
    {
        if (settings.Monitor == monitor) return;
        settings.Monitor = monitor;
        Changed?.Invoke();
    }

    public void SetTheme(string theme)
    {
        if (settings.Theme == theme) return;
        settings.Theme = theme;
        canvas?.Dispose();
        canvas = null;
    }

    public void Dispose() => canvas?.Dispose();
}
