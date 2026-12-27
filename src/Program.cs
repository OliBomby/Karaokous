global using static SDL2.SDL;
global using static SDL2.SDL.SDL_Keycode;
using Microsoft.Extensions.Hosting;
using Karaokous;
using System.Text;
using System.Globalization;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var settings = Storage.Load<Settings>("settings.json");
var folders = new List<string>();
string? play = null;
string? separate = null;
bool browser = false;
bool serverOnly = false;

try
{
    if (!ReadArguments()) return 0;

    // Exporting a single chart needs neither a library scan nor an SDL window.
    if (separate != null)
    {
        var song = Charts.Read(Path.GetFullPath(separate)).Song;
        var export = Separator.Generate(song, settings.Roformer, Console.WriteLine, default, settings.RequireGpu);
        Console.WriteLine(export.GetAwaiter().GetResult());
        return 0;
    }

    ConfigureLibrary();
    var catalog = new Catalog();
    var queue = new Playlist(settings);
    var scan = Task.Run(() =>
    {
        catalog.Scan(settings.Folders);
        queue.Restore(catalog.Songs);
    });

    if (serverOnly) RunServer(catalog, queue, scan);
    else RunDesktop(catalog, queue, scan);

    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}

// The headless server needs a complete library before accepting requests.
// The desktop can show its home screen while the same scan is in progress.
void RunServer(Catalog catalog, Playlist queue, Task scan)
{
    scan.GetAwaiter().GetResult();
    var server = Remote.Start(settings, catalog, queue);
    Console.WriteLine($"Requests: {server.Urls.Single()}");

    try { server.WaitForShutdownAsync().GetAwaiter().GetResult(); }
    finally { server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
}

void RunDesktop(Catalog catalog, Playlist queue, Task scan)
{
    SDL_SetMainReady();
    if (SDL_Init(SDL_INIT_AUDIO | SDL_INIT_VIDEO) != 0) throw new IOException(SDL_GetError());
    try
    {
        using var desktop = new Desktop(settings, catalog, queue);
        desktop.Run(scan, browser, play);
    }
    finally { SDL_Quit(); }
}

void ConfigureLibrary()
{
    if (play != null && folders.Count == 0) folders.Add(Path.GetDirectoryName(play)!);
    if (folders.Count > 0) settings.Folders = folders.Distinct().ToArray();
    if (settings.Folders.Length == 0)
        settings.Folders = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Songs")];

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
