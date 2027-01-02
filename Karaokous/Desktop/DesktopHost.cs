using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Karaokous;

/// <summary>
/// Registers the shared services, playback sessions and screen models for one desktop host.
/// </summary>
internal static class DesktopHost
{
    /// <summary>Constructs the service registrations and lifetime for one desktop run.</summary>
    /// <param name="settings">Active profile and playback preferences.</param>
    /// <param name="repositoryClient">Optional HTTP client for repository transfers.</param>
    /// <returns>Configured host ready to start on the Avalonia dispatcher.</returns>
    public static IHost Create(Settings settings, HttpClient? repositoryClient = null)
    {
        // The player has already read its command line and profile. Ignore
        // unrelated appsettings files in the directory it launched from.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true
        });

        var services = builder.Services;

        services.AddSingleton(settings);
        services.AddSingleton(new RepositoryStore(settings.Repositories, repositoryClient));
        services.AddSingleton<Catalog>();
        services.AddSingleton<Playlist>();
        services.AddSingleton<GuestServer>();
        services.AddSingleton<Notifications>();

        // The host starts and stops the very same jobs the screens use.
        services.AddSingleton<BackgroundJobs>();
        services.AddHostedService(provider => provider.GetRequiredService<BackgroundJobs>());

        // These live for one desktop run. The browser and singing
        // screens own the much shorter lifetimes of previews and songs.
        services.AddSingleton<Display>();
        services.AddSingleton<MenuMusic>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<SongBrowser>();
        services.AddSingleton<BrowserPlayback>();
        services.AddSingleton<BrowserViewModel>();
        services.AddSingleton<PlaybackSession>();
        services.AddSingleton<SingingViewModel>();
        services.AddSingleton<Navigation>();
        services.AddSingleton<Desktop>();
        services.AddSingleton<MenuPresenter>();
        services.AddSingleton<MainWindow>();

        return builder.Build();
    }
}
