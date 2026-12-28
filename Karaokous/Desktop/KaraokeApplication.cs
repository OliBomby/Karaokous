using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>Owns Avalonia startup and coordinates the window's lifetime with the .NET host.</summary>
internal sealed class KaraokeApplication(IServiceProvider services, bool browser, string? play) : Application
{
    /// <summary>
    /// Attaches the desktop window and starts services once Avalonia can process UI work.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            // Resolve controls after Avalonia has a platform and a UI thread.
            var window = services.GetRequiredService<MainWindow>();
            var desktop = services.GetRequiredService<Desktop>();
            var host = services.GetRequiredService<IHostApplicationLifetime>();

            var stopping = host.ApplicationStopping.Register(() => Dispatcher.UIThread.Post(window.Close));
            window.Closed += (_, _) => stopping.Dispose();
            window.Opened += async (_, _) => await desktop.OpenAsync(browser, play);
            lifetime.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
