global using static SDL2.SDL;
global using static SDL2.SDL.SDL_Keycode;
using Microsoft.Extensions.Hosting;
using Karaoke;
using System.Text;
using System.Globalization;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var settings = Storage.Load<Settings>("settings.json");
var folders = new List<string>();
string? play = null, separate = null;
bool browser = false, serverOnly = false;
try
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
                    Karaoke [folders...] [--browser | --play chart.txt | --server-only]
                      --theme NAME   --monitor N   --fullscreen   --windowed
                      --local | --lan   --port N   --url URL
                      --separate chart.txt [--roformer | --mdx] [--require-gpu]
                    """);
                return 0;
            default:
                if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option {args[i]}");
                folders.Add(Path.GetFullPath(args[i]));
                break;
        }
    }

    if (separate != null)
    {
        var song = Charts.Read(Path.GetFullPath(separate)).Song;
        var path = Separator.Generate(song, settings.Roformer, Console.WriteLine, default, settings.RequireGpu).GetAwaiter().GetResult();
        Console.WriteLine(path);
        return 0;
    }

    if (play != null && folders.Count == 0) folders.Add(Path.GetDirectoryName(play)!);
    if (folders.Count > 0) settings.Folders = folders.Distinct().ToArray();
    if (settings.Folders.Length == 0)
        settings.Folders = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Songs")];
    if (settings.Port is < 0 or > 65535) throw new ArgumentException("Invalid web port");
    if (!Assets.Themes().Contains(settings.Theme)) throw new ArgumentException($"Unknown theme {settings.Theme}");

    var catalog = new Catalog();
    var queue = new Playlist(settings);
    var scan = Task.Run(() =>
    {
        catalog.Scan(settings.Folders);
        queue.Restore(catalog.Songs);
    });

    if (serverOnly)
    {
        scan.GetAwaiter().GetResult();
        var server = Remote.Start(settings, catalog, queue);
        Console.WriteLine($"Requests: {server.Urls.Single()}");
        try { server.WaitForShutdownAsync().GetAwaiter().GetResult(); }
        finally { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        return 0;
    }

    Native.Register();
    SDL_SetMainReady();
    if (SDL_Init(SDL_INIT_AUDIO | SDL_INIT_VIDEO) != 0) throw new IOException(SDL_GetError());
    try
    {
        using var desktop = new Desktop(settings, catalog, queue);
        desktop.Run(scan, browser, play);
    }
    finally { SDL_Quit(); }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
