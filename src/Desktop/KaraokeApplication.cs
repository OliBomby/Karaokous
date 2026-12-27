using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous;

internal sealed class KaraokeApplication(IServiceProvider services) : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        // A window needs the platform services that Avalonia has just set up.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
            lifetime.MainWindow = services.GetRequiredService<MainWindow>();

        base.OnFrameworkInitializationCompleted();
    }
}
