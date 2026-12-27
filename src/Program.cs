global using static SDL2.SDL;
global using Key = Avalonia.Input.Key;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text;
using System.Globalization;

namespace Karaokous;

internal sealed class Program(string[] args)
{
    [STAThread]
    static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        return new Program(args).Run();
    }

    readonly Settings settings = Storage.Load<Settings>("settings.json");
    readonly List<string> folders = [];
    string? play;
    string? separate;
    bool browser;
    bool serverOnly;

    int Run()
    {
        try
        {
            if (!ReadArguments()) return 0;

            // Exporting a single chart needs neither a library scan nor a desktop window.
            if (separate != null)
            {
                var song = Charts.Read(Path.GetFullPath(separate)).Song;
                var export = Separator.Generate(song, settings.Roformer, Console.WriteLine, default, settings.RequireGpu);
                Console.WriteLine(export.GetAwaiter().GetResult());
                return 0;
            }

            ConfigureLibrary();
            if (serverOnly) RunServer();
            else RunDesktop();

            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    // The headless server needs a complete library before accepting requests.
    // The desktop can show its home screen while the same scan is in progress.
    void RunServer()
    {
        var catalog = new Catalog();
        var queue = new Playlist(settings);
        catalog.Scan(settings.Folders);
        queue.Restore(catalog.Songs);
        var server = Remote.Start(settings, catalog, queue);
        Console.WriteLine($"Requests: {server.Urls.Single()}");

        try { server.WaitForShutdownAsync().GetAwaiter().GetResult(); }
        finally { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    void RunDesktop()
    {
        SDL_SetMainReady();
        try
        {
            using var host = DesktopHost.Create(settings);
            host.Start();
            try
            {
                if (SDL_Init(SDL_INIT_AUDIO) != 0) throw new IOException(SDL_GetError());

                var desktop = host.Services.GetRequiredService<Desktop>();
                desktop.Open(browser, play);
                AppBuilder.Configure(() => new KaraokeApplication(host.Services))
                    .UsePlatformDetect()
                    .StartWithClassicDesktopLifetime([]);
            }
            finally { host.StopAsync().GetAwaiter().GetResult(); }
        }
        finally { SDL_Quit(); }
    }

    void ConfigureLibrary()
    {
        if (play != null && folders.Count == 0) folders.Add(Path.GetDirectoryName(play)!);
        if (folders.Count > 0) settings.Folders = folders.Distinct().ToArray();
        if (settings.Folders.Length == 0)
            settings.Folders = [Path.Combine(Storage.UserProfile, "Songs")];

        if (settings.Port is < 0 or > 65535) throw new ArgumentException("Invalid web port");
        if (!Assets.Themes().Contains(settings.Theme)) throw new ArgumentException($"Unknown theme {settings.Theme}");
    }

    bool ReadArguments()
    {
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--theme": settings.Theme = args[++i]; break;

                case "--lan": settings.Lan = true; break;
                case "--local": settings.Lan = false; break;
                case "--port": settings.Port = int.Parse(args[++i]); break;
                case "--url": settings.Url = args[++i]; break;

                case "--monitor": settings.Monitor = int.Parse(args[++i]); break;
                case "--fullscreen": settings.Fullscreen = true; break;
                case "--windowed": settings.Fullscreen = false; break;
                case "--play": play = Path.GetFullPath(args[++i]); break;

                case "--separate": separate = args[++i]; break;
                case "--roformer": settings.Roformer = true; break;
                case "--mdx": settings.Roformer = false; break;
                case "--require-gpu": settings.RequireGpu = true; break;

                case "--browser": browser = true; break;
                case "--server-only": serverOnly = true; break;
                case "--songdir": folders.Add(Path.GetFullPath(args[++i])); break;

                case "-h" or "--help":
                    Console.WriteLine("""
                        Karaokous [folders...] [--browser | --play chart.txt | --server-only]
                          --theme NAME   --monitor N   --fullscreen   --windowed
                          --local | --lan   --port N   --url URL
                          --separate chart.txt [--roformer | --mdx] [--require-gpu]
                        """);
                    return false;
                default:
                    if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option {args[i]}");
                    folders.Add(Path.GetFullPath(args[i]));
                    break;
            }
        }

        return true;
    }
}
