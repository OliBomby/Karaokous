using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>Owns Avalonia startup and coordinates the window's lifetime with the .NET host.</summary>
/// <param name="host">Desktop service host started on the dispatcher.</param>
/// <param name="browser">Whether to open directly in the browser.</param>
/// <param name="play">Optional chart to open after startup.</param>
internal sealed class KaraokeApplication(IHost host, bool browser, string? play) : Application
{
    /// <summary>
    /// Attaches the desktop window and starts services once Avalonia can process UI work.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            // Restoring the queue can post to the dispatcher from a worker immediately.
            // Start the host only after Avalonia has established its UI thread.
            host.Start();
            var window = host.Services.GetRequiredService<MainWindow>();
            var desktop = host.Services.GetRequiredService<Desktop>();
            var shutdown = host.Services.GetRequiredService<IHostApplicationLifetime>();

            var stopping = shutdown.ApplicationStopping.Register(() => Dispatcher.UIThread.Post(window.Close));
            window.Closed += (_, _) => stopping.Dispose();
            window.Opened += async (_, _) => await desktop.OpenAsync(browser, play);
            lifetime.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
