namespace Karaokous;

/// <summary>
/// Applies monitor, fullscreen and theme choices across the window and rendering resources.
/// </summary>
internal sealed class Display(Settings settings) : IDisposable
{
    Canvas? canvas;

    public Canvas Canvas => canvas ??= new(settings);
    public string Theme => settings.Theme;
    public int MonitorCount { get; set; } = 1;
    public int Monitor => settings.Monitor;
    public bool Fullscreen => settings.Fullscreen;

    public event Action? Changed;

    /// <summary>Updates the saved fullscreen choice and requests a matching window state.</summary>
    public void SetFullscreen(bool enabled)
    {
        settings.Fullscreen = enabled;
        Changed?.Invoke();
    }

    /// <summary>Changes the preferred screen for the next window placement.</summary>
    public void SetMonitor(int monitor)
    {
        if (settings.Monitor == monitor)
            return;

        settings.Monitor = monitor;
        Changed?.Invoke();
    }

    /// <summary>Replaces the current palette and invalidates artwork from the previous theme.</summary>
    public void SetTheme(string theme)
    {
        if (settings.Theme == theme)
            return;

        settings.Theme = theme;
        canvas?.Dispose();
        canvas = null;
    }

    public void Dispose() => canvas?.Dispose();
}
