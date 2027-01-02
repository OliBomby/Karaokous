global using static SDL2.SDL;
global using Key = Avalonia.Input.Key;
using Avalonia;
using Microsoft.Extensions.Hosting;
using System.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Karaokous;

/// <summary>
/// Loads the profile and dispatches to desktop, guest server or command-line operation.
/// </summary>
/// <param name="args">Command-line arguments without the executable name.</param>
internal sealed class Program(string[] args)
{
    const uint AttachParentProcess = 0xffffffff;
    const uint ErrorIcon = 0x10;

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBox(nint owner, string message, string title, uint type);

    /// <summary>Handles startup failures even when launched without a console on Windows.</summary>
    [STAThread]
    static int Main(string[] args)
    {
        if (args is [Separation.SeparationWorker.Command, ..])
            return Separation.SeparationWorker.Run(args);

        // Explorer starts the GUI without a console. Reuse an existing
        // terminal for --help, --server-only and other command-line output.
        bool hasConsole = !OperatingSystem.IsWindows() || AttachConsole(AttachParentProcess);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        try
        {
            return new Program(args).Run();
        }
        catch (Exception error)
        {
            if (!hasConsole && args.Length == 0)
                MessageBox(0, error.Message, "Karaokous", ErrorIcon);
            else
                Console.Error.WriteLine(error);

            return 1;
        }
    }

    readonly Settings settings = Settings.Load();
    readonly List<string> folders = [];
    string? play;
    string? theme;
    string? separate;
    bool browser;
    bool serverOnly;

    /// <summary>Applies command-line overrides before starting the selected mode.</summary>
    /// <returns>Process exit code for the selected mode.</returns>
    int Run()
    {
        if (!ReadArguments())
            return 0;

        // Exporting a single chart needs neither a library scan nor a desktop window.
        if (separate != null)
        {
            var song = Charts.Read(Path.GetFullPath(separate)).Song;
            var export = Separator.Generate(song, settings.Roformer, Console.WriteLine, default, settings.RequireGpu);
            Console.WriteLine(export.GetAwaiter().GetResult());

            return 0;
        }

        ConfigureLibrary();

        if (serverOnly)
            RunServerAsync().GetAwaiter().GetResult();
        else
            RunDesktop();

        return 0;
    }

    /// <summary>
    /// Runs the guest API against the configured library without creating a desktop window.
    /// </summary>
    /// <returns>Task completing when the standalone guest server shuts down.</returns>
    async Task RunServerAsync()
    {
        var catalog = new Catalog(settings);
        var queue = new Playlist(settings);

        await using var downloads = new MediaDownloads(new RepositoryStore(settings.Repositories), queue, settings);
        downloads.Failed += error => Console.Error.WriteLine(error.Message);
        downloads.Start();
        using var stopping = new CancellationTokenSource();
        var loading = catalog.LoadAsync(settings.ScanFolders, queue, stopping.Token);
        try
        {
            await using var server = Remote.Start(settings, catalog, queue);
            using var registration = server.Lifetime.ApplicationStopping.Register(stopping.Cancel);
            var port = new Uri(server.Urls.Single()).Port;
            Console.WriteLine($"Requests: {GuestAddress.For(settings, port).Url}");
            await loading;
            await server.WaitForShutdownAsync();
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        finally
        {
            stopping.Cancel();
            await loading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Initializes SDL audio for the lifetime of the Avalonia desktop.</summary>
    void RunDesktop()
    {
        SDL_SetMainReady();

        try
        {
            if (SDL_Init(SDL_INIT_AUDIO) != 0)
                throw new IOException(SDL_GetError());

            using var host = DesktopHost.Create(settings);
            try
            {
                AppBuilder.Configure(() => new KaraokeApplication(host, browser, play))
                    .UsePlatformDetect()
                    .StartWithClassicDesktopLifetime([]);
            }
            finally
            {
                host.StopAsync().GetAwaiter().GetResult();
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>Resolves the library and theme before opening a desktop or standalone server.</summary>
    internal Settings ConfigureLibrary()
    {
        // A direct launch must still scan the saved library to restore its guest requests.
        if (play != null)
            settings.PlaybackFolders = folders.Count == 0 ? [Path.GetDirectoryName(play)!] : folders.ToArray();
        else if (folders.Count > 0)
            settings.Folders = folders.Distinct().ToArray();

        if (settings.Port is < 0 or > 65535)
            throw new ArgumentException("Invalid web port");

        var themes = Assets.Themes();
        if (theme != null && !themes.Contains(theme))
            throw new ArgumentException($"Unknown theme {theme}");

        settings.Theme = theme ?? (themes.Contains(settings.Theme) ? settings.Theme : "default");
        if (!themes.Contains(settings.Theme))
            throw new InvalidOperationException("The default Karaokous theme is missing.");

        return settings;
    }

    /// <summary>Parses startup options and collects positional song paths.</summary>
    /// <returns>True to launch the requested mode, false when the command has already been handled.</returns>
    internal bool ReadArguments()
    {
        bool accessSpecified = false;
        bool portSpecified = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--theme":
                    theme = args[++i];
                    break;

                case "--lan" or "--local":
                    settings.Lan = args[i] == "--lan";
                    accessSpecified = true;
                    break;

                case "--port":
                    settings.Port = int.Parse(args[++i]);
                    portSpecified = true;
                    break;

                case "--url":
                    settings.Url = args[++i];
                    break;

                case "--monitor":
                    settings.Monitor = int.Parse(args[++i]);
                    break;

                case "--fullscreen":
                    settings.Fullscreen = true;
                    break;

                case "--windowed":
                    settings.Fullscreen = false;
                    break;

                case "--play":
                    play = Path.GetFullPath(args[++i]);
                    break;

                case "--separate":
                    separate = args[++i];
                    break;

                case "--roformer":
                    settings.Roformer = true;
                    break;

                case "--mdx":
                    settings.Roformer = false;
                    break;

                case "--require-gpu":
                    settings.RequireGpu = true;
                    break;

                case "--browser":
                    browser = true;
                    break;

                case "--server-only":
                    serverOnly = true;
                    break;

                case "--songdir":
                    folders.Add(Path.GetFullPath(args[++i]));
                    break;

                case "-h" or "--help":
                    Console.WriteLine("""
                        Karaokous [folders...] [--browser | --play chart.txt | --server-only]
                          --theme NAME   --monitor N   --fullscreen   --windowed
                          --local | --lan   --port N   --url URL
                          --separate chart.txt [--roformer | --mdx] [--require-gpu]
                        """);
                    return false;

                default:
                    if (args[i].StartsWith('-'))
                        throw new ArgumentException($"Unknown option {args[i]}");
                    folders.Add(Path.GetFullPath(args[i]));
                    break;
            }
        }

        // An explicit server request uses the normal listening port unless
        // the caller supplied a port, including zero for an ephemeral server.
        if ((accessSpecified || serverOnly) && !portSpecified && settings.Port == 0)
            settings.Port = Settings.DefaultPort;

        return true;
    }
}
